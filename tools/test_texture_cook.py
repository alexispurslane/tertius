#!/usr/bin/env python3
"""Tool code. The tests of the texture cook (tools/blue-danube-assets/textures.py, tools/README.md, "Block-compressed
textures"): each material map of a cooked model becomes a DDS image of its block format with every mip level, beside
its source image in the same .glb.

    nix develop --command python3 -I tools/test_texture_cook.py

The tests run the real encoder, bc7enc, which the dev shell puts on the PATH. Each test cooks into a new folder.
"""

import importlib.util
import io
import json
import struct
import tempfile
import unittest
from pathlib import Path

import numpy as np
from PIL import Image

TOOLS = Path(__file__).resolve().parent


def _load(name, file):
    spec = importlib.util.spec_from_file_location(name, TOOLS / file)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


textures = _load("textures", "blue-danube-assets/textures.py")

BC5_UNORM, BC7_UNORM, BC7_UNORM_SRGB = 83, 98, 99


def png(rgba):
    out = io.BytesIO()
    Image.fromarray(rgba, "RGBA").save(out, format="PNG")
    return out.getvalue()


def noise(height, width, seed):
    """Fixed RGBA8 noise with a smooth part, so that every block format has something to keep."""
    rng = np.random.default_rng(seed)
    y, x = np.mgrid[0:height, 0:width]
    smooth = 0.5 + 0.4 * np.sin(x / 7.0)[..., None] * np.cos(y / 5.0)[..., None] * np.array([1, 0.6, -0.8, 0])
    rough = rng.uniform(-0.08, 0.08, (height, width, 4))
    rgba = np.clip(smooth + rough, 0, 1)
    rgba[..., 3] = 1
    return np.rint(rgba * 255).astype(np.uint8)


def bumps(size):
    """A tangent-space normal map of round bumps, in glTF's encoding, with texels that are not of unit length: the
    green channel is scaled by 0.8, as some painted maps are."""
    y, x = np.mgrid[0:size, 0:size] + 0.5
    n = np.stack((0.6 * np.sin(x / 4.0), 0.8 * 0.6 * np.cos(y / 6.0), np.ones((size, size))), axis=-1)
    rgba = np.concatenate((np.rint((n * 0.5 + 0.5).clip(0, 1) * 255), np.full((size, size, 1), 255)), axis=-1)
    return rgba.astype(np.uint8)


def unit_normals(rgba):
    v = rgba[..., :3].astype(np.float64) / 255 * 2 - 1
    return v / np.linalg.norm(v, axis=-1, keepdims=True)


def decode_bc4(block):
    """The 16 values of one BC4 block, row-major, as the Vulkan spec's BC4 decode gives them, in 0 to 255."""
    r0, r1 = block[0], block[1]
    if r0 > r1:
        palette = [r0, r1] + [((7 - i) * r0 + i * r1) / 7 for i in range(1, 7)]
    else:
        palette = [r0, r1] + [((5 - i) * r0 + i * r1) / 5 for i in range(1, 5)] + [0, 255]
    bits = int.from_bytes(bytes(block[2:8]), "little")
    return [palette[(bits >> (3 * i)) & 7] for i in range(16)]


def decode_bc5(data, width, height):
    """The red and green of a BC5 level, as floats in 0 to 255."""
    blocks_x, blocks_y = (width + 3) // 4, (height + 3) // 4
    out = np.zeros((blocks_y * 4, blocks_x * 4, 2))
    for by in range(blocks_y):
        for bx in range(blocks_x):
            at = 16 * (by * blocks_x + bx)
            for channel in range(2):
                values = decode_bc4(data[at + 8 * channel: at + 8 * channel + 8])
                out[4 * by: 4 * by + 4, 4 * bx: 4 * bx + 4, channel] = np.array(values).reshape(4, 4)
    return out[:height, :width]


def glb(images, materials):
    """A glTF binary with one texture per PNG of `images` and the given materials, as Blender's exporter writes one."""
    blob = bytearray()
    views, gltf_images = [], []
    for data in images:
        views.append({"buffer": 0, "byteOffset": len(blob), "byteLength": len(data)})
        gltf_images.append({"bufferView": len(views) - 1, "mimeType": "image/png"})
        blob += data
        while len(blob) % 4:
            blob.append(0)
    gltf = {"asset": {"version": "2.0"}, "buffers": [{"byteLength": len(blob)}], "bufferViews": views,
            "images": gltf_images, "textures": [{"source": i} for i in range(len(images))], "materials": materials}
    return write_glb(gltf, bytes(blob))


def write_glb(gltf, blob):
    text = json.dumps(gltf).encode()
    text += b" " * (-len(text) % 4)
    total = 12 + 8 + len(text) + 8 + len(blob)
    return (struct.pack("<III", 0x46546C67, 2, total) + struct.pack("<II", len(text), 0x4E4F534A) + text
            + struct.pack("<II", len(blob), 0x004E4942) + blob)


def read_glb(data):
    json_length = struct.unpack_from("<I", data, 12)[0]
    gltf = json.loads(data[20:20 + json_length])
    blob = data[20 + json_length + 8:]
    return gltf, blob


def image_bytes(gltf, blob, index):
    view = gltf["bufferViews"][gltf["images"][index]["bufferView"]]
    return blob[view.get("byteOffset", 0): view.get("byteOffset", 0) + view["byteLength"]]


def level_bytes(width, height):
    return ((width + 3) // 4) * ((height + 3) // 4) * 16


class Folder(unittest.TestCase):
    def setUp(self):
        self._dir = tempfile.TemporaryDirectory()
        self.root = Path(self._dir.name)

    def tearDown(self):
        self._dir.cleanup()


class TheCookedImage(unittest.TestCase):
    def test_a_base_color_map_cooks_to_bc7_srgb_with_every_level_down_to_one_texel(self):
        dds = textures.read_dds(textures.cook_image(noise(40, 24, seed=1), "baseColor"))

        self.assertEqual(dds.format, BC7_UNORM_SRGB)
        self.assertEqual((dds.width, dds.height), (24, 40))
        # 40 x 24, 20 x 12, 10 x 6, 5 x 3, 2 x 1, 1 x 1: Vulkan's chain, each side halved and rounded down to 1.
        sizes = [(24, 40), (12, 20), (6, 10), (3, 5), (1, 2), (1, 1)]
        self.assertEqual([len(level) for level in dds.levels], [level_bytes(w, h) for w, h in sizes])

    def test_a_metallic_roughness_map_cooks_to_linear_bc7(self):
        dds = textures.read_dds(textures.cook_image(noise(16, 16, seed=2), "metallicRoughness"))

        self.assertEqual(dds.format, BC7_UNORM)
        self.assertEqual(len(dds.levels), 5)

    def test_a_normal_map_cooks_to_bc5_whose_red_and_green_rebuild_the_unit_normal(self):
        source = bumps(64)
        dds = textures.read_dds(textures.cook_image(source, "normal"))

        self.assertEqual(dds.format, BC5_UNORM)
        self.assertEqual(len(dds.levels), 7)
        xy = decode_bc5(dds.levels[0], 64, 64) / 255 * 2 - 1
        z = np.sqrt(np.maximum(0, 1 - (xy ** 2).sum(-1)))
        rebuilt = np.concatenate((xy, z[..., None]), axis=-1)
        rebuilt /= np.linalg.norm(rebuilt, axis=-1, keepdims=True)
        degrees = np.degrees(np.arccos(np.clip((rebuilt * unit_normals(source)).sum(-1), -1, 1)))
        # The source's texels are 0.8 to 1 long. The shader rebuilds z from a unit normal, so the cook stores the
        # direction: the measured BC5 error on the content's maps is 0.27° on average and 2.5° at the 99th percentile.
        self.assertLess(degrees.mean(), 1.0)
        self.assertLess(np.percentile(degrees, 99), 3.0)

    def test_the_same_map_cooks_to_the_same_bytes_twice(self):
        image = noise(32, 32, seed=3)

        self.assertEqual(textures.cook_image(image, "baseColor"), textures.cook_image(image, "baseColor"))

    def test_an_unknown_role_is_refused(self):
        with self.assertRaises(textures.CookError):
            textures.cook_image(noise(4, 4, seed=4), "emission")


class TheMipChain(unittest.TestCase):
    def test_a_base_color_level_averages_its_texels_in_linear_light(self):
        # Black and white texels average to half the light, which sRGB encodes as 188, not 128.
        checker = np.zeros((2, 2, 4), np.uint8)
        checker[0, 0, :3] = checker[1, 1, :3] = 255
        checker[..., 3] = 255

        chain = textures.mip_chain(checker, "baseColor")

        self.assertEqual(chain[1][0, 0].tolist(), [188, 188, 188, 255])

    def test_a_normal_level_holds_the_unit_mean_direction_of_its_texels(self):
        # A normal tilted 45° to +x and a flat one: their mean, (0.354, 0, 0.854), is 0.924 long, and the level holds
        # its direction, x = 0.383. Without the normalization, x would stay 0.354, 3.7 codes away.
        pair = np.zeros((1, 2, 4), np.uint8)
        pair[0, 0] = [218, 128, 218, 255]
        pair[0, 1] = [128, 128, 255, 255]

        chain = textures.mip_chain(pair, "normal")

        x, y = chain[1][0, 0, :2].astype(float) / 255 * 2 - 1
        self.assertAlmostEqual(x, 0.383, delta=1.5 / 255)
        self.assertAlmostEqual(y, 0, delta=1.5 / 255)

    def test_a_metallic_roughness_map_keeps_only_its_roughness_and_metallic_channels(self):
        image = noise(4, 4, seed=5)

        level = textures.mip_chain(image, "metallicRoughness")[0]

        # The engine reads roughness in G and metallic in B. R and A hold nothing, so the encoder spends no bits there.
        self.assertTrue((level[..., 0] == 0).all())
        self.assertTrue((level[..., 3] == 255).all())
        self.assertTrue((level[..., 1:3] == image[..., 1:3]).all())


class TheCookedModel(Folder):
    def materials(self):
        return [{"pbrMetallicRoughness": {"baseColorTexture": {"index": 0}, "metallicRoughnessTexture": {"index": 1}},
                 "normalTexture": {"index": 2}}]

    def test_each_map_gets_a_dds_image_of_its_format_beside_its_source(self):
        sources = [png(noise(16, 16, seed=6)), png(noise(16, 16, seed=7)), png(bumps(16))]
        path = self.root / "model.glb"
        path.write_bytes(glb(sources, self.materials()))

        textures.cook_glb(path)

        gltf, blob = read_glb(path.read_bytes())
        self.assertIn("MSFT_texture_dds", gltf["extensionsUsed"])
        formats = []
        for index, texture in enumerate(gltf["textures"]):
            self.assertEqual(image_bytes(gltf, blob, texture["source"]), sources[index], "the source stays")
            dds_image = texture["extensions"]["MSFT_texture_dds"]["source"]
            self.assertEqual(gltf["images"][dds_image]["mimeType"], "image/vnd-ms.dds")
            formats.append(textures.read_dds(image_bytes(gltf, blob, dds_image)).format)
        self.assertEqual(formats, [BC7_UNORM_SRGB, BC7_UNORM, BC5_UNORM])

    def test_the_same_model_cooks_to_the_same_bytes_twice(self):
        model = glb([png(noise(8, 8, seed=8)), png(noise(8, 8, seed=9)), png(bumps(8))], self.materials())
        first, second = self.root / "a.glb", self.root / "b.glb"
        first.write_bytes(model)
        second.write_bytes(model)

        textures.cook_glb(first)
        textures.cook_glb(second)

        self.assertEqual(first.read_bytes(), second.read_bytes())

    def test_a_texture_that_two_materials_use_in_two_formats_is_refused(self):
        path = self.root / "model.glb"
        both = [{"pbrMetallicRoughness": {"baseColorTexture": {"index": 0}}}, {"normalTexture": {"index": 0}}]
        path.write_bytes(glb([png(noise(8, 8, seed=10))], both))
        before = path.read_bytes()

        with self.assertRaises(textures.CookError):
            textures.cook_glb(path)
        self.assertEqual(path.read_bytes(), before, "a refused cook leaves the file as it was")

    def test_the_cook_replaces_the_file_and_leaves_its_other_hard_links_alone(self):
        # The cooked folders of several checkouts can share files through hard links.
        path, other = self.root / "model.glb", self.root / "other.glb"
        path.write_bytes(glb([png(noise(8, 8, seed=11)), png(noise(8, 8, seed=12)), png(bumps(8))], self.materials()))
        other.hardlink_to(path)
        before = other.read_bytes()

        textures.cook_glb(path)

        self.assertEqual(other.read_bytes(), before)
        self.assertNotEqual(path.read_bytes(), before)


if __name__ == "__main__":
    unittest.main()
