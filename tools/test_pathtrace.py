"""The path tracer of tools/pathtrace on dumps written by hand in the format of tools/README.md, "The dump's files".

The GPU tests (SceneDumpRenderTests) round-trip the renderer's own dumps. These tests run on the CPU, so CI checks the
tracer's light: an open floor under an even sky, a mirror under it, and the switch that turns the sky off.
"""

import os
import struct
import subprocess
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))


def build_tracer(folder):
    subprocess.run(["bash", os.path.join(HERE, "pathtrace", "build.sh"), folder], check=True)
    return os.path.join(folder, "pt")


def write_floor_dump(folder, metallic, roughness, sky, width=8, height=8, roof_flags=None):
    """A square floor 200 m wide, 1 m below the camera, of white base color, under a sky and a ground of radiance sky.

    The camera looks 45 degrees down. No light, no texture but the white default, and the environment map off. With
    roof_flags, a roof of the same size lies 2 m above the camera as a second instance with those render flags.
    """
    os.makedirs(folder, exist_ok=True)

    def write(name, fmt, values):
        with open(os.path.join(folder, name), "wb") as f:
            f.write(struct.pack("<%d%s" % (len(values), fmt), *values))

    def square(y, instance, normal_y):
        corners = [(-100, y, -100), (100, y, -100), (100, y, 100), (-100, y, 100)]
        records = []
        for a, b, c in ((0, 2, 1), (0, 3, 2)) if normal_y > 0 else ((0, 1, 2), (0, 2, 3)):
            for i in (a, b, c):
                records += corners[i]
            for _ in range(3):
                records += [0, normal_y, 0, 0.5, 0.5]
            records += [instance, 0, 0]
        return records

    triangles = square(-1, 0, 1)
    if roof_flags is not None:
        triangles += square(2, 1, -1)
    write("triangles.f32", "f", triangles)
    material = [1, 1, 1, 1, 0, 0, 0, metallic, roughness, 0.5]
    write("materials.f32", "f", material)
    with open(os.path.join(folder, "materials.f32"), "ab") as f:
        f.write(struct.pack("<6I", 0, 0xFFFFFFFF, 0, 0, 0, 0))
    write("lights.f32", "f", [])
    # The floor: opaque, visible, casts shadows, hemisphere up along +y.
    instances = [0, -1, 0, 150, 0, 0, 3, 0, 0, 0, 0, 1, 0, 1, 0, 0]
    if roof_flags is not None:
        instances += [0, 2, 0, 150, 0, 0, roof_flags, 0, 0, 0, 0, 1, 0, 1, 1, 0]
    write("instances.f32", "f", instances)
    write("textures.i32", "i", [0, 1, 1, 0])
    write("texels.u8", "B", [255, 255, 255, 255])
    s = 0.70710678
    tan_y = 0.57735027
    tan_x = tan_y * width / height
    camera = [tan_x, 0, 0, 0, 0, tan_y * s, -tan_y * s, 0, 0, -s, -s, 0]
    camera += [width, height, 1 / width, 1 / height, width, height, 1 / width, 1 / height]
    camera += [0] * 16
    write("camera.f32", "f", camera)
    write("sky.f32", "f", [sky, sky, sky, 0, sky, sky, sky, 0, 0, 0, 0, 0, 0, 0, 0, 0])


def run(tracer, folder, mode, source, samples, env=None):
    out = os.path.join(folder, "out.bin")
    subprocess.run(
        [tracer, folder, mode, source, out, str(samples)],
        check=True,
        env={**os.environ, **(env or {})},
        capture_output=True,
    )
    with open(out, "rb") as f:
        return f.read()


def luma(r, g, b):
    return 0.2126 * r + 0.7152 * g + 0.0722 * b


class PathTracerTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.work = tempfile.TemporaryDirectory()
        cls.tracer = build_tracer(os.path.join(cls.work.name, "build"))

    @classmethod
    def tearDownClass(cls):
        cls.work.cleanup()

    def floor(self, name, metallic, roughness, sky, roof_flags=None):
        folder = os.path.join(self.work.name, name)
        write_floor_dump(folder, metallic, roughness, sky, roof_flags=roof_flags)
        return folder

    def rays_down(self, folder):
        path = os.path.join(folder, "rays.f64")
        with open(path, "wb") as f:
            f.write(struct.pack("<6d", 0, 0, 0, 0.3, -1, 0.2))
        return path

    def test_an_open_white_floor_under_an_even_sky_takes_the_skys_radiance_as_its_indirect_light(self):
        folder = self.floor("open", metallic=0, roughness=1, sky=0.5)
        out = struct.unpack("<16d", run(self.tracer, folder, "irr", self.rays_down(folder), 4096))
        self.assertAlmostEqual(out[0], 0.5, delta=1e-9, msg="every path leaves the floor and reads the sky")
        self.assertAlmostEqual(out[5], 1, delta=1e-12, msg="no path meets a surface")
        self.assertAlmostEqual(out[10], 1, delta=1e-12, msg="the floor's normal faces up")

    def test_a_white_mirror_under_an_even_sky_shows_the_skys_radiance_within_one_percent(self):
        folder = self.floor("mirror", metallic=1, roughness=0, sky=0.5)
        image = struct.unpack("<256f", run(self.tracer, folder, "cam", "-", 64))
        floor = [luma(*image[i : i + 3]) for i in range(0, 256, 4)]
        self.assertTrue(all(abs(v / 0.5 - 1) < 0.01 for v in floor), floor)

    def test_without_the_sky_an_open_floor_takes_no_light(self):
        folder = self.floor("nosky", metallic=0, roughness=1, sky=0.5)
        out = struct.unpack("<16d", run(self.tracer, folder, "irr", self.rays_down(folder), 256, {"NOSKY": "1"}))
        self.assertEqual(out[0], 0)

    def test_a_roof_that_only_casts_shadows_hides_no_sky_from_the_floor_below_it(self):
        # Render flags: 1 visible, 2 casts shadows. The engine's rays see only visible instances.
        caster = self.floor("caster", metallic=0, roughness=1, sky=0.5, roof_flags=2)
        out = struct.unpack("<16d", run(self.tracer, caster, "irr", self.rays_down(caster), 1024))
        self.assertAlmostEqual(out[0], 0.5, delta=1e-9, msg="every path passes the roof and reads the sky")
        roofed = self.floor("roofed", metallic=0, roughness=1, sky=0.5, roof_flags=3)
        out = struct.unpack("<16d", run(self.tracer, roofed, "irr", self.rays_down(roofed), 1024))
        self.assertLess(out[5], 0.1, msg="a visible roof hides the sky from most paths")

    def test_a_ray_along_a_pixels_direction_with_its_seed_gives_the_pixel_of_the_camera_image(self):
        # A rough metal floor, so that the pixel takes both a reflected and a diffuse path. The camera image of 8 x 8
        # draws pixel (x, y) from seed y * 8 + x, and the mode ray draws ray i from seed PT_SEED + i.
        folder = self.floor("rays", metallic=0.5, roughness=0.5, sky=0.5)
        image = struct.unpack("<256f", run(self.tracer, folder, "cam", "-", 16))
        s, tan_y = 0.70710678, 0.57735027
        right, up, forward = (tan_y, 0, 0), (0, tan_y * s, -tan_y * s), (0, -s, -s)
        for x, y in ((2, 5), (6, 7)):
            nx, ny = (x + 0.5) / 8 * 2 - 1, (y + 0.5) / 8 * 2 - 1
            d = [forward[k] + right[k] * nx - up[k] * ny for k in range(3)]
            path = os.path.join(folder, "pixel.f64")
            with open(path, "wb") as f:
                f.write(struct.pack("<6d", 0, 0, 0, *d))
            ray = struct.unpack("<4f", run(self.tracer, folder, "ray", path, 16, {"PT_SEED": str(y * 8 + x)}))
            pixel = image[(y * 8 + x) * 4 : (y * 8 + x) * 4 + 4]
            for k in range(4):
                self.assertAlmostEqual(ray[k], pixel[k], delta=1e-6 * (1 + abs(pixel[k])), msg=(x, y, k))

    def test_texture_file_rejects_invalid_slot_non_positive_size_and_missing_file(self):
        folder = self.floor("texfile", metallic=0, roughness=1, sky=0.5)
        rays = self.rays_down(folder)
        out = os.path.join(folder, "out.bin")
        tex = os.path.join(folder, "one.rgba")
        with open(tex, "wb") as f:
            f.write(bytes([255, 255, 255, 255]))
        missing = os.path.join(folder, "missing.rgba")
        for spec in (f"-1:{tex}:1:1", f"1:{tex}:1:1", f"0:{tex}:0:1", f"0:{tex}:-1:-1", f"0:{missing}:1:1"):
            proc = subprocess.run(
                [self.tracer, folder, "irr", rays, out, "16"],
                env={**os.environ, "TEXTURE_FILE": spec},
                capture_output=True,
                text=True,
            )
            self.assertNotEqual(proc.returncode, 0, msg=(spec, proc.stderr))

    def test_cone_later_works_without_cone_and_zero_cone_skips_chains(self):
        folder = self.floor("conelater", metallic=0, roughness=1, sky=0.5)
        rays = self.rays_down(folder)
        out = os.path.join(folder, "out.bin")
        later = subprocess.run(
            [self.tracer, folder, "irr", rays, out, "16"],
            env={**os.environ, "CONE_LATER": "0.8"},
            capture_output=True,
            text=True,
            check=True,
        )
        self.assertIn("cone 0 rad (first) and 0.8 rad (later)", later.stderr)
        zero = subprocess.run(
            [self.tracer, folder, "irr", rays, out, "16"],
            env={**os.environ, "CONE": "0"},
            capture_output=True,
            text=True,
            check=True,
        )
        self.assertNotIn("textures read by cone", zero.stderr)


if __name__ == "__main__":
    unittest.main()
