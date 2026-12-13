# bandedit.py <dump.cs>: #290 research, the sample's band series: for every still frame, the mean sample luminance over
# rows 186..199 at columns 196..202 and 423..429 (the path trace's peak columns ± 3 at frame 79), rgb channels kept apart,
# into band.txt.
import sys
p = sys.argv[1]; s = open(p).read()
a = "                    if (still < 8)\n"
assert s.count(a) == 1
s = s.replace(a, """                    {
                        float[] band = renderer.ReadImage(renderer.ScreenTraceImages.Specular.Sample(0));
                        double br = 0, bg = 0, bb = 0; int n = 0;
                        for (int y = 186; y <= 199; y++)
                            foreach (int x0 in new[] { 196, 423 })
                                for (int x = x0; x <= x0 + 6; x++)
                                {
                                    int i = 4 * (y * 640 + x);
                                    if (float.IsFinite(band[i]) && float.IsFinite(band[i + 1]) && float.IsFinite(band[i + 2])) { br += band[i]; bg += band[i + 1]; bb += band[i + 2]; }
                                    n++;
                                }
                        File.AppendAllText(Path.Combine(dir, "band.txt"), $"{still} {br / n} {bg / n} {bb / n}\\n");
                    }
""" + a)
open(p, 'w').write(s)
