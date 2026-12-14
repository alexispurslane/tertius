using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The sun's shadow on a large, coarse mesh under a slowly moving camera (#365): a globe of Earth's size and of
/// demo-surface's coarse mesh, whose triangles near the pole reach 156 km from the eye.
/// </summary>
public sealed partial class ShadowTests
{
    /// <summary>The globe's radius, in m: demo-surface's mesh radius, 1 m under Earth's.</summary>
    private const float GlobeRadius = 6371e3f - 1;

    private const int GlobeWidth = 320;
    private const int GlobeHeight = 180;

    /// <summary>
    /// A globe with nothing else in the scene lies under a sun 10 degrees over its pole's horizon, and the camera rises
    /// 5 mm per frame, 2 m over the globe's surface and 65 m from its pole, as demo-surface's rise camera does. The
    /// camera keeps looking at one point of the globe 8 m ahead, so its view turns by about 0.035 degrees per frame.
    /// The globe's float place, 6371 km from the eye, rounds to 0.5 m, so on the GPU the rise itself is lost and the
    /// turn is what changes. Nothing but the globe can shade the globe, and its surface there faces the sun, so no
    /// pixel of it is in shadow, and no pixel's direct light changes from one frame to the next. Before #365 the
    /// G-buffer interpolated each pixel's position across a triangle whose far vertices lay 156 km away, which put the
    /// rebuilt point up to meters off its triangle. Whole triangles fell into their own shadow, and a different set in
    /// each frame.
    /// </summary>
    [Fact]
    public void TheSunsLightOnALargeCoarseMeshStaysStillWhileTheCameraRisesSlowly()
    {
        float elevation = 10f * MathF.PI / 180;
        var sun = Vector3.Normalize(
            new(MathF.Cos(elevation) * 0.5f, MathF.Sin(elevation), -MathF.Cos(elevation) * 0.866f)
        );
        // The globe's frame has its origin at the globe's center and its pole along +Y.
        var target = new Double3(-30, GlobeRadius + 0.5, 50);
        VulkanRenderer renderer = Gpu.Headless(width: GlobeWidth, height: GlobeHeight);
        try
        {
            MeshId globe = renderer.CreateMesh(Primitives.Sphere(GlobeRadius, segments: 256, rings: 128));
            MaterialId gray = renderer.CreateMaterial(
                MaterialDesc.Color(new(x: 0.5f, y: 0.5f, z: 0.5f, w: 1), roughness: 1)
            );
            float[]? last = null;
            Quaternion lastRotation = Quaternion.Identity;
            var shadowed = new List<double>();
            var changed = new List<double>();
            for (int frame = 0; frame < 12; frame++)
            {
                var eye = new Double3(-30, GlobeRadius + 2 + 0.005 * frame, 58);
                Quaternion rotation = LookingAlong(target - eye);
                RenderSnapshot snapshot = Gpu.Snapshot(sun);
                snapshot.Ambient.Intensity = 0;
                snapshot.Time = frame * FrameStep;
                snapshot.Camera.Rotation = rotation;
                snapshot.Camera.PreviousRotation = frame == 0 ? rotation : lastRotation;
                snapshot.Camera.PreviousPosition = frame == 0 ? Vector3.Zero : new(0, -0.005f, 0);
                snapshot.Home = new() { Id = 1, Origin = eye };
                snapshot.Instances.Add(
                    Gpu.Instance(
                        mesh: globe,
                        material: gray,
                        position: (Double3.Zero - eye).ToVector3(),
                        scale: Vector3.One,
                        chainDepth: TestChains.CamerasFrame,
                        flags: RenderFlags.CastsShadow,
                        radius: GlobeRadius
                    ) with
                    {
                        PositionInHome = Double3.Zero,
                    }
                );
                renderer.Render(snapshot, 1f);
                lastRotation = rotation;
                float[] direct = renderer.ReadDirectDiffuse();
                // The lower half of the view sees only the globe, which the sun lights at almost the same cosine
                // everywhere there.
                var light = new List<float>();
                for (int y = GlobeHeight / 2; y < GlobeHeight; y++)
                for (int x = 0; x < GlobeWidth; x++)
                    light.Add(direct[(y * GlobeWidth + x) * 4 + 1]);
                float lit = light.Order().ElementAt(light.Count * 9 / 10);
                lit.Should().BeGreaterThan(0, "the sun lights the globe in frame {0}", frame);
                shadowed.Add(100.0 * light.Count(value => value < 0.5f * lit) / light.Count);
                if (last is not null)
                {
                    int moved = 0;
                    for (int i = 0; i < light.Count; i++)
                        if (MathF.Abs(light[i] - last[i]) > 0.25f * lit)
                            moved++;
                    changed.Add(100.0 * moved / light.Count);
                }

                last = [.. light];
            }

            TestReport.Write(
                $"globe under a rising camera: % of pixels in shadow per frame {string.Join(", ", shadowed.Select(share => $"{share:F2}"))}; % whose light changed by a quarter from the frame before {string.Join(", ", changed.Select(share => $"{share:F2}"))}"
            );
            shadowed
                .Should()
                .OnlyContain(share => share < 0.5, "nothing but the globe can shade the globe, which faces the sun");
            changed.Should().OnlyContain(share => share < 0.5, "a camera that turns by 0.035 degrees moves no shadow");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>A camera's rotation that looks along <paramref name="direction"/>, level, with no roll.</summary>
    private static Quaternion LookingAlong(Double3 direction)
    {
        var forward = Vector3.Normalize(direction.ToVector3());
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        var up = Vector3.Cross(right, forward);
        Matrix4x4 basis = Matrix4x4.Identity;
        basis.M11 = right.X;
        basis.M12 = right.Y;
        basis.M13 = right.Z;
        basis.M21 = up.X;
        basis.M22 = up.Y;
        basis.M23 = up.Z;
        basis.M31 = -forward.X;
        basis.M32 = -forward.Y;
        basis.M33 = -forward.Z;
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(basis));
    }
}
