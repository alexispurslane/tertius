using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>Automatic enclosures follow the existing map assignment and contain complete prepared geometry.</summary>
public sealed class EnvironmentBoxTests
{
    /// <summary>A wall of 8 m by 3 m, 0.2 m thick, whose mesh origin lies on its floor edge.</summary>
    private static readonly ClusterBox Slab = new(new(-4, 0, -0.1f), new(4, 3, 0.1f));

    /// <summary>The box of a ball of radius 2 m, whose corners lie outside the ball.</summary>
    private static readonly ClusterBox Ball = new(new(-2), new(2));

    private static readonly MeshInfo[] Meshes =
    [
        new(FirstIndex: 0, IndexCount: 36, VertexOffset: 0, VertexCount: 24, Radius: 2, Deform: null, Closed: true),
        Boxed(Slab, radius: Slab.Max.Length()),
        Boxed(Ball, radius: 2),
    ];

    [Fact]
    public void AncestorsCapturedInAChildMapDoNotEnlargeTheChildsBox()
    {
        RenderSnapshot snapshot = Gpu.Snapshot(Vector3.UnitY);
        snapshot.Instances.Add(Instance(new(100, 0, -10), depth: 2));
        snapshot.Instances.Add(Instance(new(20, 0, -10), depth: 1));
        snapshot.Instances.Add(Instance(new(0, 0, -10), depth: 0));

        PreparedScene scene = Prepare(snapshot, maps: 3);

        scene.Constants.MapBoxes[0].Minimum.Should().Be(new Vector4(new(98, -2, -12), 1));
        scene.Constants.MapBoxes[1].Minimum.Should().Be(new Vector4(new(18, -2, -12), 1));
        scene.Constants.MapBoxes[2].Minimum.Should().Be(new Vector4(new(-2, -2, -12), 1));
        scene.Constants.MapBoxes[2].Maximum.Should().Be(new Vector4(new(2, 2, -8), 0));
    }

    [Fact]
    public void OffScreenScaledRotatedGeometryUsesItsMeshExtentInsteadOfItsCullingRadius()
    {
        RenderSnapshot snapshot = Gpu.Snapshot(Vector3.UnitY);
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: new(0),
                material: new(0),
                position: new(30, 4, -8),
                scale: new(-3, 1, 2),
                chainDepth: 0,
                rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.7f),
                radius: 0.1f
            )
        );

        PreparedScene scene = Prepare(snapshot, maps: 1);

        scene.VisibleCount.Should().Be(0);
        scene.PlacedSpan[0].Radius.Should().Be(0.1f, "projection must not change visibility bounds");
        scene.Constants.MapBoxes[0].Minimum.Should().Be(new Vector4(new(24, -2, -14), 1));
        scene.Constants.MapBoxes[0].Maximum.Should().Be(new Vector4(new(36, 10, -2), 0));
    }

    [Fact]
    public void AWallIsEnclosedByItsOwnFacesAndNotByItsSphere()
    {
        RenderSnapshot snapshot = Gpu.Snapshot(Vector3.UnitY);
        snapshot.Instances.Add(Wall(position: new(1, -1, -6), scale: Vector3.One, rotation: Quaternion.Identity));

        GpuMapBox box = Prepare(snapshot, maps: 1).Constants.MapBoxes[0];

        Holds(box, new(-3, -1, -6.1f), new(5, 2, -5.9f));
    }

    [Fact]
    public void ATurnedMirroredAndStretchedWallIsEnclosedByItsCorners()
    {
        Vector3 position = new(30, 4, -8);
        Vector3 scale = new(-1.5f, 2, 3);
        var turn = Quaternion.CreateFromYawPitchRoll(0.7f, -0.4f, 1.1f);
        RenderSnapshot snapshot = Gpu.Snapshot(Vector3.UnitY);
        snapshot.Instances.Add(Wall(position: position, scale: scale, rotation: turn));

        GpuMapBox box = Prepare(snapshot, maps: 1).Constants.MapBoxes[0];

        var minimum = new Vector3(float.PositiveInfinity);
        var maximum = new Vector3(float.NegativeInfinity);
        for (int corner = 0; corner < 8; corner++)
        {
            Vector3 at = new(
                (corner & 1) == 0 ? Slab.Min.X : Slab.Max.X,
                (corner & 2) == 0 ? Slab.Min.Y : Slab.Max.Y,
                (corner & 4) == 0 ? Slab.Min.Z : Slab.Max.Z
            );
            Vector3 drawn = position + Vector3.Transform(at * scale, turn);
            minimum = Vector3.Min(minimum, drawn);
            maximum = Vector3.Max(maximum, drawn);
        }
        Holds(box, minimum, maximum);
    }

    [Fact]
    public void AWallThatTurnsWithItsFrameKeepsItsEnclosureInTheFramesAxes()
    {
        Vector3 position = new(1, -1, -6);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.8f);
        RenderSnapshot snapshot = Gpu.Snapshot(Vector3.UnitY);
        snapshot.Instances.Add(
            Wall(position: Vector3.Transform(position, turn), scale: Vector3.One, rotation: turn, depth: 1)
        );
        snapshot.Chain.Add(new(1, Quaternion.Identity, Quaternion.Identity));
        snapshot.Chain.Add(new(2, turn, turn));

        GpuMapBox box = Prepare(snapshot, maps: 2).Constants.MapBoxes[0];

        Holds(box, new(-3, -1, -6.1f), new(5, 2, -5.9f));
    }

    [Fact]
    public void ABallThatSpinsKeepsItsEnclosure()
    {
        RenderSnapshot snapshot = Gpu.Snapshot(Vector3.UnitY);
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: new(2),
                material: new(0),
                position: new(0, 0, -10),
                scale: Vector3.One,
                chainDepth: 0,
                rotation: Quaternion.CreateFromYawPitchRoll(0.7f, -0.4f, 1.1f)
            )
        );

        GpuMapBox box = Prepare(snapshot, maps: 1).Constants.MapBoxes[0];

        Holds(box, new(-2, -2, -12), new(2, 2, -8));
    }

    [Fact]
    public void RigidFrameRotationPreservesTheLocalEnclosure()
    {
        Vector3 center = new(4, 2, -6);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.8f);
        RenderSnapshot original = Gpu.Snapshot(Vector3.UnitY);
        original.Instances.Add(Instance(center, depth: 1));
        RenderSnapshot moved = Gpu.Snapshot(Vector3.UnitY);
        moved.Instances.Add(Instance(Vector3.Transform(center, turn), depth: 1));
        moved.Chain.Add(new(1, Quaternion.Identity, Quaternion.Identity));
        moved.Chain.Add(new(2, turn, turn));

        GpuMapBox before = Prepare(original, maps: 2).Constants.MapBoxes[0];
        GpuMapBox after = Prepare(moved, maps: 2).Constants.MapBoxes[0];

        before.Minimum.Should().Be(new Vector4(new(2, 0, -8), 1));
        Vector4.Distance(before.Minimum, after.Minimum).Should().BeLessThan(0.00001f);
        Vector4.Distance(before.Maximum, after.Maximum).Should().BeLessThan(0.00001f);
    }

    [Fact]
    public void MovingTheEyeWithItsGeometryPreservesTheLocalEnclosure()
    {
        Vector3 translation = new(10000, 20000, -30000);
        RenderSnapshot original = Gpu.Snapshot(Vector3.UnitY);
        original.Instances.Add(Instance(new(4, 2, -6), depth: 0));
        RenderSnapshot moved = Gpu.Snapshot(Vector3.UnitY);
        moved.Camera.Position = translation;
        moved.Camera.PreviousPosition = translation;
        moved.Instances.Add(Instance(new Vector3(4, 2, -6) + translation, depth: 0));

        GpuMapBox before = Prepare(original, maps: 1).Constants.MapBoxes[0];
        GpuMapBox after = Prepare(moved, maps: 1).Constants.MapBoxes[0];

        after.Should().BeEquivalentTo(before);
        after.Minimum.Should().Be(new Vector4(new(2, 0, -8), 1));
    }

    [Fact]
    public void LightsWithoutGeometryLeaveEveryBoxEmpty()
    {
        RenderSnapshot snapshot = Gpu.Snapshot(Vector3.UnitY);

        PreparedScene scene = Prepare(snapshot, maps: 3);

        for (int map = 0; map < 3; map++)
            scene.Constants.MapBoxes[map].Should().BeEquivalentTo(default(GpuMapBox));
    }

    [Fact]
    public void TheServedLimitMergesOuterGeometryIntoOnlyTheOutermostBox()
    {
        RenderSnapshot snapshot = Gpu.Snapshot(Vector3.UnitY);
        snapshot.Instances.Add(Instance(new(10, 0, -8), depth: 41));
        snapshot.Instances.Add(Instance(new(20, 0, -8), depth: 44));
        snapshot.Instances.Add(Instance(new(0, 0, -8), depth: 0));

        PreparedScene scene = Prepare(snapshot, maps: EnvironmentChain.MaxMaps);

        scene.Constants.MapBoxes[0].Minimum.Should().Be(new Vector4(new(8, -2, -10), 1));
        scene.Constants.MapBoxes[0].Maximum.Should().Be(new Vector4(new(22, 2, -6), 0));
        scene.Constants.MapBoxes[1].Minimum.W.Should().Be(0);
        scene.Constants.MapBoxes[41].Maximum.Should().Be(new Vector4(new(2, 2, -6), 0));
    }

    [Fact]
    public void RemovingOrReassigningGeometryRebuildsRatherThanRetainsTheBox()
    {
        RenderSnapshot snapshot = Gpu.Snapshot(Vector3.UnitY);
        snapshot.Instances.Add(Instance(new(20, 0, -8), depth: 1));
        var scene = new PreparedScene();
        Prepare(snapshot, maps: 2, scene: scene);
        scene.Constants.MapBoxes[0].Minimum.W.Should().Be(1);

        snapshot.Instances.Clear();
        snapshot.Instances.Add(Instance(new(0, 0, -8), depth: 0));
        Prepare(snapshot, maps: 2, scene: scene);

        scene.Constants.MapBoxes[0].Minimum.W.Should().Be(0);
        scene.Constants.MapBoxes[1].Minimum.Should().Be(new Vector4(new(-2, -2, -10), 1));
    }

    /// <summary>Checks that the box is populated and runs from one corner to the other, to 0.1 mm.</summary>
    private static void Holds(GpuMapBox box, Vector3 minimum, Vector3 maximum)
    {
        Vector4.Distance(box.Minimum, new(minimum, 1)).Should().BeLessThan(1e-4f, $"{box.Minimum} is {minimum}");
        Vector4.Distance(box.Maximum, new(maximum, 0)).Should().BeLessThan(1e-4f, $"{box.Maximum} is {maximum}");
    }

    private static MeshInfo Boxed(ClusterBox box, float radius) =>
        new(
            FirstIndex: 0,
            IndexCount: 36,
            VertexOffset: 0,
            VertexCount: 24,
            Radius: radius,
            Deform: null,
            Closed: true,
            Clusters: [box]
        )
        {
            Box = box,
        };

    private static RenderInstance Wall(Vector3 position, Vector3 scale, Quaternion rotation, ushort depth = 0) =>
        Gpu.Instance(
            mesh: new(1),
            material: new(0),
            position: position,
            scale: scale,
            chainDepth: depth,
            rotation: rotation
        );

    private static RenderInstance Instance(Vector3 position, ushort depth) =>
        Gpu.Instance(mesh: new(0), material: new(0), position: position, scale: Vector3.One, chainDepth: depth);

    private static PreparedScene Prepare(RenderSnapshot snapshot, int maps, PreparedScene? scene = null)
    {
        scene ??= new();
        Batchers
            .Default()
            .Prepare(
                snapshot: snapshot,
                alpha: 1,
                highestStops: Batchers.HighestStops,
                meshes: Meshes,
                materials: MaterialSlots.Of(1),
                models: [],
                environment: new WithMap(new FaceMask[maps], new IrradianceReading?[maps]),
                region: DeformRegion.None,
                frame: Batchers.FirstFrame(),
                scene: scene
            );
        return scene;
    }
}
