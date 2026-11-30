using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The map's diffuse light on a wall while the camera walks, against a still at the same place (#74). The near map, the
/// map of the camera's own frame, draws 3 of every 4 faces, so its turn is 8 draws in a chain of four maps, and its easing
/// spans that turn. A still's first draw refreshes every face, so a still at each place of the walk gives that place's
/// settled light.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class EnvironmentWalkTests
{
    private const int Width = 160;
    private const int Height = 90;

    /// <summary>
    /// The draws of the walk: 9 turns of the near map, 8 draws each, so the lag reaches its steady size. Before the near
    /// map's share, a turn of every map was 24 draws, and the walk was three of them.
    /// </summary>
    private const int WalkDraws = 72;

    /// <summary>The walk's step along −Z per draw, in m: 1.5 m/s at 60 draws per second.</summary>
    private const float StepPerDraw = 0.025f;

    /// <summary>
    /// The lag that a walking frame may show, in draws of the walk: its light must be the settled light of a place that the
    /// eye passed in this many draws, within <see cref="RoundingLevels"/>. The easing spans one turn of the near map, 8
    /// draws, so the walking frame shows about the light of 8 draws back: 8.4 draws at the build of #74, against 21.7 draws
    /// when the near map took its turn evenly with the far maps (24 draws). The bound is that turn and two draws, the far
    /// draws of one turn. It keeps the gain that the whole corridor walk of the demo measured on the research line
    /// research/issue-74-k: the left wall's mean error against the settled light fell from 11.08 to 3.65 levels.
    /// </summary>
    private const int AllowedLagDraws = 10;

    /// <summary>
    /// The first draw of the walk whose settled light the test measures: 6 turns of the near map, well past the 10 draws
    /// of <see cref="AllowedLagDraws"/>.
    /// </summary>
    private const int SettledFrom = 48;

    /// <summary>The rounding of an 8-bit mean over a uniform wall, which can move a value by up to a level.</summary>
    private const float RoundingLevels = 1f;

    /// <summary>The turn of the open end about the corridor's axis, in radians: 30°.</summary>
    private const float OpeningTurn = MathF.PI / 6;

    /// <summary>The radiance of the corridor's open end, which is the only source of light in the scene.</summary>
    private const float OpeningRadiance = 40f;

    [Fact]
    public void AWalkingFrameShowsTheWallLightOfAStillAtTheSamePlace()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            environmentMap: SceneEnvironmentMap.Default,
            warmUpFrames: 0,
            outputDither: false
        );
        try
        {
            var corridor = new Corridor(renderer);
            Vector2 leftWall = Gpu.Project(point: new(-1f, 0f, -2f), width: Width, height: Height);
            float[] walk = new float[WalkDraws + 1];
            double time = 0;
            for (int draw = 0; draw <= WalkDraws; draw++)
            {
                time += 1.0 / 60;
                Capture frame = Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: corridor.At(eyeZ: -StepPerDraw * draw, time: time),
                    name: $"walk {draw}"
                );
                walk[draw] = Levels(frame, leftWall);
            }

            // A step of 0 makes each of these a still, whose first draw captures every face at the eye: the settled light
            // of the walk's places, from the draw at which the walk's lag has reached its steady size.
            float[] settled = new float[WalkDraws + 1];
            for (int draw = SettledFrom; draw <= WalkDraws; draw++)
                settled[draw] = Levels(
                    Gpu.RenderAndCapture(
                        renderer: renderer,
                        snapshot: corridor.At(eyeZ: -StepPerDraw * draw, time: time),
                        name: $"still at draw {draw} of the walk"
                    ),
                    leftWall
                );

            float[] recent = settled[(WalkDraws - AllowedLagDraws)..];
            float lowest = recent.Min() - RoundingLevels;
            float highest = recent.Max() + RoundingLevels;
            TestContext.Current.TestOutputHelper!.WriteLine(
                $"left wall: walk {walk[^1]:F2} levels, still at the same place {settled[^1]:F2}, "
                    + $"walk minus still {walk[^1] - settled[^1]:+0.00;-0.00}; the walk's change {walk[^1] - walk[0]:F2}; "
                    + $"the walking frame's light is settled at draw {SettledDrawOf(settled, walk[^1]):F1} of {WalkDraws}; "
                    + $"largest step of the walk from draw {SettledFrom} {LargestStep(walk.AsSpan(SettledFrom)):F2} levels"
            );

            (settled[^1] - walk[0])
                .Should()
                .BeGreaterThan(20, "the walk must change the settled light enough to show a lag");
            walk[^1]
                .Should()
                .BeInRange(
                    lowest,
                    highest,
                    "the walking frame must show the light of a place that the eye passed in the last {0} draws",
                    AllowedLagDraws
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The draw of the walk, with a fraction, whose settled light <paramref name="settled"/> last rises to
    /// <paramref name="light"/> before the walk's end: the place whose light the walking frame shows. The settled light rises
    /// along the walk.
    /// </summary>
    private static float SettledDrawOf(float[] settled, float light)
    {
        for (int draw = WalkDraws; draw > SettledFrom; draw--)
            if (settled[draw - 1] <= light && light <= settled[draw])
                return draw - 1 + (light - settled[draw - 1]) / Math.Max(settled[draw] - settled[draw - 1], 1e-6f);
        return light > settled[WalkDraws] ? WalkDraws : SettledFrom;
    }

    private static float LargestStep(ReadOnlySpan<float> levels)
    {
        float largest = 0;
        for (int i = 1; i < levels.Length; i++)
            largest = Math.Max(largest, Math.Abs(levels[i] - levels[i - 1]));
        return largest;
    }

    /// <summary>The mean luma of the 7 × 7 pixels around <paramref name="pixel"/>, in 8-bit levels.</summary>
    private static float Levels(Capture frame, Vector2 pixel) => 255 * frame.MeanLuma(pixel, radius: 3);

    /// <summary>
    /// A corridor 2 m wide and 2 m high along −Z, from z = 2 m to its open end at z = −6 m, in the camera's frame, under a
    /// chain of four frames as in the shuttle, so the near map's turn is 8 draws and the far maps' turn 72. The walls are
    /// matte and reflect no specular light, so the map's diffuse light is all that lights them. The open end is a square
    /// that glows.
    /// </summary>
    private sealed class Corridor(VulkanRenderer renderer)
    {
        private readonly MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
        private readonly MaterialId wall = renderer.CreateMaterial(
            MaterialDesc.Color(Vector4.One, roughness: 1f) with
            {
                Reflectance = 0,
            }
        );
        private readonly MaterialId opening = EnvironmentScenes.Emissive(renderer, new Vector3(OpeningRadiance));

        /// <summary>The corridor seen from the eye at <paramref name="eyeZ"/> m on its axis, looking down −Z.</summary>
        public RenderSnapshot At(float eyeZ, double time)
        {
            RenderSnapshot snapshot = EnvironmentScenes.Dark();
            TestChains.Of(
                snapshot,
                (3, Quaternion.Identity),
                (2, Quaternion.Identity),
                (1, Quaternion.Identity),
                (0, Quaternion.Identity)
            );
            snapshot.Time = time;
            snapshot.OriginInFrame = new(0, 0, eyeZ);
            var eye = new Vector3(0, 0, eyeZ);
            for (float z = 1f; z > -6f; z -= 2f)
            {
                Add(snapshot: snapshot, material: wall, center: new Vector3(-1, 0, z) - eye, normal: Vector3.UnitX);
                Add(snapshot: snapshot, material: wall, center: new Vector3(1, 0, z) - eye, normal: -Vector3.UnitX);
                Add(snapshot: snapshot, material: wall, center: new Vector3(0, -1, z) - eye, normal: Vector3.UnitY);
                Add(snapshot: snapshot, material: wall, center: new Vector3(0, 1, z) - eye, normal: -Vector3.UnitY);
            }

            // Turned about the corridor's axis, so that its edges cross the faces' texel centers one at a time. Square to
            // the faces, a whole row of texels would cross at once and step the settled light.
            snapshot.Instances.Add(
                Gpu.Instance(
                    mesh: plane,
                    material: opening,
                    position: new Vector3(0, 0, -6) - eye,
                    scale: Vector3.One,
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitZ, OpeningTurn)
                        * EnvironmentScenes.FrontToward(Vector3.UnitZ),
                    chainDepth: TestChains.CamerasFrame
                )
            );
            return snapshot;
        }

        private void Add(RenderSnapshot snapshot, MaterialId material, Vector3 center, Vector3 normal) =>
            snapshot.Instances.Add(
                EnvironmentScenes.Facing(
                    plane: plane,
                    material: material,
                    center: center,
                    normal: normal,
                    halfSize: 1f,
                    chainDepth: TestChains.CamerasFrame
                )
            );
    }
}
