using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The sun's far cascades redraw on alternate frames (#282), the CPU side: which layers a frame holds, and where a held
/// layer's matrix maps the world. No GPU needed. Each frame is prepared by the batcher and then committed, as the renderer
/// commits a submitted frame. The camera looks down −Z, and the sun stands still unless a test turns it.
/// </summary>
public sealed class HeldCascadeTests
{
    private const int Cascade2 = 1 << 2;
    private const int Cascade3 = 1 << 3;
    private static readonly Vector3 Sun = Vector3.Normalize(new(0.4f, 0.8f, -0.3f));

    /// <summary>One batcher, its scene and the renderer's frame history, which prepare and commit frames in turn.</summary>
    private sealed class Run
    {
        private readonly SceneBatcher batcher = Batchers.WithCascadedLights(1);
        private readonly FrameHistory history = new(StillRule.Window);

        public PreparedScene Scene { get; } = new();

        /// <summary>
        /// Prepares the frame of <paramref name="tick"/>, seen from <paramref name="eye"/> in reference frame
        /// <paramref name="frameId"/> under a root of id 0, after <paramref name="cuts"/> camera cuts, and commits it.
        /// Unless <paramref name="drawn"/>, the shadow pass draws no map in it, as it does without a caster. Unless
        /// <paramref name="submitted"/>, the frame throws after the batch, and the renderer commits nothing.
        /// </summary>
        public PreparedScene Frame(
            long tick,
            long frameId = 1,
            long cuts = 0,
            Double3 eye = default,
            Quaternion? rotation = null,
            float? verticalFov = null,
            PointRenderLight? star = null,
            bool drawn = true,
            bool submitted = true
        )
        {
            RenderSnapshot snapshot = Gpu.Snapshot(Sun);
            if (star is { } light)
                snapshot.Lights[0] = light;
            snapshot.Tick = tick;
            snapshot.CameraCuts = cuts;
            TestChains.Of(snapshot, (frameId, Quaternion.Identity), (0, Quaternion.Identity));
            snapshot.OriginInFrame = eye;
            snapshot.Camera.Rotation = rotation ?? Quaternion.Identity;
            snapshot.Camera.PreviousRotation = snapshot.Camera.Rotation;
            if (verticalFov is { } fov)
                snapshot.Camera.VerticalFov = fov;
            Silk.NET.Vulkan.Extent2D size = new(1600, 900);
            FrameHistory.PendingFrame frame = history.Begin(
                step: FrameHistoryTesting.FilmStep,
                draw: 0,
                snapshot: snapshot,
                outputSize: size,
                renderSize: size
            );
            batcher.Prepare(
                snapshot: snapshot,
                alpha: 1f,
                highestStops: Batchers.HighestStops,
                meshes: [],
                materials: MaterialSlots.Of(1),
                models: [],
                environment: new WithoutMap(),
                region: DeformRegion.None,
                frame: frame,
                scene: Scene
            );
            Scene.CascadeSetCount.Should().Be(1, "the sun casts shadows");
            if (!submitted)
                return Scene;
            if (!drawn)
                Scene.CascadeSetCount = 0;
            history.Drew(frame);
            batcher.Cascades.Drew(Scene);
            batcher.Cascades.AssertInvariants();
            return Scene;
        }
    }

    [Fact]
    public void TheFarCascadesAreHeldOnAlternateFramesOneAtATime()
    {
        var run = new Run();
        run.Frame(tick: 1).HeldCascades.Should().Be(0, "the first frame has no layer to hold");
        int last = 0;
        for (long tick = 2; tick <= 9; tick++)
        {
            int held = run.Frame(tick: tick).HeldCascades;
            held.Should()
                .BeOneOf([Cascade2, Cascade3], "on tick {0} one far cascade is held and the others are drawn", tick);
            held.Should().NotBe(last, "on tick {0} the far cascade that the frame before held is drawn", tick);
            last = held;
        }
    }

    [Fact]
    public void AHeldCascadeMapsPointsFixedInTheFrameWhereTheFrameThatDrewItDid()
    {
        // The matrices take positions relative to the eye. The eye walks a few centimeters a frame, so a matrix kept as
        // it was would move every shadow of the held layer by the eye's step.
        var run = new Run();
        static Double3 Eye(long tick) => new(0.031 * tick, 0.004 * tick, -0.027 * tick);
        Double3[] points = [new(37.1, -3.2, -120.4), new(-80.6, -1.5, -201.3), new(300.2, -2, -900.7)];
        var drawn = new (ShadowCascade Cascade, Double3 Eye, Vector3 Offset)[ShadowCascades.Count];
        int holds = 0;
        for (long tick = 1; tick <= 8; tick++)
        {
            PreparedScene scene = run.Frame(tick: tick, eye: Eye(tick));
            for (int c = 2; c < ShadowCascades.Count; c++)
            {
                ShadowCascade cascade = scene.CascadeSets[0][c];
                if ((scene.HeldCascades & (1 << c)) == 0)
                {
                    drawn[c] = (cascade, Eye(tick), scene.Camera.Offset);
                    continue;
                }

                holds++;
                foreach (Double3 point in points)
                {
                    Vector4 now = Clip(cascade: cascade, point: point, eye: Eye(tick), offset: scene.Camera.Offset);
                    Vector4 then = Clip(
                        cascade: drawn[c].Cascade,
                        point: point,
                        eye: drawn[c].Eye,
                        offset: drawn[c].Offset
                    );
                    float texels =
                        0.5f * ShadowMap.DefaultSize * MathF.Max(MathF.Abs(now.X - then.X), MathF.Abs(now.Y - then.Y));
                    texels
                        .Should()
                        .BeLessThan(0.01f, "tick {0}: cascade {1} holds the point where it drew it", tick, c);
                    now.Z.Should()
                        .BeApproximately(then.Z, 1e-5f, "tick {0}: cascade {1} keeps the point's depth", tick, c);
                }
            }
        }

        holds.Should().BeGreaterThanOrEqualTo(6, "every frame after the first holds a far cascade");
    }

    [Fact]
    public void AFarCascadeIsDrawnAgainWhenTheViewTurnsOutOfItsHeldBox()
    {
        // One degree a frame moves the second cascade's slice by about 1.7 m, five of its texels, and the third's by
        // about 19 m, eight of its texels: beyond the clearance that the shadow filter needs at the edge of a held box.
        var run = new Run();
        for (long tick = 1; tick <= 6; tick++)
            run.Frame(tick: tick, rotation: Quaternion.CreateFromYawPitchRoll(0.01745f * tick, 0f, 0f))
                .HeldCascades.Should()
                .Be(0, "on tick {0} the view's slices left the boxes of the frame before", tick);
    }

    [Fact]
    public void EveryHeldCascadeHoldsTheViewsSliceWithTheClearanceOfTheShadowFilter()
    {
        // The eye walks and turns by random steps, some small enough for a hold and some too large. A held box must
        // cover what a fresh fit covers: the bounding sphere of the cascade's slice of the view, with the filter's reach
        // and the normal offset inside the map. Only the held matrix says where the layer's texels lie, so the oracle
        // reads the slice through it and through nothing else that the hold carried.
        var random = new Random(282);
        var run = new Run();
        Double3 eye = default;
        float yaw = 0f;
        int holds = 0,
            draws = 0;
        for (long tick = 1; tick <= 300; tick++)
        {
            (Double3 move, float turn) = RandomStep(random);
            eye += move;
            yaw += turn;
            PreparedScene scene = run.Frame(
                tick: tick,
                eye: eye,
                rotation: Quaternion.CreateFromYawPitchRoll(yaw, -0.1f, 0f)
            );
            for (int c = 2; c < ShadowCascades.Count; c++)
            {
                if ((scene.HeldCascades & (1 << c)) == 0)
                {
                    draws++;
                    continue;
                }

                holds++;
                AssertHeldLayerCoversTheSlice(scene: scene, cascade: c, tick: tick);
            }
        }

        holds.Should().BeGreaterThan(40, "small steps keep the boxes");
        draws.Should().BeGreaterThan(300, "large steps leave them");
    }

    /// <summary>
    /// One random step of the eye: a move of none to several texels of the second cascade, or one that leaves every
    /// box, and a turn of none, a small one or a large one.
    /// </summary>
    private static (Double3 Move, float Turn) RandomStep(Random random)
    {
        double step = random.Next(4) switch
        {
            0 => 0,
            1 => 0.05,
            2 => 0.5,
            _ => 1.5,
        };
        Double3 move =
            new Double3(random.NextDouble() - 0.5, 0.1 * (random.NextDouble() - 0.5), random.NextDouble() - 0.5) * step;
        float turn =
            random.Next(3) switch
            {
                0 => 0f,
                1 => 0.0005f,
                _ => 0.01f,
            } * (random.Next(2) * 2 - 1);
        return (move, turn);
    }

    /// <summary>
    /// Checks that the held layer of <paramref name="cascade"/> covers the bounding sphere of the cascade's slice of
    /// the view, read through the held matrix alone, with the filter's reach and the cascades' normal offset inside
    /// the map.
    /// </summary>
    private static void AssertHeldLayerCoversTheSlice(PreparedScene scene, int cascade, long tick)
    {
        // The clearance in clip units: a texel is 2 / size of the clip square.
        const float clearance =
            (ShadowBias.FilterClearanceTexels + ShadowBias.CascadeNormalOffsetTexels) * 2f / ShadowMap.DefaultSize;
        Matrix4x4 m = scene.CascadeSets[0][cascade].ViewProjection;
        (float centerDepth, float radius) = ShadowCascades.BoundingSphere(
            near: ShadowCascades.BlendStart(cascade - 1),
            far: ShadowCascades.Split(cascade),
            tanHalfX: scene.Camera.TanHalfX,
            tanHalfY: scene.Camera.TanHalfY
        );
        // The map is orthographic, so the sphere spans its center's clip position ± its radius times the clip scale of
        // each axis.
        var center = Vector4.Transform(new Vector4(scene.Camera.Forward * centerDepth, 1f), m);
        float acrossX = MathF.Abs(center.X) + radius * new Vector3(m.M11, m.M21, m.M31).Length();
        float acrossY = MathF.Abs(center.Y) + radius * new Vector3(m.M12, m.M22, m.M32).Length();
        float along = radius * new Vector3(m.M13, m.M23, m.M33).Length();
        MathF
            .Max(acrossX, acrossY)
            .Should()
            .BeLessThanOrEqualTo(
                1f - clearance + 1e-5f,
                "tick {0}: the held layer of cascade {1} covers the slice across the light",
                tick,
                cascade
            );
        (center.Z - along).Should().BeGreaterThanOrEqualTo(-1e-5f, "tick {0}: cascade {1}, far face", tick, cascade);
        (center.Z + along)
            .Should()
            .BeLessThanOrEqualTo(1f + 1e-5f, "tick {0}: cascade {1}, light's face", tick, cascade);
    }

    [Fact]
    public void NothingIsHeldOnTheFrameAfterAChangeOfReferenceFrameLightOrLens()
    {
        var run = new Run();
        PointRenderLight sun = Gpu.Star(Gpu.Snapshot(Sun));
        PointRenderLight otherSun = sun with { EntityIndex = sun.EntityIndex + 1 };
        float fov = Gpu.Snapshot(Sun).Camera.VerticalFov;
        run.Frame(tick: 1);
        run.Frame(tick: 2).HeldCascades.Should().NotBe(0);

        run.Frame(tick: 3, frameId: 2).HeldCascades.Should().Be(0, "the eye stepped into another reference frame");
        run.Frame(tick: 4, frameId: 2).HeldCascades.Should().NotBe(0);

        run.Frame(tick: 5, frameId: 2, star: otherSun).HeldCascades.Should().Be(0, "another light holds the set");
        run.Frame(tick: 6, frameId: 2, star: otherSun).HeldCascades.Should().NotBe(0);

        run.Frame(tick: 7, frameId: 2, star: otherSun, verticalFov: fov * 0.9f)
            .HeldCascades.Should()
            .Be(0, "a narrower lens fits smaller texels, which the held maps do not have");
        run.Frame(tick: 8, frameId: 2, star: otherSun, verticalFov: fov * 0.9f).HeldCascades.Should().NotBe(0);

        run.Frame(tick: 9, frameId: 2, star: otherSun, verticalFov: fov * 0.9f, drawn: false);
        run.Frame(tick: 10, frameId: 2, star: otherSun, verticalFov: fov * 0.9f)
            .HeldCascades.Should()
            .Be(0, "the frame before drew no map, so no layer holds what its matrix says");
    }

    [Fact]
    public void NothingIsHeldOnTheFrameOfACameraCut()
    {
        // A cut resets every history (FrameHistory.PendingFrame.Reset). The eye stays where it was, so only the cut
        // tells the maps that the world they drew may be another one.
        var run = new Run();
        run.Frame(tick: 1);
        run.Frame(tick: 2).HeldCascades.Should().NotBe(0);
        run.Frame(tick: 3, cuts: 1).HeldCascades.Should().Be(0, "the camera cut");
        run.Frame(tick: 4, cuts: 1).HeldCascades.Should().NotBe(0, "the frame after the cut continues it");
    }

    [Fact]
    public void AFrameThatThrewBeforeItsSubmissionChangesNoHold()
    {
        var run = new Run();
        run.Frame(tick: 1);
        int heldByTheThrownFrame = run.Frame(tick: 2, submitted: false).HeldCascades;
        heldByTheThrownFrame.Should().BeOneOf(Cascade2, Cascade3);
        run.Frame(tick: 3)
            .HeldCascades.Should()
            .Be(heldByTheThrownFrame, "the shadow map still holds what tick 1 drew, so tick 3 holds what tick 2 held");
    }

    [Fact]
    public void AHeldCascadeKeepsTheLightDirectionOfItsDraw()
    {
        // The sun turns a little every frame, as on the deck of the turning station. A held layer's depth was drawn along
        // the light of its frame, so its matrix stays along that light: lookups and depths agree.
        var run = new Run();
        var drawn = new Matrix4x4[ShadowCascades.Count];
        int holds = 0;
        for (long tick = 1; tick <= 6; tick++)
        {
            float angle = 0.0004f * tick;
            var direction = Vector3.Transform(Sun, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle));
            PointRenderLight star = Gpu.Star(Gpu.Snapshot(direction));
            PreparedScene scene = run.Frame(tick: tick, star: star);
            for (int c = 2; c < ShadowCascades.Count; c++)
                if ((scene.HeldCascades & (1 << c)) == 0)
                    drawn[c] = scene.CascadeSets[0][c].ViewProjection;
                else
                {
                    holds++;
                    scene
                        .CascadeSets[0][c]
                        .ViewProjection.Should()
                        .Be(drawn[c], "tick {0}: cascade {1} is held", tick, c);
                }
        }

        holds.Should().BeGreaterThanOrEqualTo(4);
    }

    [Fact]
    public void AHeldCascadeTakesTheCastersOfItsOwnBoxWhenTheLightSpaceTurns()
    {
        // Near the zenith LightBasis.FromDirection takes another reference axis, so the sun's light space turns about the
        // light by about 143° between two frames while the sun moves by less than half a degree. The shadow pass must
        // cull the casters of a held layer in the light space that drew it.
        static Vector3 SunAt(float up)
        {
            float across = MathF.Sqrt(1 - up * up);
            return new(0.8f * across, up, -0.6f * across);
        }

        Vector3[] suns = [SunAt(0.9895f), SunAt(0.9905f), SunAt(0.9895f)];
        var run = new Run();
        var drawn = new (ShadowCascade Box, LightBasis Basis)[ShadowCascades.Count];
        int checks = 0;
        for (int tick = 1; tick <= suns.Length; tick++)
        {
            PreparedScene scene = run.Frame(tick: tick, star: Gpu.Star(Gpu.Snapshot(suns[tick - 1])));
            for (int c = HeldCascades.FirstFar; c < ShadowCascades.Count; c++)
            {
                if ((scene.HeldCascades & (1 << c)) == 0)
                {
                    drawn[c] = (scene.CascadeSets[0][c], LightBasis.FromDirection(suns[tick - 1]));
                    continue;
                }

                (ShadowCascade box, LightBasis basis) = drawn[c];
                int inBox = 0;
                foreach (float depth in (float[])[150, 300, 600, 1000, 1500])
                foreach (float side in (float[])[-200, 0, 200])
                {
                    // In reach of the maps, and well inside the held box in the light space that drew it.
                    var position = new Vector3(side, -2, -depth);
                    Vector3 inLight = basis.ToLight(position) - box.Center;
                    if (
                        position.Length() > 0.95f * ShadowCascades.Distance
                        || MathF.Max(MathF.Abs(inLight.X), MathF.Abs(inLight.Y)) > 0.8f * box.HalfExtent
                        || MathF.Abs(inLight.Z) > 0.8f * box.DepthHalfRange
                    )
                        continue;
                    inBox++;
                    (ShadowPass.CascadeMask(scene, Caster(position)) & (1 << c))
                        .Should()
                        .NotBe(
                            0,
                            "tick {0}: held cascade {1} takes the caster at {2} inside its box",
                            tick,
                            c,
                            position
                        );
                }

                inBox.Should().BeGreaterThan(0, "tick {0}: some casters lie inside held cascade {1}", tick, c);
                checks++;
            }
        }

        checks.Should().Be(2, "ticks 2 and 3 each hold one far cascade");
    }

    /// <summary>A shadow caster of radius 0.5 m at <paramref name="position"/>, camera-relative.</summary>
    private static PreparedInstance Caster(Vector3 position) =>
        new()
        {
            Flags = RenderFlags.Visible | RenderFlags.CastsShadow,
            Position = position,
            Rotation = Quaternion.Identity,
            Scale = new(0.5f),
            Radius = 0.5f,
            Distance = position.Length(),
        };

    /// <summary>
    /// The clip position, in <paramref name="cascade"/>, of a point given in the coordinates of the camera's frame, seen
    /// from <paramref name="eye"/> with the camera <paramref name="offset"/> from the render origin.
    /// </summary>
    private static Vector4 Clip(in ShadowCascade cascade, Double3 point, Double3 eye, Vector3 offset) =>
        Vector4.Transform(new Vector4((point - eye).ToVector3() - offset, 1f), cascade.ViewProjection);
}
