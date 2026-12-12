# fall.py <mkv>...: the chamber's mean gray level per frame (crop of the floor and walls), and the frames after the close
# order (frame 60) until the level stays under 2% of its open level (frames 30 to 59).
import sys, subprocess, numpy as np
for f in sys.argv[1:]:
    raw = subprocess.run(['ffmpeg','-v','error','-i',f,'-vf','scale=480:270,format=gray','-f','rawvideo','-'],capture_output=True).stdout
    v = np.frombuffer(raw,np.uint8).reshape(-1,270,480).astype(float)
    lin = (v/255.0)**2.2
    m = lin[:, 150:270, 0:480].mean(axis=(1,2))
    open_ = m[30:60].mean()
    after = m[60:] / open_
    above = np.nonzero(after >= 0.02)[0]
    stay = above[-1] + 1 if len(above) else 0
    print(f.split('/')[-1], 'open %.4f' % open_, 'frames to stay under 2%%: %d' % stay, 'at +120: %.3f +240: %.3f' % (after[120], after[240]), 'last %.4f' % after[-1])
