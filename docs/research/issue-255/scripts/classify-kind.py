def edit(p, old, new):
    s=open(p).read(); assert s.count(old)==1, (p, old); open(p,'w').write(s.replace(old,new))
G='src/Tertius.Rendering/Shaders/screen_trace.glsl'
edit(G, "    record.ray.w |= (researchLit ? 0x10000u : 0u) | researchMarks; // RESEARCH #255\n",
 """    // RESEARCH #255: the age field holds the ray's kind: 1 an unguided miss, 2 a guided miss, 3 a guided ray that does
    // not count, 4 a lit hit, 5 a shown unguided hit, 6 a shown guided hit.
    {
        bool g = (researchMarks & 0x40000u) != 0u;
        uint kind = (researchMarks & 0x20000u) != 0u ? (g ? 2u : 1u) : (researchMarks & 0x80000u) != 0u ? 3u : researchLit ? 4u : g ? 6u : 5u;
        if (traced.traced)
            record.ray.w = (record.ray.w & ~(0x3FFFu << 1)) | (kind << 1);
    }
""")
