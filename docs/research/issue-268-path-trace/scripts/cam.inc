 // cam (#268): the camera's image of the dump's frame, rendered as the renderer shades it: at the primary hit, the
 // material's emission, its diffuse light (albedo b(1-m) times traced E/pi, direct and indirect) and its GGX specular
 // reflection, sampled by D at alpha = max(roughness, 0.045)^2, with the renderer's height-correlated Smith visibility,
 // Schlick F with F0 = (1-m) 0.16 rho^2 + m b and the normal map's shading normal (tangent along +u, bitangent
 // cross(n, t)). Radiance along each sampled ray is `path` (emission, then diffuse bounces with direct light). No sky.
 // One ray through each pixel's centre, no jitter. Args: <window x0,y0,x1,y1 or -> <out> <samples>.
 // out: the frame's size of RGBA float32, rows from the top: rgb radiance, a = standard error of the luminance.
 // NODIFFUSE=1 skips the diffuse term (no albedo), NOSPEC=1 the specular one.
 if(mode=="cam"){auto C=rd<float>(S("camera"));V R(C[0],C[1],C[2]),U(C[4],C[5],C[6]),F(C[8],C[9],C[10]);D vw=C[12],vh=C[13],ivw=C[14],ivh=C[15];int w=(int)lround(1/ivw),h=(int)lround(1/ivh);
  fprintf(stderr,"camera right %g %g %g up %g %g %g fwd %g %g %g viewport %g %g %g %g -> %d x %d\n",R.x,R.y,R.z,U.x,U.y,U.z,F.x,F.y,F.z,vw,vh,ivw,ivh,w,h);
  int x0=0,y0=0,x1=w,y1=h;if(string(v[4])!="-")sscanf(v[4],"%d,%d,%d,%d",&x0,&y0,&x1,&y1);
  bool nodiff=getenv("NODIFFUSE"),nospec=getenv("NOSPEC");int NT=(int)(texSize());
  vector<float> o((size_t)w*h*4,0.f);atomic<int> k(0);vector<thread> th;
  for(unsigned t=0;t<W;t++)th.emplace_back([&]{for(int i;(i=k++)<(x1-x0)*(y1-y0);){int x=x0+i%(x1-x0),y=y0+i/(x1-x0);
   D nx=(x+.5)*ivw*2-1,ny=(y+.5)*ivh*2-1;V d=norm(F+R*nx-U*ny);Hit hh;if(!cast(V(),d,1e30,hh,false))continue;const Tri&tr=T[hh.tri];
   float*m=&mats[tr.mat*16];uint32_t*mu=&matu[tr.mat*16];D uu=tr.uv[0]*(1-hh.u-hh.v)+tr.uv[2]*hh.u+tr.uv[4]*hh.v,vv=tr.uv[1]*(1-hh.u-hh.v)+tr.uv[3]*hh.u+tr.uv[5]*hh.v;
   D b[3]={1,1,1},mr[3]={1,1,1};if((int)mu[10]>=0&&(int)mu[10]<NT)texel(mu[10],uu,vv,b);if((int)mu[12]>=0&&(int)mu[12]<NT)texel(mu[12],uu,vv,mr);
   V base(b[0]*m[0],b[1]*m[1],b[2]*m[2]);D me=m[7]*mr[2],ro=max(.045,min(1.,(D)m[8]*mr[1])),rf=m[9],al=ro*ro;V em(m[4],m[5],m[6]);if(inst[tr.inst*13+11]>0)em=V();
   V f0=V(1,1,1)*((1-me)*.16*rf*rf)+base*me,alb=base*(1-me);
   V gn=tr.n;if(dot(gn,d)>0)gn=gn*-1;V n=gn;
   if((int)mu[11]>=0&&(int)mu[11]<NT){D tn[3];int off=ti[mu[11]*4];(void)off;
    // the map's texel, read linearly (a normal map is not sRGB)
    {int ii=mu[11],ww=ti[ii*4+1],hh2=ti[ii*4+2];D u2=uu-floor(uu),v2=vv-floor(vv);int px=min(ww-1,(int)(u2*ww)),py=min(hh2-1,(int)(v2*hh2));uint8_t*pp=&tx[ti[ii*4]+4*(py*ww+px)];for(int c=0;c<3;c++)tn[c]=pp[c]/255.*2-1;}
    // tangent along +u from the triangle's uv
    D du1=tr.uv[2]-tr.uv[0],dv1=tr.uv[3]-tr.uv[1],du2=tr.uv[4]-tr.uv[0],dv2=tr.uv[5]-tr.uv[1],det=du1*dv2-du2*dv1;V tg=(tr.e1*dv2-tr.e2*dv1)*(det!=0?1/det:0.);tg=tg-gn*dot(gn,tg);
    if(len(tg)>1e-12){tg=norm(tg);V bt=cross(gn,tg);V mp=tg*tn[0]+bt*tn[1]+gn*tn[2];if(len(mp)>1e-12)n=norm(mp);}}
   if(x==x0+(x1-x0)/2&&y==y1-1)fprintf(stderr,"pixel %d %d hit %g %g %g normal %.6f %.6f %.6f rough %g alpha %g f0 %g metal %g\n",x,y,(d*hh.t).x,(d*hh.t).y,(d*hh.t).z,n.x,n.y,n.z,ro,al,f0.x,me);
   V p=d*hh.t,vo=d*-1;D nv=max(1e-4,dot(n,vo));Rng g{(uint64_t)(y*w+x)*104729+23};V sum,sq;D s1=0,s2=0;long ns=atol(v[6]);
   V tt,bb;basis(n,tt,bb);
   for(long s=0;s<ns;s++){V L=em;
    if(!nospec&&LUM(f0)>0){D u=g.f(),a=2*M_PI*g.f(),c2=(1-u)/(1+(al*al-1)*u),c=sqrt(c2),sn=sqrt(max(0.,1-c2));V hv=norm(tt*(sn*cos(a))+bb*(sn*sin(a))+n*c);D vh=dot(vo,hv);
     if(vh>0){V l=hv*(2*vh)-vo;D nl=dot(n,l);if(nl>0&&dot(gn,l)>0){D a2=al*al,vis=.5/(nl*sqrt(nv*nv*(1-a2)+a2)+nv*sqrt(nl*nl*(1-a2)+a2));D fw=pow(1-min(1.,vh),5);V Fr=f0+(V(1,1,1)-f0)*fw;D wgt=vis*4*nl*vh/c;D by[BO]={0};V p1;bool hit;L=L+Fr*path(p+gn*1e-4,l,g,by,p1,hit)*wgt;}}}
    if(!nodiff&&LUM(alb)>0){D by[BO]={0};V p1;bool hit;L=L+alb*(path(p+gn*1e-4,hemi(n,g),g,by,p1,hit)+direct(p,n,g));}
    sum=sum+L;D l=LUM(L);s1+=l;s2+=l*l;}
   sum=sum*(1./ns);D mean=s1/ns,var=max(0.,s2/ns-mean*mean);float*q=&o[((size_t)y*w+x)*4];q[0]=sum.x;q[1]=sum.y;q[2]=sum.z;q[3]=sqrt(var/ns);}});
  for(auto&t:th)t.join();ofstream(v[5],ios::binary).write((char*)o.data(),o.size()*4);return 0;}
