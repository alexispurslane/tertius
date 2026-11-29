"""Research tool (issue #48, candidate A2, the design choice of 2026-11-28 in the issue's comments): applies the
prototype switch SURFACE_OWN_FACE to the checked-out shaders. Run it from the checkout's root; restore with
`git restore --worktree -- src/Tertius.Rendering/Shaders tests/Tertius.Rendering.Tests/Shaders`.
  python3 -I docs/research/surface-light-self-occlusion/tools/a2-switch.py <0 or 1> [x, y, z or own]
- The filter's final pass weights the lobe of a cell face that holds surface by the mean normal of the surfaces in it
  (normalize(areaNormal)), as the bounce pass does, in place of the axis.
- A receiver reads, in each of the 8 cells of its trilinear read, the lobe of its own cell face: the side of its
  geometric normal's largest component, as the capture assigns it (volume_surface.frag). Where that cell face holds no
  surface, that cell keeps today's three-lobe blend by the shading normal. Broad reflections keep the three lobes.
- With the switch at 0, a second argument x, y or z keeps only that axis's lobe of a receiver's diffuse light: the
  probe "by lobe" of take 1. With the switch at 1, the second argument "own" gives the cells without surface on the
  receiver's own cell face no light in place of the three-lobe blend: the probe of take 1 that splits the two reads."""
import sys
from pathlib import Path

on = sys.argv[1]
assert on in ("0", "1")
lobe = sys.argv[2] if len(sys.argv) > 2 else None
assert lobe is None or (lobe in ("x", "y", "z") and on == "0") or (lobe == "own" and on == "1")
shaders = Path("src/Tertius.Rendering/Shaders")


def edit(name, pairs):
    path = shaders / name
    text = path.read_text()
    for old, new in pairs:
        assert text.count(old) == 1, (name, old)
        text = text.replace(old, new)
    path.write_text(text)


probe = Path("tests/Tertius.Rendering.Tests/Shaders/volume_incident_probe.comp")
old = "volumeAt(0, p, s.normal, normalize("
assert probe.read_text().count(old) == 1
probe.write_text(probe.read_text().replace(old, "volumeAt(0, p, s.normal, s.geometricNormal, normalize("))
edit("volume.glsl", [("const float EmissionScale = 4.0;",
                      f"const float EmissionScale = 4.0;\n#define SURFACE_OWN_FACE {on}")])
edit("volume_filter.comp", [("    if (pass.finalPass == 0u)\n    {\n        vec3 areaNormal",
                             "    if (pass.finalPass == 0u || (SURFACE_OWN_FACE != 0 && surface))\n    {\n        vec3 areaNormal")])
edit("volume_receive.glsl", [
    ("void volumeAt(int level, vec3 p, vec3 n, vec3 reflection, bool specular, out vec4 diffuse, out vec4 glossy)",
     """// The cell face that the capture puts a surface of geometric normal g in (volume_surface.frag).
int ownSide(vec3 g)
{
    vec3 a = abs(g);
    int axis = a.x >= max(a.y, a.z) ? 0 : a.y >= a.z ? 1 : 2;
    return axis * 2 + int(g[axis] < 0.0);
}
void volumeAt(int level, vec3 p, vec3 n, vec3 g, vec3 reflection, bool specular, out vec4 diffuse, out vec4 glossy)"""),
    ("""        int first = (firstCellOf(level) + cellIndex(level, min(base + corner, ivec3(last)))) * 12;
        diffuse += weight * volumeLobes(first, n);""",
     """        int cell = firstCellOf(level) + cellIndex(level, min(base + corner, ivec3(last)));
        int first = cell * 12;
#if SURFACE_OWN_FACE
        int own = ownSide(g);
        diffuse += weight * (volume.surfaces[cell * 6 + own].areaNormal.w != 0 ? volume.filtered[first + own]
                                                                              : volumeLobes(first, n));
#else
        diffuse += weight * volumeLobes(first, n);
#endif"""),
    ("volumeAt(level, p + 0.45 * s.geometricNormal, s.normal, reflected, needsSpecular, ld, lg);",
     "volumeAt(level, p + 0.45 * s.geometricNormal, s.normal, s.geometricNormal, reflected, needsSpecular, ld, lg);"),
])
if lobe == "own":
    edit("volume_receive.glsl", [("                                                                              : volumeLobes(first, n));",
                                  "                                                                              : vec4(0));")])
elif lobe is not None:
    mask = {"x": "vec3(1, 0, 0)", "y": "vec3(0, 1, 0)", "z": "vec3(0, 0, 1)"}[lobe]
    edit("volume_receive.glsl", [("#else\n        diffuse += weight * volumeLobes(first, n);",
                                  f"#else\n        diffuse += weight * volumeLobes(first, n * {mask});")])
