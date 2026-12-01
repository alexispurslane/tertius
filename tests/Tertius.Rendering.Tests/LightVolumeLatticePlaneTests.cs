using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A surface that lies exactly on a plane of the light volume's lattice (#101). Content is authored on round
/// coordinates, and every grid's lattice passes through the origin of the camera's frame, so a floor at y = -1 m lies on
/// a cell border of every grid. The capture gives each fragment to one cell, and that choice must not depend on where
/// the camera stands: camera-relative coordinates round differently at each camera place, and a fragment exactly on a
/// border would go to the cell above or below by that rounding, its whole area with it. The cell must be the one in
/// front of the surface, which the surface's own receivers read (volume_receive.glsl).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeLatticePlaneTests
{
    private const int Width = 512;
    private const int Height = 168;

    // A slab 1/16 m thick and 6 m wide whose outward face lies on the lattice plane 1 m from the frame's origin, on the
    // side that faces the origin. Both numbers are exact in binary.
    private const float Plane = 1;
    private const float Thickness = 0.0625f;
    private const float Span = 6;

    // The camera's places on each axis, in meters. A grid's low corner moves by one cell when the camera crosses the
    // middle between two of the grid's lattice points (LightVolumePass.GridOrigin): at 0.125 m for the 0.25 m grid,
    // 0.25 m for the 0.5 m grid and 0.5 m for the 1 m grid, and their mirrors. Each grid's snap has a place on both
    // sides of it. The other places do not round to a power of two, so the camera-relative place of the plane rounds
    // in both directions among them.
    private static readonly float[] CameraPlaces =
    [
        0,
        0.12f,
        0.13f,
        0.24f,
        0.26f,
        0.49f,
        0.51f,
        -0.13f,
        -0.26f,
        -0.51f,
    ];

    /// <summary>Each grid, and a surface that faces each sign of each axis: the floor (+y), the ceiling (-y) and the
    /// walls that face +x, -x, +z and -z.</summary>
    public static TheoryData<int, int, int> SurfacesAndGrids
    {
        get
        {
            var data = new TheoryData<int, int, int>();
            for (int level = 0; level < 3; level++)
            {
                for (int axis = 0; axis < 3; axis++)
                {
                    data.Add(axis, 1, level);
                    data.Add(axis, -1, level);
                }
            }
            return data;
        }
    }

    /// <summary>
    /// A surface on a lattice plane, facing the sign <paramref name="outward"/> of <paramref name="axis"/>, lies 1 m
    /// from the origin on the side that it faces away from. The camera stands at each place of CameraPlaces on all three
    /// axes at once, on both sides of every grid's snap. In every build, the surface's area on its own side lies in the
    /// layer of the grid's cells in front of it, which the surface's receivers read, and none lies in the layer behind
    /// it. The probe runs after the restriction, so a coarser grid's layer also holds the finer grids' area that it
    /// takes over.
    /// </summary>
    [Theory]
    [MemberData(nameof(SurfacesAndGrids))]
    public void ASurfaceOnALatticePlaneStaysInTheCellsInFrontOfItWhereverTheCameraStands(
        int axis,
        int outward,
        int level
    )
    {
        int side = SideOf(axis, outward);
        var rows = Walk(axis, outward, planeOf: _ => -outward * Plane)
            .Select(step =>
            {
                float cell = step.Faces.WidthOf(level);
                return (
                    step.Camera,
                    Behind: step.Faces.LayerArea(
                        level: level,
                        axis: axis,
                        onAxis: step.Plane - outward * cell / 2,
                        side: side
                    ),
                    Front: step.Faces.LayerArea(
                        level: level,
                        axis: axis,
                        onAxis: step.Plane + outward * cell / 2,
                        side: side
                    )
                );
            })
            .ToList();

        string all = string.Join(", ", rows);
        rows.Should().AllSatisfy(row => row.Front.Should().BeGreaterThan(0, "the surface lies in front: {0}", all));
        rows.Should().AllSatisfy(row => row.Behind.Should().Be(0, "no surface lies behind its plane: {0}", all));
    }

    /// <summary>Each grid, each axis, and the grid's low (false) and high (true) border plane on it.</summary>
    public static TheoryData<int, int, bool> BordersOfGrids => Borders(levels: 3);

    /// <summary>Each inner grid (0.25 m and 0.5 m), each axis, and its low and high border plane.</summary>
    public static TheoryData<int, int, bool> BordersOfInnerGrids => Borders(levels: 2);

    private static TheoryData<int, int, bool> Borders(int levels)
    {
        var data = new TheoryData<int, int, bool>();
        for (int level = 0; level < levels; level++)
        {
            for (int axis = 0; axis < 3; axis++)
            {
                data.Add(axis, level, false);
                data.Add(axis, level, true);
            }
        }
        return data;
    }

    /// <summary>
    /// THE GRID'S BORDER (#101), in the parent's words: "A grid's border is not a place where the rule changes: a surface
    /// belongs to the cell in front of it, and if that cell is outside this grid, this grid does not hold the surface.
    /// For an inner grid the coarser grid holds it. For the 1 m grid the surface is outside the volume." Here the surface
    /// lies on the grid's low or high border plane on <paramref name="axis"/> and faces into the grid: its cell in front
    /// is the grid's border cell, which holds the surface's whole area inside the grid in every build. The plane lies on
    /// the grid's lattice, as authored content does, not where the camera-relative corner rounds. (The corridor's end
    /// wall on the 1 m grid's far border, 9.2 m behind the camera, is such a surface.)
    /// </summary>
    [Theory]
    [MemberData(nameof(BordersOfGrids))]
    public void ASurfaceOnAGridsBorderThatFacesIntoTheGridLiesWholeInTheBorderCell(int axis, int level, bool high)
    {
        int outward = high ? -1 : 1;
        int side = SideOf(axis, outward);
        var rows = Walk(axis, outward, planeOf: faces => faces.BorderOf(level: level, axis: axis, high: high))
            .Select(step =>
                (
                    step.Camera,
                    Front: step.Faces.LayerArea(
                        level: level,
                        axis: axis,
                        onAxis: step.Plane + outward * step.Faces.WidthOf(level) / 2,
                        side: side
                    ),
                    Whole: step.Faces.AreaWithin(level: level, axis: axis, halfSpan: Span / 2)
                )
            )
            .ToList();

        string all = string.Join(", ", rows);
        rows.Should()
            .AllSatisfy(row =>
                row.Front.Should().BeApproximately(row.Whole, row.Whole / 200, "the border cell holds it all: {0}", all)
            );
    }

    /// <summary>
    /// THE GRID'S BORDER (#101), the other side of the parent's rule above: the surface lies on the inner grid's low or
    /// high border plane on <paramref name="axis"/> and faces out of the grid. Its cell in front lies outside the grid,
    /// so the grid's border cell, behind the surface, holds none of it in any build, and the next coarser grid holds its
    /// whole area in its own cells in front. The cost, accepted: an outward-facing wall on a near border plane gives that
    /// grid no cover.
    /// </summary>
    [Theory]
    [MemberData(nameof(BordersOfInnerGrids))]
    public void ASurfaceOnAGridsBorderThatFacesOutOfTheGridLiesWholeInTheCoarserGridsCellInFront(
        int axis,
        int level,
        bool high
    )
    {
        int outward = high ? 1 : -1;
        int side = SideOf(axis, outward);
        var rows = Walk(axis, outward, planeOf: faces => faces.BorderOf(level: level, axis: axis, high: high))
            .Select(step =>
                (
                    step.Camera,
                    Border: step.Faces.LayerArea(
                        level: level,
                        axis: axis,
                        onAxis: step.Plane - outward * step.Faces.WidthOf(level) / 2,
                        side: side
                    ),
                    // The inner grid's border plane can lie inside a coarser cell, so the layer is the one just in
                    // front of the plane, not half a coarser cell away.
                    Coarser: step.Faces.LayerArea(
                        level: level + 1,
                        axis: axis,
                        onAxis: step.Plane + outward * 0.01f,
                        side: side
                    ),
                    Whole: step.Faces.AreaWithin(level: level + 1, axis: axis, halfSpan: Span / 2)
                )
            )
            .ToList();

        string all = string.Join(", ", rows);
        rows.Should().AllSatisfy(row => row.Border.Should().Be(0, "the border cell lies behind the surface: {0}", all));
        rows.Should()
            .AllSatisfy(row =>
                row.Coarser.Should()
                    .BeApproximately(row.Whole, row.Whole / 200, "the coarser grid holds it all: {0}", all)
            );
    }

    private static int SideOf(int axis, int outward) => axis * 2 + (outward < 0 ? 1 : 0);

    /// <summary>
    /// Renders the camera at each place of CameraPlaces on all three axes. At each place one build without the slab
    /// gives the grids of that camera place (the grids depend on the camera alone); <paramref name="planeOf"/> picks the
    /// plane from that build's faces; a second build with the slab, whose face on the side <paramref name="outward"/> of
    /// <paramref name="axis"/> lies on that plane, gives the faces.
    /// </summary>
    private static List<(float Camera, float Plane, VolumeFaces Faces)> Walk(
        int axis,
        int outward,
        Func<VolumeFaces, float> planeOf
    )
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            screenTrace: ScreenTrace.Default,
            warmUpFrames: 0,
            lightVolume: true
        );
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_face_probe.comp");
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            var steps = new List<(float Camera, float Plane, VolumeFaces Faces)>();
            foreach (float place in CameraPlaces)
            {
                Vector3 camera = new(place);
                scene.Instances.Clear();
                scene.Camera.PreviousPosition = scene.Camera.Position;
                scene.Camera.Position = camera;
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
                float plane = planeOf(new VolumeFaces(probe.Read(), renderer.ReadVolumeGrids(), camera));
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: white,
                        position: Along(axis, onAxis: plane - outward * Thickness / 2, across: 0),
                        scale: Along(axis, onAxis: Thickness, across: Span),
                        chainDepth: TestChains.CamerasFrame,
                        entity: 1
                    )
                );
                scene.Camera.PreviousPosition = camera;
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
                steps.Add((place, plane, new VolumeFaces(probe.Read(), renderer.ReadVolumeGrids(), camera)));
            }
            return steps;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // A vector with onAxis on the axis and across on the two others.
    private static Vector3 Along(int axis, float onAxis, float across) =>
        new(x: axis == 0 ? onAxis : across, y: axis == 1 ? onAxis : across, z: axis == 2 ? onAxis : across);
}
