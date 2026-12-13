import sys,re
root=sys.argv[1]
p=f'{root}/src/Tertius.Rendering/Passes/ScreenProbePass.cs'
s=open(p).read()
s=s.replace('    internal GpuBuffer WrittenHistory => histories[placedParity];',
 '    internal GpuBuffer WrittenHistory => histories[placedParity];\n    internal GpuBuffer ResearchFreshLight => pixelLight;\n    internal GpuBuffer ResearchWrittenCounts => counts[placedParity];',1)
open(p,'w').write(s)
p=f'{root}/src/Tertius.Rendering/VulkanRenderer.cs'
s=open(p).read()
anchor='    internal float[] ReadScreenProbeDiffuse()'
code='''    // Research (#304's clip check): per word kind, how many of the last frame's packed shared-exponent words hold a
    // channel at SharedExponentMax: fresh reflection, history reflection, short diffuse, short reflection; and the pixels.
    internal int[] ResearchCountTopWords()
    {
        ScreenProbePass pass = screenProbes ?? throw new InvalidOperationException("The screen probes are off.");
        ulong bytes = 16ul * pass.WrittenSize.Width * pass.WrittenSize.Height;
        uint[] fresh = ReadBufferWords(pass.ResearchFreshLight, offset: 0, bytes: bytes);
        uint[] history = ReadBufferWords(pass.WrittenHistory, offset: 0, bytes: bytes);
        uint[] counts = ReadBufferWords(pass.ResearchWrittenCounts, offset: 0, bytes: bytes);
        return [Top(fresh, 3), Top(history, 3), Top(counts, 2), Top(counts, 3), (int)(bytes / 16)];

        static int Top(uint[] words, int lane)
        {
            int n = 0;
            for (int i = lane; i < words.Length; i += 4)
            {
                uint w = words[i];
                if (w >> 27 == 31 && ((w & 0x1FF) == 0x1FF || (w >> 9 & 0x1FF) == 0x1FF || (w >> 18 & 0x1FF) == 0x1FF))
                    n++;
            }
            return n;
        }
    }

'''
assert anchor in s
s=s.replace(anchor,code+anchor,1)
open(p,'w').write(s)
