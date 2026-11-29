using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The map's diffuse light on a wall while the camera walks, against a still at the same place (#74). The near map is
/// captured at the eye, so a walking frame must show the light of the place where the eye is.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class EnvironmentWalkTests
{
    private const int Width = 160;
    private const int Height = 90;

    /// <summary>The draws of the walk: more than two turns of the faces of four maps, so the lag reaches its steady size.</summary>
    private const int WalkDraws = 72;

    /// <summary>The walk's step along −Z per draw, in m: 1.5 m/s at 60 draws per second.</summary>
    private const float StepPerDraw = 0.025f;

    /// <summary>
    /// The lag that a walking frame may show, in draws of the walk: the walking frame's light must lie within the change
    /// that this many draws of the walk make in the settled light.
    /// </summary>
    private const int AllowedLagDraws = 4;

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

            // A step of 0 makes each of these a still, whose first draw captures every face at the eye.
            float held = Levels(
                Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: corridor.At(eyeZ: -StepPerDraw * WalkDraws, time: time),
                    name: "still at the walk's end"
                ),
                leftWall
            );
            float heldBefore = Levels(
                Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: corridor.At(eyeZ: -StepPerDraw * (WalkDraws - AllowedLagDraws), time: time),
                    name: $"still {AllowedLagDraws} draws before the walk's end"
                ),
                leftWall
            );

            float lag = walk[^1] - held;
            float allowed = Math.Abs(held - heldBefore);
            float perDraw = allowed / AllowedLagDraws;
            float largestStep = walk.Skip(WalkDraws / 2).Zip(walk.Skip(WalkDraws / 2 + 1), (a, b) => Math.Abs(b - a)).Max();
            TestContext.Current.TestOutputHelper!.WriteLine(
                $"left wall: walk {walk[^1]:F2}, still {held:F2}, walk minus still {lag:F2} levels; "
                    + $"still {AllowedLagDraws} draws back {heldBefore:F2}, settled change {perDraw:F3} levels per draw, "
                    + $"lag {(perDraw > 0 ? lag / perDraw : float.NaN):F1} draws; "
                    + $"largest step of the walk's second half {largestStep:F2} levels"
            );

            allowed.Should().BeGreaterThan(2, "the walk must change the settled light enough to measure a lag");
            Math.Abs(lag)
                .Should()
                .BeLessThanOrEqualTo(
                    allowed,
                    "the walking frame's wall light may trail the eye by at most {0} draws",
                    AllowedLagDraws
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The mean luma of the 7 × 7 pixels around <paramref name="pixel"/>, in 8-bit levels.</summary>
    private static float Levels(Capture frame, Vector2 pixel) => 255 * frame.MeanLuma(pixel, radius: 3);

    /// <summary>
    /// A corridor 2 m wide and 2 m high along −Z, from z = 2 m to its open end at z = −6 m, in the camera's frame, under a
    /// chain of four frames as in the shuttle, so a turn of the faces is 24 draws. The walls are matte and reflect no
    /// specular light, so the map's diffuse light is all that lights them. The open end is a square that glows.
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

            Add(snapshot: snapshot, material: opening, center: new Vector3(0, 0, -6) - eye, normal: Vector3.UnitZ);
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
