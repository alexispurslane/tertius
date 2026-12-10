# The far store against the tracer, texel by texel, from the eye.
from vol import *
sc=sys.argv[1]; v=Vol(sc); N=128; F=np.stack([np.fromfile(f'{PT}/dump/{sc}/far{f}-023.bin',np.float16).reshape(N,N,4).astype(float) for f in range(6)]); far=F[...,:3]@LUM
# cube_faces.glsl: forward, right, up of each face
src=open(os.environ['T']+'/src/Tertius.Rendering/Shaders/cube_faces.glsl').read(); 
B=[((1,0,0),(0,0,-1),(0,1,0)),((-1,0,0),(0,0,1),(0,1,0)),((0,1,0),(1,0,0),(0,0,-1)),((0,-1,0),(1,0,0),(0,0,1)),((0,0,1),(1,0,0),(0,1,0)),((0,0,-1),(-1,0,0),(0,1,0))]
K=3; rays=[]; st=(np.arange(N*K)+.5)/(N*K); X,Y=np.meshgrid(st,st)
for f,r,u in B: d=np.array(f)+(2*X[...,None]-1)*np.array(r)+(1-2*Y[...,None])*np.array(u); rays.append(d/np.linalg.norm(d,axis=-1,keepdims=True))
R=np.stack(rays); o=trace(sc,'rad',np.concatenate([np.zeros((R.size//3,3)),R.reshape(-1,3)],1),'a5',2).reshape(6,N*K,N*K,5); lo=v.grids[2,:3]; x=o[...,2:]; out=(o[...,1]>0)&~((x>=lo)&(x<lo+18)).all(-1); t=o[...,0]*out
pool=lambda a:a.reshape(6,N,K,N,K).mean((2,4)); tt=pool(t); cen=t[:,K//2::K,K//2::K]
print(sc,'face: engine mean, tracer (9 rays a texel), tracer (the texel center) | bright texels engine, tracer | outside share')
for f in range(6): print(f,f'{far[f].mean():.4f} {tt[f].mean():.4f} {cen[f].mean():.4f} | {(far[f]>1).mean():.4f} {(cen[f]>1).mean():.4f} | {out[f].mean():.4f} | sky engine {F[f,...,3].mean():.4f} tracer {1-o[f,...,1].mean():.4f}')
f=int(np.argmax(tt.mean((1,2)))); a=np.concatenate([far[f],cen[f]],1); np.save(f'{PT}/far-{sc}.npy',a)
from PIL import Image; m=np.clip(np.log10(np.maximum(a,1e-4)/1e-4)/7,0,1); Image.fromarray((255*m).astype(np.uint8)).resize((1536,768),0).save(f'{PT}/far-{sc}.png'); print('face',f,'saved')
