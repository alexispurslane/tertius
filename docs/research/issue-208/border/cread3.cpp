// cread <store.bin> <N> <in.bin> <out.bin> <lines> <texels a step> <most steps> <reach>: the far light of cones, read from places as far_light.glsl does (farLightAlong).
// store: 6 N N pairs of doubles (light, inverse distance). in: per cone 4 doubles (place, direction d). out: per cone 2 doubles: the cone's mean light and the share of its lines that took light above 1 after they went hidden.
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <vector>
#include <algorithm>
#include <random>
using namespace std; typedef double D; struct V{D x,y,z;}; static V operator+(V a,V b){return{a.x+b.x,a.y+b.y,a.z+b.z};} static V operator*(V a,D s){return{a.x*s,a.y*s,a.z*s};} static D dot(V a,V b){return a.x*b.x+a.y*b.y+a.z*b.z;}
static int N; static vector<D> st;
static const V Fr[6]={{0,0,-1},{0,0,1},{1,0,0},{1,0,0},{1,0,0},{-1,0,0}},Fu[6]={{0,1,0},{0,1,0},{0,0,-1},{0,0,1},{0,1,0},{0,1,0}};
static int texel(V d){D ax=fabs(d.x),ay=fabs(d.y),az=fabs(d.z);int f=ax>=ay&&ax>=az?(d.x<0):ay>=az?2+(d.y<0):4+(d.z<0);D m=max(ax,max(ay,az));int x=min(N-1,max(0,(int)floor((dot(d,Fr[f])/m*.5+.5)*N))),y=min(N-1,max(0,(int)floor((.5-dot(d,Fu[f])/m*.5)*N)));return f*N*N+y*N+x;}
static D L(int i){return st[2*i];} static D A(int i){return st[2*i+1];}
// Variants: slope = how many texel-to-texel changes of the inverse distance a surface may lie off the line and still stop it; hid = 1: a line that went behind an outline takes no light when it comes out again in front.
static D slopeK=0; static int hid=0, bis=5; static int st0=getenv("ST0")?atoi(getenv("ST0")):0;
static D walk(V p,V w,D shift,D per,int most,D reach){
  D si=1/sqrt(max(dot(p,p),1e-12));V u=p*si;D c=min(1.,max(-1.,dot(u,w))),turn=acos(c),sine=sin(turn),ta=.5*M_PI/N; if(turn<.5*ta)return L(texel(w));
  D ps=max(per*ta,turn/(most-2))/max(sine,1e-9);bool front=A(texel(u))<=si;bool was=false;D last=0,s=shift*ps; if(st0&&!front)return 0;
  auto line=[&](D q,V&x){x=u*(1-q)+w*q;return (1-q)*si/sqrt(dot(x,x));};
  // The surface's own change per texel along the arc at s: the smaller of the two sides, so an outline does not count.
  auto slope=[&](D q){V x;line(q,x);D h=1.2*ta/max(sine,1e-9)*dot(x,x);V a,b;line(max(0.,q-h),a);line(min(1.,q+h),b);D m=A(texel(x));return min(fabs(A(texel(a))-m),fabs(A(texel(b))-m));};
  for(int i=0;i<most;i++){s=min(s,1.);V x;D l=line(s,x);D sq=dot(x,x);int t=texel(x);bool in=A(t)<=l;
    if(!in&&front){D b=last,a=s;for(int j=0;j<bis;j++){D m=.5*(b+a);V y;D lm=line(m,y);int th=texel(y);if(A(th)>lm){a=m;t=th;}else b=m;}V y;D lb=line(b,y);if(A(t)<=reach*lb+(slopeK>0?slopeK*slope(a):0))return hid&&was?0:L(t);was=true;}
    else if(!in&&A(t)<=reach*l)return hid?0:L(t);
    if(s==1)break;front=in;last=s;s+=ps*sq;}
  return hid&&was?0:L(texel(w));}
int main(int c,char**v){if(c>9)slopeK=atof(v[9]);if(c>10)hid=atoi(v[10]);if(c>11)bis=atoi(v[11]);N=atoi(v[2]);st.resize(12*N*N);FILE*f=fopen(v[1],"rb");if(!f||fread(st.data(),8,st.size(),f)!=st.size())return 1;fclose(f);f=fopen(v[3],"rb");fseek(f,0,SEEK_END);size_t n=ftell(f)/32;rewind(f);vector<D> q(4*n),o(n*atoi(v[5]));if(fread(q.data(),8,4*n,f)!=4*n)return 1;fclose(f);
  int m=atoi(v[5]);D per=atof(v[6]);int most=atoi(v[7]);D reach=atof(v[8]);V src[32];for(int d=0;d<32;d++){D x[3]={1,1,1};if(d%4<3)x[d%4]=3;int oc=d/4;D k=1/sqrt(x[0]*x[0]+x[1]*x[1]+x[2]*x[2]);src[d]={-x[0]*(1-2*(oc&1))*k,-x[1]*(1-2*((oc>>1)&1))*k,-x[2]*(1-2*(oc>>2))*k};}
  // A uniform set of lines in each cone: the same for every place, as the engine's table.
  vector<vector<V>> cone(32,vector<V>(m));{FILE*g=fopen(v[12],"rb");for(auto&k:cone)if(fread(k.data(),24,m,g)!=(size_t)m)return 2;fclose(g);}
  #pragma omp parallel for schedule(dynamic,64)
  for(size_t i=0;i<n;i++){int d=(int)q[4*i+3];V p={q[4*i],q[4*i+1],q[4*i+2]};for(int j=0;j<m;j++)o[i*m+j]=walk(p,cone[d][j],fmod(.5+.618034*j,1.),per,most,reach);}
  f=fopen(v[4],"wb");fwrite(o.data(),8,o.size(),f);fclose(f);}
