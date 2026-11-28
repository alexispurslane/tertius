using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The light that a surface reads from the directional light volume where its cell face holds surface (issue #49): a
/// cell face with surface takes no light from the cells of its own layer, so a thin wall's unlit face stays dark, and
/// the light that crosses the face keeps the sweep's own position, so a receiver gets the irradiance that arithmetic
/// gives. The scenes are those of docs/research/surface-light-self-occlusion/README.md, in cells of width c. The
/// camera is at the origin. Each scene has no ambient light and no environment, and its surfaces have no specular
/// reflectance, so a white receiver's HDR value is its irradiance divided by π.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class VolumeSurfaceReadTests
{
    private const int Size = 64;

    // The orange star of the thin-wall scenes, the irradiance it gives per unit of its color, and the wall's reflectance.
    private static readonly Vector3 Orange = new(1, 0.4f, 0);
    private const float StarIrradiance = 3;
    private const float WallReflectance = 0.8f;

    // The red radiance of the lit face of the thin wall: a Lambertian face of reflectance ρ under irradiance E sends ρ E / π.
    private static readonly float LitFaceRed = WallReflectance * StarIrradiance / MathF.PI;

    private static VulkanRenderer CreateVolumeRenderer() =>
        VulkanRenderer.CreateHeadless(
            new RendererOptions
            {
                Width = Size,
                Height = Size,
                WarmUpFrames = 0,
                Validation = true,
                Impostors = false,
                Upscaling = new NoUpscaling(),
                Exposure = new FixedExposure(0),
                EnvironmentMap = new NoEnvironmentMap(),
                ScreenTrace = new NoScreenTrace(),
                LightVolume = true,
            }
        );

    private static RenderInstance Slab(MeshId mesh, MaterialId material, Vector3 position, Vector3 scale) =>
        Gpu.Instance(
            mesh: mesh,
            material: material,
            position: position,
            scale: scale,
            chainDepth: TestChains.CamerasFrame,
            entity: 1
        );

    // A one-sided square of side `side`, facing −z, centered at `center`.
    private static RenderInstance EmitterFacingDown(MeshId plane, MaterialId material, Vector3 center, float side) =>
        Gpu.Instance(
            mesh: plane,
            material: material,
            position: center,
            scale: new(side),
            chainDepth: TestChains.CamerasFrame,
            rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2),
            entity: 2
        );

    private static RenderSnapshot DarkSnapshot()
    {
        RenderSnapshot scene = Gpu.Snapshot(Vector3.UnitZ);
        scene.Lights.Clear();
        scene.Ambient = default;
        return scene;
    }

    // The point that pixel (px, py) sees on the plane `depth` ahead of the camera: x along the camera's right, y up.
    private static Vector2 PlanePoint(int px, int py, float depth)
    {
        float tan = MathF.Tan(Gpu.Fov / 2);
        return new(((px + 0.5f) / Size * 2 - 1) * tan * depth, (1 - (py + 0.5f) / Size * 2) * tan * depth);
    }

    // The irradiance at `point` of a plane from a parallel square Lambertian emitter of radiance `radiance` and side
    // `side`, centered at `center` and facing the plane from the distance h: E = L ∫ h² / r⁴ dA, because the cosines
    // at both ends are h / r. 32 × 32 midpoints.
    private static double SquareIrradiance(Vector2 point, double radiance, double side, Vector2 center, double h)
    {
        const int n = 32;
        double sum = 0,
            d = side / n;
        for (int i = 0; i < n; i++)
        for (int j = 0; j < n; j++)
        {
            double ex = center.X - side / 2 + (i + 0.5) * d,
                ey = center.Y - side / 2 + (j + 0.5) * d;
            double r2 = (point.X - ex) * (point.X - ex) + (point.Y - ey) * (point.Y - ey) + h * h;
            sum += h * h / (r2 * r2);
        }
        return radiance * sum * d * d;
    }

    // The mean irradiance that a white receiver shows (π times its red HDR value) divided by the arithmetic's mean, over
    // the pixels whose plane point at `depth` lies within `half` of the view's axis on both axes.
    private static double IrradianceRatio(float[] hdr, float depth, float half, Func<Vector2, double> exact)
    {
        double measured = 0,
            expected = 0;
        for (int py = 0; py < Size; py++)
        for (int px = 0; px < Size; px++)
        {
            Vector2 p = PlanePoint(px: px, py: py, depth: depth);
            if (MathF.Abs(p.X) > half || MathF.Abs(p.Y) > half)
                continue;
            measured += MathF.PI * hdr[4 * (py * Size + px)];
            expected += exact(p);
        }
        return measured / expected;
    }

    // The irradiance at the view-plane point p of a receiver whose light is a white wall's (ρ = 1) reflection of one
    // emitter: the wall, of half-width `wallHalf`, lies at the distance h. The square emitter, of side `side` and
    // radiance 8, lies in the receiver's plane at (emitterX, 0) and faces the wall. The wall sends ρ E / π, from the
    // emitter's irradiance on 64 × 64 patches. The camera looks along +z, so its right is the world's −x.
    private static Func<Vector2, double> SecondBounceIrradiance(float wallHalf, float side, float emitterX, float h)
    {
        const int patches = 64;
        double patch = 2.0 * wallHalf / patches;
        double[] wall = new double[patches * patches];
        for (int i = 0; i < patches; i++)
        for (int j = 0; j < patches; j++)
        {
            Vector2 q = new((float)(-wallHalf + (i + 0.5) * patch), (float)(-wallHalf + (j + 0.5) * patch));
            wall[i * patches + j] =
                SquareIrradiance(point: q, radiance: 8, side: side, center: new(emitterX, 0), h: h) / Math.PI;
        }
        return p =>
        {
            double sum = 0;
            for (int i = 0; i < patches; i++)
            for (int j = 0; j < patches; j++)
            {
                double dx = -wallHalf + (i + 0.5) * patch + p.X,
                    dy = -wallHalf + (j + 0.5) * patch - p.Y;
                double r2 = dx * dx + dy * dy + (double)h * h;
                sum += wall[i * patches + j] * h * h / (r2 * r2);
            }
            return sum * patch * patch;
        };
    }

    // The thin wall: 1 m × 1 m × 0.04 m at z −1.12 to −1.08 m, so both faces lie in one cell of the 0.25 m grid
    // (z −1.25 to −1.0 m). The orange star lights only its far face. The camera looks at the near face from 1.08 m.
    private static float[] RenderThinWall()
    {
        VulkanRenderer renderer = CreateVolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId gray = renderer.CreateMaterial(
                new(
                    BaseColor: new(x: WallReflectance, y: WallReflectance, z: WallReflectance, w: 1),
                    Roughness: 1,
                    Reflectance: 0
                )
            );
            RenderSnapshot scene = DarkSnapshot();
            scene.Lights.Add(
                Gpu.StarLight(
                    direction: -Vector3.UnitZ,
                    irradiance: StarIrradiance,
                    angularRadius: Gpu.StarAngularRadius,
                    color: Orange,
                    chainDepth: TestChains.Root
                )
            );
            scene.Instances.Add(Slab(mesh: box, material: gray, position: new(0, 0, -1.10f), scale: new(1, 1, 0.04f)));
            renderer.Render(scene, 1f);
            return renderer.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // The mean red of the thin wall's unlit face over the pixels whose plane point (m) passes `inside`.
    private static float UnlitFaceRed(float[] hdr, Func<Vector2, bool> inside)
    {
        float sum = 0;
        int count = 0;
        for (int py = 0; py < Size; py++)
        for (int px = 0; px < Size; px++)
        {
            if (!inside(PlanePoint(px: px, py: py, depth: 1.08f)))
                continue;
            sum += hdr[4 * (py * Size + px)];
            count++;
        }
        count.Should().BeGreaterThan(0);
        return sum / count;
    }

    [Fact]
    public void TheMiddleOfAThinWallsUnlitFaceGetsNoLightFromItsLitFace()
    {
        float middle = UnlitFaceRed(RenderThinWall(), p => MathF.Abs(p.X) < 0.25f && MathF.Abs(p.Y) < 0.25f);

        // Main showed 0.0164 here, 2.15% of the lit face: the sweep's blend took 6/9 of each grazing direction from the
        // wall's own cells, which hold the lit face's light. Nothing on the near side can light the face.
        middle
            .Should()
            .BeLessThan(0.0005f * LitFaceRed, "a cell face with surface takes no light from its own layer");
    }

    [Fact]
    public void NearAThinWallsEdgeItsUnlitFaceGetsOnlyAFifthOfTodaysLeak()
    {
        float band = UnlitFaceRed(
            RenderThinWall(),
            p => MathF.Abs(p.X) is > 0.40f and < 0.48f && MathF.Abs(p.Y) < 0.25f
        );

        // Main showed 0.0109 here, 1.43% of the lit face, and the across-face read leaves 0.0021, 0.27%. In these 0.08 m
        // the surface's trilinear read blends in the open cells beside the wall, which hold no surface and so keep the
        // sweep's blend of their own layer: this is the step that a neighbor cell without surface leaves on a receiver.
        band.Should()
            .BeLessThan(0.004f * LitFaceRed, "only the open cells beside the wall bring the lit face's light");
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void ASmallEmitterAcrossOpenAirLightsAReceiverAsTheArithmeticSays(float cell)
    {
        VulkanRenderer renderer = CreateVolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(8, 0, 0))
            );
            RenderSnapshot scene = DarkSnapshot();
            // The receiver's front face 4.32 cells ahead, so it reads only the grid of `cell`; the emitter of one cell
            // 3.68 cells behind the camera, facing the receiver: h = 8 cells.
            float front = 4.32f * cell,
                h = 8 * cell;
            scene.Instances.Add(
                Slab(
                    mesh: box,
                    material: white,
                    position: new(0, 0, -front - 0.08f * cell),
                    scale: new(8 * cell, 8 * cell, 0.16f * cell)
                )
            );
            scene.Instances.Add(
                EmitterFacingDown(plane: plane, material: glow, center: new(0, 0, h - front), side: cell)
            );
            renderer.Render(scene, 1f);

            double ratio = IrradianceRatio(
                hdr: renderer.ReadHdr(),
                depth: front,
                half: 4 * cell,
                exact: p => SquareIrradiance(point: p, radiance: 8, side: cell, center: Vector2.Zero, h: h)
            );

            // The sweep's 32 directions give a small source as beams, so the mean over the view (±2.5 cells) is 9.5%
            // above the arithmetic. The diagonal upwind corner put each beam's last hop 2/3 cell farther out: −10.4%.
            ratio
                .Should()
                .BeInRange(0.95, 1.15, "the light that crosses the receiver's face keeps the sweep's own slope");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ALargeEmitterNearAReceiverLightsItAsTheArithmeticSays()
    {
        const float cell = 0.25f;
        VulkanRenderer renderer = CreateVolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(8, 0, 0))
            );
            RenderSnapshot scene = DarkSnapshot();
            // An emitter of 16 × 16 cells, the whole grid, 0.68 cells behind the camera, and the receiver's front face
            // 1.32 cells ahead: h = 2 cells, so every direction of the receiver's half-sphere reaches the emitter.
            const float front = 1.32f * cell,
                h = 2 * cell,
                side = 16 * cell;
            scene.Instances.Add(
                Slab(
                    mesh: box,
                    material: white,
                    position: new(0, 0, -front - 0.08f * cell),
                    scale: new(side, side, 0.16f * cell)
                )
            );
            scene.Instances.Add(
                EmitterFacingDown(plane: plane, material: glow, center: new(0, 0, h - front), side: side)
            );
            renderer.Render(scene, 1f);

            double ratio = IrradianceRatio(
                hdr: renderer.ReadHdr(),
                depth: front,
                half: side / 2,
                exact: p => SquareIrradiance(point: p, radiance: 8, side: side, center: Vector2.Zero, h: h)
            );

            // Main gave 0.886 of the arithmetic: 6/9 of its grazing taps passed through the receiver's own slab, which
            // blocks part of them. A cell face with surface takes only the taps across the face: 0.913.
            ratio.Should().BeInRange(0.90, 1.05, "the receiver's own slab does not shade its face");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AWallLitByASmallEmitterLightsAReceiverThatSeesOnlyTheWallAsTheArithmeticSays()
    {
        const float cell = 0.25f;
        VulkanRenderer renderer = CreateVolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(8, 0, 0))
            );
            RenderSnapshot scene = DarkSnapshot();
            // The camera looks along +z at the receiver's face, which faces −z, 3.32 cells ahead. The emitter of one
            // cell lies in the receiver's plane, 3 cells to its side and out of the view, and faces −z too, so the
            // receiver cannot see it. Both face a white wall 3.68 cells behind the camera: h = 7 cells. The receiver's
            // light is the wall's reflection of the emitter: the volume's second bounce.
            scene.Camera.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
            scene.Camera.PreviousRotation = scene.Camera.Rotation;
            const float front = 3.32f * cell,
                h = 7 * cell,
                wallHalf = 6 * cell,
                receiverHalf = cell,
                emitterX = 3 * cell;
            scene.Instances.Add(
                Slab(
                    mesh: box,
                    material: white,
                    position: new(0, 0, front - h - 0.08f * cell),
                    scale: new(2 * wallHalf, 2 * wallHalf, 0.16f * cell)
                )
            );
            scene.Instances.Add(
                Slab(
                    mesh: box,
                    material: white,
                    position: new(0, 0, front + 0.08f * cell),
                    scale: new(2 * receiverHalf, 2 * receiverHalf, 0.16f * cell)
                )
            );
            scene.Instances.Add(
                EmitterFacingDown(plane: plane, material: glow, center: new(emitterX, 0, front), side: cell)
            );
            renderer.Render(scene, 1f);

            double ratio = IrradianceRatio(
                hdr: renderer.ReadHdr(),
                depth: front,
                half: 0.9f * receiverHalf,
                exact: SecondBounceIrradiance(wallHalf: wallHalf, side: cell, emitterX: emitterX, h: h)
            );

            // Main gave 0.763 of the arithmetic: its bounce pass took the wall's incoming light from the diagonal upwind
            // corner, 2/3 cell off each beam. The across-face read in the bounce pass gives 0.943.
            ratio.Should().BeInRange(0.90, 1.05, "the second bounce keeps the sweep's own slope too");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
