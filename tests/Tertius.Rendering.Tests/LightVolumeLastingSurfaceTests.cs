using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Where the light volume evaluates a cell face's direct light (#93): at the place and along the normal of the lasting
/// surface in the cell, as the lattice sees it, not of what passes through the cell. An instance is at rest when its
/// mesh is not deformed and its pose relative to the render origin equals its pose at the previous build. Only the
/// instances at rest give a face its place, at every fragment's plain area, also where a coarser grid hands the
/// fragment's light over to the finer grid. A face with no surface at rest takes the place of what its grid captured.
///
/// The camera looks along -Z. The faces under test are +x faces of the 0.5 m grid. All but the hand-over's face lie in
/// the cell at x 0 to 0.5 m, y -0.5 to 0 m and z -3 to -2.5 m, beyond the 0.25 m grid's stored cells, so no finer cell
/// restricts into it and the probe reads the shading pass's own place (volume_shading_probe.comp).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeLastingSurfaceTests
{
    private const int Width = 512;
    private const int Height = 168;
    private const int HalfMeterGrid = 1;
    private const int OneMeterGrid = 2;
    private const int PlusX = 0;

    /// <summary>A place in the cell under test of the place tests.</summary>
    private static readonly Vector3 CellPoint = new(0.25f, -0.25f, -2.75f);

    /// <summary>A white wall panel at rest whose +x face lies at x 0.1 m, y -0.45 to -0.05 m and z -2.95 to -2.8 m.</summary>
    private static readonly Block Wall = new(new(0.075f, -0.25f, -2.875f), new(0.05f, 0.4f, 0.15f));

    /// <summary>
    /// A white box of 0.2 m whose +x face lies at x 0.4 m, z -2.75 to -2.55 m, around the height <paramref name="y"/>. The
    /// raster samples a cell of the 0.5 m grid at 4 x 4 points 0.125 m apart, so the face holds at least two of them.
    /// </summary>
    private static Block Box(float y) => new(new(0.3f, y, -2.65f), new(0.2f));

    private readonly record struct Block(Vector3 Center, Vector3 Size);

    /// <summary>One build: the camera's place in its frame, and the box's place now and at the previous build, if any.</summary>
    private readonly record struct Build(Vector3 Camera, float? BoxY = null, float? BoxYBefore = null);

    [Fact]
    public void AMovingBoxGivesTheFaceNoPlaceUntilOneBuildAfterItComesToRest()
    {
        Vector3 wallOnly = Place(Run(builds: [new(Vector3.Zero)]))[0];

        Vector3[] places = Place(
            Run(
                builds:
                [
                    new(Vector3.Zero, BoxY: -0.40f, BoxYBefore: -0.42f),
                    new(Vector3.Zero, BoxY: -0.35f, BoxYBefore: -0.40f),
                    new(Vector3.Zero, BoxY: -0.30f, BoxYBefore: -0.35f),
                    new(Vector3.Zero, BoxY: -0.25f, BoxYBefore: -0.30f),
                    new(Vector3.Zero, BoxY: -0.25f, BoxYBefore: -0.25f),
                    new(Vector3.Zero, BoxY: -0.25f, BoxYBefore: -0.25f),
                    new(Vector3.Zero, BoxY: -0.25f, BoxYBefore: -0.25f),
                ]
            )
        );

        places[..4]
            .Should()
            .AllSatisfy(p => Distance(p, wallOnly).Should().BeLessThan(1e-6f, "a moving box adds no place"));
        Distance(places[4], wallOnly)
            .Should()
            .BeGreaterThan(0.01f, "the box at rest adds its place one build after it rests");
        places[5..]
            .Should()
            .AllSatisfy(p => Distance(p, places[4]).Should().BeLessThan(1e-6f, "and the place moves once"));
    }

    [Fact]
    public void ABoxThatStartsToMoveLeavesTheFacesPlaceInThatBuild()
    {
        Vector3 wallOnly = Place(Run(builds: [new(Vector3.Zero)]))[0];

        Vector3[] places = Place(
            Run(
                builds:
                [
                    new(Vector3.Zero, BoxY: -0.25f, BoxYBefore: -0.25f),
                    new(Vector3.Zero, BoxY: -0.25f, BoxYBefore: -0.25f),
                    new(Vector3.Zero, BoxY: -0.30f, BoxYBefore: -0.25f),
                    new(Vector3.Zero, BoxY: -0.35f, BoxYBefore: -0.30f),
                    new(Vector3.Zero, BoxY: -0.40f, BoxYBefore: -0.35f),
                ]
            )
        );

        Distance(places[0], wallOnly).Should().BeGreaterThan(0.01f, "the box at rest gives the face its place");
        Distance(places[1], places[0]).Should().BeLessThan(1e-6f);
        places[2..]
            .Should()
            .AllSatisfy(p => Distance(p, wallOnly).Should().BeLessThan(1e-6f, "a moving box adds no place"));
    }

    /// <summary>
    /// The camera walks 8 steps of 4 cm toward -z with a bob of up to 1 cm, crossing the 0.5 m grid's snap at z -0.25 m,
    /// while the box moves 3 cm each build. The wall at rest is at rest in every build, however the camera's own motion
    /// rounds the camera-relative places, so the face's place is the wall's in every build.
    /// </summary>
    [Fact]
    public void AWallStaysAtRestInEveryBuildWhileTheCameraWalks()
    {
        Vector3 wallOnly = Place(Run(builds: [new(Vector3.Zero)]))[0];

        Vector3[] places = Place(
            Run(
                builds:
                [
                    .. Enumerable
                        .Range(0, 8)
                        .Select(step => new Build(
                            Camera: new(0.003f * step, 0.01f * MathF.Sin(0.7f * step), -0.04f * step),
                            BoxY: -0.40f + 0.03f * step,
                            BoxYBefore: -0.43f + 0.03f * step
                        )),
                ]
            )
        );

        // The raster's own rounding moves a place by about 1e-5 of a cell as the camera moves (#93's research).
        places
            .Should()
            .AllSatisfy(p => Distance(p, wallOnly).Should().BeLessThan(1e-3f, "the wall's place, not the box's"));
    }

    /// <summary>
    /// THE CAMERA-FREE LIGHT (#93). A white panel at rest fills the +x face of the 1 m cell at x 0 to 1 m, y -1 to 0 m and
    /// z -5 to -4 m, at x 0.3 m. The test star lies along +x, and a block on the star's side shades the panel beyond
    /// z -4.62 m. The camera steps from z -0.3 m to -0.7 m, crossing the 1 m grid's snap at -0.5 m: the 0.5 m grid's
    /// share at the panel's near half (z -4.5 to -4 m) rises from 0.1 to 0.9, so the 1 m grid's capture weight there
    /// falls from 0.9 to 0.1, while the far half keeps weight 1. A face placed by those weights would move from about
    /// z -4.51 m, lit, to -4.71 m, in the shade. The face's light must not change.
    /// </summary>
    [Fact]
    public void AFacesLightDoesNotChangeAsTheFinerGridsHandOverMovesAcrossItsCell()
    {
        var panel = new Block(new(0.25f, -0.5f, -4.5f), new(0.1f, 1.0f, 1.0f));
        var shade = new Block(new(1.0f, -0.5f, -5.06f), new(1.0f, 2.0f, 0.88f));
        float[] lights =
        [
            .. Run(
                    builds:
                    [
                        .. Enumerable
                            .Range(0, 5)
                            .Select(step => new Build(Camera: new(0.002f * step, 0.003f * step, -0.3f - 0.1f * step))),
                    ],
                    blocks: [panel, shade],
                    face: (OneMeterGrid, new(0.5f, -0.5f, -4.5f)),
                    star: true
                )
                .Select(v => v.W),
        ];

        string all = string.Join(", ", lights);
        lights.Should().AllSatisfy(light => light.Should().BeGreaterThan(0, "the panel's middle is lit: {0}", all));
        (lights.Max() / lights.Min() - 1)
            .Should()
            .BeLessThan(1e-4f, "the face's light does not depend on the camera: {0}", all);
    }

    private static float Distance(Vector3 a, Vector3 b) => Vector3.Distance(a, b);

    private static Vector3[] Place(IEnumerable<Vector4> faces) => [.. faces.Select(v => new Vector3(v.X, v.Y, v.Z))];

    /// <summary>
    /// The probe's values of the face under test after each build: <see cref="Wall"/> and, where a build places it, the
    /// box, or the given <paramref name="blocks"/>, all white and casting shadows.
    /// </summary>
    private static Vector4[] Run(
        Build[] builds,
        Block[]? blocks = null,
        (int Level, Vector3 Point)? face = null,
        bool star = false
    )
    {
        (int level, Vector3 point) = face ?? (HalfMeterGrid, CellPoint);
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            screenTrace: ScreenTrace.Default,
            warmUpFrames: 0,
            lightVolume: true
        );
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_shading_probe.comp");
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = star ? Gpu.Snapshot(Vector3.UnitX) : Gpu.DarkSnapshot();
            RenderInstance Of(Block block, uint entity) =>
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: block.Center,
                    scale: block.Size,
                    chainDepth: TestChains.CamerasFrame,
                    flags: RenderFlags.CastsShadow,
                    entity: entity
                );
            uint next = 1;
            foreach (Block block in blocks ?? [Wall])
                scene.Instances.Add(Of(block, next++));
            int fixedCount = scene.Instances.Count;
            var values = new List<Vector4>();
            foreach (Build build in builds)
            {
                scene.Instances.RemoveRange(fixedCount, scene.Instances.Count - fixedCount);
                if (build.BoxY is { } y)
                {
                    RenderInstance moving = Of(Box(y), entity: next);
                    moving.PreviousPosition = Box(build.BoxYBefore ?? y).Center;
                    scene.Instances.Add(moving);
                }
                scene.Camera.PreviousPosition = scene.Camera.Position;
                scene.Camera.Position = build.Camera;
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
                values.Add(
                    new VolumeFaces(probe.Read(), renderer.ReadVolumeGrids(), build.Camera).At(level, point, PlusX)
                );
            }
            return [.. values];
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
