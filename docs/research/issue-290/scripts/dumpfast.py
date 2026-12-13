import sys
p = sys.argv[1]; s = open(p).read()
def rep(a, b):
    global s
    assert s.count(a) == 1, a; s = s.replace(a, b)
rep("float[]? hdrMean = null, slowMean = null, rayMean64 = null;", "float[]? hdrMean = null, slowMean = null, rayMean64 = null, fastMean = null;")
rep("                        rayMean64 ??= new float[sampleNow.Length];\n",
    "                        rayMean64 ??= new float[sampleNow.Length];\n"
    "                        // #290 research: the fast histories of both parities, and in slowmean's alpha the length.\n"
    "                        float[] fast0 = renderer.ReadImage(renderer.ScreenTraceImages.Specular.Fast(0, 0));\n"
    "                        float[] fast1 = renderer.ReadImage(renderer.ScreenTraceImages.Specular.Fast(0, 1));\n"
    "                        fastMean ??= new float[fast0.Length];\n"
    "                        for (int i = 0; i < fast0.Length; i++)\n"
    "                            fastMean[i] += (float.IsFinite(fast0[i]) ? fast0[i] : 0) / (2 * (settle - 64)) + (float.IsFinite(fast1[i]) ? fast1[i] : 0) / (2 * (settle - 64));\n")
rep("                    Write(\"raymean64.raw\", rayMean64!);\n", "                    Write(\"raymean64.raw\", rayMean64!);\n                    Write(\"fastmean.raw\", fastMean!);\n")
open(p, 'w').write(s)
