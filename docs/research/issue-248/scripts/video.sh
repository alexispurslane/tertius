# video.sh <scene> <film> <seed>: main (cone) left, point right, at 60 frames a second, game speed.
R=/tmp/claude-1000/r248; s=$1; f=$2; seed=${3:-0}
nice -n 10 ffmpeg -y -loglevel error -framerate 60 -i $R/films/$s/cone-s$seed/$f-%06d.png -framerate 60 -i $R/films/$s/point-s$seed/$f-%06d.png \
  -filter_complex hstack=inputs=2 -c:v libx264 -crf 16 -pix_fmt yuv420p $R/videos/$s-$f-s$seed.mp4
