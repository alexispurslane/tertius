#!/usr/bin/env bash
# Research tool (issue #49): renders the full-art hangar deck still (deck-still.json, from the #42 research: demo-exit at
# frame 500, the deck camera) at 1280 x 720 with the checked-out engine: three captures a, b and c of a frozen world.
#   nix develop --command bash docs/research/surface-light-self-occlusion/tools/deck.sh [--base] <out folder> [demo args]
# --base renders with the volume shaders of the base commit 8b0929e01 (main before #49) instead of the checkout's.
# Demo arguments pass through, such as --exposure -3.1500351 for a fixed exposure.
# The run also writes the scene-linear HDR of its last frame to <out>/frame.hdr (RGBA32F, row-major, at the render
# size), by a temporary patch of VulkanRenderer.cs. On exit it restores that file and the shaders from the index. It
# takes the GPU lock alone (tools/gpu-lock.sh).
# (The deck stills of the bounce measurement ran an earlier form of this tool on the probe of tools/probe-modes.patch,
# with its READ_PROBE modes 0, 1 and 2.)
set -euo pipefail
base=0
if [ "${1-}" = --base ]; then
    base=1
    shift
fi
out=$1
shift
tools="$(cd "$(dirname "$0")" && pwd)"
content=${TERTIUS_CONTENT_ROOT:-/Users/alexispurslane/Development/tertius/content}
shaders=(src/Tertius.Rendering/Shaders/volume.glsl src/Tertius.Rendering/Shaders/volume_filter.comp
    src/Tertius.Rendering/Shaders/volume_sweep.comp)
renderer=src/Tertius.Rendering/VulkanRenderer.cs
if [[ -n $(git diff --name-only -- "$renderer" "${shaders[@]}") ]]; then
    echo "deck.sh needs the renderer and the volume shaders as the index holds them."
    exit 1
fi
restore() {
    git restore --worktree -- "$renderer" "${shaders[@]}"
}
trap restore EXIT
if [ "$base" = 1 ]; then
    for f in "${shaders[@]}"; do
        git show "8b0929e01:$f" > "$f"
    done
fi
python3 -I - "$renderer" <<'EOF'
import sys
from pathlib import Path
path = Path(sys.argv[1])
text = path.read_text()
before = """                FinishSlot(frame);
        }
    }

    public void Render("""
after = """                FinishSlot(frame);
        }
        if (Environment.GetEnvironmentVariable("TERTIUS_ISSUE49_HDR_DUMP") is { Length: > 0 } dump)
            File.WriteAllBytes(dump, System.Runtime.InteropServices.MemoryMarshal.AsBytes(ReadHdr().AsSpan()));
    }

    public void Render("""
assert text.count(before) == 1
path.write_text(text.replace(before, after))
EOF
dotnet build src/Tertius.Demo -c Release -v quiet 2>&1 | grep -E " error |rror:" | sort -u | head -5 || true
rm -rf "$out"
mkdir -p "$out"
env TERTIUS_CONTENT_ROOT="$content" TERTIUS_ISSUE49_HDR_DUMP="$out/frame.hdr" bash tools/gpu-lock.sh "$out/render.log" \
    dotnet run --project src/Tertius.Demo -c Release --no-build -- \
    --script "$tools/deck-still.json" --headless --out "$out" --size 1280x720 "$@"
