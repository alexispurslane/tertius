# Tool code: applies one named removal variant to the light volume's shaders by exact string replacement.
import sys, pathlib
root = pathlib.Path(sys.argv[2]) / "src/Tertius.Rendering/Shaders"
V = {
 "rounded": [("volume_prep.comp", "return passShare >= 0.5 ? 1.0 : 0.0;", "return passShare;")],
 "nohit": [("volume_source.comp", "if (auth > 0.0 && hit.cell != c && hit.cell != sCell)", "if (false)")],
 "hitpure": [("volume_source.comp",
   "int side = pickInGridHitPlane(level, hit.cell, hit.slot, vec3(v) * fine.w, (cPoint - hit.place) * fine.w, c);",
   "int hGlobal = firstCellOf(level) + cellIndex(level, hit.cell);\n        int side = dot(volume.planeSurfaces[planeSlotIndex(hGlobal, hit.slot)].areaNormal.xyz, cPoint - hit.place) > 0.0 ? hit.slot : -1;")],
 "onerate": [("volume_prep.comp", "rateCross = min(1.0, ap / (wCross > 1e-6 ? wCross : wVis));", "rateCross = min(1.0, ap / wVis);"),
             ("volume_prep.comp", "rateExcess = (ap > wVis && wCorner > 1e-6) ? min(1.0, (ap - wVis) / wCorner) : 0.0;", "rateExcess = rateSelf;")],
 "nocross": [("volume_prep.comp", "rateCross = min(1.0, ap / (wCross > 1e-6 ? wCross : wVis));", "rateCross = min(1.0, ap / wVis);")],
 "noexcess": [("volume_prep.comp", "float rate = inGrid ? rExcess : rCross;", "float rate = rCross;")],
 "nokeep": [("volume_prep.comp", "keep = passTotal > 1e-6 ? min(1.0, (1.0 - selfCov) / passTotal) : 1.0;", "keep = 1.0;")],
 "noauth": [("volume_source.comp", "float auth = level == Levels - 1 ? cellShare(level, fine, vec3(hit.cell) + 0.5) : 1.0;", "float auth = 1.0;"),
            ("volume_source_border.comp", "float auth = owner == Levels - 1 ? cellShare(owner, g, vec3(hit.cell) + 0.5) : 1.0;", "float auth = 1.0;"),
            ("volume_prep.comp", "float sAuth = (level == Levels - 1) ? cellShare(level, fine, vec3(sCell) + 0.5) : 1.0;", "float sAuth = 1.0;")],
 "norays": [("volume_prep.comp", "float hPass = hasParent ? tapPassShare(selfTap) : (rayLeavesOuterGrid(c, step) ? 1.0 : 0.0);", "float hPass = hasParent ? tapPassShare(selfTap) : 1.0;")],
 "fieldend": [("volume_source_border.comp", "from = larger.xyz + (vec3(coarse) + 0.5) * larger.w;\n    }\n    else", "from = larger.xyz + fieldPointOf(level + 1, coarse) * larger.w;\n    }\n    else"),
              ("volume_source_border.comp", "from = larger.xyz + (vec3(coarse) + 0.5) * larger.w;\n            twoSegment", "from = larger.xyz + fieldPointOf(level + 1, coarse) * larger.w;\n            twoSegment")],
 "nofiner": [("volume_source.comp", "float pass = finerPlanesBlock(level, cPoint, sPoint, hit.dropped) ? 0.0 : 1.0;", "float pass = 1.0;"),
             ("volume_vis.comp", "&& !finerPlanesBlock(level, start, pointC, hit.dropped))", ")")],
 "nofinervis": [("volume_vis.comp", "&& !finerPlanesBlock(level, start, pointC, hit.dropped))", ")")],
 "nofinertap": [("volume_source.comp", "float pass = finerPlanesBlock(level, cPoint, sPoint, hit.dropped) ? 0.0 : 1.0;", "float pass = 1.0;")],
 "hitpureborder": [("volume_source_border.comp", "int hitSide = pickHitPlane(owner, hit.cell, hit.slot, lineFrom - lineTo, lineFrom - place, level, c);", "int hitSide = dot(volume.planeSurfaces[planeSlotIndex(firstCellOf(owner) + cellIndex(owner, hit.cell), hit.slot)].areaNormal.xyz, lineFrom - place) > 0.0 ? hit.slot : -1;")],
 "roundsmooth": [("volume_prep.comp", "return passShare >= 0.5 ? 1.0 : 0.0;", "return smoothstep(0.25, 0.75, passShare);")],
 "roundlow": [("volume_prep.comp", "return passShare >= 0.5 ? 1.0 : 0.0;", "return smoothstep(0.5, 1.0, passShare);")],
 "nobehind": [("volume_vis.comp", "if (dot(pointC - planePos, n) <= -0.05)\n            continue;", "")],
}
for f, old, new in V[sys.argv[1]]:
    p = root / f
    s = p.read_text()
    assert s.count(old) == 1, (f, old)
    p.write_text(s.replace(old, new))
print("applied", sys.argv[1])
