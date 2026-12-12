# meas.sh <tag>...: r20 rest (split.py), fringe mottle (mottle.py), foot grain (foot.py), edge flecks (fleck.py) on the
# phase dumps 281D/en/<tag>-p{0,1,2}, beside main 1b6a83776 (m1b) and research-281-with-300 (c281, c281pre1, c281pre2).
P=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad
E=$P/284/en
a="m1b c281 c281pre1 c281pre2"; b="m1b=$E/m1b c281=$E/c281 c281pre1=$E/c281pre1 c281pre2=$E/c281pre2"
for t in "$@"; do for k in 0 1 2; do a="$a ../../281D/en/$t-p$k"; b="$b $t-p$k=$P/281D/en/$t-p$k"; done; done
python3 -I $E/split.py $a
python3 -I $P/300/mottle.py 51 $b
python3 -I $P/300/foot.py 51 $b
python3 -I $P/300/fleck.py 51 $b
