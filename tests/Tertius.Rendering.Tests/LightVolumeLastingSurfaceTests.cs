using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Where the light volume evaluates a plane's direct light (#93, #171). A plane has two groups: the surfaces at rest in
/// the lattice's frame (the mesh is not deformed and the pose equals the previous pose) and the movers. Each group has
/// its own place, normal and light, and the plane sends each group's paint times that group's light; the class never
/// removes paint. Every place weighs each sample by 1 on every level, also where a coarser grid hands its light over to
/// the finer grid. The probes read a cell face as the cell's largest plane of the face's facing (volume_face_view.glsl).
///
/// The camera looks along -Z. The faces under test are +x faces of the 0.5 m grid. All but the hand-over's face lie in
/// the cell at x 0 to 0.5 m, y -0.5 to 0 m and z -3 to -2.5 m, beyond the 0.25 m grid's stored cells, so the 0.5 m grid
/// owns the cell's surface whole.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeLastingSurfaceTests
{
    private const int Width = 512;
    private const int Height = 168;
    private const int FinestGrid = 0;
    private const int HalfMeterGrid = 1;
    private const int OneMeterGrid = 2;
    private const int PlusX = 0;
    private const string SentProbe = "volume_sent_probe.comp";
    private const string MoversProbe = "volume_movers_probe.comp";

    /// <summary>The paint words' steps per unit of area times reflectance (volume.glsl).</summary>
    private const float ReflectanceScale = 64;

    /// <summary>A place in the cell under test of the place tests.</summary>
    private static readonly Vector3 CellPoint = new(0.25f, -0.25f, -2.75f);

    /// <summary>A white wall panel at rest whose +x face lies at x 0.1 m, y -0.45 to -0.05 m and z -2.95 to -2.8 m.</summary>
    private static readonly Block Wall = new(new(0.075f, -0.25f, -2.875f), new(0.05f, 0.4f, 0.15f));

    /// <summary>
    /// A white box of 0.2 m whose +x face lies at x 0.15 m, z -2.75 to -2.55 m, around the height <paramref name="y"/>: in
    /// the wall's third of the cell along x, so the wall's and the box's +x faces share one bin and one plane (volume.glsl,
    /// THE BINS). The capture samples a cell of the 0.5 m grid at 4 x 4 columns 0.125 m apart, so the face holds at least
    /// two of them.
    /// </summary>
    private static Block Box(float y) => new(new(0.05f, y, -2.65f), new(0.2f));

    /// <summary>A white box: its center, its size, and its turn about +y in radians.</summary>
    private readonly record struct Block(Vector3 Center, Vector3 Size, float TurnAboutY = 0);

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
    /// z -4.62 m. The camera steps from z -0.3 m to -1.0 m, crossing the 1 m grid's snap at -0.5 m: the 0.5 m grid's
    /// share at the panel's near half (z -4.5 to -4 m) rises from 0.1 to 1, so the 1 m grid's capture weight there
    /// falls from 0.9 to 0, while the far half's falls from 1 to 0.5. From z -0.8 m on, the finer grid owns the near
    /// half whole, and its fragments still place the lasting surface. A face placed by those weights would move from
    /// about z -4.51 m, lit, to -4.75 m, in the shade. The face's light must not change.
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
                            .Range(0, 8)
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

    /// <summary>
    /// THE TWO GROUPS (#93). A cell face sends, for each of its groups, the group's paint times the lamps' light at the
    /// group's place: the surfaces at rest, and the surfaces that move. The test star lies along +x. A shade on the star's
    /// side covers the box's z range (-2.78 m to -2.5 m) and not the wall's (-2.95 m to -2.8 m): the wall is lit and the
    /// white box, as bright as the wall, moves in shadow. The face sends the wall's light only.
    /// </summary>
    [Fact]
    public void AFaceWithALitWallAtRestAndABrightMoverInShadowSendsTheWallsLightOnly()
    {
        var shadeOverBox = new Block(new(0.9f, -0.25f, -2.64f), new(0.6f, 0.7f, 0.28f));
        float wallAlone = Run(builds: [new(Vector3.Zero)], blocks: [Wall, shadeOverBox], star: true, probe: SentProbe)[
            0
        ].X;

        Vector4 withMover = Run(
            builds: [new(Vector3.Zero, BoxY: -0.25f, BoxYBefore: -0.27f)],
            blocks: [Wall, shadeOverBox],
            star: true,
            probe: SentProbe
        )[0];

        wallAlone.Should().BeGreaterThan(0, "the wall is lit");
        (withMover.X / wallAlone - 1).Should().BeApproximately(0, 0.02f, "the box in shadow sends nothing");
        withMover.Z.Should().BeGreaterThan(0, "the moving box's paint lies in the face's movers' group");
    }

    /// <summary>
    /// The user's requirement (#93): a moving object keeps its bounce light. The shade covers the wall's z range and not
    /// the box's, so the wall is dark and the moving box is lit. The face sends the box's light, as much as the same box
    /// sends at rest in a face of its own.
    /// </summary>
    [Fact]
    public void ALitMoverInAFaceWithADarkWallSendsTheMoversBounce()
    {
        var shadeOverWall = new Block(new(0.9f, -0.25f, -2.9f), new(0.6f, 0.7f, 0.26f));
        float boxAlone = Run(
            builds: [new(Vector3.Zero, BoxY: -0.25f, BoxYBefore: -0.25f)],
            blocks: [shadeOverWall],
            star: true,
            probe: SentProbe
        )[0].X;

        float withDarkWall = Run(
            builds: [new(Vector3.Zero, BoxY: -0.25f, BoxYBefore: -0.27f)],
            blocks: [Wall, shadeOverWall],
            star: true,
            probe: SentProbe
        )[0].X;

        boxAlone.Should().BeGreaterThan(0, "the box is lit");
        (withDarkWall / boxAlone - 1).Should().BeApproximately(0, 0.02f, "the moving box sends its own bounce");
    }

    /// <summary>
    /// The class chooses the sample and never removes paint: as the box comes to rest, its paint moves from the movers'
    /// group to the lasting group, and the face's paint summed over both groups is the same in every build.
    /// </summary>
    [Fact]
    public void ABoxThatComesToRestMovesItsPaintBetweenTheGroupsAndTheFacesPaintStaysTheSame()
    {
        float wallPaint = Run(builds: [new(Vector3.Zero)], probe: SentProbe)[0].Y;

        Vector4[] faces = Run(
            builds:
            [
                new(Vector3.Zero, BoxY: -0.25f, BoxYBefore: -0.27f),
                new(Vector3.Zero, BoxY: -0.25f, BoxYBefore: -0.25f),
                new(Vector3.Zero, BoxY: -0.25f, BoxYBefore: -0.25f),
            ],
            probe: SentProbe
        );

        string all = string.Join(", ", faces);
        faces.Should().AllSatisfy(f => f.Y.Should().Be(faces[0].Y, "both groups' paint does not change: {0}", all));
        faces[0].Z.Should().Be(faces[0].Y - wallPaint, "the moving box's paint is the movers' group's: {0}", all);
        faces[1..]
            .Should()
            .AllSatisfy(f => f.Z.Should().Be(0, "the box at rest has joined the lasting group: {0}", all));
    }

    /// <summary>
    /// A scene at rest sends as before the two groups: the face's paint times the light at its lasting surface's place
    /// (white paint is all gray, so the face sends its gray paint times what gray paint keeps, over ReflectanceScale).
    /// </summary>
    [Fact]
    public void AFaceAtRestSendsItsPaintTimesTheLightAtItsLastingPlace()
    {
        Vector4 face = Run(builds: [new(Vector3.Zero, BoxY: -0.25f, BoxYBefore: -0.25f)], star: true, probe: SentProbe)[
            0
        ];

        face.Z.Should().Be(0, "nothing moves");
        face.X.Should().BeGreaterThan(0, "the face is lit");
        (face.X / (face.Y * face.W / ReflectanceScale) - 1).Should().BeApproximately(0, 1e-4f);
    }

    /// <summary>
    /// The class chooses the sample and never removes paint, also when a whole group changes class in one build, as when
    /// the camera's home frame changes to a frame that moves against the old one. The wall and the box move, then both
    /// come to rest. The face's paint stays the same, and in a cell that no hand-over crosses both groups' places are
    /// the owned place, so the face sends the same light from either group.
    /// </summary>
    [Fact]
    public void AWholeGroupThatChangesClassInOneBuildKeepsTheFacesPaintAndItsLight()
    {
        Vector4[] faces = Run(
            builds:
            [
                new(Vector3.Zero, BoxY: -0.25f, BoxYBefore: -0.27f),
                new(Vector3.Zero, BoxY: -0.25f, BoxYBefore: -0.25f),
            ],
            star: true,
            probe: SentProbe,
            blocksMoveFirst: true
        );

        string all = string.Join(", ", faces);
        faces[0].Z.Should().Be(faces[0].Y, "everything moves, so all the face's paint is the movers': {0}", all);
        faces[1].Z.Should().Be(0, "everything is at rest: {0}", all);
        faces[1].Y.Should().Be(faces[0].Y, "the face's paint does not change: {0}", all);
        faces[0].X.Should().BeGreaterThan(0, "the face is lit: {0}", all);
        (faces[1].X / faces[0].X - 1).Should().BeApproximately(0, 1e-3f, "both groups lie at one place: {0}", all);
    }

    /// <summary>
    /// The movers' place is the movers' mean place at the weight 1 (volume.glsl, THE PLANES' LOOK): the restriction adds a
    /// finer cell's movers' shape whole, so the 1 m grid's movers' place does not follow the hand-over's band as the camera
    /// moves. A moving panel spans the 1 m cell in depth, and the 0.5 m grid's band covers its near part by 0.1 with the
    /// camera at z -0.3 m and by 0.9 at -0.7 m. The movers' place lies at the panel's middle in depth, 0.5 of the cell,
    /// in both builds.
    /// </summary>
    [Fact]
    public void TheMoversPlaceIsTheirMeanPlaceWhereverTheHandOversBandLies()
    {
        Vector4[] faces = Run(
            builds:
            [
                new(new(0, 0, -0.3f), BoxY: -0.5f, BoxYBefore: -0.52f),
                new(new(0, 0, -0.7f), BoxY: -0.5f, BoxYBefore: -0.52f),
            ],
            mover: y => new Block(new(0.25f, y, -4.5f), new(0.1f, 1.0f, 1.0f)),
            face: (OneMeterGrid, new(0.5f, -0.5f, -4.5f)),
            probe: MoversProbe
        );

        string all = string.Join(", ", faces);
        faces.Should().AllSatisfy(f => f.W.Should().BeGreaterThan(0, "the panel moves: {0}", all));
        faces
            .Should()
            .AllSatisfy(f => f.Z.Should().BeApproximately(0.5f, 0.01f, "the panel's middle in depth: {0}", all));
    }

    /// <summary>
    /// THE MOVERS' PAINT IN THE HAND-OVER'S BAND (#93). Each fragment of a mover adds its paint to the movers' group at
    /// the same capture weight as to the face's paint, so the movers' paint is a part of the face's paint, and the
    /// lasting group's paint, the face's less the movers', is never negative. The panel's near half lies in the band of
    /// the 0.5 m grid, where the 1 m grid keeps half of each fragment. The star lights the whole panel evenly, so the
    /// face's light does not depend on where either group's sample lies: the panel sends the same light as a mover as
    /// at rest.
    /// </summary>
    [Fact]
    public void APanelInTheHandOversBandSendsTheSameLightMovingAsAtRest()
    {
        static Vector4 Sent(float yBefore) =>
            Run(
                builds: [new(new(0, 0, -0.5f), BoxY: -0.5f, BoxYBefore: yBefore)],
                blocks: [],
                mover: y => new Block(new(0.25f, y, -4.5f), new(0.1f, 1.0f, 1.0f)),
                face: (OneMeterGrid, new(0.5f, -0.5f, -4.5f)),
                star: true,
                probe: SentProbe
            )[0];
        Vector4 moving = Sent(yBefore: -0.52f);
        Vector4 resting = Sent(yBefore: -0.5f);

        moving.Z.Should().BeGreaterThan(0, "the panel moves");
        resting.Z.Should().Be(0, "the panel rests");
        resting.X.Should().BeGreaterThan(0, "the star lights the panel");
        moving
            .X.Should()
            .BeApproximately(
                resting.X,
                1e-3f * resting.X,
                "a class decides only where the sample lies: {0} {1}",
                moving,
                resting
            );
    }

    /// <summary>
    /// THE HAND-OVER'S PAINT (#93's hardening, mutant S26). A coarser grid captures a fragment in the finer grid's
    /// hand-over band at its capture weight, and the restriction adds the finer grid's part at the share, so after the
    /// restriction a face holds the paint of its surface once. A white panel at rest whose +x face covers the +x face of
    /// a 1 m cell gives that face the same gray paint in the 0.5 m grid's band (z -5 to -4 m, where the 1 m grid keeps
    /// half of each fragment) as beyond the 0.5 m grid's cells (z -9 to -8 m), where the 1 m grid keeps it whole. Paint
    /// captured at the plain area in the band would count the finer grid's part twice.
    /// </summary>
    [Fact]
    public void AFaceInTheHandOversBandHoldsItsSurfacesPaintOnce()
    {
        static float Paint(float z) =>
            Run(
                builds: [new(new(0, 0, -0.5f), BoxY: -0.5f, BoxYBefore: -0.5f)],
                blocks: [],
                mover: y => new Block(new(0.25f, y, z), new(0.1f, 1.0f, 1.0f)),
                face: (OneMeterGrid, new(0.5f, -0.5f, z)),
                probe: SentProbe
            )[0].Y;
        float band = Paint(z: -4.5f);
        float whole = Paint(z: -8.5f);

        whole.Should().BeGreaterThan(0, "the panel covers the face");
        band.Should().BeApproximately(whole, 0.01f * whole, "the two grids' parts of the band add up to 1");
    }

    /// <summary>
    /// THE HAND-OVER'S LIGHT (#171). The bins and their looks weigh every sample by 1 on every level (volume.glsl, THE
    /// PLANES' LOOK), and the read hands each place's light over between the grids by their shares. So a plane in the
    /// 0.5 m grid's band holds its surface once and sends the same light as one beyond the 0.5 m grid's cells: the panel
    /// of <see cref="AFaceInTheHandOversBandHoldsItsSurfacesPaintOnce"/>, lit by the star along +x, sends from the 1 m
    /// cell's +x plane the same area times radiance at z -4.5 m as at z -8.5 m.
    /// </summary>
    [Fact]
    public void APlaneInTheHandOversBandSendsTheSameLightAsOneBeyondTheFinerGrid()
    {
        static float Sent(float z) =>
            Run(
                builds: [new(new(0, 0, -0.5f), BoxY: -0.5f, BoxYBefore: -0.5f)],
                blocks: [],
                mover: y => new Block(new(0.25f, y, z), new(0.1f, 1.0f, 1.0f)),
                face: (OneMeterGrid, new(0.5f, -0.5f, z)),
                star: true,
                probe: SentProbe
            )[0].X;
        float band = Sent(z: -4.5f);
        float whole = Sent(z: -8.5f);

        whole.Should().BeGreaterThan(0, "the star lights the panel");
        band.Should().BeApproximately(whole, 0.02f * whole, "the plane holds its surface once in the band");
    }

    /// <summary>
    /// THE FINEST GRID'S LASTING SURFACE (#93). In the finest grid every fragment has the capture weight 1, so the
    /// lasting group is the face's owned sums less the movers': its place, its normal and its paint. A white wall at
    /// rest fills part of the +x face of the 0.25 m cell at x 0 to 0.25 m, y -0.25 to 0 m and z -1 to -0.75 m. A box
    /// turned 40 degrees about +y moves in the same face, so its normal leans toward -z; its +x side crosses the cell's
    /// middle line in the wall's third along x, so both lie in one bin and one plane. The test star lies along +x and
    /// shades nothing. The face's lasting group has the wall's own place and the wall's own light: the mover moves
    /// neither the place nor, through its leaning normal, the light.
    /// </summary>
    [Fact]
    public void TheFinestGridsLastingGroupIsTheWallAloneWhenATurnedMoverSharesItsFace()
    {
        var wall = new Block(new(0.025f, -0.125f, -0.935f), new(0.05f, 0.23f, 0.11f));
        (int Level, Vector3 Point) face = (FinestGrid, new(0.125f, -0.125f, -0.875f));
        Block Turned(float y) => new(new(0.05f, y, -0.79f), new(0.12f), TurnAboutY: 40 * MathF.PI / 180);
        Vector4 Shared(string probe) =>
            Run(
                builds: [new(Vector3.Zero, BoxY: -0.125f, BoxYBefore: -0.145f)],
                blocks: [wall],
                mover: Turned,
                face: face,
                star: true,
                probe: probe
            )[0];
        Vector4 alone = Run(builds: [new(Vector3.Zero)], blocks: [wall], face: face, star: true)[0];
        Vector4 shared = Shared("volume_shading_probe.comp");
        Vector4 movers = Shared(MoversProbe);

        movers.W.Should().BeGreaterThan(0, "the turned box's paint lies in the face's movers' group");
        alone.W.Should().BeGreaterThan(0, "the star lights the wall");
        // The wall's face lies at x 0.05 m, y -0.24 to -0.01 m and z -0.99 to -0.88 m: 0.2, 0.5 and about 0.25 of the cell.
        Distance(new(alone.X, alone.Y, alone.Z), new(0.2f, 0.5f, 0.25f))
            .Should()
            .BeLessThan(0.05f, "the lasting place is where the wall lies: {0}", alone);
        Distance(new(shared.X, shared.Y, shared.Z), new(alone.X, alone.Y, alone.Z))
            .Should()
            .BeLessThan(1e-3f, "the lasting place is the wall's: {0} {1}", shared, alone);
        shared
            .W.Should()
            .BeApproximately(alone.W, 1e-3f * alone.W, "the lasting light is the wall's: {0} {1}", shared, alone);
    }

    /// <summary>
    /// THE GROUP'S NORMAL (#93). The shading pass lights each group at its own surfaces' normal. A white panel at rest,
    /// turned 40 degrees about +y, fills the +x face of the 0.5 m cell under test; the test star lies along +x and
    /// shades nothing. The face's light is cos 40 degrees of the same panel's unturned light.
    /// </summary>
    [Fact]
    public void ATurnedPanelTakesTheLightOfItsOwnNormal()
    {
        static float Light(float turn) =>
            Run(
                builds: [new(Vector3.Zero)],
                blocks: [new Block(new(0.2f, -0.25f, -2.75f), new(0.05f, 0.4f, 0.3f), TurnAboutY: turn)],
                star: true
            )[0].W;
        float flat = Light(0);
        float turned = Light(40 * MathF.PI / 180);

        flat.Should().BeGreaterThan(0, "the star lights the panel");
        (turned / flat).Should().BeApproximately(MathF.Cos(40 * MathF.PI / 180), 0.02f, "{0} {1}", turned, flat);
    }

    /// <summary>
    /// A GROUP WHOSE AREA ROUNDS TO 0 (#93). The 0.5 m grid's share at a finer cell is 8 less the cell center's distance
    /// from the camera in its cells, so with the camera at z -0.7495 m the share at the panel's cells (centers at z
    /// -4.25 m, 7.001 cells away) is 0.999, and the 1 m grid keeps 0.001 of each fragment. A fragment of a mover then
    /// adds an area that rounds to 0 to the movers' group and paint that does not. A wall at rest in the far half, where
    /// the share is 0, gives the face area, so the outgoing pass sends both groups' light. The movers' place stays in
    /// the cell, so no light of the face is undefined.
    /// </summary>
    [Fact]
    public void AMoverWhoseAreaRoundsTo0KeepsItsPlaceInTheCell()
    {
        Vector4 face = Run(
            builds: [new(new(0, 0, -0.7495f), BoxY: -0.5f, BoxYBefore: -0.52f)],
            blocks: [new Block(new(0.25f, -0.5f, -4.75f), new(0.1f, 1.0f, 0.5f))],
            mover: y => new Block(new(0.25f, y, -4.25f), new(0.1f, 1.0f, 0.5f)),
            face: (OneMeterGrid, new(0.5f, -0.5f, -4.5f)),
            probe: MoversProbe
        )[0];

        face.W.Should().BeGreaterThan(0, "the panel's paint lies in the movers' group");
        new[] { face.X, face.Y, face.Z }
            .Should()
            .AllSatisfy(v => v.Should().BeInRange(0, 1, "the place lies in the cell: {0}", face));
    }

    private static float Distance(Vector3 a, Vector3 b) => Vector3.Distance(a, b);

    private static Vector3[] Place(IEnumerable<Vector4> faces) => [.. faces.Select(v => new Vector3(v.X, v.Y, v.Z))];

    /// <summary>
    /// Sets the previous place of the first <paramref name="fixedCount"/> instances of <paramref name="scene"/>: 2 cm
    /// below their place when <paramref name="moved"/>, so they are movers in this build, and their place otherwise.
    /// </summary>
    private static void SetFixedBlocksMoved(RenderSnapshot scene, int fixedCount, bool moved)
    {
        for (int i = 0; i < fixedCount; i++)
        {
            RenderInstance block = scene.Instances[i];
            block.PreviousPosition = block.Position - (moved ? new Vector3(0, 0.02f, 0) : Vector3.Zero);
            scene.Instances[i] = block;
        }
    }

    /// <summary>
    /// The values of <paramref name="probe"/> for the face under test after each build: <see cref="Wall"/> and, where a
    /// build places it, the box, or the given <paramref name="blocks"/>, all white and casting shadows. A given
    /// <paramref name="mover"/> takes the box's place, at the build's height. With <paramref name="blocksMoveFirst"/>,
    /// the fixed blocks moved 2 cm up since the build before the first one, so they are movers in that build only.
    /// </summary>
    private static Vector4[] Run(
        Build[] builds,
        Block[]? blocks = null,
        (int Level, Vector3 Point)? face = null,
        bool star = false,
        string probe = "volume_shading_probe.comp",
        Func<float, Block>? mover = null,
        bool blocksMoveFirst = false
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
            var probeOf = ScreenTraceProbe.On(renderer, probe);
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
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, block.TurnAboutY),
                    flags: RenderFlags.CastsShadow,
                    entity: entity
                );
            uint next = 1;
            foreach (Block block in blocks ?? [Wall])
                scene.Instances.Add(Of(block, next++));
            int fixedCount = scene.Instances.Count;
            var values = new List<Vector4>();
            Func<float, Block> moverAt = mover ?? Box;
            for (int b = 0; b < builds.Length; b++)
            {
                Build build = builds[b];
                scene.Instances.RemoveRange(fixedCount, scene.Instances.Count - fixedCount);
                SetFixedBlocksMoved(scene, fixedCount, moved: blocksMoveFirst && b == 0);
                if (build.BoxY is { } y)
                {
                    RenderInstance moving = Of(moverAt(y), entity: next);
                    moving.PreviousPosition = moverAt(build.BoxYBefore ?? y).Center;
                    scene.Instances.Add(moving);
                }
                scene.Camera.PreviousPosition = scene.Camera.Position;
                scene.Camera.Position = build.Camera;
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
                values.Add(
                    new VolumeFaces(probeOf.Read(), renderer.ReadVolumeGrids(), build.Camera).At(level, point, PlusX)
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
