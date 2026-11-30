# Tool code of #75: copies a timing job's folder into the research record with the run's transfer code replaced by
# <code> in result.json, so the code reaches no commit. usage: scrubjob75.py <job folder> <target folder>
import json, re, shutil, sys
from pathlib import Path
src, dst = Path(sys.argv[1]), Path(sys.argv[2])
shutil.copytree(src, dst, dirs_exist_ok=True)
text = (src / "result.json").read_text()
text = re.sub(r"(ab73b\.sh) \S+", r"\1 <code>", text)
(dst / "result.json").write_text(text)
assert "ab73b.sh <code>" in text and not re.search(r"\d{4}-[a-z]+-[a-z]+-[a-z]+-\d+", text)
