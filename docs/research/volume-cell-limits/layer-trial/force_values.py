"""Measurement patch of #47's layer-rule trial: each numeric check of the five volume test files gets a check before
it that must fail, so the first check of each test prints its value ("but found ..."), as the fallback trial's values
did. It also removes the skips of the #47 wall test and the #56 restraint test, so that they run and report. It edits
the files in place; git checkout restores them."""
import re
import sys
from pathlib import Path

tests = Path(sys.argv[1])
forced = {"BeInRange": "1000000000, 1000000001", "BeGreaterThan": "1000000000", "BeLessThan": "-1000000000",
          "BeGreaterThanOrEqualTo": "1000000000", "BeLessThanOrEqualTo": "-1000000000"}
pattern = re.compile(r"\.(BeGreaterThanOrEqualTo|BeLessThanOrEqualTo|BeGreaterThan|BeLessThan|BeInRange)\(")
for name in ["LightVolumeRenderTests", "LightVolumeRestraintTests", "LightVolumeInheritanceTests",
             "VolumeSourceRadianceTests", "VolumeSurfaceReadTests"]:
    path = tests / f"{name}.cs"
    text = path.read_text()
    text, count = pattern.subn(lambda m: f".{m[1]}({forced[m[1]]}).And.{m[1]}(", text)
    path.write_text(text)
    print(name, count, "checks")
wall = tests / "LightVolumeWallTests.cs"
text = wall.read_text()
text, count = re.subn(r", Skip = ThroughTheWall \+ \"[^\"]*\"", "", text)
wall.write_text(text)
print("LightVolumeWallTests", count, "skips removed")
restraint = tests / "LightVolumeRestraintTests.cs"
text = restraint.read_text()
text, count = re.subn(r"\[Fact\(\s*Skip = (\"[^\"]*\"\s*\+?\s*)+\)\]", "[Fact]", text)
restraint.write_text(text)
print("LightVolumeRestraintTests", count, "skips removed")
