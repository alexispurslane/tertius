def edit(p, old, new):
    s=open(p).read(); assert s.count(old)==1, (p, old); open(p,'w').write(s.replace(old,new))
V='src/Tertius.Rendering/VulkanRenderer.cs'
edit(V, '            W<float>("ownray", ReadLevel(image: st.OwnRay, layer: 0, mip: 0).Values);\n',
 '            W<float>("ownray", ReadLevel(image: st.OwnRay, layer: 0, mip: 0).Values);\n            W<float>("slow", ReadLevel(image: st.Specular.Slow(0), layer: 0, mip: 0).Values); // RESEARCH #255\n            W<float>("sample", ReadLevel(image: st.Specular.Sample(0), layer: 0, mip: 0).Values); // RESEARCH #255\n')
