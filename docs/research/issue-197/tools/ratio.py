# ratio.py <takes g> <takes w30> <out.png>: the floor rows as a ratio to the far store captured at each floor point.
import sys,numpy as np,matplotlib; matplotlib.use('Agg'); import matplotlib.pyplot as plt
from readout import decode
G,W,out=sys.argv[1:4]; fig,ax=plt.subplots(1,5,figsize=(17,4.2),sharey=True)
for a,(K,sc,g,t) in zip(ax,((W,'w30',0,'Walk, frame 30 (ship)'),(G,'cabin',0,'Exit cabin'),(G,'orbitcabin',6,'Orbit cabin'),(G,'deck',0,'Deck'),(G,'handoff540',0,'Hand-off, tick 540'))):
    P=np.loadtxt(f'{K}/pts-{sc}.txt'); X=[];Y=[]
    for b in (3,5,6,7,8,9,10,11,13,16):
        if sc=='w30' and b>9: continue
        r=P[P[:,0]==b]
        try: i=decode(f'{K}/ref-{sc}-{b}.png')
        except FileNotFoundError: continue
        if not len(r): continue
        h=i.shape[0]; s=2**((np.median(i[h-28:h-4,100:-100,0])-.5)*16-g); X.append(b); Y.append(r[0,5:9]/s)
    Y=np.array(Y); a.axhspan(.5,2,color='#e8ece8',zorder=0); a.axvspan(6.5,7.5,color='#d9d9e6',zorder=0); a.axvline(9,color='#888',lw=.8,ls=':')
    for j,c,n,m in ((0,'#555555',"#191's branch",'o'),(3,'#0072b2','A, eye only','s'),(1,'#56b4e9','A, with the volume','^'),(2,'#d55e00','B','D')): a.plot(X,Y[:,j],color=c,marker=m,ms=4.5,lw=1.8,label=n)
    a.set_yscale('log'); a.set_ylim(.01,60); a.set_title(t,fontsize=11); a.set_xlabel('Chebyshev distance (m)'); a.spines[['top','right']].set_visible(False)
ax[0].set_ylabel('diffuse light / reference'); ax[3].legend(fontsize=9,frameon=False,loc='upper left'); plt.tight_layout(); plt.savefig(out,dpi=110)
