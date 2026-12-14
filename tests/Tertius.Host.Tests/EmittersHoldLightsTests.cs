using System.Numerics;
using System.Runtime.InteropServices;
using Tertius.Demo;
using Tertius.Simulation;
using static Tertius.Host.Tests.HostTesting;

namespace Tertius.Host.Tests;

/// <summary>
/// The convention for emitters (ARCHITECTURE.md, "An entity sends its power once"): a small, bright emitter holds a
/// light. The analytic light's lobe draws such an emitter's reflection and its light on the surfaces around it. A bare
/// emitter reaches them only through the rays, which find a small one too rarely: its reflection boils and lags, and the
/// probes draw it as a round glow (#328, #329). Large bare emitters, such as screens, windows and glowing bars, stay ray
/// only.
/// </summary>
public sealed class EmittersHoldLightsTests
{
    /// <summary>Every scene of the demo by its name.</summary>
    public static TheoryData<string> Scenes => [.. DemoScenes.All.Select(scene => scene.Name)];

    /// <summary>
    /// The bounding radius, in m, at and below which an emitter counts as small. Every bare emitter of the demo is
    /// larger: the suits' and crates' markers from 0.61 to 1 m, the bounce scene's panels 1.38 m and the hair-rugs
    /// bar 2.14 m. The lamps that hold lights are from 5 mm to 0.44 m.
    /// </summary>
    private const float SmallRadius = 0.5f;

    /// <summary>
    /// The largest channel of the emitted radiance at and above which an emitter counts as bright. The demo's cabin panels
    /// send 2.2 and the glossy floor walk's doorway 3, which the rays find well. Its lamps send 40, and the lamp halls'
    /// bulbs 25.
    /// </summary>
    private const float BrightRadiance = 10;

    [Theory]
    [MemberData(nameof(Scenes))]
    public void EverySmallBrightEmitterOfTheSceneHoldsALight(string name)
    {
        EmittersOf(name)
            .Where(BreaksTheConvention)
            .Should()
            .BeEmpty("a small, bright emitter holds a light, whose lobe draws its reflection");
    }

    [Fact]
    public void ABareSmallLampBreaksTheConventionAndTheSameLampHoldingALightKeepsIt()
    {
        // The glossy floor walk's lamp: a cube of 15 cm, radius 0.106 m, of radiance 40.
        Emitter bare = new(Entity: "lamp", Radiance: 40, Radius: 0.106f, HoldsLight: false);
        Emitter marker = new(Entity: "marker", Radiance: 270, Radius: 0.866f, HoldsLight: false);
        Emitter doorway = new(Entity: "doorway", Radiance: 3, Radius: 1.7f, HoldsLight: false);

        BreaksTheConvention(bare).Should().BeTrue("a bare lamp of 15 cm and radiance 40 is small and bright");
        BreaksTheConvention(bare with { HoldsLight = true }).Should().BeFalse("the lamp holds a light");
        BreaksTheConvention(marker).Should().BeFalse("a marker of 0.87 m is large, and the rays find it");
        BreaksTheConvention(doorway).Should().BeFalse("a doorway of radiance 3 is not bright");
    }

    /// <summary>Whether <paramref name="emitter"/> is small and bright and holds no light.</summary>
    private static bool BreaksTheConvention(Emitter emitter) =>
        !emitter.HoldsLight && emitter.Radius <= SmallRadius && emitter.Radiance >= BrightRadiance;

    /// <summary>
    /// A glowing instance of a scene: its entity, the largest channel of its material's emitted radiance, its bounding
    /// radius in m, and whether its entity holds a light.
    /// </summary>
    private readonly record struct Emitter(string Entity, float Radiance, float Radius, bool HoldsLight);

    /// <summary>The glowing instances of the scene <paramref name="name"/> after it settles for a tenth of a second.</summary>
    private static IReadOnlyList<Emitter> EmittersOf(string name)
    {
        using World world = NewJoltWorld();
        var resources = new RecordedResources();
        DemoScenes.All.Single(scene => scene.Name == name).Build(world, resources);
        for (int tick = 0; tick < 6; tick++)
            world.Tick();
        world.PublishRenderSnapshot();
        RenderSnapshot snapshot = world.RenderSnapshots.AcquireLatest() ?? world.RenderSnapshots.ReadBuffer;
        HashSet<Entity> holders = [.. snapshot.Lights.Select(HolderOf).OfType<Entity>()];
        List<Emitter> emitters = [];
        foreach (ref readonly RenderInstance instance in CollectionsMarshal.AsSpan(snapshot.Instances))
        foreach ((MeshId mesh, MaterialId material) in resources.PartsOf(instance))
        {
            Vector3 glow = resources.Materials[material.Value].Emissive;
            float radiance = MathF.Max(glow.X, MathF.Max(glow.Y, glow.Z));
            if (radiance <= 0)
                continue;
            float scale = MathF.Max(instance.Scale.X, MathF.Max(instance.Scale.Y, instance.Scale.Z));
            emitters.Add(
                new(
                    Entity: instance.Entity.ToString(),
                    Radiance: radiance,
                    Radius: resources.MeshRadius(mesh) * scale,
                    HoldsLight: holders.Contains(instance.Entity)
                )
            );
        }
        return emitters;
    }

    /// <summary>The entity that holds <paramref name="light"/>, as the batcher collects light holders.</summary>
    private static Entity? HolderOf(RenderLight light) =>
        light switch
        {
            PointRenderLight point => point.Entity,
            SpotRenderLight spot => spot.Entity,
            TubeRenderLight tube => tube.Entity,
            RectRenderLight rect => rect.Entity,
            null => null,
        };

    /// <summary>Resources that keep each mesh, material and model that a scene hands them, by the ids that they give.</summary>
    private sealed class RecordedResources : IRenderResources
    {
        private readonly List<MeshData> meshes = [];
        private readonly List<ModelDesc> models = [];
        private readonly Lock gate = new();

        public List<MaterialDesc> Materials { get; } = [];

        public MeshId CreateMesh(MeshData mesh)
        {
            lock (gate)
            {
                meshes.Add(mesh);
                return new(meshes.Count - 1);
            }
        }

        public TextureId CreateTexture(TextureData texture) => default;

        public MaterialId CreateMaterial(MaterialDesc material)
        {
            lock (gate)
            {
                Materials.Add(material);
                return new(Materials.Count - 1);
            }
        }

        public ModelId CreateModel(ModelDesc model)
        {
            lock (gate)
            {
                models.Add(model);
                return new(models.Count - 1);
            }
        }

        /// <summary>The meshes and materials that <paramref name="instance"/> draws: its own, or its model's parts.</summary>
        public IEnumerable<(MeshId Mesh, MaterialId Material)> PartsOf(RenderInstance instance)
        {
            if (!instance.Model.IsNone)
                return models[instance.Model.Value].Parts.Select(part => (part.Mesh, part.Material));
            if (instance.Material.IsNone || instance.Mesh.IsNone)
                return [];
            return [(instance.Mesh, instance.Material)];
        }

        /// <summary>The largest distance of a vertex of <paramref name="mesh"/> from its origin, in the mesh's units.</summary>
        public float MeshRadius(MeshId mesh) => meshes[mesh.Value].Vertices.Max(vertex => vertex.Position.Length());
    }
}
