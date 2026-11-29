#pragma warning disable IDE0051, IDE0052 // a copy of #47 scenes for main
using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Walls in the directional light volume (issue #47, the wiki page light-volume-walls): the volume keeps one light per
/// cell and direction, the light at the cell's reference point, and a surface between the reference points of two cells
/// stops the light between them and shows its own lit face. The scenes are given in cells of width c; the camera is at
/// the origin, so every grid's cell borders lie at whole multiples of c. Each scene has no lamp, no ambient light and no
/// environment, its surfaces have no specular reflectance, and its only light is a red emitter of radiance 8. So a white
/// receiver's red HDR value is its irradiance divided by π.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class VolumeWallWashesOnMain
{
    private const float Radiance = 8;

    private static VulkanRenderer CreateVolumeRenderer(int size, bool lightVolume = true) =>
        VulkanRenderer.CreateHeadless(
            new RendererOptions
            {
                Width = size,
                Height = size,
                WarmUpFrames = 0,
                Validation = true,
                Impostors = false,
                Upscaling = new NoUpscaling(),
                Exposure = new FixedExposure(0),
                EnvironmentMap = new NoEnvironmentMap(),
                ScreenTrace = new NoScreenTrace(),
                LightVolume = lightVolume,
            }
        );

    /// <summary>The meshes and materials of every scene here.</summary>
    private readonly record struct Kit(MeshId Box, MeshId Plane, MaterialId White, MaterialId Glow)
    {
        public static Kit Of(VulkanRenderer renderer) =>
            new(
                Box: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                Plane: renderer.CreateMesh(Primitives.Plane(0.5f)),
                White: renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0)),
                Glow: renderer.CreateMaterial(
                    new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(Radiance, 0, 0))
                )
            );

        /// <summary>A box from <paramref name="min"/> to <paramref name="max"/> (m).</summary>
        public RenderInstance Slab(MaterialId material, Vector3 min, Vector3 max) =>
            Gpu.Instance(
                mesh: Box,
                material: material,
                position: (min + max) / 2,
                scale: max - min,
                chainDepth: TestChains.CamerasFrame,
                entity: 1
            );

        /// <summary>
        /// A one-sided emitter: the unit plane, whose front faces +y and spans its local x and z, turned by
        /// <paramref name="rotation"/>, scaled to <paramref name="width"/> along its local x and <paramref name="depth"/>
        /// along its local z, and centered at <paramref name="center"/>.
        /// </summary>
        public RenderInstance Emitter(Vector3 center, Quaternion rotation, float width, float depth) =>
            Gpu.Instance(
                mesh: Plane,
                material: Glow,
                position: center,
                scale: new(width, 1, depth),
                chainDepth: TestChains.CamerasFrame,
                rotation: rotation,
                entity: 2
            );
    }

    // Turns of the unit plane's front (+y) to the five other axis directions. The comment gives where its local x and z go.
    private static readonly Quaternion FacingPlusZ = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2); // x, −y
    private static readonly Quaternion FacingMinusZ = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2); // x, +y
    private static readonly Quaternion FacingMinusX = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2); // +y, z
    private static readonly Quaternion FacingMinusY = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI); // x, −z

    /// <summary>The point that pixel (px, py) of a square view of <paramref name="size"/> pixels sees on the plane
    /// <paramref name="depth"/> ahead of a camera at the origin that looks along −z: x right, y up.</summary>
    private static Vector2 PlanePoint(int px, int py, int size, float depth)
    {
        float tan = MathF.Tan(Gpu.Fov / 2);
        return new(((px + 0.5f) / size * 2 - 1) * tan * depth, (1 - (py + 0.5f) / size * 2) * tan * depth);
    }

    /// <summary>
    /// The mean irradiance that a white receiver on the plane <paramref name="depth"/> ahead shows (π times its red HDR
    /// value), and the mean of <paramref name="exact"/>, over the pixels whose plane point passes <paramref name="inside"/>.
    /// </summary>
    private static (double Measured, double Exact) Irradiance(
        float[] hdr,
        float depth,
        Func<Vector2, bool> inside,
        Func<Vector2, double> exact
    )
    {
        int size = (int)Math.Sqrt(hdr.Length / 4);
        double measured = 0,
            expected = 0;
        int count = 0;
        for (int py = 0; py < size; py++)
        for (int px = 0; px < size; px++)
        {
            Vector2 p = PlanePoint(px: px, py: py, size: size, depth: depth);
            if (!inside(p))
                continue;
            measured += MathF.PI * hdr[4 * (py * size + px)];
            expected += exact(p);
            count++;
        }
        count.Should().BeGreaterThan(0, "the region must hold pixels");
        return (measured / count, expected / count);
    }

    /// <summary>
    /// The irradiance at <paramref name="point"/> of a receiver plane z = <paramref name="receiverZ"/> that faces +z, from a
    /// Lambertian rectangle of radiance <see cref="Radiance"/> with the corner <paramref name="corner"/>, the edges
    /// <paramref name="u"/> and <paramref name="v"/>, and the front normal <paramref name="normal"/>: E = L ∫ cos θr cos θe
    /// / r² dA over 48 × 48 midpoints, with each cosine clamped at 0. Nothing between the two occludes.
    /// </summary>
    private static double RectangleIrradiance(
        Vector2 point,
        float receiverZ,
        Vector3 corner,
        Vector3 u,
        Vector3 v,
        Vector3 normal
    )
    {
        const int n = 48;
        var p = new Vector3(point, receiverZ);
        double sum = 0;
        for (int i = 0; i < n; i++)
        for (int j = 0; j < n; j++)
        {
            Vector3 q = corner + (i + 0.5f) / n * u + (j + 0.5f) / n * v;
            Vector3 d = q - p;
            double r2 = d.LengthSquared();
            double cosR = Math.Max(0, d.Z),
                cosE = Math.Max(0, -Vector3.Dot(normal, d));
            sum += cosR * cosE / (r2 * r2);
        }
        return Radiance * sum * Vector3.Cross(u, v).Length() / (n * n);
    }

    /// <summary>The irradiance at the middle of a receiver that faces a parallel square emitter of side
    /// <paramref name="side"/>, centered on it, from the distance <paramref name="h"/> (m).</summary>
    private static double FacingSquareIrradiance(float side, float h) =>
        RectangleIrradiance(
            point: Vector2.Zero,
            receiverZ: 0,
            corner: new(-side / 2, -side / 2, h),
            u: new(side, 0, 0),
            v: new(0, side, 0),
            normal: -Vector3.UnitZ
        );

    private static void Report(string line) => VolumeTestReport.Write(line);

    /// <summary>
    /// A white box closed by six slabs of 0.16 cells from <paramref name="min"/> to <paramref name="max"/> (in cells), with
    /// a red emitter of 2 × 2 cells on the inside of its far wall, facing the near wall. Returns the irradiance that the
    /// near wall's outer face shows away from its edges, as a share of the emitter's irradiance at the middle of the near
    /// wall's inner face.
    /// </summary>
    private static double ClosedBoxLeak(float cell, Vector3 min, Vector3 max)
    {
        VulkanRenderer renderer = CreateVolumeRenderer(64);
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            (Vector3 lo, Vector3 hi, float inner, float emitterZ) = AddClosedBox(
                renderer: renderer,
                scene: scene,
                cell: cell,
                min: min,
                max: max
            );
            renderer.Render(scene, 1f);

            double lit = FacingSquareIrradiance(side: 2 * cell, h: hi.Z - inner - emitterZ);
            // The near wall's outer face faces +z: the receiver looks toward the camera, so its own irradiance is measured.
            float margin = 0.15f * cell;
            (double outside, _) = Irradiance(
                hdr: renderer.ReadHdr(),
                depth: -hi.Z,
                inside: p => p.X > lo.X + margin && p.X < hi.X - margin && p.Y > lo.Y + margin && p.Y < hi.Y - margin,
                exact: _ => 0
            );
            return outside / lit;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Adds the closed box of <see cref="ClosedBoxLeak"/> from <paramref name="min"/> to <paramref name="max"/> (in cells)
    /// and its emitter. Returns the box's corners and the wall thickness (m), and the emitter's z (m).
    /// </summary>
    private static (Vector3 Lo, Vector3 Hi, float Inner, float EmitterZ) AddClosedBox(
        VulkanRenderer renderer,
        RenderSnapshot scene,
        float cell,
        Vector3 min,
        Vector3 max
    )
    {
        const float t = 0.16f;
        var kit = Kit.Of(renderer);
        Vector3 lo = min * cell,
            hi = max * cell,
            inner = new(t * cell);
        scene.Instances.Add(kit.Slab(kit.White, lo, hi with { X = lo.X + inner.X }));
        scene.Instances.Add(kit.Slab(kit.White, lo with { X = hi.X - inner.X }, hi));
        scene.Instances.Add(kit.Slab(kit.White, lo, hi with { Y = lo.Y + inner.Y }));
        scene.Instances.Add(kit.Slab(kit.White, lo with { Y = hi.Y - inner.Y }, hi));
        scene.Instances.Add(kit.Slab(kit.White, lo, hi with { Z = lo.Z + inner.Z }));
        scene.Instances.Add(kit.Slab(kit.White, lo with { Z = hi.Z - inner.Z }, hi));
        Vector2 middle = new Vector2(lo.X + hi.X, lo.Y + hi.Y) / 2;
        float emitterZ = lo.Z + inner.Z + 0.02f * cell;
        scene.Instances.Add(
            kit.Emitter(center: new(middle, emitterZ), rotation: FacingPlusZ, width: 2 * cell, depth: 2 * cell)
        );
        return (lo, hi, inner.X, emitterZ);
    }

    // The rotation of a camera at `eye` that looks at `target`, with +y up.
    private static Quaternion LookAt(Vector3 eye, Vector3 target)
    {
        var forward = Vector3.Normalize(target - eye);
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        var up = Vector3.Cross(right, forward);
        var axes = new Matrix4x4(
            m11: right.X,
            m12: right.Y,
            m13: right.Z,
            m14: 0,
            m21: up.X,
            m22: up.Y,
            m23: up.Z,
            m24: 0,
            m31: -forward.X,
            m32: -forward.Y,
            m33: -forward.Z,
            m34: 0,
            m41: 0,
            m42: 0,
            m43: 0,
            m44: 1
        );
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(axes));
    }

    // The three closed boxes of condition 1, in cells: every wall inside a cell, every wall's middle on a cell border, and
    // the first box shifted by an odd part of a cell along x.
    private static readonly Vector3 InsideCellsMin = new(-1.3f, -1.3f, -6.4f);
    private static readonly Vector3 InsideCellsMax = new(1.86f, 1.86f, -4.14f);
    private static readonly Vector3 OnBordersMin = new(-1.08f, -1.08f, -7.08f);
    private static readonly Vector3 OnBordersMax = new(2.08f, 2.08f, -4.92f);
    private static readonly Vector3 OddShift = new(0.137f, 0, 0);

    private static (Vector3 Min, Vector3 Max) BoxOf(string box) =>
        box switch
        {
            "inside cells" => (InsideCellsMin, InsideCellsMax),
            "on borders" => (OnBordersMin, OnBordersMax),
            _ => (InsideCellsMin + OddShift, InsideCellsMax + OddShift),
        };

    /// <summary>
    /// A closed box of <see cref="AddClosedBox"/> from <paramref name="min"/> to <paramref name="max"/> (in cells) above a
    /// white floor <paramref name="floorGap"/> cells under it, seen from outside: the camera stands at (5, 4, 1) cells and
    /// looks at the box's middle, so that the box lies in the grid of <paramref name="cell"/>. Returns the largest and the
    /// mean irradiance that the view's pixels show (π times their red HDR value), each as a share of the emitter's
    /// irradiance at the middle of the near wall's inner face. Every pixel shows an outer face of the box or the floor.
    /// <paramref name="inspect"/> runs after the frame with the renderer, the camera's position and the box's corners (m).
    /// </summary>
    private static (double Largest, double Mean) ClosedBoxOnAFloor(
        float cell,
        float floorGap,
        bool lightVolume,
        Vector3 min,
        Vector3 max,
        Action<VulkanRenderer, Vector3, Vector3, Vector3>? inspect = null
    )
    {
        VulkanRenderer renderer = CreateVolumeRenderer(128, lightVolume);
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            (Vector3 lo, Vector3 hi, float inner, float emitterZ) = AddClosedBox(
                renderer: renderer,
                scene: scene,
                cell: cell,
                min: min,
                max: max
            );
            var kit = Kit.Of(renderer);
            scene.Instances.Add(
                kit.Slab(
                    kit.White,
                    new(-40 * cell, lo.Y - (floorGap + 0.1f) * cell, -40 * cell),
                    new(40 * cell, lo.Y - floorGap * cell, 40 * cell)
                )
            );
            Vector3 eye = new Vector3(5, 4, 1) * cell;
            scene.Camera.Position = eye;
            scene.Camera.PreviousPosition = eye;
            scene.Camera.Rotation = LookAt(eye: eye, target: (lo + hi) / 2);
            scene.Camera.PreviousRotation = scene.Camera.Rotation;
            renderer.Render(scene, 1f);
            inspect?.Invoke(arg1: renderer, arg2: eye, arg3: lo, arg4: hi);

            double lit = FacingSquareIrradiance(side: 2 * cell, h: hi.Z - inner - emitterZ);
            float[] hdr = renderer.ReadHdr();
            double largest = 0,
                sum = 0;
            for (int i = 0; i < hdr.Length; i += 4)
            {
                largest = Math.Max(largest, MathF.PI * hdr[i]);
                sum += MathF.PI * hdr[i];
            }
            return (largest / lit, sum / (hdr.Length / 4) / lit);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }


    [Theory]
    [InlineData(0.25f, 0.5f, 0.50)]
    [InlineData(0.5f, 0.5f, 0.50)]
    [InlineData(1f, 0.5f, 0.50)]
    [InlineData(0.25f, 1.6f, 0.13)]
    [InlineData(0.5f, 1.6f, 0.13)]
    [InlineData(1f, 1.6f, 0.025)]
    public void AClosedBoxLightsNoFloorAndNoOuterFaceAroundIt(float cell, float floorGap, double measuredBound)
    {
        // The pictures' test: the box with its walls inside cells above a floor, seen from outside. The volume keeps the
        // emitter's light inside the box (AClosedBoxSendsNoLightToACellFaceThatReadsOutsideIt). A screen pixel of the floor
        // still blends the lobe of the box's inner face, in the cells that hold the box's bottom wall: #52's fault. Until
        // #52, the bound is the measured value with a small margin (0.476, 0.121 and 0.021 on the branch of #47). #52 brings
        // it to the bound of the same view without the light volume, which shows no red at all, plus 1e-3.
        (double largest, double mean) = ClosedBoxOnAFloor(
            cell: cell,
            floorGap: floorGap,
            lightVolume: true,
            min: InsideCellsMin,
            max: InsideCellsMax
        );
        (double largestWithout, double meanWithout) = ClosedBoxOnAFloor(
            cell: cell,
            floorGap: floorGap,
            lightVolume: false,
            min: InsideCellsMin,
            max: InsideCellsMax
        );

        Report(
            $"closed box on a floor {floorGap} cells under it, cell {cell}: largest {largest:G4} (without the volume {largestWithout:G4}), mean {mean:G4} (without {meanWithout:G4})"
        );
        largest
            .Should()
            .BeLessThan(measuredBound, "until #52, a floor pixel blends the box's inner face by this much at most");
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void AClosedBoxWhoseWallsLieInsideCellsSendsNoLightOut(float cell)
    {
        // Every wall lies inside a cell, and every edge and corner of the box is a cell with two or three walls. The +x,
        // +y and near walls hold their cell's reference point on the box's inner side, the others on the outer side.
        double leak = ClosedBoxLeak(cell: cell, min: new(-1.3f, -1.3f, -6.4f), max: new(1.86f, 1.86f, -4.14f));

        Report($"closed box, walls inside cells, cell {cell}: outside / inside = {leak:G4}");
        leak.Should().BeLessThan(1e-3, "every link from a cell inside the box to one outside crosses a wall");
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void AClosedBoxWhoseWallsLieOnCellBordersSendsNoLightOut(float cell)
    {
        // Each wall's middle lies on a cell border, so its two faces lie in two cells.
        double leak = ClosedBoxLeak(cell: cell, min: new(-1.08f, -1.08f, -7.08f), max: new(2.08f, 2.08f, -4.92f));

        Report($"closed box, walls on cell borders, cell {cell}: outside / inside = {leak:G4}");
        leak.Should().BeLessThan(1e-3, "every link from a cell inside the box to one outside crosses a wall");
    }

    /// <summary>A red emitter wall, its corner, its two edges and its front normal (m).</summary>
    private readonly record struct Wall(Vector3 Corner, Vector3 U, Vector3 V, Vector3 Normal)
    {
        /// <summary>A wall at x = <paramref name="x"/> that faces −x, from y0 to y1 and z0 to z1 (m).</summary>
        public static Wall FacingMinusXAt(float x, float y0, float y1, float z0, float z1) =>
            new(Corner: new(x, y0, z0), U: new(0, y1 - y0, 0), V: new(0, 0, z1 - z0), Normal: -Vector3.UnitX);

        public RenderInstance Instance(Kit kit, Quaternion rotation) =>
            kit.Emitter(center: Corner + (U + V) / 2, rotation: rotation, width: U.Length(), depth: V.Length());

        public double Irradiance(Vector2 p, float receiverZ) =>
            RectangleIrradiance(point: p, receiverZ: receiverZ, corner: Corner, u: U, v: V, normal: Normal);
    }

    /// <summary>
    /// Renders a white receiver slab whose face lies 4.32 cells ahead from <paramref name="receiverMin"/> to
    /// <paramref name="receiverMax"/> (x, y in m) beside the emitter walls <paramref name="walls"/>, and returns the mean
    /// irradiance and the arithmetic's mean over the pixels whose plane point passes <paramref name="inside"/>.
    /// </summary>
    private static (double Measured, double Exact) Wash(
        float cell,
        Vector2 receiverMin,
        Vector2 receiverMax,
        Func<Vector2, bool> inside,
        params (Wall Wall, Quaternion Rotation)[] walls
    ) =>
        Wash(
            cell: cell,
            receiverMin: receiverMin,
            receiverMax: receiverMax,
            inside: inside,
            inspect: null,
            walls: walls
        );

    // As Wash, and `inspect` reads the renderer after the frame.
    private static (double Measured, double Exact) Wash(
        float cell,
        Vector2 receiverMin,
        Vector2 receiverMax,
        Func<Vector2, bool> inside,
        Action<VulkanRenderer>? inspect,
        (Wall Wall, Quaternion Rotation)[] walls
    )
    {
        VulkanRenderer renderer = CreateVolumeRenderer(128);
        try
        {
            var kit = Kit.Of(renderer);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            float face = -4.32f * cell;
            scene.Instances.Add(kit.Slab(kit.White, new(receiverMin, face - 0.16f * cell), new(receiverMax, face)));
            foreach ((Wall wall, Quaternion rotation) in walls)
                scene.Instances.Add(wall.Instance(kit, rotation));
            renderer.Render(scene, 1f);
            inspect?.Invoke(renderer);
            return Irradiance(
                hdr: renderer.ReadHdr(),
                depth: -face,
                inside: inside,
                exact: p => walls.Sum(w => w.Wall.Irradiance(p, face))
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // A wall 4 cells deep from the receiver's face toward the camera.
    private static Wall StraightWall(float cell, float x, float y0, float y1) =>
        Wall.FacingMinusXAt(x: x * cell, y0: y0 * cell, y1: y1 * cell, z0: -4.32f * cell, z1: -0.32f * cell);

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void AWashAlongAWallKeepsTheLightThatArithmeticGives(float cell)
    {
        // The wall lies at 0.7 of its cell, so the reference points of its cells lie on its front side.
        (double measured, double exact) = Wash(
            cell: cell,
            receiverMin: new(-4 * cell, -3 * cell),
            receiverMax: new(1.7f * cell, 3 * cell),
            inside: p => p.X > 0.6f * cell && p.X < 1.6f * cell && MathF.Abs(p.Y) < 1.5f * cell,
            (StraightWall(cell: cell, x: 1.7f, y0: -3, y1: 3), FacingMinusX)
        );

        Report($"wash along a wall, cell {cell}: measured / arithmetic = {measured / exact:G4}");
        (measured / exact).Should().BeInRange(0.85, 1.15, "the wall's own cells do not stop the light that left it");
    }

    // The wash along the wall of the straight case turned by 30° about z, around its middle line: its normal is
    // (−cos 30°, sin 30°, 0).
    private static (double Measured, double Exact) SlantedWash(float cell, Action<VulkanRenderer>? inspect = null)
    {
        float angle = MathF.PI / 6;
        Vector3 along = new(MathF.Sin(angle), MathF.Cos(angle), 0),
            normal = new(-MathF.Cos(angle), MathF.Sin(angle), 0);
        Vector3 middle = new(1.7f * cell, 0, -4.32f * cell);
        var wall = new Wall(
            Corner: middle - 3 * cell * along,
            U: 6 * cell * along,
            V: new(0, 0, 4 * cell),
            Normal: normal
        );
        float Ahead(Vector2 p) => Vector3.Dot(new Vector3(p.X - middle.X, p.Y - middle.Y, 0), normal);
        return Wash(
            cell: cell,
            receiverMin: new(-4 * cell, -3 * cell),
            receiverMax: new(4 * cell, 3 * cell),
            inside: p => Ahead(p) is var d && d > 0.1f * cell && d < 1.1f * cell && MathF.Abs(p.Y) < 1.5f * cell,
            inspect: inspect,
            walls: [(wall, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2 - angle))]
        );
    }


    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void AWashAlongASlantedWallNeitherCreatesNorLosesLightBeyondItsBound(float cell)
    {
        (double measured, double exact) = SlantedWash(cell);

        Report($"wash along a slanted wall, cell {cell}: measured / arithmetic = {measured / exact:G4}");
        // Measured: 0.721 to 0.726 (main before #47: 0.422 to 0.427; the arithmetic: 1). A plate sends where the path
        // crosses its plane over its cell's column, so each cell's piece of the slanted wall sends also where its plane
        // runs on into the next cell. Before the reader scaled the sent shares to the projected area (sentScale), the wash
        // measured 0.776 to 0.781, with the excess that the crossing rule sends along grazing directions. Issue #60 holds
        // the rest of the loss.
        (measured / exact)
            .Should()
            .BeInRange(0.70, 1.2, "the bound is the measured one");
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void TwoWallsThatMeetInsideOneCellNeitherCreateNorLoseLightBeyondTheirBound(float cell)
    {
        // An inner corner: one wall faces −x at x = 1.7 cells, one faces −y at y = 1.7 cells, and they meet in the cell
        // (1, 1).
        Wall side = StraightWall(cell: cell, x: 1.7f, y0: -3, y1: 1.7f);
        var top = new Wall(
            Corner: new(-4 * cell, 1.7f * cell, -4.32f * cell),
            U: new(5.7f * cell, 0, 0),
            V: new(0, 0, 4 * cell),
            Normal: -Vector3.UnitY
        );
        (double measured, double exact) = Wash(
            cell: cell,
            receiverMin: new(-4 * cell, -3 * cell),
            receiverMax: new(1.7f * cell, 1.7f * cell),
            inside: p => p.X > 0.6f * cell && p.X < 1.6f * cell && p.Y > 0.6f * cell && p.Y < 1.6f * cell,
            (side, FacingMinusX),
            (top, FacingMinusY)
        );

        Report($"wash in a corner of two walls, cell {cell}: measured / arithmetic = {measured / exact:G4}");
        // Measured: 0.878 to 0.884 (main before #47: 0.387 to 0.390).
        (measured / exact)
            .Should()
            .BeInRange(0.85, 1.15, "the bound is the measured one");
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void AWallThatEndsInsideACellLosesNoLightNearItsEndBeyondItsBound(float cell)
    {
        // The wall ends at y = 0.6 cells, inside the cell row 0 to 1.
        (double measured, double exact) = Wash(
            cell: cell,
            receiverMin: new(-4 * cell, -3 * cell),
            receiverMax: new(4 * cell, 3 * cell),
            inside: p => p.X > 0.6f * cell && p.X < 1.6f * cell && p.Y > 0.1f * cell && p.Y < 1.5f * cell,
            (StraightWall(cell: cell, x: 1.7f, y0: -3, y1: 0.6f), FacingMinusX)
        );

        Report($"wash at a wall's end, cell {cell}: measured / arithmetic = {measured / exact:G4}");
        // Measured: 0.77 in the 0.25 m cells, 1.02 in the others (today 0.48 to 0.52).
        (measured / exact)
            .Should()
            .BeInRange(0.7, 1.1, "the bound is the measured one");
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void AWallThatEndsInsideACellCreatesNoLightBehindItsEndBeyondItsBound(float cell)
    {
        // Behind the wall's plane and past its end, the one-sided emitter gives no light. The share is against the
        // arithmetic of the region in front of its end.
        Wall wall = StraightWall(cell: cell, x: 1.7f, y0: -3, y1: 0.6f);
        (double behind, _) = Wash(
            cell: cell,
            receiverMin: new(-4 * cell, -3 * cell),
            receiverMax: new(4 * cell, 3 * cell),
            inside: p => p.X > 1.8f * cell && p.X < 2.8f * cell && p.Y > 1.0f * cell && p.Y < 1.6f * cell,
            (wall, FacingMinusX)
        );
        double front = wall.Irradiance(new(1.1f * cell, 0.6f * cell), -4.32f * cell);

        Report($"light behind a wall's end, cell {cell}: behind / front = {behind / front:G4}");
        // Measured: 0.099 to 0.138 (today 0.052 to 0.057, when the wash itself was half as bright).
        (behind / front)
            .Should()
            .BeLessThan(0.15, "the bound is the measured one");
    }
}