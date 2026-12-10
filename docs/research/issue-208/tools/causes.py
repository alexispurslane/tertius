# The table of causes: means over the four cells of each floor row from 2.4 to 5.9 m, out of the results of lobes_by_surfaces, lobes_by_place and read_by_place.
import re,sys,os,numpy as np
D=os.path.join(os.path.dirname(os.path.abspath(__file__)),'..','results'); num=lambda s:[float(x) for x in re.findall(r'-?\d+\.\d+',s)]
def block(f,sc): # the lines of one scene
    out=[]; on=False
    for l in open(f'{D}/{f}.txt'):
        if l.startswith(('orbitcabin','w30','cabin')) : on=l.startswith(sc+' ')
        if on and re.match(r'(dist|\d+\.\d+ m|'+sc+r' \d)',l): out.append(num(l))
    return out
for sc in ('orbitcabin','w30','cabin'):
    a=np.array([r[:14] for r in block('lobes_by_surfaces',sc)][:4]); b=np.array(block('lobes_by_place',sc)[:4]); later=(a[:,4]+a[:,8]).mean()
    ie,it,oe,ot,se,s1,s2=b[:,[1,2,4,5,7,8,9]].mean(0); st=s1+s2; E=ie+oe+se; T=it+ot+st+later; lost=T-E
    print(f'{sc}: rows at {b[:,0]} m | engine {E:.5f} traced {T:.5f} ratio {E/T:.3f}, against two surfaces {E/(T-later):.3f}')
    for n,e,t in (('starts and stays inside',ie,it),('outside, then one surface inside',oe,ot),('straight from outside',se,st),('three and more surfaces',0,later)): print(f'   {n:34} engine {e:.5f} traced {t:.5f} lost {t-e:.5f} share {100*(t-e)/lost:.1f}%')
    c=np.array(block('read_by_place',sc)); c=c[:4]; print('   far light of one surface: today, by place from the eye\'s map, by place from the store without near surfaces, by place all surfaces, traced',c[:,-5:].mean(0).round(5),f'({len(c)} cells)')
