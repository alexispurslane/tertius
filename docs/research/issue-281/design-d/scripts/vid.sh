# vid.sh <tag> <label>: the plain r20 walk video (main 1b6a83776 left, <tag> right, frames 0..119 at 60 fps, native
# exposure 0.5331, Reinhard and gamma 2.2 as vid1.sh), the 3x crop sheet and the full sheet, as the #300 agent's vid1.sh.
set -e
P=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad
O=$P/281D; M=$O/media; tag=$1; label=$2
python3 - <<PY
import numpy as np, os
w,h=640,360; k=0.5331
for side,src in (('m1b','$P/284/f/m1b/r51'),('$tag','$O/f/$tag/r51')):
    out='$O/vpng/'+side; os.makedirs(out,exist_ok=True)
    for i in range(120):
        a=np.nan_to_num(np.fromfile(f'{src}/f{i:03d}.raw',dtype=np.float32).reshape(h,w,4)[:,:,:3])*k
        y=np.clip(a/(1+a),0,1)**(1/2.2)
        with open(f'{out}/{i:03d}.ppm','wb') as f:
            f.write(f'P6 {w} {h} 255\n'.encode()); f.write((y*255+0.5).astype(np.uint8).tobytes())
PY
ffmpeg -nostdin -y -loglevel error -framerate 60 -i $O/vpng/m1b/%03d.ppm -framerate 60 -i $O/vpng/$tag/%03d.ppm -filter_complex "[0][1]hstack=inputs=2" -c:v libx264 -crf 14 -pix_fmt yuv420p $M/r20-walk-main1b6a837-left-$tag-right.mp4
cd $P/pt268
set -- "path trace, 16384 rays per pixel"=trace/pt-r51.raw "main 1b6a83776, walk frame 100"=$P/284/d/m1b/r51/walk.raw "$label, walk frame 100"=$O/d/$tag/r51/walk.raw "main 1b6a83776, still after 256 frames"=$P/284/d/m1b/r51/still.raw "$label, still after 256 frames"=$O/d/$tag/r51/still.raw
python3 sheet.py $M/r20-crop3x-pt-main-$tag.png 0.5331 150,160,300,310 3 "$@"
python3 sheet.py $M/r20-full-pt-main-$tag.png 0.5331 - 1 "$@"
ls -la $M
