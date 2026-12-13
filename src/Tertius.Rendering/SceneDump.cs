using System.Globalization;

namespace Tertius.Rendering;

/// <summary>
/// The scene dump (tools/README.md, "Path-trace a frame"): which shown frames of a renderer to write for the CPU path
/// tracer of tools/pathtrace, and where. The switch is the environment variable <see cref="Variable"/>, which each
/// renderer reads once when it is made. A test sets <see cref="VulkanRenderer.SceneDump"/> instead.
/// <para>
/// A shown frame is one call of <see cref="VulkanRenderer.Render"/> that drew, counted from 0 from the first frame that
/// the dump sees: the still number of a demo take, and the frame of a test's loop that starts with a new renderer.
/// Frame k of the n-th renderer of the process that dumps under a root folder goes to <see cref="FolderOf"/>(root, n, k), so a run that makes
/// several renderers, such as a test theory, writes each one's frames apart.
/// </para>
/// </summary>
internal sealed class SceneDump
{
    /// <summary>The switch: <c>&lt;frames&gt;:&lt;folder&gt;</c>, such as <c>100,356:/tmp/dump</c>.</summary>
    public const string Variable = "TERTIUS_SCENE_DUMP";

    /// <summary>The version of the files that <see cref="VulkanRenderer.WriteSceneDump"/> writes, which dump.json records.</summary>
    public const int FormatVersion = 1;

    /// <summary>How many renderers of this process have written a frame under each root folder.</summary>
    private static readonly Dictionary<string, int> RenderersByRoot = [];

    /// <summary>This dump's renderer number, from its first written frame, or -1 before it.</summary>
    private int rendererNumber = -1;

    /// <summary>The shown frames that this dump has seen.</summary>
    private int shownFrames;

    public SceneDump(string root, IEnumerable<int> frames)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        ArgumentNullException.ThrowIfNull(frames);
        Root = root;
        Frames = new HashSet<int>(frames);
    }

    /// <summary>The folder that holds a folder per renderer.</summary>
    public string Root { get; }

    /// <summary>The shown frames to write, counted from 0.</summary>
    public IReadOnlySet<int> Frames { get; }

    /// <summary>The dump that <see cref="Variable"/> asks for, or null without it.</summary>
    /// <exception cref="ArgumentException">The variable is not <c>&lt;frames&gt;:&lt;folder&gt;</c>.</exception>
    public static SceneDump? FromEnvironment() => Parse(Environment.GetEnvironmentVariable(Variable));

    /// <summary>The dump that <paramref name="value"/> of <see cref="Variable"/> asks for, or null for none or an empty value.</summary>
    /// <exception cref="ArgumentException"><paramref name="value"/> is not <c>&lt;frames&gt;:&lt;folder&gt;</c>.</exception>
    public static SceneDump? Parse(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return null;
        int colon = value.IndexOf(':', StringComparison.Ordinal);
        string folder = colon < 0 ? "" : value[(colon + 1)..];
        string[] frames = colon <= 0 ? [] : value[..colon].Split(',');
        if (folder.Length == 0 || frames.Length == 0 || !frames.All(IsFrame))
            throw new ArgumentException(
                $"{Variable} is '{value}', but it must be <frames>:<folder>, such as 100,356:/tmp/dump, with each frame a whole number from 0.",
                nameof(value)
            );
        return new(root: folder, frames: frames.Select(frame => int.Parse(frame, CultureInfo.InvariantCulture)));
    }

    /// <summary>The folder of frame <paramref name="frame"/> of the <paramref name="renderer"/>th renderer that dumped under <paramref name="root"/>.</summary>
    public static string FolderOf(string root, int renderer, int frame) =>
        Path.Combine(path1: root, path2: $"renderer-{renderer}", path3: $"frame-{frame}");

    /// <summary>
    /// Counts one shown frame of <paramref name="renderer"/>, and writes it with <see cref="VulkanRenderer.WriteSceneDump"/>
    /// if it is one of <see cref="Frames"/>.
    /// </summary>
    public void AfterShownFrame(VulkanRenderer renderer)
    {
        int frame = shownFrames++;
        if (!Frames.Contains(frame))
            return;
        if (rendererNumber < 0)
            lock (RenderersByRoot)
            {
                rendererNumber = RenderersByRoot.GetValueOrDefault(Root);
                RenderersByRoot[Root] = rendererNumber + 1;
            }
        string folder = FolderOf(root: Root, renderer: rendererNumber, frame: frame);
        Directory.CreateDirectory(folder);
        renderer.WriteSceneDump(folder: folder, frame: frame, rendererNumber: rendererNumber);
    }

    private static bool IsFrame(string text) =>
        int.TryParse(s: text, style: NumberStyles.None, provider: CultureInfo.InvariantCulture, result: out int frame)
        && frame >= 0;
}
