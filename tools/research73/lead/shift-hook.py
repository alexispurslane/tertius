"""Tool code of #73: puts the snap offset's research hook into a tree's LightVolumePass.cs (never for merge).

TERTIUS_DEBUG_VOLUME_SHIFT moves the light volume's grids by whole cells against the camera, so that one camera place
renders with a grid placed one snap apart. It holds one "x,y,z" per grid, finest first, separated by ";", in cells; a
missing grid moves 0. Only the grids' placement changes: the scene, the camera, the lights and the exposure do not.

usage: shift-hook.py <tree>"""
import sys
from pathlib import Path

path = Path(sys.argv[1]) / "src/Tertius.Rendering/Passes/LightVolumePass.cs"
s = path.read_text()
old = "            grids[level] = new(x: Origin(anchor.X), y: Origin(anchor.Y), z: Origin(anchor.Z), w: width);\n"
new = """            Vector3 shift = level < ResearchShift.Length ? ResearchShift[level] * width : Vector3.Zero;
            grids[level] = new(
                x: Origin(anchor.X) + shift.X,
                y: Origin(anchor.Y) + shift.Y,
                z: Origin(anchor.Z) + shift.Z,
                w: width
            );
"""
assert s.count(old) == 1, "the placement line is not there once"
s = s.replace(old, new)
old = "    public override void Record(FrameContext context)\n"
new = """    // RESEARCH hook of #67 and #73, never for merge: TERTIUS_DEBUG_VOLUME_SHIFT, "x,y,z" cells per grid, finest first,
    // separated by ';'. It moves each grid's placement by whole cells against the camera.
    private static readonly Vector3[] ResearchShift =
    [
        .. (Environment.GetEnvironmentVariable("TERTIUS_DEBUG_VOLUME_SHIFT") ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(grid => grid.Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray())
            .Select(v => new Vector3(v[0], v[1], v[2])),
    ];

    public override void Record(FrameContext context)
"""
assert s.count(old) == 1
s = s.replace(old, new)
path.write_text(s)
print(f"hooked {path}")

# The control of #74's lag: TERTIUS_DEBUG_EVERY_FACE=1 redraws every face of every environment map in every draw, as the
# first draw of a still does, so the maps' diffuse light blends over one draw (EnvironmentMap.FacesFor) and carries no
# lag behind the walking camera.
path = Path(sys.argv[1]) / "src/Tertius.Rendering/Frame/FrameHistory.cs"
s = path.read_text()
old = "            RefreshesEveryFace: (still && draw == 0) || CutsFrom(snapshot),\n"
new = (
    "            RefreshesEveryFace: (still && draw == 0) || CutsFrom(snapshot)\n"
    "                || Environment.GetEnvironmentVariable(\"TERTIUS_DEBUG_EVERY_FACE\") == \"1\",\n"
)
assert s.count(old) == 1, "the refresh line is not there once"
path.write_text(s.replace(old, new))
print(f"hooked {path}")
