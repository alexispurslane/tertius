def edit(p, old, new):
    s=open(p).read(); assert s.count(old)==1, (p, old); open(p,'w').write(s.replace(old,new))
G='src/Tertius.Rendering/Shaders/screen_trace.glsl'
edit(G, "bool researchLit = false; // RESEARCH #255\n", "bool researchLit = false; // RESEARCH #255\nuint researchMarks = 0u; // RESEARCH #255: 0x20000 a miss, 0x40000 a guided ray, 0x80000 a guided ray that does not count\n")
edit(G, "    researchLit = false;\n", "    researchLit = false;\n    researchMarks = 0u;\n")
edit(G, "    RayHit h = traceRay(origin, result.direction, MissDistance);\n    if (!h.hit)\n    {\n",
 "    RayHit h = traceRay(origin, result.direction, MissDistance);\n    researchMarks |= guided ? 0x40000u : 0u;\n    if (!h.hit)\n    {\n        researchMarks |= 0x20000u;\n")
edit(G, "        if (guided && !counts)\n            return result;\n    }\n    result.distance = h.t;\n    if (!shown)",
 "        if (guided && !counts)\n        {\n            researchMarks |= 0x80000u;\n            return result;\n        }\n    }\n    result.distance = h.t;\n    if (!shown)")
edit(G, "    record.ray.w |= researchLit ? 0x10000u : 0u; // RESEARCH #255\n", "    record.ray.w |= (researchLit ? 0x10000u : 0u) | researchMarks; // RESEARCH #255\n")
