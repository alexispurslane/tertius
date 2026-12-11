# Mean of lin.py's patch values over frames 8 to 23 of each take: patches.py <stops> <patches: orbit|cabin> name=dir/prefix ...
import sys, numpy as np
sys.argv=[sys.argv[0]]+sys.argv[1:]
stops=float(sys.argv[1]); kind=sys.argv[2]
import os; exec(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'lin.py')).read().split("P={")[0])
P={'floor':(300,380,660,500),'back wall':(380,205,580,280),'ceiling':(330,40,630,120)} if kind=='orbit' else {'back wall':(300,150,600,250),'floor middle':(350,290,480,318),'near floor':(150,420,450,520)}
runs=[]
for a in sys.argv[3:]:
    n,pre=a.split('=')
    ims=[linear(f'{pre}-{i:06d}.png',stops) for i in range(8,24)]
    runs.append((n,ims))
print('patch',*[n for n,_ in runs],sep='\t')
for k,(x0,y0,x1,y1) in P.items():
    vals=[]
    for _,ims in runs:
        v=[(r[y0:y1,x0:x1]@LUM).mean() for r in ims]; vals.append('%.4f±%.4f'%(np.mean(v),np.std(v)))
    print(k,*vals,sep='\t')
