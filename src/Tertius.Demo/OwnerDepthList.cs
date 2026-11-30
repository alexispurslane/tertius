using Tertius.Host;
using Tertius.Host.Scripting;
using Tertius.Assets;
using Tertius.Physics;
using Tertius.Simulation;

namespace Tertius.Demo;

/// <summary>
/// RESEARCH #74, never for merge: <c>--owner-depth &lt;script&gt; &lt;list&gt;</c> runs a script with no renderer, with the
/// art of this checkout's content root and stand-in resources that give every mesh and model an id, so that every entity
/// with art draws. At each capture it builds a render snapshot and lists each entity whose environment map changes under
/// TERTIUS_OWNER_DEPTH = 1: its scene id, its old map, its new map, the count of served maps, the camera and the captures.
/// Run it with the switch on.
/// </summary>
public sealed class OwnerDepthList : IPlayback
{
    private readonly SceneInstance scene;
    private readonly SortedDictionary<string, (string First, string Last, int Count)> rows = [];

    private OwnerDepthList(SceneInstance scene) => this.scene = scene;

    public bool WaitForTick() => true;

    /// <summary>Builds a snapshot and records the changes of its maps.</summary>
    public bool Capture(World world, string name)
    {
        OwnerDepthResearch.Changes.Clear();
        world.PublishRenderSnapshot();
        RenderSnapshot snapshot = world.RenderSnapshots.AcquireLatest() ?? world.RenderSnapshots.ReadBuffer;
        int maps = Math.Clamp(snapshot.Chain.Count, 1, 42);
        int MapOf(int depth) => maps - 1 - Math.Min(depth, maps - 1);
        string camera = scene.IdOf(world.Camera);
        foreach ((Entity entity, int old, int @new) in OwnerDepthResearch.Changes.Keys)
        {
            if (MapOf(old) == MapOf(@new))
                continue;
            string key = $"{scene.IdOf(entity)} | {MapOf(old)} | {MapOf(@new)} | {maps} | {camera}";
            rows[key] = rows.TryGetValue(key, out var row) ? (row.First, name, row.Count + 1) : (name, name, 1);
        }
        return true;
    }

    /// <summary>Runs <paramref name="scriptPath"/> and writes the list to <paramref name="listPath"/>.</summary>
    public static int Write(string scriptPath, string listPath, TextWriter output)
    {
        if (!OwnerDepthResearch.On)
            throw new InvalidOperationException("Set TERTIUS_OWNER_DEPTH=1.");
        Script script = Script.Load(scriptPath);
        Scene sceneDef = DemoScenes.For(ContentFolders.Find()).Single(s => s.Name == script.Scene);
        using var world = new World(new() { DisposePhysics = true }, new JoltPhysicsBackend(JoltBackendOptions.Unpaced));
        SceneInstance instance = sceneDef.Build(world, new Ids());
        var list = new OwnerDepthList(instance);
        ScriptRunner.Run(script: script, world: world, scene: instance, outputFolder: null, playback: list);
        using var writer = new StreamWriter(listPath);
        writer.WriteLine($"# {script.Scene}: entity | old map | new map | served maps | camera | first capture | last capture | captures");
        foreach ((string key, (string first, string last, int count)) in list.rows)
            writer.WriteLine($"{key} | {first} | {last} | {count}");
        output.WriteLine($"{listPath}: {list.rows.Count} rows");
        return 0;
    }

    /// <summary>Resources that give each mesh, texture, material and model its own id, with nothing behind it.</summary>
    private sealed class Ids : IRenderResources
    {
        private int next = 1;

        public MeshId CreateMesh(MeshData mesh) => new(next++);

        public TextureId CreateTexture(TextureData texture) => new(next++);

        public MaterialId CreateMaterial(MaterialDesc material) => new(next++);

        public ModelId CreateModel(ModelDesc model) => new(next++);
    }
}
