# gedit.py <accumulate_temporal.comp> <mode>: #290 research guides for the spread box filter's edge stop.
# mode 1 G1: compare the taps' last fast history (reprojected place + offset) with the pixel's own; mode 2 G3: compare
# the taps' hit distances; mode 3 F0: no edge stop (the Gaussian footprint alone).
import sys
p, mode = sys.argv[1], int(sys.argv[2]); s = open(p).read()
def rep(a, b):
    global s
    assert s.count(a) == 1, a; s = s.replace(a, b)
rep("const float EdgeStopSpreads = 4.0;\n", "const float EdgeStopSpreads = 4.0;\n\n"
    f"const int R290Mode = {mode}; // #290 research: 1 history guide, 2 hit-distance guide, 3 no edge stop\n"
    "const float R290GuideNoiseShare = 0.5; // the fast history's noise as a share of one sample's\n"
    "const float R290HitStop = 0.1; // the share of the farther hit distance at which a tap keeps the weight 1 / e\n")
rep("FilteredSample filteredSampleAt(ivec2 pixel)\n{", "FilteredSample filteredSampleAt(ivec2 pixel, ivec2 guidePlace, bool hasGuide)\n{")
rep("    float footprint = FootprintShare * float(FilterRadius);\n",
    "    float footprint = FootprintShare * float(FilterRadius);\n"
    "    bool useHistory = R290Mode == 1 && hasGuide;\n"
    "    float ownGuide = useHistory ? luminance(imageLoad(lastFast, guidePlace).rgb) : 0.0;\n"
    "    float ownHit = imageLoad(sampleImage, pixel).a;\n"
    "    ownHit = isnan(ownHit) ? 0.0 : ownHit;\n")
rep("""        float weight = exp(-abs(luminance(sampled) - centre) / (EdgeStopSpreads * (spread + centreSpread) + 1e-6)
            - dot""", """        float stop = abs(luminance(sampled) - centre) / (EdgeStopSpreads * (spread + centreSpread) + 1e-6);
        if (useHistory)
        {
            ivec2 g = guidePlace + offset;
            bool inside = all(greaterThanEqual(g, ivec2(0))) && all(lessThan(g, imageSize(lastFast)));
            float tapGuide = inside ? luminance(imageLoad(lastFast, g).rgb) : ownGuide;
            stop = abs(tapGuide - ownGuide) / (EdgeStopSpreads * R290GuideNoiseShare * (spread + centreSpread) + 1e-6);
        }
        else if (R290Mode == 2)
        {
            float tapHit = imageLoad(sampleImage, neighbor).a;
            tapHit = isnan(tapHit) ? 0.0 : tapHit;
            float far = max(tapHit, ownHit);
            stop = far > 0.0 ? abs(tapHit - ownHit) / (R290HitStop * far) : 0.0;
        }
        else if (R290Mode == 3)
            stop = 0.0;
        float weight = exp(-stop
            - dot""")
rep("""        bool traced = imageLoad(sampleSpread, pixel).g >= 0.0;
        filtered = traced ? filteredSampleAt(pixel) : FilteredSample(sampled, 0.0, vec2(0.0));
        slowSample = filtered.light;
    }
#endif
""", """    }
#endif
""")
rep("""    Reprojection r = places.first;
""", """    Reprojection r = places.first;
#ifdef TERTIUS_PRECISE_SPECULAR_HISTORY
    if (filters)
    {
        // #290 research: the filter reads the guide at the pixel's history place, the tap of most weight.
        bool traced = imageLoad(sampleSpread, pixel).g >= 0.0;
        uint best = 0u;
        for (uint t = 1u; t < 4u; t++)
            if (r.weights[t] > r.weights[best])
                best = t;
        filtered = traced ? filteredSampleAt(pixel, tapTexel(r, best), holdsHistory(r)) : FilteredSample(sampled, 0.0, vec2(0.0));
        slowSample = filtered.light;
    }
#endif
""")
open(p, 'w').write(s)
