"""RESEARCH tool code of #90, never for merge: crops of the right wall at frames 96 and 97 of several walks, one row per walk."""
import sys, cv2, numpy as np
A='captures/issue90/a'; out=sys.argv[1]; walks=sys.argv[2].split(','); names=sys.argv[3].split(',')
x0,y0,x1,y1=900,300,1280,640
def label(im,t):
    cv2.rectangle(im,(0,0),(im.shape[1],26),(0,0,0),-1); cv2.putText(im,t,(6,19),cv2.FONT_HERSHEY_SIMPLEX,0.55,(255,255,255),1,cv2.LINE_AA); return im
rows=[]
for w,n in zip(walks,names):
    tiles=[]
    for k in (96,97):
        im=cv2.imread(f'{A}/{w}/cockpit-{k:06d}.png')[y0:y1,x0:x1].copy()
        cv2.rectangle(im,(1040-x0,400-y0),(1180-x0,520-y0),(0,0,255),1)
        tiles.append(np.pad(label(im,f'{n}, frame {k}'),((4,4),(4,4),(0,0)),constant_values=255))
    rows.append(np.hstack(tiles))
cv2.imwrite(out,np.vstack(rows),[cv2.IMWRITE_JPEG_QUALITY,90])
