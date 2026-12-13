# diagedit.py <tree> <mode>: #290 research, the resolve's split by ray source. Mode 0 leaves the sample alone. Mode 1
# writes in the sample's rgb each source's Σ ω ℓ / Σ ω (luminance; own ray, four nearest blocks, footprint), which sum
# to the sample's luminance; mode 2 each source's share of Σ ω; mode 3 (1 where the core's rays weigh, the rays in the
# chosen set, the rays in both sets). The dump also writes the sample of still frames 0 to 7 (stillsample-<i>.raw).
import sys
t, mode = sys.argv[1], int(sys.argv[2])
def edit(p, pairs):
    s = open(p).read()
    for a, b in pairs:
        assert s.count(a) == 1, (p, a); s = s.replace(a, b)
    open(p, 'w').write(s)
R = t + '/src/Tertius.Rendering/Shaders/screen_trace_resolve.comp'
edit(R, [
 ("const int FootprintBlocks = 32;\n", "const int FootprintBlocks = 32;\n\n"
  f"const int R290Diag = {mode}; // #290 research: the split by ray source\nint raySource = 0;\nbool usedCore = false;\nfloat allRays = 0.0;\n"),
 ("    ScaledSquares squares;  // the squares of ω' ℓ'\n", "    ScaledSquares squares;  // the squares of ω' ℓ'\n    vec3 sourceWeights;     // #290 research: Σ ω' by source\n    vec3 sourceLight;       // Σ ω' ℓ' by source\n    float count;\n"),
 ("        rays.squares.scale *= ratio;\n        rays.scale = largest;\n", "        rays.squares.scale *= ratio;\n        rays.sourceWeights *= ratio;\n        rays.sourceLight *= ratio;\n        rays.scale = largest;\n"),
 ("    rays.crossMoment += omega * omega * luminance(light);\n", "    rays.crossMoment += omega * omega * luminance(light);\n    rays.sourceWeights[raySource] += omega;\n    rays.sourceLight[raySource] += omega * luminance(light);\n    rays.count += 1.0;\n"),
 ("    rays.squares = noSquares();\n", "    rays.squares = noSquares();\n    rays.sourceWeights = vec3(0.0);\n    rays.sourceLight = vec3(0.0);\n    rays.count = 0.0;\n"),
 ("    if ((plan & PlanOwnReflection) != 0u)\n        addSenderRay(", "    raySource = 0;\n    if ((plan & PlanOwnReflection) != 0u)\n        addSenderRay("),
 ("    ivec2 side = ivec2(pixel.x % 2 == 0 ? -1 : 1, pixel.y % 2 == 0 ? -1 : 1);\n    ivec2 blocks = ivec2(ceil(frame.viewport.xy * 0.5));\n    for (int k = 0; k < 4; k++)",
  "    ivec2 side = ivec2(pixel.x % 2 == 0 ? -1 : 1, pixel.y % 2 == 0 ? -1 : 1);\n    ivec2 blocks = ivec2(ceil(frame.viewport.xy * 0.5));\n    raySource = 1;\n    for (int k = 0; k < 4; k++)"),
 ("    addFootprintRays(rays, pixel, p, lobes, factors, nearestHit);\n    return rays.core.scale > 0.0 ? rays.core : rays.outside;",
  "    raySource = 2;\n    addFootprintRays(rays, pixel, p, lobes, factors, nearestHit);\n    usedCore = rays.core.scale > 0.0;\n    allRays = rays.core.count + rays.outside.count;\n    return rays.core.scale > 0.0 ? rays.core : rays.outside;"),
 ("        specularLight = rays.light / max(rays.weights, vec3(1e-30));\n",
  "        specularLight = rays.light / max(rays.weights, vec3(1e-30));\n"
  "        if (R290Diag == 1)\n            specularLight = rays.luminanceWeights > 0.0 ? rays.sourceLight / rays.luminanceWeights : vec3(0.0);\n"
  "        else if (R290Diag == 2)\n            specularLight = rays.luminanceWeights > 0.0 ? rays.sourceWeights / rays.luminanceWeights : vec3(0.0);\n"
  "        else if (R290Diag == 3)\n            specularLight = vec3(usedCore ? 1.0 : 0.0, rays.count, allRays);\n"),
])
D = t + '/tests/Tertius.Rendering.Tests/GlossyFloorResearchDump.cs'
edit(D, [("                    renderer.Render(scene, 1f);\n                    if (still < 4)\n                        continue;\n",
          "                    renderer.Render(scene, 1f);\n                    if (still < 8)\n                        Write($\"stillsample-{still}.raw\", renderer.ReadImage(renderer.ScreenTraceImages.Specular.Sample(0)));\n                    if (still < 4)\n                        continue;\n")])
