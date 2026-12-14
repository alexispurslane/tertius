using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

// The width of a shadow's edge follows the light's disc (#325): sharp where the caster meets its receiver, wider with the
// gap between them.
public sealed partial class ShadowTests
{
    /// <summary>
    /// A wall 3 m tall stands on the ground under a sun 35 degrees high, of angular radius 0.012 rad. Its shadow's side
    /// edge runs away from the wall's foot. At a distance d from the foot along the shadow, the wall's edge that casts it
    /// lies t = d / cos 35° from the ground, and a disc light blurs the edge over a band of half width r = t tan α across
    /// it. A disc's share behind a straight edge rises from 10% to 90% over 1.374 r. So the edge is under a pixel wide at
    /// 0.15 m from the foot, and 4.0 cm wide at 2 m: there the measured width lies within a factor of 1.5 of that, and it
    /// is at least twice the width at the foot. On main 1a07c1736 the cascades blurred the edge by their filter's width
    /// near the foot too.
    /// </summary>
    [Fact]
    public void AShadowsEdgeIsSharpAtTheCastersFootAndWidensWithTheGapAsTheSunsDiscMakesIt()
    {
        const int width = 1280,
            height = 720;
        const float alpha = 0.012f,
            elevation = 35f * MathF.PI / 180f,
            ground = -2.5f,
            edgeZ = -2f,
            wallFoot = 1.9f;
        VulkanRenderer renderer = Gpu.Headless(width: width, height: height);
        try
        {
            var kit = Kit.Create(renderer);
            // The sun lies toward +x, so the wall's shadow falls toward −x, along the ground, with its side edge at z = edgeZ.
            var sun = new Vector3(MathF.Cos(elevation), MathF.Sin(elevation), 0f);
            RenderSnapshot snapshot = Gpu.Snapshot(sun);
            snapshot.Lights[0] = Gpu.StarLight(
                direction: sun,
                irradiance: 3f,
                angularRadius: alpha,
                color: Gpu.StarColor,
                chainDepth: TestChains.Root
            );
            var target = new Vector3(0.8f, ground, edgeZ);
            Quaternion camera = Gpu.PitchDown(MathF.Atan2(-ground, -target.Z));
            snapshot.Camera.Rotation = camera;
            snapshot.Camera.PreviousRotation = camera;
            snapshot.Instances.Add(
                Gpu.Instance(
                    mesh: kit.Box,
                    material: kit.White,
                    position: new(0f, ground - 0.5f, -4f),
                    scale: new(14f, 1f, 14f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            // The wall: 0.2 m thick along x, 3 m tall, 1.6 m wide along z, its near side face at z = edgeZ.
            snapshot.Instances.Add(
                Gpu.Instance(
                    mesh: kit.Box,
                    material: kit.White,
                    position: new(wallFoot + 0.1f, ground + 1.5f, edgeZ - 0.8f),
                    scale: new(0.2f, 3f, 1.6f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            Capture image = Gpu.RenderAndCapture(renderer: renderer, snapshot: snapshot, name: "penumbra-wall");

            float Width(float d)
            {
                // The luminance along z across the edge, at the place d m from the wall's foot along the shadow, from
                // the four pixels around each point's projection.
                float Luma(float s)
                {
                    Vector2 p = Gpu.Project(
                        point: new(wallFoot - d, ground, edgeZ + s),
                        cameraRotation: camera,
                        width: width,
                        height: height
                    );
                    float x = p.X - 0.5f,
                        y = p.Y - 0.5f;
                    int x0 = (int)MathF.Floor(x),
                        y0 = (int)MathF.Floor(y);
                    float fx = x - x0,
                        fy = y - y0;
                    return (1 - fy) * ((1 - fx) * image.Luma(x0, y0) + fx * image.Luma(x0 + 1, y0))
                        + fy * ((1 - fx) * image.Luma(x0, y0 + 1) + fx * image.Luma(x0 + 1, y0 + 1));
                }

                const float step = 0.001f,
                    reach = 0.2f;
                float shadow = Enumerable.Range(0, 30).Average(i => Luma(-reach + i * step));
                float lit = Enumerable.Range(0, 30).Average(i => Luma(reach - i * step));
                lit.Should().BeGreaterThan(2f * shadow, "the lit ground is far brighter than the shadow at {0} m", d);
                float Crossing(float share)
                {
                    float level = shadow + share * (lit - shadow);
                    float last = Luma(-reach);
                    for (float s = -reach + step; s <= reach; s += step)
                    {
                        float now = Luma(s);
                        if (last < level && now >= level)
                            return s - step + step * (level - last) / (now - last);
                        last = now;
                    }
                    throw new InvalidOperationException($"no crossing of {share} at {d} m");
                }
                return Crossing(0.9f) - Crossing(0.1f);
            }

            const float nearD = 0.15f,
                farD = 2f;
            float near = Width(nearD),
                far = Width(farD);
            float physics = 1.374f * farD / MathF.Cos(elevation) * MathF.Tan(alpha);
            // One render pixel's width along z on the ground at the near place.
            float pixel =
                2f
                * MathF.Tan(Gpu.Fov / 2f)
                / height
                * new Vector3(wallFoot - nearD, ground, edgeZ).Length()
                / MathF.Sin(MathF.Atan2(-ground, -edgeZ));
            near.Should()
                .BeLessThanOrEqualTo(
                    3f * pixel,
                    "the edge is sharp at the wall's foot, where the sun's penumbra is under a pixel (far {0:F4} m)",
                    far
                );
            far.Should()
                .BeInRange(
                    physics / 1.5f,
                    physics * 1.5f,
                    "a disc of {0} rad blurs the edge 2 m from the foot over {1:F4} m (near {2:F4} m)",
                    alpha,
                    physics,
                    near
                );
            far.Should().BeGreaterThanOrEqualTo(2f * near, "the edge widens with the gap to its caster");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
