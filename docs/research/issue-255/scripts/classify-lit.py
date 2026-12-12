def edit(p, old, new):
    s=open(p).read(); assert s.count(old)==1, (p, old); open(p,'w').write(s.replace(old,new))
G='src/Tertius.Rendering/Shaders/screen_trace.glsl'
edit(G, "TracedRay traceFrom(ivec2 pixel, ivec2 cell, TracingPixel p)\n{\n", "TracedRay traceFrom(ivec2 pixel, ivec2 cell, TracingPixel p)\n{\n    researchLit = false;\n")
edit(G, "    if (!shown)\n    {\n        result.light = min(hitRadiance(", "    if (!shown)\n    {\n        researchLit = true;\n        result.light = min(hitRadiance(")
edit(G, "// The rest of traceFrom for a ray that traces the ray scene (#247)", "// RESEARCH #255\nbool researchLit = false;\n\n// The rest of traceFrom for a ray that traces the ray scene (#247)")
edit(G, "    record.ray = uvec4(directionCodeOf(traced.direction), densityCodeOf(traced.density), traced.traced ? RayTraced : 0u);\n",
 "    record.ray = uvec4(directionCodeOf(traced.direction), densityCodeOf(traced.density), traced.traced ? RayTraced : 0u);\n#ifdef TERTIUS_HARDWARE_REFLECTIONS\n    record.ray.w |= researchLit ? 0x10000u : 0u; // RESEARCH #255\n#endif\n")
V='src/Tertius.Rendering/VulkanRenderer.cs'
edit(V, '            W<float>("ownray", ReadLevel(image: st.OwnRay, layer: 0, mip: 0).Values);\n',
 '            W<float>("ownray", ReadLevel(image: st.OwnRay, layer: 0, mip: 0).Values);\n            W<float>("slow", ReadLevel(image: st.Specular.Slow(0), layer: 0, mip: 0).Values); // RESEARCH #255\n            W<float>("sample", ReadLevel(image: st.Specular.Sample(0), layer: 0, mip: 0).Values); // RESEARCH #255\n')
