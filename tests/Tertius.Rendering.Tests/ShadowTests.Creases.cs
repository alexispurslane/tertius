using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

// The creases where a stair's step meets its floor, under a low sun (#235).
public sealed partial class ShadowTests
{
    /// <summary>The height of the steps of the crease scene, in meters.</summary>
    private const float StepHeight = 0.4f;

    /// <summary>The depth of the steps of the crease scene from riser to back, in meters.</summary>
    private const float StepDepth = 0.6f;

    /// <summary>The width of the steps of the crease scene and of their floors, in meters.</summary>
    private const float StepWidth = 2f;

    /// <summary>The height of the floors of the crease scene, in meters, 1.5 m below the camera.</summary>
    private const float StepFloorY = -1.5f;

    /// <summary>The z of the riser of the near and of the far step of the crease scene, in meters.</summary>
    private static readonly float[] StepRisers = [-6f, -30f];

    /// <summary>The rise of each block of the block stair, in meters: the boarding stair's 3.22 m in ten steps.</summary>
    private const float StairRise = 0.322f;

    /// <summary>The depth of each block of the block stair, in meters, as the boarding stair's tread.</summary>
    private const float StairTread = 0.4f;

    /// <summary>The width of the block stair and of its floor, in meters, as the boarding stair's.</summary>
    private const float StairWidth = 1.6f;

    /// <summary>How many blocks the block stair has.</summary>
    private const int StairBlocks = 4;

    /// <summary>The z of the block stair's lowest riser, in meters.</summary>
    private const float StairFoot = -5f;

    /// <summary>The camera of the crease scene: 15 degrees down from looking along −Z.</summary>
    private static readonly Quaternion StepCamera = Gpu.PitchDown(15f * MathF.PI / 180f);

    /// <summary>
    /// A step stands on a floor 6 m in front of the camera and another 30 m in front, under a sun in front of them,
    /// <paramref name="sunAzimuthDegrees"/> round from straight in front. Each floor is as wide as its step, and ends at
    /// the step's back, so the steps' shadows fall on no surface. The sun lights the floor up to the crease at each
    /// riser's foot, the riser, and the step's top up to its nose. None of those lies behind the step, so their lit
    /// pixels must come out the same whether the steps cast or not. A sun round the side lights the riser at a slant,
    /// so the shadow filter at the riser's foot reaches across the crease to the floor in front, which lies nearer the
    /// sun than the riser's foot. Since #313 that floor drew a row of teeth along the foot of each riser of the boarding
    /// stair (#319).
    /// </summary>
    [Theory]
    [InlineData(10f, 20f)]
    [InlineData(20f, 20f)]
    [InlineData(20f, 80f)]
    [InlineData(50f, 45f)]
    [InlineData(70f, 20f)]
    public void ASunInFrontOfAStepLightsItsCreasesWithoutAcne(float sunElevationDegrees, float sunAzimuthDegrees)
    {
        VulkanRenderer renderer = Gpu.Headless(width: 640, height: 360);
        try
        {
            var kit = Kit.Create(renderer);
            Vector3 sun = StepSun(
                sunElevationDegrees: sunElevationDegrees,
                inFront: true,
                sunAzimuthDegrees: sunAzimuthDegrees
            );
            Capture reference = Gpu.RenderAndCapture(
                renderer: renderer,
                snapshot: StepsScene(kit: kit, sun: sun, stepsCast: false),
                name: $"steps-{sunElevationDegrees:F0}-{sunAzimuthDegrees:F0}-reference"
            );
            Capture image = Gpu.RenderAndCapture(
                renderer: renderer,
                snapshot: StepsScene(kit: kit, sun: sun, stepsCast: true),
                name: $"steps-{sunElevationDegrees:F0}-{sunAzimuthDegrees:F0}"
            );
            AssertLitPixelsUnchanged(reference: reference, image: image, least: 5_000, what: "the steps and floors");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The sun stands low behind the steps of the crease scene, so each step's shadow covers its floor from the riser's
    /// foot out to 2.3 m at 10 degrees up. No light passes the crease at the foot: the floor there takes less than 5%
    /// of the sun's light that it takes without the steps, at both steps. The samples lie 2 to 40 cm in front of each
    /// riser. At the far step the floor is so foreshortened that all of them fall on the pixel row whose center lies
    /// about 10 cm in front of the riser.
    /// </summary>
    [Fact]
    public void ASunBehindAStepLeavesTheCreaseAtItsFootInShadow()
    {
        const int width = 960,
            height = 540;
        VulkanRenderer renderer = Gpu.Headless(width: width, height: height);
        try
        {
            var kit = Kit.Create(renderer);
            Vector3 sun = StepSun(sunElevationDegrees: 10f, inFront: false);
            renderer.Render(StepsScene(kit: kit, sun: sun, stepsCast: false, ambient: false), 1f);
            float[] lit = renderer.ReadHdr();
            renderer.Render(StepsScene(kit: kit, sun: sun, stepsCast: true, ambient: false), 1f);
            float[] shadowed = renderer.ReadHdr();

            var shares = new List<string>();
            float worst = 0;
            foreach (float riser in StepRisers)
            foreach (float x in (float[])[-0.6f, 0f, 0.6f])
            foreach (float distance in (float[])[0.02f, 0.05f, 0.1f, 0.2f, 0.4f])
            {
                Vector2 pixel = Gpu.Project(
                    point: new(x, StepFloorY, riser + distance),
                    cameraRotation: StepCamera,
                    width: width,
                    height: height
                );
                int green = ((int)pixel.Y * width + (int)pixel.X) * 4 + 1;
                lit[green].Should().BeGreaterThan(0, "the sun lights the floor there when the steps do not cast");
                float share = shadowed[green] / lit[green];
                shares.Add($"{share:F3} at {distance} m from the riser at {riser} m, x = {x}");
                worst = MathF.Max(worst, share);
            }

            worst
                .Should()
                .BeLessThan(
                    0.05f,
                    "each step hides the sun from its floor up to its foot ({0})",
                    string.Join("; ", shares)
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The direction toward a sun <paramref name="sunElevationDegrees"/> up, <paramref name="sunAzimuthDegrees"/> round
    /// from straight in front of the steps of the crease scene when <paramref name="inFront"/>, and from straight behind
    /// them otherwise.
    /// </summary>
    private static Vector3 StepSun(float sunElevationDegrees, bool inFront, float sunAzimuthDegrees = 20f)
    {
        float elevation = sunElevationDegrees * MathF.PI / 180f,
            azimuth = sunAzimuthDegrees * MathF.PI / 180f;
        float along = (inFront ? 1f : -1f) * MathF.Cos(azimuth) * MathF.Cos(elevation);
        return new(MathF.Sin(azimuth) * MathF.Cos(elevation), MathF.Sin(elevation), along);
    }

    /// <summary>
    /// The crease scene under <paramref name="sun"/>: at each of <see cref="StepRisers"/>, a step on a floor that is as
    /// wide as the step and runs 8 m toward the camera from the step's back. The floors cast, and the steps cast when
    /// <paramref name="stepsCast"/>. Without <paramref name="ambient"/>, the sun is the only light.
    /// </summary>
    private static RenderSnapshot StepsScene(Kit kit, Vector3 sun, bool stepsCast, bool ambient = true)
    {
        RenderSnapshot snapshot = Gpu.Snapshot(sun);
        if (!ambient)
            snapshot.Ambient.Intensity = 0;
        snapshot.Camera.Rotation = StepCamera;
        snapshot.Camera.PreviousRotation = StepCamera;
        foreach (float riser in StepRisers)
        {
            float back = riser - StepDepth;
            snapshot.Instances.Add(
                Gpu.Instance(
                    mesh: kit.Box,
                    material: kit.White,
                    position: new(0, StepFloorY - 0.1f, back + 4f),
                    scale: new(StepWidth, 0.2f, 8f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            snapshot.Instances.Add(
                Gpu.Instance(
                    mesh: kit.Box,
                    material: kit.White,
                    position: new(0, StepFloorY + StepHeight / 2, riser - StepDepth / 2),
                    scale: new(StepWidth, StepHeight, StepDepth),
                    flags: stepsCast ? Caster : RenderFlags.None,
                    chainDepth: TestChains.CamerasFrame
                )
            );
        }

        return snapshot;
    }

    /// <summary>
    /// A stair built as the boarding stair is: each step a block that stands on the floor, 0.322 m lower than the one
    /// behind it and 0.4 m deep, so that each block's back face lies against the riser of the block behind it, hidden
    /// below that block's tread. The sun stands in front of the stair, <paramref name="sunAzimuthDegrees"/> round to its
    /// side, and lights every riser and tread. The floor lies only under the stair and in front of it, so the stair's
    /// shadow falls on no surface. So the lit pixels must come out the same whether the stair casts or not. The hidden
    /// back face looks away from the sun. Since #305 such a face takes no bias, and it drew a row of teeth along the foot
    /// of each riser of the boarding stair (#319).
    /// </summary>
    [Theory]
    [InlineData(10f, 20f)]
    [InlineData(20f, 45f)]
    [InlineData(30f, 70f)]
    [InlineData(45f, 30f)]
    public void ASunInFrontOfAStairOfBlocksLightsTheFootOfEachRiserWithoutAcne(
        float sunElevationDegrees,
        float sunAzimuthDegrees
    )
    {
        VulkanRenderer renderer = Gpu.Headless(width: 640, height: 360);
        try
        {
            var kit = Kit.Create(renderer);
            Vector3 sun = StepSun(
                sunElevationDegrees: sunElevationDegrees,
                inFront: true,
                sunAzimuthDegrees: sunAzimuthDegrees
            );
            string name = $"stair-blocks-{sunElevationDegrees:F0}-{sunAzimuthDegrees:F0}";
            Capture reference = Gpu.RenderAndCapture(
                renderer: renderer,
                snapshot: BlockStairScene(kit: kit, sun: sun, stairCasts: false),
                name: name + "-reference"
            );
            Capture image = Gpu.RenderAndCapture(
                renderer: renderer,
                snapshot: BlockStairScene(kit: kit, sun: sun, stairCasts: true),
                name: name
            );
            AssertLitPixelsUnchanged(reference: reference, image: image, least: 5_000, what: "the stair and its floor");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The block stair's scene under <paramref name="sun"/>: <see cref="StairBlocks"/> blocks of the boarding stair's
    /// rise and tread, the tallest at the back, whose lowest riser stands <see cref="StairFoot"/> in front of the camera.
    /// The floor runs from the stair's back 6 m toward the camera and casts. The blocks cast when
    /// <paramref name="stairCasts"/>.
    /// </summary>
    private static RenderSnapshot BlockStairScene(Kit kit, Vector3 sun, bool stairCasts)
    {
        RenderSnapshot snapshot = Gpu.Snapshot(sun);
        snapshot.Camera.Rotation = StepCamera;
        snapshot.Camera.PreviousRotation = StepCamera;
        float back = StairFoot - StairBlocks * StairTread;
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Box,
                material: kit.White,
                position: new(0, StepFloorY - 0.1f, back + 3f),
                scale: new(StairWidth, 0.2f, 6f),
                flags: Caster,
                chainDepth: TestChains.CamerasFrame
            )
        );
        for (int step = 0; step < StairBlocks; step++)
        {
            float height = (StairBlocks - step) * StairRise;
            snapshot.Instances.Add(
                Gpu.Instance(
                    mesh: kit.Box,
                    material: kit.White,
                    position: new(0, StepFloorY + height / 2, back + (step + 0.5f) * StairTread),
                    scale: new(StairWidth, height, StairTread),
                    flags: stairCasts ? Caster : RenderFlags.None,
                    chainDepth: TestChains.CamerasFrame
                )
            );
        }

        return snapshot;
    }
}
