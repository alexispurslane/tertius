import numpy as np, sys, matplotlib
matplotlib.use('Agg'); import matplotlib.pyplot as plt
S=sys.argv[1]
def load(f): return np.fromfile(f,np.float32).reshape(360,640,4)[...,:3]
def lum(a): return a@np.array([0.2126,0.7152,0.0722],np.float32)
series=[('path trace, 16384 rays per pixel','pt-r26.raw','#257de0','-'),
        ('branch head','head/r26/walk.raw','#f47230','-'),
        ('main 5aa68b372','main/r26/walk.raw','#00b894','--'),
        ('branch head, no probe tail below 0.15 (test variant)','notail/r26/walk.raw','#f2a600',':')]
bands=[(186,200,'rows 186 to 199: through the lamps\' reflections (lamps at columns 194 and 428)'),
       (240,280,'rows 240 to 279: beside the doorway\'s reflection (columns 264 to 373)')]
fig,axes=plt.subplots(2,1,figsize=(11,8),sharex=True)
for ax,(y0,y1,title) in zip(axes,bands):
    for lab,f,col,ls in series:
        p=lum(load(f'{S}/{f}'))[y0:y1].mean(0)
        ax.plot(np.arange(640),np.maximum(p,1e-5),color=col,lw=2 if ls=='-' else 1.6,ls=ls,label=lab)
    ax.set_yscale('log'); ax.set_ylim(1e-5,10); ax.set_title(title,fontsize=11,loc='left',color='#333333')
    ax.grid(True,which='major',color='#e6e6e6',lw=0.8); ax.set_axisbelow(True)
    for s in ('top','right'): ax.spines[s].set_visible(False)
    ax.spines['left'].set_color('#9c9c9c'); ax.spines['bottom'].set_color('#9c9c9c')
    ax.set_ylabel('mean luminance of the band\n(scene radiance, log scale)',color='#333333')
axes[1].set_xlabel('image column (px), 640 x 360 render',color='#333333')
axes[0].legend(loc='upper right',frameon=False,fontsize=9)
fig.suptitle('Floor reflection glow at roughness 0.1, noise phase 2, walk frame 79',x=0.01,ha='left',fontsize=13)
fig.tight_layout(); fig.savefig(sys.argv[2],dpi=110); print(sys.argv[2])
