// Variants: slope = how many texel-to-texel changes of the inverse distance a surface may lie off the line and still stop it; hid = 1: a line that went behind an outline takes no light when it comes out again in front.
static D slopeK=0; static int hid=0, bis=5;
static D walk(V p,V w,D shift,D per,int most,D reach){
  D si=1/sqrt(max(dot(p,p),1e-12));V u=p*si;D c=min(1.,max(-1.,dot(u,w))),turn=acos(c),sine=sin(turn),ta=.5*M_PI/N; if(turn<.5*ta)return L(texel(w));
  D ps=max(per*ta,turn/(most-2))/max(sine,1e-9);bool front=A(texel(u))<=si;bool was=false;D last=0,s=shift*ps;
  auto line=[&](D q,V&x){x=u*(1-q)+w*q;return (1-q)*si/sqrt(dot(x,x));};
  // The surface's own change per texel along the arc at s: the smaller of the two sides, so an outline does not count.
  auto slope=[&](D q){V x;line(q,x);D h=1.2*ta/max(sine,1e-9)*dot(x,x);V a,b;line(max(0.,q-h),a);line(min(1.,q+h),b);D m=A(texel(x));return min(fabs(A(texel(a))-m),fabs(A(texel(b))-m));};
  for(int i=0;i<most;i++){s=min(s,1.);V x;D l=line(s,x);D sq=dot(x,x);int t=texel(x);bool in=A(t)<=l;
    if(!in&&front){D b=last,a=s;for(int j=0;j<bis;j++){D m=.5*(b+a);V y;D lm=line(m,y);int th=texel(y);if(A(th)>lm){a=m;t=th;}else b=m;}V y;D lb=line(b,y);if(A(t)<=reach*lb+(slopeK>0?slopeK*slope(a):0))return hid&&was?0:L(t);was=true;}
    else if(!in&&A(t)<=reach*l)return hid?0:L(t);
    if(s==1)break;front=in;last=s;s+=ps*sq;}
  return hid&&was?0:L(texel(w));}
