set -e
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/r281; P=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad; D=/home/alexis/.t3/worktrees/tertius/research-281-edge-widths/docs/research/issue-281/round2; O=$S/out2/dump
python3 -c "
import numpy as np
for r in (64,97,128):
    for k,src in (('pt','/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/r281/out/edge/pt-%d.f32'),('current','/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/r281/out2/edge/current-%d.f32'),('split','/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/r281/out2/edge/split-%d.f32'),('probe-rays','/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/r281/out2/edge/probe-rays-%d.f32')):
        l=np.fromfile(src%r,np.float32); a=np.stack([l,l,l,np.ones_like(l)],1).astype(np.float32); a.tofile('/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/r281/out2/rgba/%s-%d.raw'%(k,r))
"
for r in 64 97 128; do
  rr=$(python3 -c "print('%.2f'%($r/255))")
  python3 $P/pt268/sheet.py $D/panel-edge-r$r-3x.png 0.5 200,182,400,302 3 "path trace r$rr"=$S/out2/rgba/pt-$r.raw "baseline"=$S/out2/rgba/current-$r.raw "B lobe split"=$S/out2/rgba/split-$r.raw "C probe rays"=$S/out2/rgba/probe-rays-$r.raw
  python3 $P/pt268/sheet.py $D/panel-full-r$r.png 0.5 - 1 "path trace r$rr"=$S/out2/rgba/pt-$r.raw "baseline"=$S/out2/rgba/current-$r.raw "B lobe split"=$S/out2/rgba/split-$r.raw "C probe rays"=$S/out2/rgba/probe-rays-$r.raw
  python3 $P/pt268/sheet.py $D/walk-lamp-door-r$r-3x.png 0.533 140,170,340,320 3 "path trace r$rr f100"=$S/out/lamps/pt-$r.raw "baseline walk"=$O/current/f100/r$r/walk.raw "B walk"=$O/split/f100/r$r/walk.raw "C walk"=$O/probe-rays/f100/r$r/walk.raw
  python3 $P/pt268/sheet.py $D/walk-full-r$r.png 0.533 - 1 "path trace r$rr f100"=$S/out/lamps/pt-$r.raw "baseline walk"=$O/current/f100/r$r/walk.raw "B walk"=$O/split/f100/r$r/walk.raw "C walk"=$O/probe-rays/f100/r$r/walk.raw
done
