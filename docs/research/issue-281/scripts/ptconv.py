import numpy as np, sys
out=sys.argv[1]; W,H=640,360
for r in [64,77,97,115,128]:
    a=np.fromfile(f'{out}/pt/r{r}/pt.raw',dtype=np.float32).reshape(H,W,4)
    L=(0.2126*a[...,0]+0.7152*a[...,1]+0.0722*a[...,2]).astype(np.float32); L.tofile(f'{out}/edge/pt-{r}.f32')
    cur=np.fromfile(f'{out}/edge/current-{r}.f32',dtype=np.float32).reshape(H,W)
    rays=np.fromfile(f'{out}/edge/rays-{r}.f32',dtype=np.float32).reshape(H,W)
    # pose: the panel's foot row (first floor row under the glow, column 400) and left edge column (row 150, the panel itself)
    def foot(img): col=img[150:230,400]; return 150+int(np.argmax(np.diff(col)<-0.5*col.max()))
    def edge(img): row=img[150,250:330]; return 250+int(np.argmax(row>0.5*row.max()))
    rel=np.median(a[200:300,300:400,3]/np.maximum(L[200:300,300:400],1e-6))
    print(r,'foot row pt/current/rays',foot(L),foot(cur),foot(rays),'edge col',edge(L),edge(cur),edge(rays),
          'level pt/rays/current at (330:380, 260:290)',f'{np.median(L[260:290,330:380]):.3f} {np.median(rays[260:290,330:380]):.3f} {np.median(cur[260:290,330:380]):.3f}', f'rel stderr {rel:.4f}')
