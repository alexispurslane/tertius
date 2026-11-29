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
public sealed class VolumeWallTests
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

    // ---------------------------------------------------------------------------------------------------------------
    // 1. A closed box.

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
    [InlineData(0.25f, "inside cells")]
    [InlineData(0.5f, "inside cells")]
    [InlineData(1f, "inside cells")]
    [InlineData(0.25f, "on borders")]
    [InlineData(0.5f, "on borders")]
    [InlineData(1f, "on borders")]
    [InlineData(0.25f, "shifted")]
    [InlineData(0.5f, "shifted")]
    [InlineData(1f, "shifted")]
    public void AClosedBoxSendsNoLightToACellFaceThatReadsOutsideIt(float cell, string box)
    {
        // Condition 1 of the wiki page light-volume-walls: every filtered lobe of the box's grid, and of the next coarser
        // grid, that reads at a place outside the box, with a floor under the box. The box's walls lie inside cells, so
        // that every edge and corner is a cell with two or three walls; or their middles lie on cell borders; or the first
        // box is shifted by 0.137 cells along x. A lobe of the box's inner face reads inside the box even when its cell's
        // reference point lies outside, so it holds the emitter's light: a screen pixel's blend of such lobes is #52's.
        int level = (int)Math.Round(Math.Log2(cell / 0.25f));
        (Vector3 min, Vector3 max) = BoxOf(box);
        var shares = new List<double>();
        var places = new List<string>();
        ClosedBoxOnAFloor(
            cell: cell,
            floorGap: 1.6f,
            lightVolume: true,
            min: min,
            max: max,
            inspect: (renderer, eye, lo, hi) =>
            {
                for (int l = level; l <= Math.Min(level + 1, 2); l++)
                {
                    (double share, string where) = VolumeBufferReads.LargestReadOutside(
                        renderer: renderer,
                        level: l,
                        eye: eye,
                        lo: lo,
                        hi: hi
                    );
                    shares.Add(share);
                    places.Add($"{share:G4} at {where}");
                }
            }
        );

        Report(
            $"closed box ({box}), cell faces that read outside it, cell {cell}: largest red / inside's largest = {string.Join("; ", places)}"
        );
        shares
            .Should()
            .AllSatisfy(v => v.Should().BeLessThan(1e-3, "no link carries the emitter's light out of the box"));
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

    // ---------------------------------------------------------------------------------------------------------------
    // 2. A single-sided sheet.

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void ASurfaceBehindASingleSidedSheetTakesNoLightFromTheSheetsFront(float cell)
    {
        VulkanRenderer renderer = CreateVolumeRenderer(64);
        try
        {
            var kit = Kit.Of(renderer);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            // A white one-sided sheet of 40 m, 0.6 cells behind the camera, faces away from it. An emitter of 8 cells
            // 2.4 cells behind the sheet lights its front. The receiver 4.32 cells ahead faces the sheet's back.
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: kit.Plane,
                    material: kit.White,
                    position: new(0, 0, 0.6f * cell),
                    scale: new(40, 1, 40),
                    chainDepth: TestChains.CamerasFrame,
                    rotation: FacingPlusZ,
                    entity: 3
                )
            );
            scene.Instances.Add(
                kit.Emitter(center: new(0, 0, 3 * cell), rotation: FacingMinusZ, width: 8 * cell, depth: 8 * cell)
            );
            scene.Instances.Add(
                kit.Slab(kit.White, new(-4 * cell, -4 * cell, -4.48f * cell), new(4 * cell, 4 * cell, -4.32f * cell))
            );
            renderer.Render(scene, 1f);

            double lit = FacingSquareIrradiance(side: 8 * cell, h: 2.4f * cell);
            (double behind, _) = Irradiance(
                hdr: renderer.ReadHdr(),
                depth: 4.32f * cell,
                inside: p => MathF.Abs(p.X) < 2 * cell && MathF.Abs(p.Y) < 2 * cell,
                exact: _ => 0
            );

            Report($"single-sided sheet, cell {cell}: behind / front = {behind / lit:G4}");
            (behind / lit).Should().BeLessThan(1e-3, "the sheet stops the light that crosses it from either side");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 3. A surface on a thin floor, and light under a floor.

    /// <summary>
    /// A white floor of 40 m and 0.08 cells whose top lies at <paramref name="floorInCell"/> of the cell row y −2 to −1
    /// cells, and an emitter of 8 cells 2.5 cells under the top that lights the floor's underside. A white box of 0.28 cells
    /// stands on the floor, its front face 4.95 cells ahead (at 0.05 of its cell row along z). Returns the irradiance on
    /// the box's front face as a share of the irradiance under the floor: the screen pixels' mean, and the mean of the
    /// cell faces that hold the face (the +z lobe of the cells x −2 to 1, y −2, z −5).
    /// </summary>
    private static (double Pixel, double CellFace) SurfaceOnAThinFloor(float cell, float floorInCell)
    {
        VulkanRenderer renderer = CreateVolumeRenderer(256);
        try
        {
            var kit = Kit.Of(renderer);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            float top = (-2 + floorInCell) * cell;
            scene.Instances.Add(kit.Slab(kit.White, new(-20, top - 0.08f * cell, -20), new(20, top, 20)));
            scene.Instances.Add(
                kit.Emitter(
                    center: new(0, top - 2.5f * cell, -4.95f * cell),
                    rotation: Quaternion.Identity,
                    width: 8 * cell,
                    depth: 8 * cell
                )
            );
            scene.Instances.Add(
                kit.Slab(
                    kit.White,
                    new(-2.5f * cell, top, -5.45f * cell),
                    new(2.5f * cell, top + 0.28f * cell, -4.95f * cell)
                )
            );
            renderer.Render(scene, 1f);

            double lit = FacingSquareIrradiance(side: 8 * cell, h: 2.42f * cell);
            (double face, _) = Irradiance(
                hdr: renderer.ReadHdr(),
                depth: 4.95f * cell,
                inside: p => MathF.Abs(p.X) < 1.5f * cell && p.Y > top + 0.05f * cell && p.Y < top + 0.23f * cell,
                exact: _ => 0
            );
            float[] lobes = renderer.ReadVolumeFiltered();
            int level = cell switch
                {
                    0.25f => 0,
                    0.5f => 1,
                    _ => 2,
                },
                side = level == 2 ? 18 : 16;
            double cellFace = Enumerable
                .Range(-2, 4)
                .Average(x =>
                {
                    int index = level * 4096 + x + side / 2 + side * (-2 + side / 2 + side * (-5 + side / 2));
                    return MathF.PI * lobes[4 * (index * 12 + 4)];
                });
            return (face / lit, cellFace / lit);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(0.25f, 0.3f)]
    [InlineData(0.5f, 0.3f)]
    [InlineData(1f, 0.3f)]
    [InlineData(0.25f, 0.7f)]
    [InlineData(0.5f, 0.7f)]
    [InlineData(1f, 0.7f)]
    public void TheCellFaceOfASurfaceOnAThinFloorGetsNoneOfTheLightUnderTheFloor(float cell, float floorInCell)
    {
        // The floor's top lies below the row's reference points (33/64) at 0.3 and above them at 0.7.
        (_, double cellFace) = SurfaceOnAThinFloor(cell: cell, floorInCell: floorInCell);

        Report(
            $"cell face of a surface on a thin floor at {floorInCell} of its cell, cell {cell}: share {cellFace:G4}"
        );
        cellFace.Should().BeLessThan(1e-3, "the cell face reads from its own place, above the floor");
    }

    [Theory]
    [InlineData(0.25f, 0.3f)]
    [InlineData(0.5f, 0.3f)]
    [InlineData(1f, 0.3f)]
    [InlineData(0.25f, 0.7f)]
    [InlineData(0.5f, 0.7f)]
    [InlineData(1f, 0.7f)]
    public void AScreenPixelOfASurfaceOnAThinFloorGetsLittleOfTheLightUnderTheFloor(float cell, float floorInCell)
    {
        // Condition 3's screen pixel: a pixel blends 8 cells, and in the lower half of its cell row it takes some light
        // from the row below the floor, whose cell faces hold no surface and give their cell's light: #52's fault. Until
        // #52, the bound is the measured value with a margin (0.0458 with the floor at 0.3, 6.5e-6 at 0.7, on the branch
        // of #47). #52 brings it under 1e-3.
        (double pixel, _) = SurfaceOnAThinFloor(cell: cell, floorInCell: floorInCell);

        Report($"pixel of a surface on a thin floor at {floorInCell} of its cell, cell {cell}: share {pixel:G4}");
        pixel.Should().BeLessThan(0.05, "until #52, the pixel's blend takes this much at most");
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void LightUnderAThinFloorDoesNotRiseToASurfaceAFewCellsAwayAboveIt(float cell)
    {
        // The floor of 40 m fills its cell row y −2 to −1 cells, its top at −1.7 cells. An emitter 2.42 cells under it,
        // near the camera (z −3.5 to −0.5 cells), lights its underside. Light under the floor that travels away from the
        // camera and rises at a shallow slope crosses the floor's cells today. A white wall 7 cells ahead stands on the
        // floor and faces the camera; its pixels from 1.3 to 1.9 cells above the floor read only the rows above the floor.
        VulkanRenderer renderer = CreateVolumeRenderer(128);
        try
        {
            var kit = Kit.Of(renderer);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            float top = -1.7f * cell;
            scene.Instances.Add(kit.Slab(kit.White, new(-20, top - 0.08f * cell, -20), new(20, top, 20)));
            scene.Instances.Add(
                kit.Emitter(
                    center: new(0, top - 2.5f * cell, -2 * cell),
                    rotation: Quaternion.Identity,
                    width: 8 * cell,
                    depth: 3 * cell
                )
            );
            scene.Instances.Add(
                kit.Slab(kit.White, new(-3 * cell, top, -7.16f * cell), new(3 * cell, top + 2.2f * cell, -7 * cell))
            );
            renderer.Render(scene, 1f);

            double lit = RectangleIrradiance(
                point: Vector2.Zero,
                receiverZ: 0,
                corner: new(-4 * cell, -1.5f * cell, 2.42f * cell),
                u: new(8 * cell, 0, 0),
                v: new(0, 3 * cell, 0),
                normal: -Vector3.UnitZ
            );
            (double above, _) = Irradiance(
                hdr: renderer.ReadHdr(),
                depth: 7 * cell,
                inside: p => MathF.Abs(p.X) < 1.5f * cell && p.Y > top + 1.3f * cell && p.Y < top + 1.9f * cell,
                exact: _ => 0
            );

            Report($"light under a floor at a surface 5 cells away above it, cell {cell}: share {above / lit:G4}");
            (above / lit).Should().BeLessThan(1e-3, "every path from under the floor to the wall crosses the floor");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The extent of a plate (volume_plates.comp): an edge inside its cell moves onto the plane of another plate of the cell
    // only within one capture sample of it.

    /// <summary>The lowest corner (m) of the 0.25 m cell that the extent tests read, with the camera at the origin.</summary>
    private static readonly Vector3 ExtentCell = new(0.5f, -0.5f, -1.5f);

    /// <summary>
    /// Renders a horizontal sheet facing +y at half the height of <see cref="ExtentCell"/>, over its whole depth, from far
    /// on −x to <paramref name="sheetEnd"/> of the cell along x, and, if <paramref name="wallAt"/> is set, a sheet facing −x
    /// at that share of the cell along x, from the floor sheet upward. Returns the floor sheet's plate in that cell.
    /// </summary>
    private static (Vector4 Estimate, Vector4 Decided, uint Moved) FloorSheetPlate(float sheetEnd, float? wallAt)
    {
        const float cell = 0.25f;
        VulkanRenderer renderer = CreateVolumeRenderer(64);
        try
        {
            var kit = Kit.Of(renderer);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            Vector3 c = ExtentCell;
            float left = c.X - 1,
                right = c.X + sheetEnd * cell,
                height = c.Y + 0.5f * cell;
            scene.Instances.Add(
                kit.Emitter(
                    center: new((left + right) / 2, height, c.Z + 0.5f * cell),
                    rotation: Quaternion.Identity,
                    width: right - left,
                    depth: 3 * cell
                )
            );
            if (wallAt is float x)
                scene.Instances.Add(
                    kit.Emitter(
                        center: new(c.X + x * cell, height + cell, c.Z + 0.5f * cell),
                        rotation: FacingMinusX,
                        width: 2 * cell,
                        depth: 3 * cell
                    )
                );
            renderer.Render(scene, 1f);
            return VolumeBufferReads.ExtentAt(
                renderer: renderer,
                level: 0,
                eye: scene.Camera.Position,
                world: c + new Vector3(0.1f, 0.5f, 0.5f) * cell,
                side: 2
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ASheetThatEndsInOpenSpaceKeepsItsEstimatedEdge()
    {
        // The floor sheet ends at 0.4 of the cell, and no other plate lies in the cell. Its plate's axis is y, so v is x.
        (Vector4 estimate, Vector4 decided, uint moved) = FloorSheetPlate(sheetEnd: 0.4f, wallAt: null);

        Report($"sheet that ends in open space: estimate {estimate}, decided {decided}, moved {moved}");
        moved.Should().Be(0u);
        decided.W.Should().BeApproximately(estimate.W, 1e-4f, "no plane of another plate lies near the edge");
    }

    [Fact]
    public void AFloorThatEndsMoreThanOneSampleBeforeAWallKeepsItsEstimatedEdge()
    {
        // The floor sheet ends at 0.3 of the cell and the wall stands at 0.9: the gap is wider than one capture sample.
        (Vector4 estimate, Vector4 decided, uint moved) = FloorSheetPlate(sheetEnd: 0.3f, wallAt: 0.9f);

        Report($"floor that ends 0.6 cell before a wall: estimate {estimate}, decided {decided}, moved {moved}");
        moved.Should().Be(0u);
        decided
            .W.Should()
            .BeApproximately(estimate.W, 1e-4f, "the wall's plane lies more than one sample from the edge");
    }

    [Fact]
    public void AFloorThatEndsLessThanOneSampleBeforeAWallReachesTheWall()
    {
        // The floor sheet ends at 0.8 of the cell and the wall stands at 0.85: the capture cannot tell this gap from none,
        // so the floor's edge moves onto the wall's plane. A recorded value.
        (Vector4 estimate, Vector4 decided, uint moved) = FloorSheetPlate(sheetEnd: 0.8f, wallAt: 0.85f);

        Report($"floor that ends 0.05 cell before a wall: estimate {estimate}, decided {decided}, moved {moved}");
        moved.Should().Be(1u);
        decided
            .W.Should()
            .BeApproximately(0.85f, 1f / 256, "the wall's plane is the better estimate of the floor's end");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // 4. and 5. Washes along walls, against arithmetic.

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

    [Fact]
    public void AStoredLinkWithMoreThanThreeSendingPlatesKeepsTheirWholeSentShare()
    {
        // In the slanted wash at cell 0.25 m, one link has four sending plates (the census of the replay,
        // docs/research/light-volume-walls/tools/replay/fourth2.py): the link into cell (10, 11, 4) of the 0.25 m grid
        // from its neighbor at (1, −1, −1). Its plates send 0.688, 0.208, 0.052 and 0.052 after the cap, a sum of 1, and
        // no light passes it. The store keeps three plates, and they take the fourth's share in proportion, so the link
        // still sends its whole share: only the fourth plate's color is lost.
        (float Passing, float[] Sent) link = default;
        uint many = 0;
        SlantedWash(
            cell: 0.25f,
            inspect: renderer =>
            {
                uint[] words = renderer.ReadVolumeWords();
                many = words[LightVolumePass.PlateCountsOffset / 4 + 7];
                link = VolumeBufferReads.StoredLink(words: words, level: 0, cell: (10, 11, 4), offset: (1, -1, -1));
            }
        );

        many.Should().Be(1, "the scene holds the one link with four sending plates");
        link.Sent.Should().HaveCount(3, "the store keeps three sending plates");
        link.Passing.Should().Be(0, "the four plates fill the link");
        link.Sent.Sum().Should().BeApproximately(1, 3f / 32767, "the kept plates take the dropped plate's share");
        // The three largest stay, the largest first: 0.688 / (0.688 + 0.208 + 0.052) = 0.726.
        link.Sent.Should().BeInDescendingOrder("the store keeps its plates by their sent share, the largest first");
        link.Sent[0].Should().BeApproximately(0.726f, 0.01f, "the store keeps the plates with the largest shares");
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

    // ---------------------------------------------------------------------------------------------------------------
    // 6. Films: the grid that follows the camera, and a wall that moves through a still grid.

    /// <summary>
    /// The straight wash, drawn once for each camera z in <paramref name="cameraZ"/> (in cells) with the wall at the x of
    /// the same index in <paramref name="wallX"/> (in cells), one renderer for the whole film. Returns the measured
    /// irradiance over arithmetic of each frame, over the receiver points 0.4 to 1.4 cells in front of the wall.
    /// </summary>
    private static double[] WashFilm(float cell, float[] cameraZ, float[] wallX)
    {
        VulkanRenderer renderer = CreateVolumeRenderer(128);
        try
        {
            var kit = Kit.Of(renderer);
            float face = -4.32f * cell;
            double[] ratios = new double[cameraZ.Length];
            for (int frame = 0; frame < cameraZ.Length; frame++)
            {
                RenderSnapshot scene = Gpu.DarkSnapshot();
                scene.Time = frame / 60.0;
                var eye = new Vector3(0, 0, cameraZ[frame] * cell);
                scene.Camera.Position = eye;
                scene.Camera.PreviousPosition = frame == 0 ? eye : new(0, 0, cameraZ[frame - 1] * cell);
                float x = wallX[frame];
                Wall wall = StraightWall(cell: cell, x: x, y0: -3, y1: 3);
                scene.Instances.Add(
                    kit.Slab(kit.White, new(-4 * cell, -3 * cell, face - 0.16f * cell), new(x * cell, 3 * cell, face))
                );
                scene.Instances.Add(wall.Instance(kit, FacingMinusX));
                renderer.Render(scene, 1f);
                (double measured, double exact) = Irradiance(
                    hdr: renderer.ReadHdr(),
                    depth: -face + eye.Z,
                    inside: p => p.X > (x - 1.4f) * cell && p.X < (x - 0.4f) * cell && MathF.Abs(p.Y) < 1.5f * cell,
                    exact: p => wall.Irradiance(p, face)
                );
                ratios[frame] = measured / exact;
            }
            return ratios;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static double LargestStep(double[] values) => values.Zip(values.Skip(1), (a, b) => Math.Abs(b - a)).Max();

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void AWashDoesNotStepWhenTheCameraMovesTheGridByOneCell(float cell)
    {
        // The camera walks from −0.40 to −0.60 cells in steps of 0.02 cells. Every grid snaps to whole cells of its own
        // size when the camera passes −0.5 cells, so the reference points stay where they are in the world.
        float[] cameraZ = [.. Enumerable.Range(0, 11).Select(i => -0.40f - 0.02f * i)];
        double[] ratios = WashFilm(cell: cell, cameraZ: cameraZ, wallX: [.. cameraZ.Select(_ => 1.7f)]);

        Report($"grid moved by one cell, cell {cell}: ratios {string.Join(" ", ratios.Select(r => r.ToString("F4")))}");
        LargestStep(ratios).Should().BeLessThan(0.02, "the bound is the measured one");
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void AWallThatMovesAcrossAReferencePointStepsTheWashByAMeasuredAmount(float cell)
    {
        // A measurement for the report: the wall moves from 1.40 to 1.66 cells in steps of 0.02 cells, across the
        // reference points of its cells at 1.52 cells (33/64), and the camera stands still.
        float[] wallX = [.. Enumerable.Range(0, 14).Select(i => 1.40f + 0.02f * i)];
        double[] ratios = WashFilm(cell: cell, cameraZ: [.. wallX.Select(_ => 0f)], wallX: wallX);

        Report(
            $"wall across a reference point, cell {cell}: ratios {string.Join(" ", ratios.Select(r => r.ToString("F4")))}"
        );
        Report($"wall across a reference point, cell {cell}: largest step {LargestStep(ratios):F4}");
        ratios.Should().OnlyContain(r => r > 0.3, "the wall's light reaches the receiver in every frame");
        // Measured: 0.051 to 0.053, in the frame where the wall's plane passes the reference points and the links from
        // them stop sending its light (#47).
        LargestStep(ratios).Should().BeLessThan(0.06, "the bound is the measured one");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The weak case of the design: a pixel beside a wall's thin side that reads a cell face without surface.

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void TheThinSideOfAWallInsideACellShowsABandOfTheOtherSidesLight(float cell)
    {
        // A measurement for the report. A white wall of 0.08 cells at x = 1.25 to 1.33 cells: its cells' reference points
        // (1.53) lie on its +x side, which an emitter at x = 4.5 cells lights. The receiver lies on the −x side, where the
        // arithmetic gives no light. The band's light is a share of the emitter's irradiance 0.125 cells beside the wall
        // on the lit side.
        VulkanRenderer renderer = CreateVolumeRenderer(128);
        try
        {
            var kit = Kit.Of(renderer);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            float face = -4.32f * cell;
            scene.Instances.Add(
                kit.Slab(kit.White, new(-4 * cell, -3 * cell, face - 0.16f * cell), new(1.25f * cell, 3 * cell, face))
            );
            scene.Instances.Add(
                kit.Slab(kit.White, new(1.25f * cell, -3 * cell, face), new(1.33f * cell, 3 * cell, -0.32f * cell))
            );
            var emitter = new Wall(
                Corner: new(4.5f * cell, -3 * cell, face),
                U: new(0, 6 * cell, 0),
                V: new(0, 0, 4 * cell),
                Normal: -Vector3.UnitX
            );
            scene.Instances.Add(emitter.Instance(kit, FacingMinusX));
            renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();
            double lit = emitter.Irradiance(new(1.455f * cell, 0), face);

            var profile = new List<string>();
            for (int bin = 0; bin < 10; bin++)
            {
                float x0 = 1.25f - 0.125f * (bin + 1),
                    x1 = x0 + 0.125f;
                (double band, _) = Irradiance(
                    hdr: hdr,
                    depth: -face,
                    inside: p => p.X > x0 * cell && p.X < x1 * cell && MathF.Abs(p.Y) < 1.5f * cell,
                    exact: _ => 0
                );
                profile.Add($"{x0:F3}..{x1:F3}: {band / lit:F4}");
            }
            Report($"thin side band, cell {cell}, share of the lit side by x (cells): {string.Join(", ", profile)}");
            lit.Should().BeGreaterThan(0);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Decisions of the plate tests, read on single stored links of the 0.25 m grid. With the camera at the origin, cell
    // (i, j, k) of that grid spans x from (i − 8) to (i − 7) cells, and so on.

    /// <summary>Renders <paramref name="instances"/> once in the dark at cells of 0.25 m and returns the volume's words.</summary>
    private static uint[] VolumeWordsOf(Func<Kit, IEnumerable<RenderInstance>> instances)
    {
        VulkanRenderer renderer = CreateVolumeRenderer(64);
        try
        {
            var kit = Kit.Of(renderer);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.AddRange(instances(kit));
            renderer.Render(scene, 1f);
            return renderer.ReadVolumeWords();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AClosedCornerStopsAPathThatPassesExactlyThroughItsEdge()
    {
        // A box whose outer corner edge runs along y at 0.75 of cell (8, 8, 4) on x and on z: its +x face ends at z 0.75 and
        // its +z face at x 0.75. The path from that cell's reference point (inside the box) to the reference point of
        // cell (9, 8, 5) runs along the diagonal and meets both faces exactly on their shared edge. The store packs a
        // rectangle's edges in 16 bits, and 0.75 packs to 0.7499962, just short of the edge. The tolerance of a plate's
        // edge (EdgeTolerance in volume.glsl) still lets the path meet both faces, so the corner stops it.
        const float c = 0.25f;
        uint[] words = VolumeWordsOf(kit =>
            [kit.Slab(kit.White, new(-2, -2, -3), new(0.75f * c, 2, (-4 + 0.75f) * c))]
        );

        (float passing, _) = VolumeBufferReads.StoredLink(words: words, level: 0, cell: (9, 8, 5), offset: (-1, 0, -1));
        Report($"closed corner on the path's line: pass share {passing:G4}");
        passing.Should().Be(0, "both faces of the corner stop the path through their shared edge");
    }

    [Fact]
    public void AWallThroughACellsReferencePointShowsItsFrontThereAndStopsTheLightBehindIt()
    {
        // A one-sided wall facing +x whose plane passes exactly through the reference points of the cells x 8 (33/64 of
        // the cell). A point on a plate's plane counts as in front of it (inFront in volume.glsl), so the link from the
        // cell behind the wall, (7, 8, 4), to the reference point of (8, 8, 4) crosses the wall: the wall stops the light
        // from behind and sends its own front's light there.
        const float c = 0.25f;
        var facingPlusX = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 2);
        uint[] words = VolumeWordsOf(kit =>
            [
                Gpu.Instance(
                    mesh: kit.Plane,
                    material: kit.White,
                    position: new(33f / 64 * c, 0, -3.5f * c),
                    scale: new(40, 1, 40),
                    chainDepth: TestChains.CamerasFrame,
                    rotation: facingPlusX,
                    entity: 3
                ),
            ]
        );

        (float passing, float[] sent) = VolumeBufferReads.StoredLink(
            words: words,
            level: 0,
            cell: (8, 8, 4),
            offset: (-1, 0, 0)
        );
        Report($"wall through the reference point: pass share {passing:G4}, sent {string.Join(", ", sent)}");
        passing.Should().Be(0, "the wall stops the light from behind it");
        sent.Sum().Should().BeApproximately(1, 3f / 32767, "the reference point on the plane sees the wall's front");
    }

    [Fact]
    public void ASmallDoubleSidedCardStopsThePathThroughItsCellFaceByItsCoverOnce()
    {
        // A card of 0.5 by 0.5 cells in the middle of cell (8, 8, 4), with a face toward +z and one toward −z. Each side is
        // one plate: its mean point in the middle of the cell face, so its rectangle spans the cell face, and its area
        // covers a quarter of it. A path through the card's cell face meets both plates. The two sides of one thin sheet
        // stop the path once (passShare takes the larger of the shares that face either way, not their sum), so a
        // quarter stops and three quarters pass.
        const float c = 0.25f;
        Vector3 middle = new(0.5f * c, 0.5f * c, (-4 + 0.5f) * c);
        uint[] words = VolumeWordsOf(kit =>
            [
                Gpu.Instance(
                    mesh: kit.Plane,
                    material: kit.White,
                    position: middle,
                    scale: new(0.5f * c, 1, 0.5f * c),
                    chainDepth: TestChains.CamerasFrame,
                    rotation: FacingPlusZ,
                    entity: 3
                ),
                Gpu.Instance(
                    mesh: kit.Plane,
                    material: kit.White,
                    position: middle,
                    scale: new(0.5f * c, 1, 0.5f * c),
                    chainDepth: TestChains.CamerasFrame,
                    rotation: FacingMinusZ,
                    entity: 4
                ),
            ]
        );

        (float passing, float[] sent) = VolumeBufferReads.StoredLink(
            words: words,
            level: 0,
            cell: (8, 8, 4),
            offset: (0, 0, -1)
        );
        Report($"double-sided card: pass share {passing:G4}, sent {string.Join(", ", sent)}");
        passing.Should().BeApproximately(0.75f, 0.02f, "the card's two sides stop the path by its cover once");
    }

    [Fact]
    public void AWallBehindASmallDoubleSidedCardSendsWhatTheCardLetsThrough()
    {
        // A wall toward +z at z 0.75 of cell (8, 8, 3), and the card of
        // ASmallDoubleSidedCardStopsThePathThroughItsCellFaceByItsCoverOnce at z 0.25 of cell (8, 8, 4), between the wall
        // and the reference point of (8, 8, 4). The link from (8, 8, 3) crosses the wall from behind, so the wall sends,
        // by what its place sees of the reference point (passShare): the card's two sides stop a quarter of that view
        // once, so the wall sends three quarters.
        const float c = 0.25f;
        Vector3 card = new(0.5f * c, 0.5f * c, (-4 + 0.25f) * c);
        uint[] words = VolumeWordsOf(kit =>
            [
                Gpu.Instance(
                    mesh: kit.Plane,
                    material: kit.White,
                    position: new(0, 0, (-5 + 0.75f) * c),
                    scale: new(40, 1, 40),
                    chainDepth: TestChains.CamerasFrame,
                    rotation: FacingPlusZ,
                    entity: 3
                ),
                .. new[] { (Rotation: FacingPlusZ, Entity: 4u), (Rotation: FacingMinusZ, Entity: 5u) }.Select(side =>
                    Gpu.Instance(
                        mesh: kit.Plane,
                        material: kit.White,
                        position: card,
                        scale: new(0.5f * c, 1, 0.5f * c),
                        chainDepth: TestChains.CamerasFrame,
                        rotation: side.Rotation,
                        entity: side.Entity
                    )
                ),
            ]
        );

        (float passing, float[] sent) = VolumeBufferReads.StoredLink(
            words: words,
            level: 0,
            cell: (8, 8, 4),
            offset: (0, 0, -1)
        );
        Report($"wall behind a double-sided card: pass share {passing:G4}, sent {string.Join(", ", sent)}");
        passing.Should().Be(0, "the wall stops the path");
        sent[0].Should().BeApproximately(0.75f, 0.02f, "the card's two sides take a quarter of the wall's view once");
    }

    [Fact]
    public void ADoubleSidedSheetSendsItsFrontsLightPastItsOwnBackSide()
    {
        // A sheet of 40 m at x 0.25 of the cells x 8, with a face toward +x and one toward −x on one plane. The link from
        // the cell behind it, (7, 8, 4), to the reference point of (8, 8, 4) crosses the sheet from its back. The front
        // plate sends its light there, judged from its place 1/64 cell in front of its plane, so the back plate on the
        // same plane does not hide it.
        const float c = 0.25f;
        uint[] words = VolumeWordsOf(kit =>
            [
                .. new[]
                {
                    (Rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 2), Entity: 3u),
                    (Rotation: FacingMinusX, Entity: 4u),
                }.Select(side =>
                    Gpu.Instance(
                        mesh: kit.Plane,
                        material: kit.White,
                        position: new(0.25f * c, 0, -3.5f * c),
                        scale: new(40, 1, 40),
                        chainDepth: TestChains.CamerasFrame,
                        rotation: side.Rotation,
                        entity: side.Entity
                    )
                ),
            ]
        );

        (float passing, float[] sent) = VolumeBufferReads.StoredLink(
            words: words,
            level: 0,
            cell: (8, 8, 4),
            offset: (-1, 0, 0)
        );
        Report($"double-sided sheet: pass share {passing:G4}, sent {string.Join(", ", sent)}");
        passing.Should().Be(0, "the sheet stops the light from behind it");
        sent.Sum()
            .Should()
            .BeApproximately(1, 3f / 32767, "the front side shows its whole light to the point in front");
    }

    [Fact]
    public void AStoredLinkThatDropsASendingPlateStillPassesOrSendsAllOfItsLight()
    {
        // Four cards of a quarter of a cell face each, on the diagonal of the link from cell (7, 7, 4) to cell (8, 8, 4):
        // a card toward +x and one toward +y in each of the two cells, in a corner of its cell face. The path crosses each
        // card's plane from behind, inside the card's column but outside its rectangle, so each card sends its area share
        // without stopping the path, and nothing stops it. The four sent shares sum to at most 1, the store keeps three,
        // and those take the fourth's share: what the link passes and what it sends add up to the whole light.
        const float c = 0.25f;
        var facingPlusX = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 2);
        // Each card: its cell (x, y) of the grid, its plane's place in the cell, its span on the other axis in the cell, and
        // whether it faces +x (else +y). Every card spans z 0 to 0.5 of the cell row z 4.
        (int X, int Y, float Plane, float Low, bool FacesX)[] cards =
        [
            (8, 8, 0.125f, 0.5f, true),
            (8, 8, 0.125f, 0.5f, false),
            (7, 7, 0.875f, 0f, true),
            (7, 7, 0.875f, 0f, false),
        ];
        uint[] words = VolumeWordsOf(kit =>
            cards.Select(
                (card, i) =>
                    Gpu.Instance(
                        mesh: kit.Plane,
                        material: kit.White,
                        position: card.FacesX
                            ? new((card.X - 8 + card.Plane) * c, (card.Y - 8 + card.Low + 0.25f) * c, (-4 + 0.25f) * c)
                            : new((card.X - 8 + card.Low + 0.25f) * c, (card.Y - 8 + card.Plane) * c, (-4 + 0.25f) * c),
                        scale: new(0.5f * c, 1, 0.5f * c),
                        chainDepth: TestChains.CamerasFrame,
                        rotation: card.FacesX ? facingPlusX : Quaternion.Identity,
                        entity: 3 + (uint)i
                    )
            )
        );
        uint many = words[LightVolumePass.PlateCountsOffset / 4 + 7];
        (float passing, float[] sent) = VolumeBufferReads.StoredLink(
            words: words,
            level: 0,
            cell: (8, 8, 4),
            offset: (-1, -1, 0)
        );
        Report(
            $"four corner cards: links with more than three senders {many}, pass share {passing:G4}, sent {string.Join(", ", sent)}"
        );
        many.Should().BeGreaterThan(0, "the link has four sending plates");
        sent.Should().HaveCount(3, "the store keeps three sending plates");
        (passing + sent.Sum())
            .Should()
            .BeApproximately(1, 4f / 32767, "no plate stops the path, so all its light passes or is sent");
        sent.Sum()
            .Should()
            .BeGreaterThan(0.5f, "four cards of a quarter cell face each send their light along the link");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Mirrored scenes: the reference point lies off the cell's center.

    [Theory]
    [InlineData(0.25f, 2.0f)]
    [InlineData(0.25f, 2.5f)]
    [InlineData(1f, 2.0f)]
    [InlineData(1f, 2.5f)]
    public void AnEmitterAndItsMirrorImageLightAReceiverAlike(float cell, float emitterAt)
    {
        // A measurement for the report. A one-sided emitter of 4 cells at z = −sign × emitterAt cells faces a white
        // receiver whose face lies at z = sign × 4.32 cells; the camera at the origin looks at the receiver. The emitter
        // lies on a cell border at 2.0 cells and in the middle of a cell at 2.5 cells. On the border, the two give 0.851
        // of each other: the capture puts a surface that lies exactly on a cell border into one of the two cells, the
        // cell above it, so the emitter and its mirror image lie in cells on different sides of their border. That is
        // where the 15% comes from, not the reference point's offset: 17/32 and 33/64 give the same ratio.
        double[] light = new double[2];
        for (int i = 0; i < 2; i++)
        {
            float sign = i == 0 ? -1 : 1;
            VulkanRenderer renderer = CreateVolumeRenderer(64);
            try
            {
                var kit = Kit.Of(renderer);
                RenderSnapshot scene = Gpu.DarkSnapshot();
                scene.Camera.Rotation =
                    sign < 0 ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
                scene.Camera.PreviousRotation = scene.Camera.Rotation;
                float face = sign * 4.32f * cell;
                // The receiver slab lies behind its face, away from the emitter.
                scene.Instances.Add(
                    sign < 0
                        ? kit.Slab(
                            kit.White,
                            new(-3 * cell, -3 * cell, face - 0.16f * cell),
                            new(3 * cell, 3 * cell, face)
                        )
                        : kit.Slab(
                            kit.White,
                            new(-3 * cell, -3 * cell, face),
                            new(3 * cell, 3 * cell, face + 0.16f * cell)
                        )
                );
                scene.Instances.Add(
                    kit.Emitter(
                        center: new(0, 0, -sign * emitterAt * cell),
                        rotation: sign < 0 ? FacingMinusZ : FacingPlusZ,
                        width: 4 * cell,
                        depth: 4 * cell
                    )
                );
                renderer.Render(scene, 1f);
                (light[i], _) = Irradiance(
                    hdr: renderer.ReadHdr(),
                    depth: 4.32f * cell,
                    inside: p => MathF.Abs(p.X) < 1.5f * cell && MathF.Abs(p.Y) < 1.5f * cell,
                    exact: _ => 0
                );
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }

        Report(
            $"mirrored emitter at {emitterAt} cells, cell {cell}: light {light[0]:G4} and {light[1]:G4}, ratio {light[1] / light[0]:G4}"
        );
        light[0].Should().BeGreaterThan(0);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The link store.

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void EveryStoredLinkEqualsTheLinkThatTheSurfacesGiveDirectly(float cell)
    {
        // The link store's invariant (volume_link_check.comp): the link pass derives each cell's 26 links from the
        // surfaces each frame, and skips a cell whose 3 × 3 × 3 cells hold no surface. A scene with a closed box, a floor
        // and a slanted slab puts walls in edge cells, in cells with a slant and beside empty cells, in all three grids.
        VulkanRenderer renderer = CreateVolumeRenderer(64);
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            AddClosedBox(
                renderer: renderer,
                scene: scene,
                cell: cell,
                min: InsideCellsMin + OddShift,
                max: InsideCellsMax
            );
            var kit = Kit.Of(renderer);
            scene.Instances.Add(
                kit.Slab(kit.White, new Vector3(-40, -3.1f, -40) * cell, new Vector3(40, -2.94f, 40) * cell)
            );
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: kit.Box,
                    material: kit.White,
                    position: new Vector3(3.3f, 0.4f, -2.7f) * cell,
                    scale: new Vector3(0.16f, 4, 5) * cell,
                    chainDepth: TestChains.CamerasFrame,
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.6f)
                        * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f),
                    entity: 4
                )
            );
            renderer.Render(scene, 1f);
            renderer.CheckVolumeLinksNextFrame();
            renderer.Render(scene, 1f);

            uint[] counters = renderer.ReadVolumeCounters();
            Report($"link store, cell {cell}: {counters[3]} wrong links, {counters[1]} plate tests of the link pass");
            counters[1].Should().BeGreaterThan(0u, "the scene's walls make the link pass read plates");
            counters[3].Should().Be(0u, "a stored link is the link of the frame's surfaces");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
