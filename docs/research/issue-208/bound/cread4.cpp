// cread4 <store.bin> <N> <lines.bin> <out.bin> <layers>: the far light of single lines, read as far_light.glsl and
// volume_far_border.comp do (THE LINE, THE ARC), from a store of one or two layers.
// store: 6 N N texels of 6 doubles: the first surface's light and inverse distance, the inverse distance of its back (0 when
// it has none: it stands solid to infinity), the second surface's light and inverse distance, unused.
// lines: 6 doubles each, the place (the eye at the origin) and the line's unit direction. out: 4 doubles each, the light,
// how the line ended (0 behind a surface on the first layer, 1 on the second layer, 2 on its own texel, 3 the place lies behind
// a surface), the texel where it ended and the line's inverse distance there.
// layers 1 reads the first surface alone, as the engine does. layers 2 lets a line that passes beyond the first surface's
// back go on, and end on the second surface when it goes behind it. layers 3 is layers 2 with an outline test: a line that
// was in front of the first surface at its last step and is behind it now crossed the surface's depth between the steps.
// It went behind the surface's outline only when the last step's texel showed a surface at least twice as far (its inverse
// distance at most half). Otherwise it went into the surface, and ends on it, however thin the surface is.
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <vector>
#include <algorithm>
using namespace std; typedef double D; struct V{D x,y,z;}; static V operator+(V a,V b){return{a.x+b.x,a.y+b.y,a.z+b.z};} static V operator-(V a,V b){return{a.x-b.x,a.y-b.y,a.z-b.z};} static V operator*(V a,D s){return{a.x*s,a.y*s,a.z*s};} static D dot(V a,V b){return a.x*b.x+a.y*b.y+a.z*b.z;}
static int N, layers; static vector<D> st;
static const V Fr[6]={{0,0,-1},{0,0,1},{1,0,0},{1,0,0},{1,0,0},{-1,0,0}},Fu[6]={{0,1,0},{0,1,0},{0,0,-1},{0,0,1},{0,1,0},{0,1,0}};
static int texel(V d){D ax=fabs(d.x),ay=fabs(d.y),az=fabs(d.z);int f=ax>=ay&&ax>=az?(d.x<0):ay>=az?2+(d.y<0):4+(d.z<0);D m=max(ax,max(ay,az));int x=min(N-1,max(0,(int)floor((dot(d,Fr[f])/m*.5+.5)*N))),y=min(N-1,max(0,(int)floor((.5-dot(d,Fu[f])/m*.5)*N)));return f*N*N+y*N+x;}
// Where a point at the inverse distance li in a texel stands: 0 in front of the first surface, 1 behind it (inside its slab, or
// behind it to infinity), 2 in the open between the first surface's back and the second surface, 3 behind the second surface.
static int where(int t,D li){const D*x=&st[6*t];if(x[1]<li)return 0;if(layers==1||li>=x[2])return 1;return x[4]>=li?3:2;}
static void walk(V p,V w,D shift,D*out){
  D r=sqrt(dot(p,p));V u=p*(1/r);int s0=where(texel(u),1/r);if(s0==1||s0==3){out[0]=0;out[1]=3;out[2]=texel(u);out[3]=1/r;return;}
  D c=min(1.,max(-1.,dot(u,w))),th=acos(c),sn=sin(th),step=M_PI/N;V e=w-u*c;D el=sqrt(dot(e,e));e=el>1e-12?e*(1/el):V{0,0,0};int last=s0,lt=texel(u);
  for(int j=0;;j++){D a=(shift+j)*step;if(a>=th)break;int t=texel(u*cos(a)+e*sin(a));int s=where(t,sin(th-a)/(sn*r));
    if(layers==3&&last==0&&s>=1&&!(st[6*lt+1]<=.5*st[6*t+1])){out[0]=st[6*t];out[1]=0;out[2]=t;out[3]=sin(th-a)/(sn*r);return;}
    if(s==1){out[0]=st[6*t];out[1]=0;out[2]=t;out[3]=sin(th-a)/(sn*r);return;} if(s==3){out[0]=st[6*t+3];out[1]=1;out[2]=t;out[3]=sin(th-a)/(sn*r);return;} last=s;lt=t;}
  // The line's own texel: it ends on the surface it was last in front of.
  int t=texel(w);out[0]=last==2?st[6*t+3]:st[6*t];out[1]=2;out[2]=t;out[3]=0;}
int main(int c,char**v){N=atoi(v[2]);layers=atoi(v[5]);st.resize(36*N*N);FILE*f=fopen(v[1],"rb");if(!f||fread(st.data(),8,st.size(),f)!=st.size())return 1;fclose(f);
  f=fopen(v[3],"rb");fseek(f,0,SEEK_END);size_t n=ftell(f)/48;rewind(f);vector<D> q(6*n),o(4*n);if(fread(q.data(),8,6*n,f)!=6*n)return 2;fclose(f);
  #pragma omp parallel for schedule(dynamic,4096)
  for(size_t i=0;i<n;i++)walk({q[6*i],q[6*i+1],q[6*i+2]},{q[6*i+3],q[6*i+4],q[6*i+5]},fmod(.5+.618034*(double)(i%64),1.),&o[4*i]);
  f=fopen(v[4],"wb");fwrite(o.data(),8,o.size(),f);fclose(f);}
