using Tertius.Assets;
using Tertius.Demo;
using Tertius.Physics;
using Tertius.Simulation;

namespace Tertius.Host.Tests;

/// <summary>
/// Bug #86: every demo scene, built with its art, gives each entity attached to a frame's owner the environment map of
/// the frame that its chain's root owns (https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame, "The
/// snapshot: the chain and the chain depths"). The shuttle's art is such an entity: from inside, it must take the cabin's
/// map, which holds the cabin's lamps. The tests skip without the converted art, because without it no scene attaches a
/// visible entity to a frame's owner.
/// </summary>
public sealed class AttachedEntityMapTests
{
    /// <summary>
    /// For every view of every scene: each instance and each light of an entity whose chain's root owns a frame has the
    /// chain depth of that frame, as <see cref="ExpectedDepth"/> finds it from the snapshot's chain. The list of the
    /// entities that differ is empty, and the scene demo-surface holds such an entity inside the shuttle's cabin, so the
    /// check is not empty.
    /// </summary>
    [Fact]
    public void EveryEntityAttachedToAFrameOwnerTakesTheDepthOfTheFrameThatItsRootOwns()
    {
        var content = ContentFolders.Find();
        Assert.SkipWhen(
            content is null || BlueDanubeArt.All.Any(reference => !File.Exists(content.CookedModel(reference))),
            $"The Blue Danube art is not converted: run `{BlueDanubeArt.SetupCommand}`."
        );
        var wrong = new List<string>();
        int insideCabin = 0;
        foreach (Scene scene in DemoScenes.For(content))
        {
            using var world = new World(
                new() { MaxDegreeOfParallelism = 1, DisposePhysics = true },
                new JoltPhysicsBackend(JoltBackendOptions.Unpaced)
            );
            SceneInstance instance = scene.Build(world, new RecordingResources());
            foreach (string view in instance.Views)
            {
                world.Camera = instance[view];
                world.PublishRenderSnapshot();
                RenderSnapshot snapshot = world.RenderSnapshots.AcquireLatest() ?? world.RenderSnapshots.ReadBuffer;
                IEnumerable<(Entity Entity, ushort Depth)> objects = snapshot
                    .Instances.Select(drawn => (drawn.Entity, drawn.ChainDepth))
                    .Concat(snapshot.Lights.Select(EntityAndDepthOf));
                foreach ((Entity entity, ushort depth) in objects)
                {
                    Entity root = world.Attachments.RootOf(entity);
                    if (root.IsNull || world.Frames.OwnedFrame(root) is not { } owned)
                        continue;
                    int expected = ExpectedDepth(world.Frames, snapshot, owned);
                    if (depth != expected)
                        wrong.Add(
                            $"{scene.Name}, view {view}: {instance.IdOf(entity)} has depth {depth}, its root's frame {expected}"
                        );
                    else if (scene.Name == "demo-surface" && expected == 0)
                        insideCabin++;
                }
            }
        }

        wrong.Should().BeEmpty();
        insideCabin
            .Should()
            .BePositive("the shuttle's art is attached to the hull, which owns the cabin of the cabin camera");
    }

    /// <summary>
    /// The chain depth of <paramref name="frame"/> in <paramref name="snapshot"/>: its index in the chain, or else the index
    /// of its nearest semantic ancestor in the chain, or else the root's depth for a frame of another tree.
    /// </summary>
    private static int ExpectedDepth(FrameTree frames, RenderSnapshot snapshot, FrameHandle frame)
    {
        for (FrameHandle at = frame; !at.IsNull; at = frames.Parent(at))
        {
            long id = at.Id;
            int index = snapshot.Chain.FindIndex(chainFrame => chainFrame.FrameId == id);
            if (index >= 0)
                return index;
        }

        return snapshot.Chain.Count - 1;
    }

    /// <summary>The entity that carries a snapshot's light, and the light's chain depth.</summary>
    private static (Entity Entity, ushort Depth) EntityAndDepthOf(RenderLight light) =>
        light switch
        {
            PointRenderLight point => (point.Entity, point.ChainDepth),
            SpotRenderLight spot => (spot.Entity, spot.ChainDepth),
            TubeRenderLight tube => (tube.Entity, tube.ChainDepth),
            RectRenderLight rect => (rect.Entity, rect.ChainDepth),
            WindowRenderLight window => (window.Entity, window.ChainDepth),
        };
}
