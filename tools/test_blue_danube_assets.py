#!/usr/bin/env python3
"""Tool code. The tests of the fetch and the check of the Blue Danube art (tools/blue-danube-assets/fetch.py): the
approval record, the source cache, the staging folder, the download and the list of sidecars and cooked models.

    nix develop --command python3 -I tools/test_blue_danube_assets.py

The standard library only. No test touches the network or the real package: each one works in a new folder, and a fake
download function stands in for HTTPS. In the assets shell, where TERTIUS_BLENDER names Blender, the file also runs the
habitat overlay's own check (tools/blue-danube-assets/check_habitat.py):

    nix develop .#assets --command python3 -I tools/test_blue_danube_assets.py
"""

import hashlib
import importlib.util
import json
import os
import subprocess
import tempfile
import unittest
from pathlib import Path

TOOLS = Path(__file__).resolve().parent


def _load(name, file):
    spec = importlib.util.spec_from_file_location(name, TOOLS / file)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


fetch = _load("fetch", "blue-danube-assets/fetch.py")
pioneer = _load("pioneer", "blue-danube-assets/pioneer.py")


def pin(data):
    return {"url": "https://example.org/" + hashlib.md5(data).hexdigest(), "bytes": len(data),
            "sha256": "sha256:" + hashlib.sha256(data).hexdigest()}


class FakeServer:
    """A download function that serves fixed bytes per URL and counts its requests."""

    def __init__(self, files=None):
        self.files = dict(files or {})
        self.requests = []

    def __call__(self, url, limit):
        self.requests.append((url, limit))
        if url not in self.files:
            raise fetch.FetchError(f"AS9005: {url} did not answer")
        return self.files[url][: limit + 1]


class Folder(unittest.TestCase):
    def setUp(self):
        self._dir = tempfile.TemporaryDirectory()
        self.root = Path(self._dir.name)

    def tearDown(self):
        self._dir.cleanup()


class TheApprovalRecord(unittest.TestCase):
    """The approval pins the fetch record: a changed URL, size or hash needs a new approval (asset-pipeline.md, AS9007)."""

    def source(self):
        files = {"a.dae": pin(b"mesh"), "a.dds": pin(b"texture")}
        source = {"files": files, "approved": {"on": "2026-11-24", "record": ""}}
        source["approved"]["record"] = fetch.approval_record(source)
        return source

    def test_the_record_is_the_sha256_of_the_canonical_json_of_the_files_and_archives(self):
        source = self.source()
        canonical = json.dumps({"archives": {}, "files": source["files"]}, sort_keys=True, separators=(",", ":"))
        self.assertEqual(fetch.approval_record(source), "sha256:" + hashlib.sha256(canonical.encode()).hexdigest())

    def test_a_record_that_matches_its_approval_passes(self):
        fetch.check_approval(self.source())

    def test_a_file_whose_hash_changed_after_the_approval_is_refused(self):
        source = self.source()
        source["files"]["a.dae"]["sha256"] = "sha256:" + "0" * 64
        with self.assertRaisesRegex(fetch.FetchError, "AS9007"):
            fetch.check_approval(source)

    def test_a_record_without_an_approval_is_refused(self):
        source = self.source()
        del source["approved"]
        with self.assertRaisesRegex(fetch.FetchError, "AS9007"):
            fetch.check_approval(source)


class TheSourceCache(Folder):
    """ensure_file puts exactly the pinned bytes at the destination, or nothing."""

    def test_a_cached_file_with_the_pinned_hash_is_ready_and_nothing_downloads(self):
        data = b"cached"
        dest = self.root / "cache" / "a.dae"
        dest.parent.mkdir(parents=True)
        dest.write_bytes(data)
        server = FakeServer()
        status = fetch.ensure_file(pin(data), dest, fetch.Staging(None), server)
        self.assertEqual(status, "ready")
        self.assertEqual(server.requests, [])

    def test_a_missing_file_downloads_from_its_pinned_url(self):
        data = b"downloaded bytes"
        entry = pin(data)
        dest = self.root / "cache" / "sub" / "a.dae"
        status = fetch.ensure_file(entry, dest, fetch.Staging(None), FakeServer({entry["url"]: data}))
        self.assertEqual(status, "downloaded")
        self.assertEqual(dest.read_bytes(), data)

    def test_a_cached_file_with_another_hash_counts_as_missing_and_is_replaced(self):
        data = b"the approved bytes"
        entry = pin(data)
        dest = self.root / "a.dae"
        dest.write_bytes(b"other bytes of a tampered copy")
        status = fetch.ensure_file(entry, dest, fetch.Staging(None), FakeServer({entry["url"]: data}))
        self.assertEqual(status, "downloaded")
        self.assertEqual(dest.read_bytes(), data)

    def test_a_download_with_other_bytes_fails_and_leaves_no_file(self):
        entry = pin(b"the approved bytes")
        dest = self.root / "a.dae"
        server = FakeServer({entry["url"]: b"the served bytes!!"})
        with self.assertRaisesRegex(fetch.FetchError, "AS9006"):
            fetch.ensure_file(entry, dest, fetch.Staging(None), server)
        self.assertEqual(list(self.root.iterdir()), [])

    def test_the_download_reads_at_most_one_byte_past_the_pinned_size(self):
        data = b"12345"
        entry = pin(data)
        server = FakeServer({entry["url"]: data + b"a file that grew"})
        with self.assertRaisesRegex(fetch.FetchError, "AS9006"):
            fetch.ensure_file(entry, self.root / "a.dae", fetch.Staging(None), server)
        self.assertEqual(server.requests, [(entry["url"], 5)])

    def test_a_failed_request_keeps_the_error_of_the_download(self):
        with self.assertRaisesRegex(fetch.FetchError, "AS9005"):
            fetch.ensure_file(pin(b"x"), self.root / "a.dae", fetch.Staging(None), FakeServer())


class TheStagingFolder(Folder):
    """A staging folder holds copies of approved files at any path; only a copy with the pinned hash is used."""

    def test_a_staged_copy_with_the_pinned_hash_is_copied_and_nothing_downloads(self):
        data = b"staged texture"
        staged = self.root / "staging" / "deep" / "other-name.dds"
        staged.parent.mkdir(parents=True)
        staged.write_bytes(data)
        server = FakeServer()
        dest = self.root / "cache" / "a.dds"
        status = fetch.ensure_file(pin(data), dest, fetch.Staging(self.root / "staging"), server)
        self.assertEqual(status, "staged")
        self.assertEqual(dest.read_bytes(), data)
        self.assertEqual(server.requests, [])

    def test_a_staged_file_of_the_same_size_and_another_hash_is_skipped_for_the_download(self):
        data = b"approved"
        staged = self.root / "staging" / "a.dds"
        staged.parent.mkdir(parents=True)
        staged.write_bytes(b"tampered")
        entry = pin(data)
        dest = self.root / "cache" / "a.dds"
        status = fetch.ensure_file(entry, dest, fetch.Staging(self.root / "staging"), FakeServer({entry["url"]: data}))
        self.assertEqual(status, "downloaded")
        self.assertEqual(dest.read_bytes(), data)


class TheSidecars(Folder):
    """load_sidecars finds every sidecar below the art folder, and names its cooked model."""

    def write(self, relative, content):
        path = self.root / "assets" / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps(content))
        return path

    def test_each_sidecar_names_its_source_and_its_cooked_model_by_the_source_file_name(self):
        self.write("ship/shuttle.model.import.json", {"source": {"files": {}}, "convert": {"kind": "pioneer"}})
        self.write("props/box.gltf.import.json", {"source": {"files": {}}, "convert": {"kind": "gltf"}})
        sidecars = fetch.load_sidecars(self.root / "assets")
        self.assertEqual([s.model for s in sidecars], ["props/box.gltf", "ship/shuttle.model"])
        self.assertEqual(sidecars[1].folder, Path("ship"))
        self.assertEqual(sidecars[1].convert, {"kind": "pioneer"})

    def test_the_cooked_model_lies_in_the_folder_named_after_its_source(self):
        self.write("ship/shuttle.model.import.json", {"source": {"files": {}}, "convert": {"kind": "pioneer"}})
        (sidecar,) = fetch.load_sidecars(self.root / "assets")
        self.assertEqual(sidecar.cooked(self.root / "bin" / "assets"),
                         self.root / "bin" / "assets" / "ship" / "shuttle.model" / "model.glb")

    def test_the_fetched_files_lie_in_the_source_cache_beside_the_sidecars_path(self):
        self.write("ship/shuttle.model.import.json",
                   {"source": {"files": {"textures/a.dds": pin(b"a")}}, "convert": {"kind": "pioneer"}})
        (sidecar,) = fetch.load_sidecars(self.root / "assets")
        self.assertEqual(sidecar.cached("textures/a.dds", self.root / "sources"),
                         self.root / "sources" / "ship" / "textures" / "a.dds")


class PioneersMaterialFile(unittest.TestCase):
    """parse_model_file reads the textures and flags of each material block of a .model file."""

    TEXT = """version 2
material "facade_window" {
	shader "multi"
	texture diffuse  "facades_diff.dds"
	texture glow     "facades_glow.dds"
	opacity 40
		render_state {
		blend alpha
		depth_write off
	}
}
# a comment
material "facade" {
	texture diffuse "facades_diff.dds"
	diffuse 0.75 0.75 0.75
	unlit
}
lod 100 {
	mesh "station_hub_B.dae"
}
"""

    def test_a_material_keeps_its_diffuse_and_glow_textures(self):
        window = pioneer.parse_model_file(self.TEXT)["facade_window"]
        self.assertEqual((window.diffuse, window.glow), ("facades_diff.dds", "facades_glow.dds"))

    def test_the_render_state_block_inside_a_material_does_not_end_it(self):
        window = pioneer.parse_model_file(self.TEXT)["facade_window"]
        self.assertEqual((window.opacity, window.blend_alpha), (40.0, True))

    def test_unlit_and_the_diffuse_color_are_read(self):
        facade = pioneer.parse_model_file(self.TEXT)["facade"]
        self.assertEqual((facade.unlit, facade.diffuse_color, facade.glow), (True, (0.75, 0.75, 0.75), None))

    def test_blocks_outside_materials_make_no_material(self):
        self.assertEqual(sorted(pioneer.parse_model_file(self.TEXT)), ["facade", "facade_window"])


class PioneersColladaMeshes(unittest.TestCase):
    """read_collada returns the triangles of each geometry and the world matrix of each placed instance."""

    TEXT = """<?xml version="1.0"?>
<COLLADA xmlns="http://www.collada.org/2005/11/COLLADASchema" version="1.4.1">
 <library_materials><material id="hull-material" name="hull"/></library_materials>
 <library_geometries><geometry id="quad-mesh"><mesh>
  <source id="p"><float_array count="12">0 0 0 1 0 0 1 1 0 0 1 0</float_array>
   <technique_common><accessor stride="3"/></technique_common></source>
  <source id="n"><float_array count="3">0 0 1</float_array><technique_common><accessor stride="3"/></technique_common></source>
  <source id="t0"><float_array count="8">0 0 1 0 1 1 0 1</float_array><technique_common><accessor stride="2"/></technique_common></source>
  <source id="t1"><float_array count="2">9 9</float_array><technique_common><accessor stride="2"/></technique_common></source>
  <vertices id="v"><input semantic="POSITION" source="#p"/></vertices>
  <polylist material="hull-material" count="1">
   <input semantic="VERTEX" source="#v" offset="0"/><input semantic="NORMAL" source="#n" offset="1"/>
   <input semantic="TEXCOORD" source="#t1" offset="2" set="1"/><input semantic="TEXCOORD" source="#t0" offset="3" set="0"/>
   <vcount>4</vcount><p>0 0 0 0 1 0 0 1 2 0 0 2 3 0 0 3</p></polylist>
  <lines count="1"><input semantic="VERTEX" source="#v" offset="0"/><p>0 1</p></lines>
 </mesh></geometry></library_geometries>
 <library_visual_scenes><visual_scene id="s">
  <node name="body"><matrix>1 0 0 10 0 1 0 0 0 0 1 0 0 0 0 1</matrix>
   <node name="panel"><matrix>2 0 0 0 0 2 0 0 0 0 2 0 0 0 0 1</matrix>
    <instance_geometry url="#quad-mesh"><bind_material><technique_common>
     <instance_material symbol="hull-material" target="#hull-material"/></technique_common></bind_material></instance_geometry>
   </node>
   <node name="navlight_red_001"><matrix>1 0 0 0 0 1 0 0 0 0 1 0 0 0 0 1</matrix>
    <instance_geometry url="#quad-mesh"/></node>
  </node>
 </visual_scene></library_visual_scenes>
</COLLADA>"""

    def read(self):
        return pioneer.read_collada(self.TEXT, ["navlight"])

    def test_a_quad_becomes_two_triangles_that_keep_its_winding(self):
        geometries, _, _ = self.read()
        (primitive,) = geometries["#quad-mesh"].primitives
        self.assertEqual([c[0] for c in primitive.corners], [0, 1, 2, 0, 2, 3])

    def test_the_first_texture_set_gives_the_uvs(self):
        geometries, _, _ = self.read()
        (primitive,) = geometries["#quad-mesh"].primitives
        self.assertEqual([c[2] for c in primitive.corners[:3]], [(0, 0), (1, 0), (1, 1)])

    def test_an_instance_carries_the_product_of_its_parents_matrices(self):
        _, instances, _ = self.read()
        (panel,) = instances
        self.assertEqual(panel.matrix[0], (2.0, 0.0, 0.0, 10.0))
        self.assertEqual(panel.materials, {"hull-material": "hull"})

    def test_a_node_with_a_dropped_prefix_is_left_out_and_listed(self):
        _, instances, dropped = self.read()
        self.assertEqual(([i.node for i in instances], dropped), (["panel"], ["navlight_red_001"]))


class TheEarthMaterial(unittest.TestCase):
    def test_southward_and_eastward_rises_tilt_the_normal_north_and_west(self):
        import numpy as np
        earth = _load("earth", "blue-danube-assets/earth.py")
        rows, columns = 8, 16
        y, x = np.indices((rows + 1, columns + 1))
        elevation = 1000 + x * 50 + y * 75
        clear = np.zeros((rows, columns))
        maps, water = earth.surface_maps(np.zeros((rows, columns, 3)), clear, elevation)
        normal = maps["normal"][3, 4] * 2 - 1
        north_spacing = 6371000 * np.pi / rows
        east_spacing = north_spacing * np.sin(3.5 * np.pi / rows)
        self.assertAlmostEqual(normal[0] / normal[2], -50 / east_spacing, places=10)
        self.assertAlmostEqual(normal[1] / normal[2], 75 / north_spacing, places=10)

    def test_ocean_floor_relief_cannot_tilt_the_water_and_clouds_break_its_glint(self):
        import numpy as np
        earth = _load("earth", "blue-danube-assets/earth.py")
        elevation = -1 - np.arange(45).reshape(5, 9)
        clouds = np.zeros((4, 8))
        clouds[:, 4:] = 1
        color = np.broadcast_to([0.01, 0.03, 0.10], (4, 8, 3))
        maps, water = earth.surface_maps(color, clouds, elevation)
        np.testing.assert_array_equal(maps["normal"], np.broadcast_to([0.5, 0.5, 1], color.shape))
        self.assertLess(maps["roughness"][1, 1], maps["roughness"][1, 5])
        mixed = earth.cloud_color(color, clouds, water)
        self.assertGreater(mixed[0, 0, 2], color[0, 0, 2], "deep water returns some blue daylight")
        self.assertGreater(mixed[:, 4:].min(), 0.8)

    def test_the_coastal_ocean_normal_stays_level_next_to_a_mountain(self):
        import numpy as np
        earth = _load("earth", "blue-danube-assets/earth.py")
        elevation = np.full((5, 9), -100, dtype=float)
        elevation[:, 4:] = 1500
        color = np.broadcast_to([0.02, 0.03, 0.12], (4, 8, 3))
        maps, water = earth.surface_maps(color, np.zeros((4, 8)), elevation)
        np.testing.assert_array_equal(maps["normal"][water], np.tile([0.5, 0.5, 1], (water.sum(), 1)))

    def test_filtering_past_the_north_pole_samples_the_opposite_longitude_of_the_same_cap(self):
        import numpy as np
        from PIL import Image
        earth = _load("earth", "blue-danube-assets/earth.py")
        pixels = np.zeros((128, 256, 3), dtype=np.uint8)
        pixels[1, 130] = [10, 50, 250]
        image = Image.fromarray(pixels)
        self.assertEqual(earth.polar_border(image, normal=False).getpixel((2, 0)), (10, 50, 250))
        self.assertEqual(earth.polar_border(image, normal=True).getpixel((2, 0)), (245, 205, 250))


class TheCookedHullNormals(unittest.TestCase):
    def test_one_spoke_tile_spans_32_metres_and_the_wrap_crosses_the_seam_continuously(self):
        import math
        import numpy as np
        industrial = _load("industrial", "blue-danube-assets/industrial.py")
        points = [(x, 56.7 * math.cos(a), 56.7 * math.sin(a) - 14.6)
                  for x, a in ((0, math.pi - 0.02), (32, math.pi - 0.02), (0, -math.pi + 0.02))]
        uv = np.asarray(industrial.spoke_uvs(points))
        np.testing.assert_allclose(uv[1] - uv[0], [1, 0])
        np.testing.assert_allclose(uv[2] - uv[0], [0, 22 * 0.04 / math.tau])

    def test_a_rising_height_field_tilts_the_normal_downhill_at_the_measured_slope(self):
        import numpy as np
        industrial = _load("industrial", "blue-danube-assets/industrial.py")
        v, u = np.indices((8, 8)) * 0.125
        normal = 2 * industrial.surface_normal(0.3 * u - 0.4 * v, 0.125) - 1
        np.testing.assert_allclose(normal[4, 4], np.array([-0.3, 0.4, 1]) / np.sqrt(1.25))

    def test_the_facade_window_has_a_recessed_lip_and_a_level_pane(self):
        import numpy as np
        industrial = _load("industrial", "blue-danube-assets/industrial.py")
        normal = 2 * industrial.station_atlas_normal("facade")[::-1] - 1
        size = len(normal)
        # Cross the top reveal of the fourth pane in the first row.
        section = normal[int(30 * size / 480):int(34.5 * size / 480), int(80 * size / 480)]
        # Image rows increase downwards, opposite Blender's V axis.
        depth = -(section[:, 1] / section[:, 2]).sum() * 104 / size
        self.assertAlmostEqual(depth, 0.075, places=4)
        np.testing.assert_array_equal(section[-1], [0, 0, 1])

    def test_opaque_station_surfaces_share_their_relief_with_each_emission_group(self):
        import struct
        cooked = TOOLS.parent / "content/tertius.demo/bin/assets/blue-danube/orbital-station"
        model = next(cooked.glob("*/model.glb"), None)
        if not model:
            self.skipTest("needs cooked Blue Danube station")
        with model.open("rb") as glb:
            glb.seek(12)
            length, _ = struct.unpack("<II", glb.read(8))
            doc = json.loads(glb.read(length))
        glow = json.loads(model.with_name("report.json").read_text())["glow"]
        materials = {mat["name"]: mat for mat in doc["materials"]}
        for name in ("facade", "floor", "tunnels", "strut"):
            with self.subTest(material=name):
                self.assertIn("normalTexture", materials[name])
                for group in glow.get("hub/" + name, {}).get("groups", []):
                    copy = materials[group["material"]]
                    base_texture = doc["textures"][materials[name]["normalTexture"]["index"]]
                    glow_texture = doc["textures"][copy["normalTexture"]["index"]]
                    self.assertEqual(glow_texture["source"], base_texture["source"])
                    strength = copy["extensions"]["KHR_materials_emissive_strength"]["emissiveStrength"]
                    for factor, source in zip(copy["emissiveFactor"], group["linearColor"]):
                        self.assertAlmostEqual(factor * strength, 60 * source, delta=0.0031)
        for mesh in doc["meshes"]:
            for part in mesh["primitives"]:
                material = doc["materials"][part["material"]]
                if material["name"].split(".")[0] in ("facade", "floor", "tunnels", "strut"):
                    self.assertIn("TANGENT", part["attributes"])
                if material["name"].startswith(("facade_window", "ring_glass")):
                    self.assertNotIn("normalTexture", material)

    def test_the_active_hub_spoke_and_cargo_materials_have_tangent_space_relief(self):
        import struct
        cooked = TOOLS.parent / "content/tertius.demo/bin/assets/blue-danube"
        for folder, names in (("orbital-station", ["ring", "spokes", "Gallery panels"]), ("cargo-pod", ["cargo"])):
            model = next((cooked / folder).glob("*/model.glb"), None)
            if not model:
                self.skipTest("needs cooked Blue Danube art")
            with model.open("rb") as glb:
                glb.seek(12)
                length, _ = struct.unpack("<II", glb.read(8))
                doc = json.loads(glb.read(length))
            for name in names:
                index = next(i for i, mat in enumerate(doc["materials"]) if mat["name"] == name)
                parts = [part for mesh in doc["meshes"] for part in mesh["primitives"] if part["material"] == index]
                with self.subTest(material=name):
                    self.assertTrue(parts)
                    self.assertIn("normalTexture", doc["materials"][index])
                    self.assertIn("metallicRoughnessTexture", doc["materials"][index]["pbrMetallicRoughness"])
                    self.assertTrue(all("TANGENT" in part["attributes"] for part in parts))


@unittest.skipUnless(os.environ.get("TERTIUS_BLENDER"), "needs Blender: run in nix develop .#assets")
class TheHabitatOverlay(unittest.TestCase):
    """The ring's galleries (habitat.py) survive a glTF round trip: panes on both faces, their light levels, one level
    off, and the packed normal map (check_habitat.py, the overlay author's own check)."""

    def test_the_habitat_check_passes_in_blender(self):
        result = subprocess.run(
            [os.environ["TERTIUS_BLENDER"], "-b", "--factory-startup", "--python-exit-code", "1", "-P",
             str(TOOLS / "blue-danube-assets" / "check_habitat.py")],
            capture_output=True, text=True, check=False)
        self.assertEqual(result.returncode, 0, result.stdout[-2000:] + result.stderr[-2000:])


class TheShuttleCabinOverlay(unittest.TestCase):
    """The Lunar Shuttle sidecar keeps its upstream approval record and configures the fitted cabin overlay and PBR maps."""

    SIDECAR = TOOLS.parent / "content" / "tertius.demo" / "assets" / "blue-danube" / "lunar-shuttle" / "lunarshuttle.model.import.json"

    def test_the_shuttle_sidecar_keeps_its_upstream_approval_and_configures_fitted_cabin_and_pbr(self):
        data = json.loads(self.SIDECAR.read_text(encoding="utf-8"))
        fetch.check_approval(data["source"])
        self.assertEqual(data["convert"]["overlay"], {"module": "shuttle_cabin", "parent": "shuttle"})
        self.assertTrue(data["convert"]["finish"]["pbr"])
        self.assertTrue(data["convert"]["finish"]["clearWindowGlow"])
        self.assertTrue(data["source"]["changes"], "procedural edits are documented in source.changes")


def _read_glb(path):
    """The JSON document of a .glb and a function that reads an accessor as a list of tuples."""
    import struct
    data = path.read_bytes()
    length = struct.unpack_from("<I", data, 12)[0]
    doc = json.loads(data[20:20 + length])
    binary = 20 + length + 8
    formats = {5126: "f", 5125: "I", 5123: "H", 5121: "B"}
    widths = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}

    def accessor(index):
        a = doc["accessors"][index]
        view = doc["bufferViews"][a["bufferView"]]
        fmt = "<" + formats[a["componentType"]] * widths[a["type"]]
        size = struct.calcsize(fmt)
        stride = view.get("byteStride", 0) or size
        start = binary + view.get("byteOffset", 0) + a.get("byteOffset", 0)
        return [struct.unpack_from(fmt, data, start + k * stride) for k in range(a["count"])]

    return doc, accessor


class TheShuttleGlowFaces(unittest.TestCase):
    """A glow face of the shuttle emits from its painted side only, and its back is an opaque face that does not glow
    (shuttle_cabin.py, _back_glow_faces). The reader gives a double-sided material reversed copies of its triangles
    (GlbReader.WithBackFaces), so a double-sided glow material would glow into the closed inside of the hull (#20, #47).
    The faces that this guards: the eight lamp patches on the nose (glow0 to glow3), the two small glow0 patches under
    the cockpit ceiling, and the cabin's three screens (Cabin_Display). A face's opaque back is either a reversed copy
    of the face in an opaque single-sided material, as the glow bake's faces (`*.glowN`) get, or an opaque face at most
    BACK_DEPTH behind it, as the screens have in the instrument panel 2 to 3 cm behind them."""

    # The farthest that an opaque face behind a glow face counts as its back: 5 cm, in the model's units (1.6 m each).
    BACK_DEPTH = 0.05 / 1.6

    MODEL = TOOLS.parent / "content/tertius.demo/bin/assets/blue-danube/lunar-shuttle/lunarshuttle.model/model.glb"

    def setUp(self):
        if not self.MODEL.exists():
            self.skipTest("needs the cooked Lunar Shuttle (tools/blue-danube-assets/setup.sh --only lunar-shuttle)")
        self.doc, accessor = _read_glb(self.MODEL)
        self.glow, self.backs, self.opaque = [], {}, []
        for mesh in self.doc["meshes"]:
            for part in mesh["primitives"]:
                material = self.doc["materials"][part["material"]]
                strength = material.get("extensions", {}).get("KHR_materials_emissive_strength", {}).get(
                    "emissiveStrength", 1.0)
                emits = max(material.get("emissiveFactor", [0, 0, 0])) * strength > 0
                positions = accessor(part["attributes"]["POSITION"])
                indices = [i[0] for i in accessor(part["indices"])]
                for k in range(0, len(indices), 3):
                    corners = tuple(tuple(round(c, 4) for c in positions[i]) for i in indices[k:k + 3])
                    if emits:
                        self.glow.append((material, corners))
                    else:
                        self.backs.setdefault(self._turn(corners), []).append(material)
                        if material.get("alphaMode", "OPAQUE") == "OPAQUE":
                            self.opaque.append(corners)

    def _opaque_face_behind(self, corners):
        """Whether the ray from the triangle's centre straight back, against its winding's normal, meets an opaque face
        within BACK_DEPTH (the Moller-Trumbore test)."""

        def sub(u, v):
            return [u[i] - v[i] for i in range(3)]

        def cross(u, v):
            return [u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0]]

        def dot(u, v):
            return sum(u[i] * v[i] for i in range(3))

        normal = cross(sub(corners[1], corners[0]), sub(corners[2], corners[0]))
        length = dot(normal, normal) ** 0.5
        if length == 0:
            return False
        back = [-c / length for c in normal]
        centre = [sum(c[i] for c in corners) / 3 for i in range(3)]
        for a, b, c in self.opaque:
            e1, e2 = sub(b, a), sub(c, a)
            p = cross(back, e2)
            det = dot(e1, p)
            if abs(det) < 1e-12:
                continue
            s = sub(centre, a)
            u = dot(s, p) / det
            q = cross(s, e1)
            v = dot(back, q) / det
            t = dot(e2, q) / det
            if u >= 0 and v >= 0 and u + v <= 1 and 1e-6 < t <= self.BACK_DEPTH:
                return True
        return False

    @staticmethod
    def _turn(corners):
        """The triangle's corners from its smallest corner on, so two listings of one winding compare equal."""
        first = corners.index(min(corners))
        return corners[first:] + corners[:first]

    @staticmethod
    def _patches(triangles):
        """The patches of glow triangles (triangles of one material joined by a shared corner), each with its material and centre
        in the shuttle frame (art x 1.6 + (0, 0, 1), DemoScenes.Shuttle)."""
        parent = {}

        def root(x):
            while parent.setdefault(x, x) != x:
                x = parent[x]
            return x

        for material, corners in triangles:
            for c in corners[1:]:
                parent[root((material["name"], c))] = root((material["name"], corners[0]))
        groups = {}
        for material, corners in triangles:
            groups.setdefault(root((material["name"], corners[0])), []).append((material["name"], corners))
        lines = []
        for members in groups.values():
            points = [c for _, corners in members for c in corners]
            centre = [sum(p[i] for p in points) / len(points) * 1.6 + (1.0 if i == 2 else 0.0) for i in range(3)]
            names = ", ".join(sorted({name.rsplit(".", 1)[-1] for name, _ in members}))
            lines.append(f"  ({centre[0]:+.2f}, {centre[1]:+.2f}, {centre[2]:+.2f}) m: {names}, {len(members)} triangles")
        return f"{len(groups)} patches\n" + "\n".join(sorted(lines))

    def test_no_glow_material_is_double_sided(self):
        double = [(m, c) for m, c in self.glow if m.get("doubleSided", False)]
        if double:
            self.fail("these glow faces also glow from their back, into the hull: " + self._patches(double))

    def test_every_glow_triangle_has_an_opaque_back_that_does_not_glow(self):
        bare = []
        for material, corners in self.glow:
            backs = self.backs.get(self._turn(corners[::-1]), [])
            reversed_copy = any(
                b.get("alphaMode", "OPAQUE") == "OPAQUE" and not b.get("doubleSided", False) for b in backs)
            if not reversed_copy and not self._opaque_face_behind(corners):
                bare.append((material, corners))
        self.assertTrue(any(".glow" in m["name"] for m, _ in self.glow), "the shuttle has glow faces of the glow bake")
        if bare:
            self.fail("these glow faces have no opaque back: " + self._patches(bare))


if __name__ == "__main__":
    unittest.main()
