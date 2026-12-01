using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The axis along which the light volume's capture takes a surface (#122). The capture projects each triangle along
/// one axis of the grid and adds its area to the cell sides of that axis. A surface whose normal ties two or three axes
/// (a wall at 45° to the grid) must still lie in each cell once: not in no axis's sides (a hole) and not in two (a
/// double). Each scene is one wide slab, 1/16 m thick and 32 m across, so its two big faces cross every grid from side to
/// side and its edges lie outside the grids. The camera stands at the frame's origin. A cell's true area of a face is
/// counted by 64 × 64 samples across the face's largest axis, at the capture's place 1 mm in front of the face
/// (CaptureInset), in the probe's units of 4096 per cell face.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeCaptureAxisTests
{
    private const int Width = 512;
    private const int Height = 168;
    private const float Thickness = 0.0625f;
    private const float Span = 32;

    // The slab's middle lies this far from the origin along its normal. A face whose normal ties two axes cuts the cells
    // of a row in pieces of √2 f and √2 (1 − f) of a cell face, where f is the fraction of a cell at which it crosses
    // the lattice's diagonals. Here f lies within 0.12 of a whole number for both faces in all three grids (the front's
    // √2 · 0.04225 m is 0.06, 0.12 and 0.24 of a cell of 1, 0.5 and 0.25 m), so every grid has many cells that hold
    // more than 3/4 of a cell face of each face. A face along (1, 1, 1) always cuts one cell of three in a row so.
    private const float Offset = 0.011f;

    // The capture's place lies 1 mm in front of its surface (volume.glsl, CaptureInset).
    private const float CaptureInset = 0.001f;

    // The cells that hold at least 3/4 of a cell face of the surface. A correct capture at 4 × 4 pixels per cell side
    // misses such a cell's true area by at most 0.25 of it: the largest miss over the walls of the research rooms of
    // #111 at 0°, 20°, 30°, 45° and along (1, 1, 1), in all three grids, in the CPU model of #122's design stop. A hole
    // misses it all, and a double by about as much again.
    private const float Holding = 0.75f * 4096;
    private const float Tolerance = 0.4f;

    /// <summary>The ties: a normal between two axes about each axis, and the normal along (1, 1, 1); each plain and mirrored.</summary>
    public static TheoryData<string, bool, int> Ties
    {
        get
        {
            var data = new TheoryData<string, bool, int>();
            for (int level = 0; level < 3; level++)
            {
                foreach (string tie in new[] { "about x", "about y", "about z", "along (1, 1, 1)" })
                {
                    data.Add(tie, false, level);
                    data.Add(tie, true, level);
                }
            }
            return data;
        }
    }

    /// <summary>Normals turned about y from x by 0°, 20° and 30°, which tie no axes, in each grid.</summary>
    public static TheoryData<float, int> NoTies
    {
        get
        {
            var data = new TheoryData<float, int>();
            for (int level = 0; level < 3; level++)
            {
                foreach (float degrees in new[] { 0f, 20f, 30f })
                    data.Add(degrees, level);
            }
            return data;
        }
    }

    /// <summary>
    /// A slab whose normal ties two axes, or all three, is captured once in every cell that one of its faces crosses:
    /// each face's area in the cell's sides that face it lies within the capture's tolerance of the face's true area
    /// there. A mirrored instance of the same slab is captured the same way.
    /// </summary>
    [Theory]
    [MemberData(nameof(Ties))]
    public void ASurfaceAtATieOfAxesIsCapturedOnceInEveryCellThatItCrosses(string tie, bool mirrored, int level)
    {
        Vector3 normal = tie switch
        {
            "about x" => Vector3.Normalize(new(0, 1, 1)),
            "about y" => Vector3.Normalize(new(1, 0, 1)),
            "about z" => Vector3.Normalize(new(1, 1, 0)),
            _ => Vector3.Normalize(Vector3.One),
        };
        VolumeFaces faces = Capture(normals: [normal], mirrored: mirrored);

        FaceCells front = Measure(faces: faces, level: level, outward: normal, plane: Offset + Thickness / 2);
        FaceCells back = Measure(faces: faces, level: level, outward: -normal, plane: -(Offset - Thickness / 2));

        VolumeTestReport.Write($"tie {tie}{(mirrored ? ", mirrored" : "")}, grid {level}: front {front}; back {back}");
        front.Cells.Should().BeGreaterThan(8, "the face crosses many cells of the grid");
        back.Cells.Should().BeGreaterThan(8, "the face crosses many cells of the grid");
        front.Worst.Should().BeLessThanOrEqualTo(Tolerance, "each cell holds the front face once: {0}", front);
        back.Worst.Should().BeLessThanOrEqualTo(Tolerance, "each cell holds the back face once: {0}", back);
    }

    /// <summary>
    /// A slab whose normal ties no axes is captured in the sides of its normal's largest axis alone, within the capture's
    /// tolerance of its true area in every cell that it crosses. This is the capture's behavior before #122.
    /// </summary>
    [Theory]
    [MemberData(nameof(NoTies))]
    public void ASurfaceWithoutATieIsCapturedAlongItsLargestAxisAlone(float degrees, int level)
    {
        float turn = degrees * MathF.PI / 180;
        Vector3 normal = new(MathF.Cos(turn), 0, MathF.Sin(turn));
        VolumeFaces faces = Capture(normals: [normal], mirrored: false);

        FaceCells front = Measure(faces: faces, level: level, outward: normal, plane: Offset + Thickness / 2);

        VolumeTestReport.Write($"no tie, {degrees}° about y, grid {level}: front {front}");
        front.Cells.Should().BeGreaterThan(8, "the face crosses many cells of the grid");
        front.Worst.Should().BeLessThanOrEqualTo(Tolerance, "each cell holds the face once: {0}", front);
        front.Elsewhere.Should().Be(0, "only the x sides hold a face whose normal is mostly x");
    }

    /// <summary>
    /// Three slabs whose normals are x, y and z cross the grids together, so that their projections share the capture's
    /// pixels. Each face of each is captured whole in its own axis's sides: the projections of different axes do not
    /// disturb each other.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void SurfacesOfThreeAxesThatShareTheCapturesPixelsAreEachCapturedWhole(int level)
    {
        Vector3[] normals = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ];
        VolumeFaces faces = Capture(normals: normals, mirrored: false);

        FaceCells[] fronts =
        [
            .. normals.Select(normal =>
                Measure(faces: faces, level: level, outward: normal, plane: Offset + Thickness / 2)
            ),
        ];

        VolumeTestReport.Write($"three axes, grid {level}: {string.Join("; ", fronts)}");
        fronts
            .Should()
            .AllSatisfy(front =>
            {
                front.Cells.Should().BeGreaterThan(8, "each face crosses many cells of the grid");
                front.Worst.Should().BeLessThanOrEqualTo(Tolerance, "each cell holds each face once: {0}", front);
            });
    }

    /// <summary>
    /// A posed mesh deformed into the deform region of the global vertex buffer is captured by the light volume through
    /// its buffer device address at its deformed place, not at its static rest place, with clean Vulkan synchronization.
    /// </summary>
    [Fact]
    public void ADeformedMeshIsCapturedAtItsDeformedPositionInTheLightVolume()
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
            MeshData cylinder = Primitives.BendingCylinder(radius: 0.2f, length: 2);
            Rig rig = cylinder.Rigging!.Rig;
            int tip = rig.JointNamed("Tip")!.Value;
            RigPose bent = rig.Rest with
            {
                Joints = rig.Rest.Joints.SetItem(
                    tip,
                    rig.Rest.Joints[tip] with
                    {
                        Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2),
                    }
                ),
            };
            MeshId mesh = renderer.CreateMesh(cylinder);
            MaterialId white = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            var stand = new Vector3(0, -1, -1);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: mesh,
                    material: white,
                    position: stand,
                    scale: Vector3.One,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            scene.AddRigPose(
                instance: 0,
                joints: bent.Joints.AsSpan(),
                previousJoints: bent.Joints.AsSpan(),
                weights: bent.Weights.AsSpan(),
                previousWeights: bent.Weights.AsSpan()
            );

            renderer.Render(scene, 1f);
            renderer.LastFrameStats.DeformedInstances.Should().Be(1, "the posed cylinder runs through the deform pass");
            var faces = new VolumeFaces(probe.Read(), renderer.ReadVolumeGrids(), Vector3.Zero);

            float bentArea = NeighborhoodArea(faces, level: 0, center: stand + new Vector3(-0.7f, 1, 0));
            float restArea = NeighborhoodArea(faces, level: 0, center: stand + new Vector3(0, 1.8f, 0));
            bentArea
                .Should()
                .BeGreaterThan(0, "the capture reads the bent tip's deformed vertices from the deform region");
            restArea.Should().Be(0, "nothing remains captured at the cylinder's undeformed rest tip");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float NeighborhoodArea(VolumeFaces faces, int level, Vector3 center)
    {
        float width = faces.WidthOf(level);
        float sum = 0;
        for (int dz = -1; dz <= 1; dz++)
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            Vector3 point = center + new Vector3(dx, dy, dz) * width;
            for (int side = 0; side < 6; side++)
                sum += faces.At(level, point, side).X;
        }
        return sum;
    }

    /// <summary>A face's cells in one grid: those that hold at least 3/4 of a cell face of it, and how they hold it.</summary>
    /// <param name="Cells">The cells whose true area of the face is at least <see cref="Holding"/>.</param>
    /// <param name="Holes">Those that hold under a quarter of their true area.</param>
    /// <param name="Doubles">Those that hold over 1.5 times their true area.</param>
    /// <param name="Worst">The largest |captured / true − 1| among them.</param>
    /// <param name="Elsewhere">The area, in all the grid's cells, that the sides facing the face of the axes other than its normal's largest hold.</param>
    private readonly record struct FaceCells(int Cells, int Holes, int Doubles, float Worst, float Elsewhere);

    /// <summary>
    /// Renders one frame of a slab for each of <paramref name="normals"/>, whose big faces have the normals ±normal, and
    /// gives the probe's faces. Each slab is the unit box turned so that its x axis lies along its normal;
    /// <paramref name="mirrored"/> scales it by −0.1 along that axis instead of 0.1, which gives the same faces from a
    /// mirrored instance.
    /// </summary>
    private static VolumeFaces Capture(Vector3[] normals, bool mirrored)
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
            uint entity = 1;
            foreach (Vector3 normal in normals)
            {
                var axis = Vector3.Cross(Vector3.UnitX, normal);
                Quaternion turn =
                    axis.Length() < 1e-6f
                        ? Quaternion.Identity
                        : Quaternion.CreateFromAxisAngle(
                            Vector3.Normalize(axis),
                            MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.UnitX, normal), -1, 1))
                        );
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: white,
                        position: normal * Offset,
                        scale: new((mirrored ? -1 : 1) * Thickness, Span, Span),
                        chainDepth: TestChains.CamerasFrame,
                        rotation: turn,
                        entity: entity++
                    )
                );
            }
            renderer.Render(scene, 1f);
            return new VolumeFaces(probe.Read(), renderer.ReadVolumeGrids(), Vector3.Zero);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The cells of <paramref name="level"/>'s grid that hold the face <c>outward · p = plane</c>, and the area that the
    /// sides facing it hold in each. The face's sides are, for each axis on which <paramref name="outward"/> has a part,
    /// the side of the axis toward which it points.
    /// </summary>
    private static FaceCells Measure(VolumeFaces faces, int level, Vector3 outward, float plane)
    {
        int n = VolumeFaces.CellsAcross(level);
        int largest = LargestAxis(outward);
        int cells = 0,
            holes = 0,
            doubles = 0;
        float worst = 0,
            elsewhere = 0;
        for (int z = 0; z < n; z++)
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            Vector3 low = faces.LowCornerOf(level, (x, y, z));
            Vector3 middle = low + new Vector3(faces.WidthOf(level) / 2);
            float captured = 0;
            for (int axis = 0; axis < 3; axis++)
            {
                float part = VolumeFaces.OnAxis(outward, axis);
                if (MathF.Abs(part) < 0.1f)
                    continue;
                float area = faces.At(level, middle, axis * 2 + (part < 0 ? 1 : 0)).X;
                captured += area;
                if (axis != largest)
                    elsewhere += area;
            }
            float truth = TrueArea(
                low: low,
                width: faces.WidthOf(level),
                outward: outward,
                plane: plane + CaptureInset
            );
            if (truth < Holding)
                continue;
            cells++;
            holes += captured < 0.25f * truth ? 1 : 0;
            doubles += captured > 1.5f * truth ? 1 : 0;
            worst = MathF.Max(worst, MathF.Abs(captured / truth - 1));
        }
        return new(Cells: cells, Holes: holes, Doubles: doubles, Worst: worst, Elsewhere: elsewhere);
    }

    /// <summary>
    /// The area of the plane <c>outward · p = plane</c> inside the cube of side <paramref name="width"/> whose low corner
    /// is <paramref name="low"/>, in 1/4096 of a cell face: 64 × 64 samples of the cube's section across the normal's
    /// largest axis, each the plane's place on that axis, counted when it lies in the cube, each worth 1 / |n| of its
    /// share of the section.
    /// </summary>
    private static float TrueArea(Vector3 low, float width, Vector3 outward, float plane)
    {
        const int Samples = 64;
        int a = LargestAxis(outward);
        int u = (a + 1) % 3,
            v = (a + 2) % 3;
        double nA = VolumeFaces.OnAxis(outward, a),
            nU = VolumeFaces.OnAxis(outward, u),
            nV = VolumeFaces.OnAxis(outward, v);
        double lowA = VolumeFaces.OnAxis(low, a),
            lowU = VolumeFaces.OnAxis(low, u),
            lowV = VolumeFaces.OnAxis(low, v);
        int inside = 0;
        for (int j = 0; j < Samples; j++)
        for (int i = 0; i < Samples; i++)
        {
            double pu = lowU + (i + 0.5) / Samples * width;
            double pv = lowV + (j + 0.5) / Samples * width;
            double pa = (plane - nU * pu - nV * pv) / nA;
            inside += pa >= lowA && pa < lowA + width ? 1 : 0;
        }
        // Samples × Samples is 4096, the probe's units of a cell face.
        return (float)(inside / Math.Abs(nA));
    }

    private static int LargestAxis(Vector3 v)
    {
        var a = Vector3.Abs(v);
        if (a.X >= MathF.Max(a.Y, a.Z))
            return 0;
        if (a.Y >= a.Z)
            return 1;
        return 2;
    }
}
