import sys
root=sys.argv[1]
p=f'{root}/src/Tertius.Rendering/Tertius.Rendering.csproj'
s=open(p).read()
s=s.replace('    <InternalsVisibleTo Include="Tertius.LtcFit" />','    <InternalsVisibleTo Include="Tertius.LtcFit" />\n    <InternalsVisibleTo Include="Tertius.Host" />',1)
open(p,'w').write(s)
p=f'{root}/src/Tertius.Host/ScriptCommand.cs'
s=open(p).read()
a='                    readings.Add(renderer.LastFrameStats);\n'
assert a in s
s=s.replace(a,a+'''                    if (Environment.GetEnvironmentVariable("R304_CLIP") is string clipFile)
                    {
                        float[] hdr = renderer.ReadHdr();
                        float top = 0;
                        for (int i = 0; i < hdr.Length; i += 4)
                            top = MathF.Max(top, 0.2126f * hdr[i] + 0.7152f * hdr[i + 1] + 0.0722f * hdr[i + 2]);
                        File.AppendAllText(clipFile, string.Join(' ', renderer.ResearchCountTopWords()) + $" {renderer.ReadExposureStops().Stops} {top}\\n");
                    }
''',1)
open(p,'w').write(s)
print('ok')
