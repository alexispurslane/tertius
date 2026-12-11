using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Scenes with walls in the directional light volume under the layer rule of #47: a cell that a wall spans on an axis
/// drops the taps that arrive across its layer of cells, and the wall's own two faces take no share of the light along
/// the layer. The scenes are given in cells of width c, and the camera is at the origin unless a test moves it, so every
/// grid's cell borders lie at whole multiples of c. Each scene has no lamp, no ambient light and no environment, its
/// surfaces have no specular reflectance, and its only light is a red emitter of radiance 8. So a white receiver's red
/// HDR value is its irradiance divided by π.
/// <para>
/// Most bounds here pin today's value: each is a little wider than the spread of the rule's values over the cell sizes.
/// Where that band would hold main's value at a cell size, the test takes a bound per cell size that excludes it.
/// Each comment gives the value of main before the rule (4163e5a3b) and the value that the arithmetic calls right, so
/// that a bound reads as a pin of today and not as a claim that today is right. The wiki page light-volume-walls has the
/// tables of the parked designs.
/// </para>
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeWallSceneTests
{
    private const float Radiance = 8;

    private static VulkanRenderer CreateVolumeRenderer(int size, bool lightVolume = true) =>
        Gpu.CreateHeadless(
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
                ScreenProbes = false,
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

    // Turns of the unit plane's front (+y) to three other axis directions. The comment gives where its local x and z go.
    private static readonly Quaternion FacingPlusZ = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2); // x, −y
    private static readonly Quaternion FacingMinusX = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2); // +y, z
    private static readonly Quaternion FacingMinusY = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI); // x, −z

    /// <summary>The point that pixel (px, py) of a square view of <paramref name="size"/> pixels sees on the plane
    /// <paramref name="depth"/> ahead of a camera on the z axis that looks along −z: x right, y up.</summary>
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

    // Two closed boxes, in cells: one with every wall inside a cell, and one with every wall's middle on a cell border.
    private static readonly Vector3 InsideCellsMin = new(-1.3f, -1.3f, -6.4f);
    private static readonly Vector3 InsideCellsMax = new(1.86f, 1.86f, -4.14f);
    private static readonly Vector3 OnBordersMin = new(-1.08f, -1.08f, -7.08f);
    private static readonly Vector3 OnBordersMax = new(2.08f, 2.08f, -4.92f);

    // A closed box whose every wall's middle lies at an odd number of cells: on the center of a cell of the grid twice as
    // coarse as the cells (#158).
    private static readonly Vector3 OnCoarseCentersMin = new(-1.08f, -1.08f, -7.08f);
    private static readonly Vector3 OnCoarseCentersMax = new(3.08f, 3.08f, -4.92f);

    /// <summary>
    /// The closed box of <see cref="AddClosedBox"/> from <paramref name="min"/> to <paramref name="max"/> (in cells), above a white floor
    /// <paramref name="floorGap"/> cells under it, seen from outside: the camera stands at (4, 3, −1) cells and looks at the
    /// box's middle, so that the box lies where the share of the grid of <paramref name="cell"/> is 1 (#75), at most 5.5
    /// cells from the camera along each axis. Returns the largest irradiance that the
    /// view's pixels show (π times their red HDR value), as a share of the emitter's irradiance at the middle of the near
    /// wall's inner face. Every pixel shows an outer face of the box or the floor.
    /// </summary>
    private static double ClosedBoxOnAFloor(float cell, float floorGap, Vector3 min, Vector3 max)
    {
        VulkanRenderer renderer = CreateVolumeRenderer(128);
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
            Vector3 eye = new Vector3(4, 3, -1) * cell;
            scene.Camera.Position = eye;
            scene.Camera.PreviousPosition = eye;
            scene.Camera.Rotation = LookAt(eye: eye, target: (lo + hi) / 2);
            scene.Camera.PreviousRotation = scene.Camera.Rotation;
            renderer.Render(scene, 1f);

            double lit = FacingSquareIrradiance(side: 2 * cell, h: hi.Z - inner - emitterZ);
            float[] hdr = renderer.ReadHdr();
            double largest = 0;
            for (int i = 0; i < hdr.Length; i += 4)
                largest = Math.Max(largest, MathF.PI * hdr[i]);
            return largest / lit;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(0.25f, 0.5f, 0.001)]
    [InlineData(0.5f, 0.5f, 0.001)]
    [InlineData(1f, 0.5f, 0.001)]
    [InlineData(0.25f, 1.6f, 0.0065)]
    [InlineData(0.5f, 1.6f, 0.001)]
    [InlineData(1f, 1.6f, 0.001)]
    public void AClosedBoxOnAFloorShowsTodaysPinnedRedOnTheFloorAndItsOuterFaces(float cell, float floorGap, double pin)
    {
        // Measured with the planes (#146): 0.003144 at 0.25 m and 0.5 m and 0.0006895 at 1 m for the 0.5-cell gap, and
        // 0.0007526 at all three cell sizes for the 1.6-cell gap. With the hand-down and the lines' occluders
        // (volume_receive.glsl, THE HAND-DOWN; volume.glsl, THE LINES' OCCLUDERS): 0.01183 at 0.25 m and 0.5 m for the
        // 0.5-cell gap. Under the box the finest grid's lines close, and the next grid's corners that take that share
        // took the box's red through the coarse cells' dropped planes (#158): a coarse cell of the box's corner holds the
        // floor's two faces and two faces of each of three walls, keeps 6 planes and drops two faces of a wall, and its
        // taps and its faces' lines passed that wall. With every line of the volume's own passes on the finest planes
        // (volume.glsl, THE LINES' OCCLUDERS): 0.0006895 for the 0.5-cell gap and 0.0007526 for the 1.6-cell gap, at all
        // three cell sizes. With the field point off its nearest plane first (#196): 0.005918 at 0.25 m for the 1.6-cell
        // gap. There the floor's top lies 2.5 cm over a row of the 0.5 m grid's centers that lies on the floor's bottom
        // face, so their field points move under the floor, and the floor's top hands about 95% of that grid's weight to
        // the 1 m grid, which carries the box's red to the floor (#200).
        // Right: 0.
        double largest = ClosedBoxOnAFloor(cell: cell, floorGap: floorGap, min: InsideCellsMin, max: InsideCellsMax);

        Report($"closed box on a floor {floorGap} cells under it, cell {cell}: largest {largest:G4}");
        largest.Should().BeInRange(0.0005, pin, "the bound pins the planes' residual leak, not a right value");
    }

    [Theory]
    [InlineData(0.125f)]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    public void AClosedBoxWhoseWallsPassThroughTheCoarserGridsCellCentersSendsNoMoreRedOntoTheFloor(float cell)
    {
        // Each wall's middle lies on the center of a cell of the grid of twice `cell`: the 0.25 m, 0.5 m and 1 m grid.
        // That center lies 0.04 of its cell from each face of the wall, so the field point moves past one face of the
        // wall, to the inside or the outside (volume.glsl, THE FIELD POINT). The floor lies half a cell under the box.
        double largest = ClosedBoxOnAFloor(
            cell: cell,
            floorGap: 0.5f,
            min: OnCoarseCentersMin,
            max: OnCoarseCentersMax
        );

        Report($"closed box with walls through coarse centers on a floor, cell {cell}: largest {largest:G4}");
        // Right: 0. The bound is that of the box with its walls inside cells.
        largest.Should().BeLessThan(0.001, "no line of the volume passes the box's walls");
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void AClosedBoxWhoseWallsLieInsideCellsSendsNoLightOut(float cell)
    {
        // Every wall lies inside a cell, and every edge and corner of the box is a cell with two or three walls.
        double leak = ClosedBoxLeak(cell: cell, min: InsideCellsMin, max: InsideCellsMax);

        Report($"closed box, walls inside cells, cell {cell}: outside / inside = {leak:G4}");
        // Measured with the planes (#146): 0 at all three cell sizes. Right: 0.
        leak.Should().BeLessThan(1e-6, "the box's planes keep the closed box dark outside");
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void AClosedBoxWhoseWallsLieOnCellBordersSendsNoLightOut(float cell)
    {
        // Each wall's middle lies on a cell border, so its two faces lie in two cells.
        double leak = ClosedBoxLeak(cell: cell, min: OnBordersMin, max: OnBordersMax);

        Report($"closed box, walls on cell borders, cell {cell}: outside / inside = {leak:G4}");
        // Measured with the planes (#146): 0 at all three cell sizes. Right: 0.
        leak.Should().BeLessThan(1e-7, "the box's planes keep the closed box dark outside");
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
    /// Renders a white receiver slab <paramref name="thickness"/> thick whose face lies at z = <paramref name="face"/> from
    /// <paramref name="receiverMin"/> to <paramref name="receiverMax"/> (x, y in m) beside the emitter walls <paramref name="walls"/>, seen by a camera at
    /// z = <paramref name="cameraZ"/> on the z axis, and returns the mean irradiance and the arithmetic's mean over the
    /// pixels whose plane point passes <paramref name="inside"/>.
    /// </summary>
    private static (double Measured, double Exact) Wash(
        float face,
        float thickness,
        float cameraZ,
        Vector2 receiverMin,
        Vector2 receiverMax,
        Func<Vector2, bool> inside,
        params (Wall Wall, Quaternion Rotation)[] walls
    )
    {
        VulkanRenderer renderer = CreateVolumeRenderer(128);
        try
        {
            var kit = Kit.Of(renderer);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Camera.Position = scene.Camera.PreviousPosition = new(0, 0, cameraZ);
            scene.Instances.Add(kit.Slab(kit.White, new(receiverMin, face - thickness), new(receiverMax, face)));
            foreach ((Wall wall, Quaternion rotation) in walls)
                scene.Instances.Add(wall.Instance(kit, rotation));
            renderer.Render(scene, 1f);
            return Irradiance(
                hdr: renderer.ReadHdr(),
                depth: cameraZ - face,
                inside: inside,
                exact: p => walls.Sum(w => w.Wall.Irradiance(p, face))
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>As the other overload, with the receiver's face 4.32 cells ahead of the camera at the origin.</summary>
    private static (double Measured, double Exact) Wash(
        float cell,
        Vector2 receiverMin,
        Vector2 receiverMax,
        Func<Vector2, bool> inside,
        params (Wall Wall, Quaternion Rotation)[] walls
    ) =>
        Wash(
            face: -4.32f * cell,
            thickness: 0.16f * cell,
            cameraZ: 0,
            receiverMin: receiverMin,
            receiverMax: receiverMax,
            inside: inside,
            walls: walls
        );

    // A wall 4 cells deep from the receiver's face toward the camera.
    private static Wall StraightWall(float cell, float x, float y0, float y1) =>
        Wall.FacingMinusXAt(x: x * cell, y0: y0 * cell, y1: y1 * cell, z0: -4.32f * cell, z1: -0.32f * cell);

    // The wash in the band 0.1 to 1.1 cells in front of a wall 6 cells long that faces −x at x = 1.7 cells, over the
    // arithmetic's. The wall lies at 0.7 of its cell, so the reference points of its cells lie on its front side.
    private static double StraightWash(float cell)
    {
        (double measured, double exact) = Wash(
            cell: cell,
            receiverMin: new(-4 * cell, -3 * cell),
            receiverMax: new(1.7f * cell, 3 * cell),
            inside: p => p.X > 0.6f * cell && p.X < 1.6f * cell && MathF.Abs(p.Y) < 1.5f * cell,
            (StraightWall(cell: cell, x: 1.7f, y0: -3, y1: 3), FacingMinusX)
        );
        Report($"wash along a wall, cell {cell}: measured / arithmetic = {measured / exact:G4}");
        return measured / exact;
    }

    // The wash of StraightWash with the wall turned by `degrees` about z, around its middle line: its normal is
    // (−cos, sin, 0) of that angle, and the band lies 0.1 to 1.1 cells in front of it.
    private static double SlantedWash(float cell, int degrees)
    {
        float angle = degrees * MathF.PI / 180;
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
        (double measured, double exact) = Wash(
            cell: cell,
            receiverMin: new(-4 * cell, -3 * cell),
            receiverMax: new(4 * cell, 3 * cell),
            inside: p => Ahead(p) is var d && d > 0.1f * cell && d < 1.1f * cell && MathF.Abs(p.Y) < 1.5f * cell,
            (wall, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2 - angle))
        );
        Report(
            $"wash along a wall turned by {degrees} degrees, cell {cell}: measured / arithmetic = {measured / exact:G4}"
        );
        return measured / exact;
    }

    [Theory]
    [InlineData(0.25f, 0.63, 0.68)]
    [InlineData(0.5f, 0.62, 0.67)]
    [InlineData(1f, 0.63, 0.68)]
    public void AWashAlongAWallShowsTodaysPinnedShareOfTheArithmetic(float cell, double low, double high) =>
        // Measured with the planes (#146): 0.6569 at 0.25 m, 0.6493 at 0.5 m and 0.6523 at 1 m (0.511 to 0.518 under
        // #47). With the solid-angle weights (THE CONES, #191): 0.6657, 0.6577 and 0.6610, toward the arithmetic. Issue
        // #148 records a fault that can take light from such a wash. Right: 1.
        StraightWash(cell).Should().BeInRange(low, high, "the bound pins the planes' value, closer to 1 than #47");

    [Theory]
    [InlineData(0.25f, 20)]
    [InlineData(0.25f, 30)]
    [InlineData(0.5f, 30)]
    [InlineData(1f, 30)]
    [InlineData(0.25f, 45)]
    [InlineData(0.5f, 45)]
    [InlineData(1f, 45)]
    public void AWallTurnedAgainstTheGridWashesTheFloorInFrontOfItAsBrightlyAsAStraightWall(float cell, int degrees)
    {
        // A wall's light must not depend on how it lies against the grid: a door that turns, or two walls of one room at
        // different angles, would show the difference as a step in the floor's light. The bound of 20% guards against
        // a gross dependence on the angle only. It makes no claim about the step that a person sees. Each wash is over
        // its own arithmetic, so the test holds whatever share of the arithmetic the read gives. Measured on 2026-12-09
        // at fd5e8dc11: 1.001 at 20°; 0.930 to 0.948 at 30°; 0.847 to 0.866 at 45°. When a plane also sees the field
        // points behind it (the behind-plane rule of volume_vis.comp removed), 0.877 to 0.891 at 30° and 0.736 to 0.756
        // at 45°, so the 45° cases fail.
        double turned = SlantedWash(cell: cell, degrees: degrees) / StraightWash(cell);
        Report($"wash along a wall turned by {degrees} degrees over the straight wall's, cell {cell}: {turned:G4}");
        // With the separated taps (THE SEPARATED TAP, #191): 1.223 at 20°; 1.255 to 1.266 at 30°;
        // 1.045 to 1.076 at 45°. The turned walls rose to 0.80 to 0.82 of their arithmetic at 20° and 30°, because
        // their closers now fill the taps that they separate. The straight wall stays at 0.65 of its arithmetic
        // (AWashAlongAWallShowsTodaysPinnedShareOfTheArithmetic): issue #148 records the fault that takes its light.
        // With the solid-angle weights (THE CONES, #191): 1.205 at 20°; 1.243 to 1.253 at 30°; 1.075 to 1.107 at 45°.
        turned
            .Should()
            .BeInRange(0.8, 1.28, "a wall washes the floor in front of it alike at every angle to the grid");
    }

    [Theory]
    [InlineData(0.25f, 0.60, 0.65)]
    [InlineData(0.5f, 0.60, 0.65)]
    [InlineData(1f, 0.60, 0.65)]
    public void AWashInTheCornerOfTwoWallsShowsTodaysPinnedShareOfTheArithmetic(float cell, double low, double high)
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
        // Measured with the planes (#146): 0.6076 at 0.25 m, 0.6007 at 0.5 m and 0.6011 at 1 m (0.375 to 0.379 under
        // #47). With the solid-angle weights (THE CONES, #191): 0.6264, 0.6192 and 0.6207, toward the arithmetic.
        // Right: 1.
        (measured / exact)
            .Should()
            .BeInRange(low, high, "the bound pins the planes' value, closer to 1 than #47");
    }

    [Theory]
    [InlineData(0.25f, 0.81, 0.85)]
    [InlineData(0.5f, 0.86, 0.90)]
    [InlineData(1f, 0.86, 0.90)]
    public void AWashAtAWallsEndShowsTodaysPinnedShareOfTheArithmetic(float cell, double low, double high)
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
        // Measured with the planes (#146): 0.7142 at 0.25 m, 0.7808 at 0.5 m and 0.7850 at 1 m (0.521 to 0.554 under
        // #47). With the separated taps (THE SEPARATED TAP, #191), whose closers fill the
        // share of the cone that their line does not pass: 0.8179, 0.8643 and 0.8686. With the solid-angle weights
        // (THE CONES, #191): 0.8294, 0.8783 and 0.8829, toward the arithmetic. Right: 1.
        (measured / exact)
            .Should()
            .BeInRange(low, high, "the bound pins the planes' value, closer to 1 than #47");
    }

    [Theory]
    [InlineData(0.25f, 0.105, 0.125)]
    [InlineData(0.5f, 0.082, 0.097)]
    [InlineData(1f, 0.083, 0.098)]
    public void TheLightBehindAWallsEndShowsTodaysPinnedShareOfTheLightInFront(float cell, double low, double high)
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
        // Measured with the planes (#146), whose taps pass whole or not at all: 0.0696 at 0.25 m, 0.0769 at 0.5 m and
        // 0.0780 at 1 m. With the mask's cover in the reader (volume.glsl, THE MASK'S COVER), whose shadow of the
        // wall's end column reaches a quarter column further: 0.0601, 0.0665 and 0.0673. With two masks per plane
        // (volume.glsl, THE TWO MASKS), whose read mask drops the touch bits beside the wall's set center bits, and the
        // read's cover edge of 15/32: 0.0907, 0.0759 and 0.0768. The 0.25 m value is the same at every read cover edge
        // from 1/4 to 1/2, so the read mask, not its edge, sets it. With the separated taps (THE SEPARATED TAP, #191):
        // 0.1080, 0.0842 and 0.0851. The rise is the cells at the wall's end whose own planes fill the share of their
        // separated taps: their line to the cell behind the end crosses the wall, so the wall's light fills the whole
        // closed share, although part of that cone passes the wall's end. With the solid-angle weights (THE CONES,
        // #191): 0.1147, 0.0894 and 0.0903. The light that wraps around the end lies in a few cones, and a per-cone
        // weight moves such light either way. Right: 0.
        (behind / front)
            .Should()
            .BeInRange(low, high, "the bound pins the planes' value, not a right value");
    }

    [Fact]
    public void AWashBesideAWallStepsByTodaysPinnedShareWhenTheFineGridsEdgeMovesOverIt()
    {
        // The 0.25 m grid's share is 1 up to 1.375 m from the camera and 0 from 1.625 m (#75). The receiver's face lies
        // 1.25 m ahead of the camera at z = -0.5 m and 1.75 m ahead of the camera at z = 0, one cell of the 0.5 m grid
        // back, so its read moves from the 0.25 m grid to the 0.5 m grid. Both grids' cell borders stay where they
        // were. The emitter wall at x = 0.45 m faces −x and spans its cells. The read region, 0.05 m to 0.25 m in
        // x, lies in the wall's layer of cells at 0.5 m (0 to 0.5 m) and outside it at 0.25 m (0.25 to 0.5 m).
        const float face = -1.75f;
        var wall = Wall.FacingMinusXAt(x: 0.45f, y0: -1.5f, y1: 1.5f, z0: face, z1: -0.25f);
        (double Measured, double Exact) At(float cameraZ) =>
            Wash(
                face: face,
                thickness: 0.08f,
                cameraZ: cameraZ,
                receiverMin: new(-1.5f, -1.5f),
                receiverMax: new(0.45f, 1.5f),
                inside: p => p.X > 0.05f && p.X < 0.25f && MathF.Abs(p.Y) < 0.5f,
                (wall, FacingMinusX)
            );
        (double fine, double exact) = At(cameraZ: -0.5f);
        (double coarse, _) = At(cameraZ: 0);
        double change = (coarse - fine) / fine;

        Report(
            $"wash beside a wall as the fine grid's edge moves over it: 0.25 m grid {fine / exact:G4}, 0.5 m grid {coarse / exact:G4} of the arithmetic, change {change:G4}"
        );
        // Measured with the planes (#146): 0.9744 of the arithmetic in the 0.25 m grid and 0.5528 in the 0.5 m grid,
        // change -0.4327 (-0.578 under #47): the receiver's top lies on the 0.5 m grid's row of cell centers, and the
        // wall's faces there saw none of that row (issue #148). With the field points (volume.glsl, THE FIELD POINT,
        // #157), which lie an eighth of a cell over the receiver: 0.734 in the 0.5 m grid, change -0.2468, near the
        // step of -0.2025 that the light volume reached before the planes. With the separated taps (THE SEPARATED TAP,
        // #191): change -0.2109. With the solid-angle weights (THE CONES, #191): -0.2016. Right: 0.
        change
            .Should()
            .BeInRange(-0.23, -0.19, "the bound pins a hand-over step of about a fifth, not a right value");
    }
}
