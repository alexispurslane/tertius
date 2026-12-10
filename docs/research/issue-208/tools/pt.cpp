// Ray reference (#197), from #191's floor-line tracer: diffuse path tracing over the frame's own triangles, lights, sun and
// textures. Glass is open and the sky is black. It needs no numbers of one scene: the dump says which instance holds a light.
//   pt <dump dir> <frame> irr <points> <out> <samples>   points: 6 doubles each, a ray's origin and direction. The light is
//       that of the first surface that the ray meets. out: 16 doubles each, see `irr` below.
//   pt <dump dir> <frame> img <points> <out> <samples>   the same points. out: 6 doubles, E / pi in rgb of the indirect and of the direct light.
//   pt <dump dir> <frame> hit <points> <out> 1   the same points. out: 7 doubles each: 1 for a hit, the place, the normal.
// NOSUN=1 leaves out the sun's light, so also that of every planet.
// NOPLANET=1 leaves out the planets and moons.
// NOSLOT=1 lets the light of a lamp without a shadow slot pass through walls, as the engine does.
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <cstdint>
#include <cmath>
#include <vector>
#include <string>
#include <algorithm>
#include <thread>
#include <atomic>
#include <fstream>
#include <iterator>
using namespace std;
typedef double D;
struct V{D x,y,z; V(D a=0,D b=0,D c=0):x(a),y(b),z(c){} V operator+(V o)const{return V(x+o.x,y+o.y,z+o.z);} V operator-(V o)const{return V(x-o.x,y-o.y,z-o.z);} V operator*(D s)const{return V(x*s,y*s,z*s);} V operator*(V o)const{return V(x*o.x,y*o.y,z*o.z);} D& operator[](int i){return i==0?x:i==1?y:z;} D operator[](int i)const{return i==0?x:i==1?y:z;}};
D dot(V a,V b){return a.x*b.x+a.y*b.y+a.z*b.z;} V cross(V a,V b){return V(a.y*b.z-a.z*b.y,a.z*b.x-a.x*b.z,a.x*b.y-a.y*b.x);} D len(V a){return sqrt(dot(a,a));} V norm(V a){return a*(1/len(a));}
template<class T> vector<T> rd(string p){ifstream f(p,ios::binary); if(!f){fprintf(stderr,"no %s\n",p.c_str());exit(1);} vector<char> c((istreambuf_iterator<char>(f)),{}); vector<T> v(c.size()/sizeof(T)); memcpy(v.data(),c.data(),v.size()*sizeof(T)); return v;}
struct Tri{V a,e1,e2,n; float uv[6]; int inst,mat; bool shadow;};
vector<Tri> T; struct Node{V lo,hi; int l,r,s,c;}; vector<Node> N; vector<int> ix;
vector<float> mats; vector<uint32_t> matu; vector<int> ti; vector<uint8_t> tx; vector<float> lights; vector<float> inst; D lin[256];
int build(int s,int e){Node n; n.lo=V(1e300,1e300,1e300);n.hi=V(-1e300,-1e300,-1e300); V cl=n.lo,ch=n.hi; for(int i=s;i<e;i++){Tri&t=T[ix[i]]; V p[3]={t.a,t.a+t.e1,t.a+t.e2}; V c=(p[0]+p[1]+p[2])*(1./3); for(int k=0;k<3;k++){for(int j=0;j<3;j++){n.lo[k]=min(n.lo[k],p[j][k]);n.hi[k]=max(n.hi[k],p[j][k]);} cl[k]=min(cl[k],c[k]);ch[k]=max(ch[k],c[k]);}}
 int id=N.size(); n.s=s;n.c=e-s;n.l=n.r=-1; N.push_back(n); if(e-s<=4)return id; V d=ch-cl; int ax=d.x>d.y?(d.x>d.z?0:2):(d.y>d.z?1:2); if(d[ax]<=0)return id;
 // binned SAH
 const int B=16; V blo[B],bhi[B]; int bc[B]={0}; for(int i=0;i<B;i++){blo[i]=V(1e300,1e300,1e300);bhi[i]=V(-1e300,-1e300,-1e300);} auto bin=[&](int i){Tri&t=T[i];D c=(t.a[ax]*3+t.e1[ax]+t.e2[ax])/3;return min(B-1,max(0,(int)(B*(c-cl[ax])/d[ax])));};
 for(int i=s;i<e;i++){int b=bin(ix[i]);bc[b]++;Tri&t=T[ix[i]];V p[3]={t.a,t.a+t.e1,t.a+t.e2};for(auto&q:p)for(int k=0;k<3;k++){blo[b][k]=min(blo[b][k],q[k]);bhi[b][k]=max(bhi[b][k],q[k]);}}
 auto area=[](V l,V h){V d=h-l;return d.x<0?0.:d.x*d.y+d.y*d.z+d.z*d.x;}; D best=1e300;int bs=-1; for(int c=1;c<B;c++){V l1(1e300,1e300,1e300),h1(-1e300,-1e300,-1e300),l2=l1,h2=h1;int n1=0,n2=0;for(int i=0;i<B;i++){V&l=i<c?l1:l2;V&h=i<c?h1:h2;(i<c?n1:n2)+=bc[i];if(bc[i])for(int k=0;k<3;k++){l[k]=min(l[k],blo[i][k]);h[k]=max(h[k],bhi[i][k]);}} if(!n1||!n2)continue; D q=n1*area(l1,h1)+n2*area(l2,h2);if(q<best){best=q;bs=c;}}
 int m; if(bs<0){m=(s+e)/2;nth_element(ix.begin()+s,ix.begin()+m,ix.begin()+e,[&](int a,int b){return T[a].a[ax]<T[b].a[ax];});} else m=partition(ix.begin()+s,ix.begin()+e,[&](int i){return bin(i)<bs;})-ix.begin();
 int l=build(s,m),r=build(m,e);N[id].l=l;N[id].r=r;N[id].c=0;return id;}
struct Hit{D t;int tri;D u,v;};
bool isect(const Tri&t,V o,V d,D tmax,Hit&h){V p=cross(d,t.e2);D det=dot(t.e1,p);if(fabs(det)<1e-300)return false;D inv=1/det;V q=o-t.a;D u=dot(q,p)*inv;if(u<0||u>1)return false;V r=cross(q,t.e1);D v=dot(d,r)*inv;if(v<0||u+v>1)return false;D s=dot(t.e2,r)*inv;if(s<=1e-5||s>=tmax)return false;h.t=s;h.u=u;h.v=v;return true;}
bool cast(V o,V d,D tmax,Hit&best,bool shadow){V inv(1/d.x,1/d.y,1/d.z);int st[128],sp=0;st[sp++]=0;best.t=tmax;best.tri=-1;auto box=[&](const Node&n){D a=0,b=best.t;for(int k=0;k<3;k++){D t0=(n.lo[k]-o[k])*inv[k],t1=(n.hi[k]-o[k])*inv[k];if(t0>t1)swap(t0,t1);if(t0==t0)a=max(a,t0);if(t1==t1)b=min(b,t1);}return a<=b?a:-1.;};
 while(sp){const Node&n=N[st[--sp]];if(box(n)<0)continue;if(n.l<0){for(int i=n.s;i<n.s+n.c;i++){const Tri&t=T[ix[i]];if(shadow&&!t.shadow)continue;Hit h;if(isect(t,o,d,best.t,h)){best=h;best.tri=ix[i];if(shadow)return true;}}}else{D a=box(N[n.l]),b=box(N[n.r]);if(a>=0&&b>=0){if(a<b){st[sp++]=n.r;st[sp++]=n.l;}else{st[sp++]=n.l;st[sp++]=n.r;}}else if(a>=0)st[sp++]=n.l;else if(b>=0)st[sp++]=n.r;}}
 return best.tri>=0;}
struct Rng{uint64_t s;uint64_t n(){s+=0x9e3779b97f4a7c15ull;uint64_t z=s;z=(z^(z>>30))*0xbf58476d1ce4e5b9ull;z=(z^(z>>27))*0x94d049bb133111ebull;return z^(z>>31);}D f(){return (n()>>11)*(1.0/9007199254740992.0);}};
void basis(V n,V&t,V&b){t=norm(fabs(n.x)<.9?cross(V(1,0,0),n):cross(V(0,1,0),n));b=cross(n,t);}
void texel(int i,D u,D v,D*o){int off=ti[i*4],w=ti[i*4+1],h=ti[i*4+2],s=ti[i*4+3];u-=floor(u);v-=floor(v);int x=min(w-1,(int)(u*w)),y=min(h-1,(int)(v*h));uint8_t*p=&tx[off+4*(y*w+x)];for(int k=0;k<3;k++)o[k]=s?lin[p[k]]:p[k]/255.;}
void surf(const Hit&h,V&alb,V&em){const Tri&t=T[h.tri];float*m=&mats[t.mat*16];uint32_t*mu=&matu[t.mat*16];D u=t.uv[0]*(1-h.u-h.v)+t.uv[2]*h.u+t.uv[4]*h.v,v=t.uv[1]*(1-h.u-h.v)+t.uv[3]*h.u+t.uv[5]*h.v;D b[3],mr[3];texel(mu[10],u,v,b);texel(mu[12],u,v,mr);D me=m[7]*mr[2];V base(b[0]*m[0],b[1]*m[1],b[2]*m[2]);alb=base*(1-me);em=V(m[4],m[5],m[6]);
 // an entity that holds a light sends its power through the light alone (glowSent)
 if(inst[t.inst*13+11]>0)em=V();}
V sunDir,sunE;int sunI=-1;bool sunFar=false;/* SUNFAR=1: the sun lights only what lies more than 1 km from the eye, the planets */ bool noslot=false;
D shadowRay(V p,V d,D tm){Hit h;return cast(p,d,tm,h,true)?0:1;}
// E / pi of the direct light at p with normal n, one sample per light
// With `sunPart`, also the sun's part alone.
V direct(V p,V n,Rng&r,V*sunPart=nullptr){V o=p+n*1e-4,L;D c=dot(n,sunDir);if(c>0&&(!sunFar||len(p)>1000)){V t,b;basis(sunDir,t,b);D q=sqrt(r.f())*4.571e-3,a=2*M_PI*r.f();V d=norm(sunDir+t*(q*cos(a))+b*(q*sin(a)));if(shadowRay(o,d,1e12)>0)L=L+sunE*(c/M_PI);}if(sunPart)*sunPart=L;
 int nl=lights.size()/32;for(int i=0;i<nl;i++){float*l=&lights[i*32];if(i==sunI)continue;V c0(l[0],l[1],l[2]);D reach=l[3];int kind=(int)l[7];bool slot=((uint32_t*)l)[20]!=0||!noslot;
  if(kind==3){V hw(l[8],l[9],l[10]),hh(l[16],l[17],l[18]);V f=cross(hw,hh);D ar=4*len(f);f=norm(f);V q=c0+hw*(2*r.f()-1)+hh*(2*r.f()-1);V d=q-p;D d2=dot(d,d),di=sqrt(d2);d=d*(1/di);D cs=dot(n,d),cl=-dot(f,d);if(cs<=0||cl<=0)continue;
   V tc=c0-p;D w2=dot(hw,hw),h2=dot(hh,hh);auto cl1=[](D x){return max(-1.,min(1.,x));};V tn=tc-hw*cl1(dot(tc,hw)/w2)-hh*cl1(dot(tc,hh)/h2);D fr=max(reach-sqrt(w2+h2),0.),nq=dot(tn,tn);if(nq>=fr*fr)continue;D ra=nq/(fr*fr),wi=max(0.,1-ra*ra);
   if(slot&&shadowRay(o,d,di-1e-3)==0)continue;L=L+V(l[4],l[5],l[6])*(cs*cl/d2/M_PI*wi*wi);}
  else if(kind==0||kind==1){V d=c0-p;D d2=dot(d,d),di=sqrt(d2);d=d*(1/di);D cs=dot(n,d);if(cs<=0||di>=reach)continue;D ra=d2/(reach*reach),wi=max(0.,1-ra*ra),g=wi*wi/max(d2,max((D)l[13]*l[13],1e-4));if(kind==1){D x=(-(d.x*l[8]+d.y*l[9]+d.z*l[10])-l[11])/(l[12]-l[11]);x=max(0.,min(1.,x));g*=x*x*(3-2*x);}
   if(slot&&shadowRay(o,d,di-1e-3)==0)continue;L=L+V(l[4],l[5],l[6])*(g*cs/M_PI);}
  else{fprintf(stderr,"tube light %d is not supported\n",i);exit(1);}}
 return L;}
const int BO=8;
// radiance along d from o: adds per bounce number into out[0..BO]; k classes of the first hit
D LUM(V a){return .2126*a.x+.7152*a.y+.0722*a.z;}
// The light along d from o. by: the luma of each bounce: by[0] is what the first surface sends of its own direct light and glow.
V path(V o,V d,Rng&r,D*by,V&p1,bool&hit){V thr(1,1,1),tot;hit=false;for(int b=0;b<BO;b++){Hit h;if(!cast(o,d,1e30,h,false))break;const Tri&t=T[h.tri];V al,em;surf(h,al,em);V n=t.n;if(dot(n,d)>0)n=n*-1;V p=o+d*h.t;if(b==0){hit=true;p1=p;}V L=em;if(LUM(al)>0)L=L+al*direct(p,n,r);V c=thr*L;by[b]+=LUM(c);tot=tot+c;thr=thr*al;D q=max(thr.x,max(thr.y,thr.z));if(q<=0)break;if(b>=2){D s=min(.95,q);if(r.f()>s)break;thr=thr*(1/s);}V tt,bb;basis(n,tt,bb);D u=r.f(),a=2*M_PI*r.f(),sq=sqrt(u);d=norm(tt*(sq*cos(a))+bb*(sq*sin(a))+n*sqrt(1-u));o=p+n*1e-4;}return tot;}
bool first(V o,V d,V&p,V&n){Hit h;if(!cast(o,d,1e30,h,false))return false;n=T[h.tri].n;if(dot(n,d)>0)n=n*-1;p=o+d*h.t;return true;}
int main(int c,char**v){string d=v[1],f=v[2],mode=v[3];noslot=getenv("NOSLOT");sunFar=getenv("SUNFAR");for(int i=0;i<256;i++){D x=i/255.;lin[i]=x<=.04045?x/12.92:pow((x+.055)/1.055,2.4);}
 auto S=[&](string n){return d+"/"+n+"-"+f+".bin";};auto sc=rd<float>(S("scene"));mats=rd<float>(S("materials"));matu=rd<uint32_t>(S("materials"));ti=rd<int>(S("texindex"));tx=rd<uint8_t>(S("texels"));lights=rd<float>(S("lights"));inst=rd<float>(S("instances"));auto K=rd<float>(S("constants"));
 V lo(K[K.size()-4],K[K.size()-3],K[K.size()-2]);D side=K[K.size()-1];
 for(size_t i=0;i<lights.size()/32;i++)if(lights[i*32+3]>1e12)sunI=i;
 int nt=sc.size()/27;for(int i=0;i<nt;i++){float*s=&sc[i*27];int in=s[24];float*q=&inst[in*13];if(q[3]>(getenv("NOPLANET")?1e6:1e8))continue;/* the sun's ball, and with NOPLANET=1 every planet */if(q[7]==1)continue;/* glass */Tri t;t.a=V(s[0],s[1],s[2]);t.e1=V(s[3],s[4],s[5])-t.a;t.e2=V(s[6],s[7],s[8])-t.a;V n=cross(t.e1,t.e2);D l=len(n);if(!(l>0))continue;t.n=n*(1/l);for(int k=0;k<3;k++){t.uv[2*k]=s[9+5*k+3];t.uv[2*k+1]=s[9+5*k+4];}t.inst=in;t.mat=s[25];t.shadow=((int)q[6])&2;T.push_back(t);}
 for(size_t i=0;i<T.size();i++)ix.push_back(i);build(0,T.size());
 if(sunI>=0){float*l=&lights[sunI*32];V sp(l[0],l[1],l[2]);D sd=len(sp);sunDir=sp*(1/sd);sunE=V(l[4],l[5],l[6])*((getenv("NOSUN")?0:1)/(sd*sd));}
 fprintf(stderr,"tris %zu nodes %zu sun %d dir %g %g %g E %g box %g %g %g %g\n",T.size(),N.size(),sunI,sunDir.x,sunDir.y,sunDir.z,sunE.x,lo.x,lo.y,lo.z,side);
 auto P=rd<double>(v[4]);long ns=atol(v[6]);unsigned W=max(1u,thread::hardware_concurrency());
 auto hemi=[&](V n,Rng&g){V t,b;basis(n,t,b);D u=g.f(),a=2*M_PI*g.f(),q=sqrt(u);return norm(t*(q*cos(a))+b*(q*sin(a))+n*sqrt(1-u));};
 // cells: points of 3 doubles. The light that arrives at each, in the cone of each of the volume's 32 directions (THE CONES in volume.glsl).
 // out, per point and direction, 14 doubles of mean radiance (luma) over the cone: [inside the box, outside][1, 2, 3 and more surfaces][lamps and
 // glow, sun], where the first surface decides inside or outside, then the share of the cone whose first surface lies inside, and the open share.
 if(mode=="cells"){int n=P.size()/3;const int Q=14;vector<double> o(n*32*Q);V src[32];for(int d=0;d<32;d++){int q=d/4,m=d%4;V v(1,1,1);if(m<3)v[m]=3;if(q&1)v.x=-v.x;if(q&2)v.y=-v.y;if(q&4)v.z=-v.z;src[d]=norm(v)*-1;}
  atomic<int> k(0);vector<thread> th;for(unsigned w=0;w<W;w++)th.emplace_back([&]{for(int i;(i=k++)<n;){V p(P[3*i],P[3*i+1],P[3*i+2]);Rng g{(uint64_t)i*104729+99};double*z=&o[i*32*Q];long cnt[32]={0};
   for(long m=0;m<ns;m++){D c=2*g.f()-1,a=2*M_PI*g.f(),q=sqrt(1-c*c);V d(q*cos(a),c,q*sin(a));int best=0;D bd=-2;for(int j=0;j<32;j++){D x=dot(d,src[j]);if(x>bd){bd=x;best=j;}}cnt[best]++;double*y=z+best*Q;
    V thr(1,1,1),q0=p,dir=d;int side_=-1;for(int b=0;b<BO;b++){Hit h;if(!cast(q0,dir,1e30,h,false)){if(b==0)y[13]+=1;break;}V al,em;surf(h,al,em);V nn=T[h.tri].n;if(dot(nn,dir)>0)nn=nn*-1;V x=q0+dir*h.t;if(b==0){V u=x-lo;side_=u.x>=0&&u.y>=0&&u.z>=0&&u.x<side&&u.y<side&&u.z<side?0:1;if(side_==0)y[12]+=1;}
     V sp,L=direct(x,nn,g,&sp);int bb=min(b,2);y[side_*6+bb*2]+=LUM(thr*(em+al*(L-sp)));y[side_*6+bb*2+1]+=LUM(thr*(al*sp));thr=thr*al;D pq=max(thr.x,max(thr.y,thr.z));if(pq<=0)break;if(b>=2){D s=min(.95,pq);if(g.f()>s)break;thr=thr*(1/s);}V tt,b2;basis(nn,tt,b2);D u=g.f(),a2=2*M_PI*g.f(),sq=sqrt(u);dir=norm(tt*(sq*cos(a2))+b2*(sq*sin(a2))+nn*sqrt(1-u));q0=x+nn*1e-4;}}
   for(int j=0;j<32;j++)for(int q=0;q<Q;q++)z[j*Q+q]/=max(1l,cnt[j]);}});for(auto&t:th)t.join();ofstream(v[5],ios::binary).write((char*)o.data(),o.size()*8);return 0;}
 // rad: rays of 6 doubles. out: the radiance (luma) that the first surface sends from its direct light and glow, 1 for a hit, the place.
 // prad: the same points. out: 5 doubles each, the full path radiance along the ray in luma (mean of ns paths, all bounces), 1 for a hit, and the first hit's place.
 if(mode=="prad"){int n=P.size()/6;vector<double> o(n*5);atomic<int> k(0);vector<thread> th;for(unsigned w=0;w<W;w++)th.emplace_back([&]{for(int i;(i=k++)<n;){double*z=&P[6*i],*y=&o[5*i];V q0(z[0],z[1],z[2]),d(z[3],z[4],z[5]);Rng g{(uint64_t)i*104729+11};V L;V p1;bool hit=false;D by[BO]={0};for(long m=0;m<ns;m++){bool h1;L=L+path(q0,d,g,by,p1,h1);hit=hit||h1;}y[0]=LUM(L*(1./ns));y[1]=hit;y[2]=p1.x;y[3]=p1.y;y[4]=p1.z;}});for(auto&t:th)t.join();ofstream(v[5],ios::binary).write((char*)o.data(),o.size()*8);return 0;}
 if(mode=="rad"){int n=P.size()/6;vector<double> o(n*5);atomic<int> k(0);vector<thread> th;for(unsigned w=0;w<W;w++)th.emplace_back([&]{for(int i;(i=k++)<n;){double*z=&P[6*i],*y=&o[5*i];V q0(z[0],z[1],z[2]),d(z[3],z[4],z[5]);Hit h;if(!cast(q0,d,1e30,h,false))continue;Rng g{(uint64_t)i*104729+5};V al,em;surf(h,al,em);V nn=T[h.tri].n;if(dot(nn,d)>0)nn=nn*-1;V x=q0+d*h.t;V L;for(long m=0;m<ns;m++)L=L+direct(x,nn,g);y[0]=LUM(em+al*(L*(1./ns)));y[1]=1;y[2]=x.x;y[3]=x.y;y[4]=x.z;}});for(auto&t:th)t.join();ofstream(v[5],ios::binary).write((char*)o.data(),o.size()*8);return 0;}
 // far: unit directions from the eye, as 6 doubles with a place that is not read. out as rad, for the first surface that the far store keeps: outside the box less INSET m on every side,
 // or with h (1/r - 1/f) at most STRIP rad, where h is the eye's distance from its plane, r its distance and f the distance at which the ray leaves the box.
 if(mode=="far"){D IN=atof(getenv("INSET")),ST=atof(getenv("STRIP"));int n=P.size()/6;vector<double> o(n*5);atomic<int> k(0);vector<thread> th;for(unsigned w=0;w<W;w++)th.emplace_back([&]{for(int i;(i=k++)<n;){double*z=&P[6*i],*y=&o[5*i];V d(z[3],z[4],z[5]);D f=1e30;for(int a=0;a<3;a++){D c=d[a];if(c!=0)f=min(f,((c>0?lo[a]+side:lo[a]))/c);}D r=0;Hit h;bool ok=false;V x;for(int j=0;j<400;j++){if(!cast(d*r,d,1e30,h,false))break;r+=h.t;x=d*r;V u=x-lo;bool in=u.x>=IN&&u.y>=IN&&u.z>=IN&&u.x<side-IN&&u.y<side-IN&&u.z<side-IN;if(!in||fabs(dot(T[h.tri].n,x))*(1/r-1/f)<=ST){ok=true;break;}r+=1e-3;}
  if(!ok)continue;Rng g{(uint64_t)i*104729+5};V al,em;surf(h,al,em);V nn=T[h.tri].n;if(dot(nn,d)>0)nn=nn*-1;V L;for(long m=0;m<ns;m++)L=L+direct(x,nn,g);y[0]=LUM(em+al*(L*(1./ns)));y[1]=1;y[2]=x.x;y[3]=x.y;y[4]=x.z;}});for(auto&t:th)t.join();ofstream(v[5],ios::binary).write((char*)o.data(),o.size()*8);return 0;}
 // lobes: points of 3 doubles. The light that arrives at each as E/pi (luma) on the six axis normals (+x, -x, +y, -y, +z, -z), exact cosines.
 // out, per point and axis, 13 doubles: [first surface inside the box, outside][1, 2, 3 and more surfaces][lamps and glow, sun], then the
 // share of the cosine whose first surface lies outside or that is open.
 if(mode=="lobes"){int n=P.size()/3;const int Q=13;vector<double> o(n*6*Q);
  atomic<int> k(0);vector<thread> th;for(unsigned w=0;w<W;w++)th.emplace_back([&]{for(int i;(i=k++)<n;){V p(P[3*i],P[3*i+1],P[3*i+2]);Rng g{(uint64_t)i*104729+99};double*z=&o[i*6*Q];
   for(long m=0;m<ns;m++){D c=2*g.f()-1,a=2*M_PI*g.f(),q=sqrt(1-c*c);V d(q*cos(a),c,q*sin(a));double y[Q]={0};
    V thr(1,1,1),q0=p,dir=d;int side_=1;for(int b=0;b<BO;b++){Hit h;if(!cast(q0,dir,1e30,h,false)){if(b==0)y[12]=1;break;}V al,em;surf(h,al,em);V nn=T[h.tri].n;if(dot(nn,dir)>0)nn=nn*-1;V x=q0+dir*h.t;if(b==0){V u=x-lo;side_=u.x>=0&&u.y>=0&&u.z>=0&&u.x<side&&u.y<side&&u.z<side?0:1;y[12]=side_;}
     V sp,L=direct(x,nn,g,&sp);int bb=min(b,2);y[side_*6+bb*2]+=LUM(thr*(em+al*(L-sp)));y[side_*6+bb*2+1]+=LUM(thr*(al*sp));thr=thr*al;D pq=max(thr.x,max(thr.y,thr.z));if(pq<=0)break;if(b>=2){D s=min(.95,pq);if(g.f()>s)break;thr=thr*(1/s);}V tt,b2;basis(nn,tt,b2);D u=g.f(),a2=2*M_PI*g.f(),sq=sqrt(u);dir=norm(tt*(sq*cos(a2))+b2*(sq*sin(a2))+nn*sqrt(1-u));q0=x+nn*1e-4;}
    for(int a=0;a<3;a++){D e=d[a];int f=2*a+(e<0);e=fabs(e)*4;for(int j=0;j<Q;j++)z[f*Q+j]+=e*y[j];}}
   for(int j=0;j<6*Q;j++)z[j]/=ns;}});for(auto&t:th)t.join();ofstream(v[5],ios::binary).write((char*)o.data(),o.size()*8);return 0;}
 // split: points of 3 doubles and a unit normal. Cosine-weighted E/pi (luma) at each. out, 5 doubles: light of one-surface paths from inside the box, from outside, of
 // two-surface paths whose surfaces are inside then inside, inside then outside, and any other two-surface path.
 if(mode=="split"){int n=P.size()/6;vector<double> o(n*5);atomic<int> k(0);vector<thread> th;auto in=[&](V x){V u=x-lo;return u.x>=0&&u.y>=0&&u.z>=0&&u.x<side&&u.y<side&&u.z<side;};
  for(unsigned w=0;w<W;w++)th.emplace_back([&]{for(int i;(i=k++)<n;){double*z=&P[6*i],*y=&o[5*i];V p(z[0],z[1],z[2]),nm(z[3],z[4],z[5]);Rng g{(uint64_t)i*104729+31};for(long m=0;m<ns;m++){V q0=p,dir=hemi(nm,g),thr(1,1,1);bool i0=false;for(int b=0;b<2;b++){Hit h;if(!cast(q0,dir,1e30,h,false))break;V al,em;surf(h,al,em);V nn=T[h.tri].n;if(dot(nn,dir)>0)nn=nn*-1;V x=q0+dir*h.t;bool ii=in(x);D l=LUM(thr*(em+al*direct(x,nn,g)));if(b==0){y[ii?0:1]+=l;i0=ii;}else y[!i0?4:ii?2:3]+=l;thr=thr*al;dir=hemi(nn,g);q0=x+nn*1e-4;}}for(int j=0;j<5;j++)y[j]/=ns;}});for(auto&t:th)t.join();ofstream(v[5],ios::binary).write((char*)o.data(),o.size()*8);return 0;}
 // split: points of 3 doubles and a unit normal. Cosine-weighted E/pi (luma) at each. out, 5 doubles: light of one-surface paths from inside the box, from outside, of
 // two-surface paths whose surfaces are inside then inside, inside then outside, and any other two-surface path.
 if(mode=="split"){int n=P.size()/6;vector<double> o(n*5);atomic<int> k(0);vector<thread> th;auto in=[&](V x){V u=x-lo;return u.x>=0&&u.y>=0&&u.z>=0&&u.x<side&&u.y<side&&u.z<side;};
  for(unsigned w=0;w<W;w++)th.emplace_back([&]{for(int i;(i=k++)<n;){double*z=&P[6*i],*y=&o[5*i];V p(z[0],z[1],z[2]),nm(z[3],z[4],z[5]);Rng g{(uint64_t)i*104729+31};for(long m=0;m<ns;m++){V q0=p,dir=hemi(nm,g),thr(1,1,1);bool i0=false;for(int b=0;b<2;b++){Hit h;if(!cast(q0,dir,1e30,h,false))break;V al,em;surf(h,al,em);V nn=T[h.tri].n;if(dot(nn,dir)>0)nn=nn*-1;V x=q0+dir*h.t;bool ii=in(x);D l=LUM(thr*(em+al*direct(x,nn,g)));if(b==0){y[ii?0:1]+=l;i0=ii;}else y[!i0?4:ii?2:3]+=l;thr=thr*al;dir=hemi(nn,g);q0=x+nn*1e-4;}}for(int j=0;j<5;j++)y[j]/=ns;}});for(auto&t:th)t.join();ofstream(v[5],ios::binary).write((char*)o.data(),o.size()*8);return 0;}
 // lay: rays of 6 doubles. out: 19 doubles each. [0] 1 for a first surface, [1] its distance, [2] its light (glow and direct, luma), [3-5] its
 // albedo, [6-8] its normal toward the ray's origin, [9] the distance of its back: the first hit after it whose face looks away from the ray,
 // before any face that looks toward it, or -1. [10-18] the same as [0-8] for the second surface: the first hit after the back, or after the
 // first surface when it has no back, whose face looks toward the ray. With INSET and STRIP, the first surface follows the far store's rule
 // (mode far), for rays from the eye.
 if(mode=="lay"){const char*ie=getenv("INSET");D IN=ie?atof(ie):0,ST=ie?atof(getenv("STRIP")):0;int n=P.size()/6;vector<double> o(n*19,0.);atomic<int> k(0);vector<thread> th;
  for(unsigned w=0;w<W;w++)th.emplace_back([&]{for(int i;(i=k++)<n;){double*z=&P[6*i],*y=&o[19*i];V q0(z[0],z[1],z[2]),d=norm(V(z[3],z[4],z[5]));Rng g{(uint64_t)i*104729+5};
   D f=1e30;for(int a=0;a<3;a++){D c=d[a];if(c!=0)f=min(f,((c>0?lo[a]+side:lo[a])-q0[a])/c);}
   D r=0;Hit h;int stage=0;y[9]=-1;
   auto put=[&](double*s,const Hit&hh,D t){V al,em;surf(hh,al,em);V nn=T[hh.tri].n;if(dot(nn,d)>0)nn=nn*-1;V x=q0+d*t;V L;for(long m=0;m<ns;m++)L=L+direct(x,nn,g);s[0]=1;s[1]=t;s[2]=LUM(em+al*(L*(1./ns)));s[3]=al.x;s[4]=al.y;s[5]=al.z;s[6]=nn.x;s[7]=nn.y;s[8]=nn.z;};
   for(int j=0;j<400;j++){if(!cast(q0+d*r,d,1e30,h,false))break;r+=h.t;V x=q0+d*r;bool facing=dot(T[h.tri].n,d)<0;
    if(stage==0){bool keep=true;if(ie){V u=x-lo;bool in=u.x>=IN&&u.y>=IN&&u.z>=IN&&u.x<side-IN&&u.y<side-IN&&u.z<side-IN;keep=!in||fabs(dot(T[h.tri].n,x))*(1/r-1/f)<=ST;}
     if(keep){put(y,h,r);stage=1;}}
    else if(stage==1){if(!facing){y[9]=r;stage=2;}else{put(y+10,h,r);break;}}
    else if(facing){put(y+10,h,r);break;}
    r+=1e-3;}}});
  for(auto&t:th)t.join();ofstream(v[5],ios::binary).write((char*)o.data(),o.size()*8);return 0;}
 // prgb: rays of 6 doubles. out: 3 doubles each, the full path radiance along the ray in rgb (mean of ns paths).
 if(mode=="prgb"){int n=P.size()/6;vector<double> o(n*3);atomic<int> k(0);vector<thread> th;for(unsigned w=0;w<W;w++)th.emplace_back([&]{for(int i;(i=k++)<n;){double*z=&P[6*i],*y=&o[3*i];V q0(z[0],z[1],z[2]),d(z[3],z[4],z[5]);Rng g{(uint64_t)i*104729+13};V L,p1;bool h1;D by[BO]={0};for(long m=0;m<ns;m++)L=L+path(q0,d,g,by,p1,h1);L=L*(1./ns);y[0]=L.x;y[1]=L.y;y[2]=L.z;}});for(auto&t:th)t.join();ofstream(v[5],ios::binary).write((char*)o.data(),o.size()*8);return 0;}
 if(mode=="hit"){int n=P.size()/6;vector<double> o(n*7);atomic<int> k(0);vector<thread> th;for(unsigned w=0;w<W;w++)th.emplace_back([&]{for(int i;(i=k++)<n;){V p,nn;double*z=&P[6*i],*r=&o[7*i];if(first(V(z[0],z[1],z[2]),norm(V(z[3],z[4],z[5])),p,nn)){r[0]=1;r[1]=p.x;r[2]=p.y;r[3]=p.z;r[4]=nn.x;r[5]=nn.y;r[6]=nn.z;}}});for(auto&t:th)t.join();ofstream(v[5],ios::binary).write((char*)o.data(),o.size()*8);return 0;}
 if(mode=="img"){int n=P.size()/6;vector<double> o(n*6);atomic<int> k(0);vector<thread> th;for(unsigned w=0;w<W;w++)th.emplace_back([&]{for(int i;(i=k++)<n;){V p,nn,s,q;double*z=&P[6*i];if(z[3]*z[3]+z[4]*z[4]+z[5]*z[5]>0&&first(V(z[0],z[1],z[2]),V(z[3],z[4],z[5]),p,nn)){Rng g{(uint64_t)i*104729+17};for(long m=0;m<ns;m++){D by[BO]={0};V p1;bool h;V x=hemi(nn,g);s=s+path(p+nn*1e-4,x,g,by,p1,h);q=q+direct(p,nn,g);}}s=s*(1./ns);q=q*(1./ns);double*w=&o[6*i];w[0]=s.x;w[1]=s.y;w[2]=s.z;w[3]=q.x;w[4]=q.y;w[5]=q.z;}});for(auto&t:th)t.join();ofstream(v[5],ios::binary).write((char*)o.data(),o.size()*8);return 0;}
 // irr: 0 E / pi of the indirect light, 1 its standard error, 2 and 3 the light of one and of two surfaces' paths, 4 the part
 // whose first surface lies inside the light volume's box, 5 the open share of the hemisphere, 6 to 8 the place, 9 to 11
 // the normal, 12 the direct light
 const int NO=16,BL=256;int n=P.size()/6;vector<double> out(n*NO);
 for(int i=0;i<n;i++){double*q=&P[6*i],*oo=&out[i*NO];V p,nn;if(!first(V(q[0],q[1],q[2]),norm(V(q[3],q[4],q[5])),p,nn))continue;vector<vector<double>> R(BL,vector<double>(8,0.));atomic<int> k(0);vector<thread> th;
  for(unsigned w=0;w<W;w++)th.emplace_back([&]{for(int b;(b=k++)<BL;){auto&r=R[b];Rng g{(uint64_t)b*7919+1234567+(uint64_t)i*15485863};long m=max(1l,ns/BL);for(long s=0;s<m;s++){D by[BO]={0};V p1;bool h;V x=hemi(nn,g);D L=LUM(path(p+nn*1e-4,x,g,by,p1,h));r[0]+=L;r[1]+=by[0];r[2]+=by[0]+by[1];if(h){V z=p1-lo;if(z.x>=0&&z.y>=0&&z.z>=0&&z.x<side&&z.y<side&&z.z<side)r[3]+=L;}else r[4]+=1;r[5]+=LUM(direct(p,nn,g));}for(auto&x:r)x/=m;}});for(auto&t:th)t.join();
  D m[8]={0};for(auto&r:R)for(int j=0;j<8;j++)m[j]+=r[j]/BL;D e=0;for(auto&r:R)e+=(r[0]-m[0])*(r[0]-m[0]);oo[0]=m[0];oo[1]=sqrt(e/(BL-1)/BL);oo[2]=m[1];oo[3]=m[2];oo[4]=m[3];oo[5]=m[4];oo[6]=p.x;oo[7]=p.y;oo[8]=p.z;oo[9]=nn.x;oo[10]=nn.y;oo[11]=nn.z;oo[12]=m[5];}
 ofstream(v[5],ios::binary).write((char*)out.data(),out.size()*8);}
