"""Tool code of #47: writes mutants.json for tools/mutate.py from the list below. Each original must occur exactly once
in its file; the script finds its line. usage: make_mutants.py <out.json> (run from the repository root)"""
import json, sys
S = "src/Tertius.Rendering/Shaders/"
P = "tests/Tertius.Rendering.Tests"
W = ["VolumeWallTests"]
WI = ["VolumeWallTests", "LightVolumeInheritanceTests"]
MUTANTS = [
    # volume.glsl: the plates
    ("G01", S + "volume.glsl", "lessThanEqual(abs(extent - border), vec4(MomentStep))", "lessThanEqual(abs(extent - border), vec4(-1.0))", W, "No snap of an estimated edge onto the cell border"),
    ("G02", S + "volume.glsl", "const float EdgeTolerance = 1.0 / 4096.0;", "const float EdgeTolerance = 0.0;", W, "No tolerance at a plate's edge"),
    ("G03", S + "volume.glsl", "return dot(point, plane.normal) >= plane.offset;", "return dot(point, plane.normal) > plane.offset;", W, "A point on a plate's plane counts as behind it"),
    ("G04", S + "volume.glsl", "    return plate.cover;\n}", "    return 1.0;\n}", W, "A plate stops the whole path, whatever it covers"),
    ("G05", S + "volume.glsl", "    return 1.0 - min(1.0, max(toward, away));\n}", "    return 1.0 - min(1.0, toward);\n}", W, "passShare ignores the plates that face away from the end"),
    ("G06", S + "volume.glsl", "    return 1.0 - min(1.0, max(toward, away));\n}", "    return 1.0 - min(1.0, toward + away);\n}", W, "passShare sums both facings"),
    # volume.glsl: the links
    ("G07", S + "volume.glsl", "                    crossing[plate.axis] = 0.5;\n", "", W, "Rule (c): the crossing must lie inside the plate's own cell"),
    ("G08", S + "volume.glsl", "if (!toAt || inFront(plane, a) || any(", "if (!toAt || any(", W, "A plate sends also when the path starts in front of it"),
    ("G09", S + "volume.glsl", "float share = min(1.0, abs(plate.area[plate.axis])) *", "float share = 1.0 *", W, "A plate sends without its area share"),
    ("G10", S + "volume.glsl", "passShare(level, c, place, at, min(q, ivec3(0)), max(q, ivec3(0)), k);", "1.0;", W, "A plate sends what its place does not see"),
    ("G11", S + "volume.glsl", "vec3 place = plate.point + plate.normal / 64.0 + vec3(q);", "vec3 place = plate.point + vec3(q);", W, "A sender's place lies on its plane"),
    ("G12", S + "volume.glsl", "        link.sent[i] *= sending / kept;", "        link.sent[i] /= max(1.0, kept);", W, "The dropped plates' share is lost"),
    ("G13", S + "volume.glsl", "    link.passing = max(0.0, min(1.0 - min(1.0, max(toward, away)), 1.0 - sending));", "    link.passing = 1.0 - min(1.0, max(toward, away));", W, "The sent light takes no share of the passing light"),
    ("G14", S + "volume.glsl", "for (; j > 0 && link.sent[j - 1] < share; --j)", "for (; j > 0 && link.sent[j - 1] > share; --j)", W, "The store keeps the smallest senders"),
    ("G15", S + "volume.glsl", "        if (dot(vec3(volume.surfaces[k].areaNormal.xyz), step) <= 0.0)\n            continue;\n", "", W, "A sender shows its light also against its facing"),
    ("G16", S + "volume.glsl", "    float scale = 1.0 / max(1.0, showing);", "    float scale = 1.0;", W, "The shown shares are not scaled down to 1"),
    ("G17", S + "volume.glsl", "    dark = max(0.0, 1.0 - link.passing - showing * scale);", "    dark = 0.0;", W, "A link has no dark share"),
    # volume_plates.comp
    ("P01", S + "volume_plates.comp", "return inFront(planeOf(q), p.point) == inFront(planeOf(p), q.point);", "return inFront(planeOf(q), p.point) != inFront(planeOf(p), q.point);", W, "meetBySides inverted"),
    ("P02", S + "volume_plates.comp", "if (distance > CapturePitch)", "if (distance > 2.0 * CapturePitch)", W, "An edge moves to a plane two samples away"),
    ("P03", S + "volume_plates.comp", "        if (extent[edge] == 0.0 || extent[edge] == 1.0)\n            continue;\n", "", W, "An edge on the cell border moves too"),
    ("P04", S + "volume_plates.comp", "rectangle - covered <= CapturePitch * max(size.x, size.y) ? 1.0 : ", "", W, "A moved plate keeps its measured cover"),
    ("P05", S + "volume_plates.comp", "            if (q.axis != w)\n                continue;\n", "", W, "A plate of any axis can end an edge"),
    # volume_link.comp
    ("L01", S + "volume_link.comp", "if ((occupied & cellsBetween(offset)) != 0u)", "if ((occupied & 1u << 13) != 0u)", W, "A link reads plates only when its own cell holds surface"),
    # volume_filter.comp
    ("F01", S + "volume_filter.comp", "total += fraction * (1.0 - dark);", "total += fraction;", W, "The reader keeps the dark share in its weights"),
    ("F02", S + "volume_filter.comp", "vec3 at = own.point + own.normal / 64.0;", "vec3 at = CellReference;", W, "The reader reads at the cell's reference point"),
    ("F03", S + "volume_filter.comp", "light += fraction * (link.a * outgoingAt(", "light += fraction * (outgoingAt(", W, "The reader's links pass everything"),
    ("F04", S + "volume_filter.comp", "linkTo(level, c, at, offset, direction, pass.finalPass, k, dark)", "linkTo(level, c, at, offset, direction, pass.finalPass, -1, dark)", W, "The reader's own plate takes part in its links"),
    # volume_source.comp and volume_sweep.comp
    ("O01", S + "volume_source.comp", "        passing[i] = link.a;", "        passing[i] = 1.0;", W, "The sweep's taps pass everything"),
    ("O02", S + "volume_source.comp", "        shown += fraction * link.rgb;", "        shown += link.rgb;", W, "The shown light ignores the taps' weights"),
    ("O03", S + "volume_sweep.comp", "            incoming = outgoing;\n", "", W, "The field's incoming half keeps the light before the cell's own"),
    # volume_restrict.comp and volume_surface.frag
    ("R01", S + "volume_restrict.comp", "+ 256.0 * offset * float(sampleBucket.areaNormal.w)", "", WI, "The parent's moment ignores the child's offset"),
    ("R02", S + "volume_restrict.comp", "    if (added.w > 0)\n        atomicOr(", "    if (false)\n        atomicOr(", WI, "A coarse cell that only inherits surface is not marked occupied"),
    ("R03", S + "volume_surface.frag", "int(round(area * place[i] * 256.0))", "int(round(area * 128.0))", W, "Every plate's mean point at its cell's center"),
    ("R04", S + "volume_surface.frag", "    atomicOr(volume.occupied[cell >> 5], 1u << (cell & 31));\n", "", W, "The capture marks no cell occupied"),
]
out = []
for id, f, orig, repl, cls, note in MUTANTS:
    text = open(f).read()
    n = text.count(orig)
    if n != 1:
        sys.exit(f"{id}: the original occurs {n} times in {f}")
    line = text[:text.index(orig)].count("\n") + 1
    out.append({"id": id, "file": f, "line": line, "original": orig, "replacement": repl, "project": P, "class": cls, "note": note})
json.dump(out, open(sys.argv[1], "w"), indent=1)
print(f"{len(out)} mutants")
