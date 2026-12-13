# cnt.py <tree>: research readbacks for the X check (#281 D2): #304's top word counter (counter.py) and a count of
# non-finite floats in the probes' fresh light and history (lanes x, y, z), and of the HDR.
import sys, subprocess
root = sys.argv[1]
subprocess.run([sys.executable, '-I', root + '/docs/research/issue-296/scripts/counter.py', root], check=True)
p = f'{root}/src/Tertius.Rendering/VulkanRenderer.cs'
s = open(p).read()
anchor = '    internal float[] ReadScreenProbeDiffuse()'
code = '''    // Research (#281 D2's X check): non-finite floats in the fresh probe light's and the history's lanes x, y, z.
    internal int[] ResearchCountNonFinite()
    {
        ScreenProbePass pass = screenProbes ?? throw new InvalidOperationException("The screen probes are off.");
        ulong bytes = 16ul * pass.WrittenSize.Width * pass.WrittenSize.Height;
        uint[] fresh = ReadBufferWords(pass.ResearchFreshLight, offset: 0, bytes: bytes);
        uint[] history = ReadBufferWords(pass.WrittenHistory, offset: 0, bytes: bytes);
        return [Bad(fresh), Bad(history)];

        static int Bad(uint[] words)
        {
            int n = 0;
            for (int i = 0; i < words.Length; i++)
                if (i % 4 != 3 && !float.IsFinite(BitConverter.UInt32BitsToSingle(words[i])))
                    n++;
            return n;
        }
    }

'''
assert anchor in s
s = s.replace(anchor, code + anchor, 1)
open(p, 'w').write(s)
print('cnt applied')
