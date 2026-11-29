"""Applies (or with --revert, removes) the research hooks of #47's cockpit take, never committed:
- TERTIUS_DEBUG_VOLUME_FRAME=n and TERTIUS_DEBUG_VOLUME_DUMP=<prefix>: at the n-th filmed frame, the host writes the
  volume's words (<prefix>-words.bin), a meta line for replay.py (<prefix>-meta.txt), the distance and normal targets.
  TERTIUS_DEBUG_VOLUME_EVERY_CAPTURE=<prefix>: the same after every capture n, as <prefix>-n.
- NOSE_N1 in volume_surface.frag (#20's N1): when defined, the shuttle art's nose lamps send glow from their front sides
  only. Build with it by running this script with --n1."""
import sys
root = sys.argv[sys.argv.index("--root") + 1] if "--root" in sys.argv else "."
edits = [
("src/Tertius.Host/ScriptCommand.cs",
"""                    readings.Add(renderer.LastFrameStats);
""",
"""                    readings.Add(renderer.LastFrameStats);
                    if (System.Environment.GetEnvironmentVariable("TERTIUS_DEBUG_VOLUME_FRAME") == readings.Exposures.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)) // RESEARCH
                        renderer.DebugDumpVolume(System.Environment.GetEnvironmentVariable("TERTIUS_DEBUG_VOLUME_DUMP") ?? "volume"); // RESEARCH
                    if (System.Environment.GetEnvironmentVariable("TERTIUS_DEBUG_VOLUME_EVERY_CAPTURE") is { Length: > 0 } everyPrefix) // RESEARCH
                        renderer.DebugDumpVolume(everyPrefix + "-" + readings.Exposures.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)); // RESEARCH
"""),
("src/Tertius.Rendering/VulkanRenderer.cs",
"""    /// <summary>Every word of the volume's buffer. A test hook: it waits for the device to be idle.</summary>
""",
"""    public void DebugDumpVolume(string prefix) // RESEARCH of #47, never committed
    {
        uint[] words = ReadVolumeWords();
        System.IO.File.WriteAllBytes(prefix + "-words.bin", System.Runtime.InteropServices.MemoryMarshal.AsBytes(words.AsSpan()).ToArray());
        System.IO.File.WriteAllText(prefix + "-meta.txt", $"0 0 0 0 0 0 0 0 0 {LightVolumePass.SurfacesOffset} {LightVolumePass.FieldOffset} {LightVolumePass.BounceOffset} {LightVolumePass.LinksOffset} {LightVolumePass.PlateFactsOffset}");
        float[] distance = ReadDistance();
        System.IO.File.WriteAllBytes(prefix + "-distance.bin", System.Runtime.InteropServices.MemoryMarshal.AsBytes(distance.AsSpan()).ToArray());
        float[] normals = ReadNormals();
        System.IO.File.WriteAllBytes(prefix + "-normals.bin", System.Runtime.InteropServices.MemoryMarshal.AsBytes(normals.AsSpan()).ToArray());
        float[] hdr = ReadHdr();
        System.IO.File.WriteAllBytes(prefix + "-hdr.bin", System.Runtime.InteropServices.MemoryMarshal.AsBytes(hdr.AsSpan()).ToArray());
    }

    /// <summary>Every word of the volume's buffer. A test hook: it waits for the device to be idle.</summary>
"""),
("src/Tertius.Rendering/Shaders/volume_surface.frag",
"""    vec3 glow = min(glowSent(m.emissive, draw.words.z), vec3(32256));
""",
"""    vec3 glow = min(glowSent(m.emissive, draw.words.z), vec3(32256));
#ifdef NOSE_N1 // RESEARCH of #47, the switch of #20: the nose lamps send glow from their front sides only
    float e = max(m.emissive.r, max(m.emissive.g, m.emissive.b));
    if (world.z < -4.0 && world.y < -1.5 && e > 4.0)
    {
        bool front = e > 40.0 ? n.z < 0.0 : (abs(e - 11.28) < 1.0 ? n.y < 0.0 : n.y > 0.0);
        if (!front)
            glow = vec3(0);
    }
#endif
"""),
]
n1 = ("src/Tertius.Rendering/Shaders/volume_surface.frag", "#extension GL_GOOGLE_include_directive : require\n",
      "#extension GL_GOOGLE_include_directive : require\n#define NOSE_N1 // RESEARCH\n")
revert = "--revert" in sys.argv
todo = edits + ([n1] if "--n1" in sys.argv or revert else [])
for f, a, b in todo:
    p = f"{root}/{f}"; s = open(p).read()
    if revert:
        if b in s: s = s.replace(b, a)
    else:
        assert s.count(a) == 1, (f, a[:60]); s = s.replace(a, b)
    open(p, "w").write(s)
print("reverted" if revert else "applied", len(todo))
