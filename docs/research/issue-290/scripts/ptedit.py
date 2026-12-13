import sys
p = sys.argv[1]; s = open(p).read()
a = "D wgt=vis*4*nl*vh/c;D by[BO]={0};V p1;bool hit;L=L+Fr*path(p+gn*1e-4,l,g,by,p1,hit)*wgt;}}}"
b = "D wgt=vis*4*nl*vh/c;wa+=wgt;bool inc=c>=coreCos;if(!core||inc){D by[BO]={0};V p1;bool hit;V Lp=Fr*path(p+gn*1e-4,l,g,by,p1,hit)*wgt;L=L+Lp;if(core){wc+=wgt;Lc=Lc+Lp;}}}}}"
assert a in s; s = s.replace(a, b)
a = "V tt,bb;basis(n,tt,bb);"
assert a in s; s = s.replace(a, a + 'double wa=0,wc=0;V Lc;bool core=getenv("CORE")!=nullptr;D coreCos=core?cos(atof(getenv("CORE"))*M_PI/180):-2;')
a = "q[3]=sqrt(var/ns);}});"
assert a in s; s = s.replace(a, "q[3]=sqrt(var/ns);if(core){V lc=wc>0?Lc*(1./wc):V();q[0]=lc.x;q[1]=lc.y;q[2]=lc.z;q[3]=wa>0?wc/wa:0;}}});")
s = s.replace(" // NODIFFUSE=1 skips", " // CORE=<deg> (#290): only half vectors within <deg> of the shading normal; rgb is then the lobe-weighted mean light over that\n // core, sum(w L) / sum(w) with w the sample's weight, and a is the core's share of the weights, sum_core(w) / sum(w).\n // NODIFFUSE=1 skips")
open(p, 'w').write(s); print('ok')
