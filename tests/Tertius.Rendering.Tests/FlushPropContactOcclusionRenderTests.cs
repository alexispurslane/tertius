using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Bent-cone contact occlusion for distant flush bright props on rough grazing floors (#423): verifies that a flush
/// bright crate on a distant rough semi-metallic floor recovers its path-traced grazing specular and medium-range
/// diffuse contact shadow without over-darkening open floors, white-furnace junctions (#308), probe-seen close walls,
/// or distant backgrounds behind foreground silhouettes.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class FlushPropContactOcclusionRenderTests
{
    private const int Width = 640;
    private const int Height = 360;
    private const int SettlingFrames = 90;
    private const float DeckFloorY = -2.2f;
    private const float CrateFrontZ = -26f;

    private static readonly MaterialDesc DeckFloorMaterial = new(
        BaseColor: new(x: 0.075f, y: 0.075f, z: 0.075f, w: 1),
        Roughness: 0.64f,
        Reflectance: 0.5f,
        Model: new StandardShading(Metallic: 0.44f)
    );

    private static readonly MaterialDesc BrightCrateMaterial = new(
        BaseColor: new(x: 0.75f, y: 0.75f, z: 0.75f, w: 1),
        Roughness: 0.65f,
        Reflectance: 0.5f
    );

    private static readonly MaterialDesc DimBayWallMaterial = new(
        BaseColor: new(x: 0.12f, y: 0.12f, z: 0.12f, w: 1),
        Roughness: 0.85f,
        Reflectance: 0.5f
    );

    private static readonly MaterialDesc WhiteRoughFloorMaterial = new(
        BaseColor: Vector4.One,
        Roughness: 0.64f,
        Reflectance: 0.5f
    );

    private static readonly MaterialDesc WhiteRoughMetalMaterial = new(
        BaseColor: Vector4.One,
        Roughness: 0.64f,
        Reflectance: 0.5f,
        Model: new StandardShading(Metallic: 1f)
    );

    private static readonly MaterialDesc DarkWallMaterial = new(
        BaseColor: new(x: 0.04f, y: 0.04f, z: 0.04f, w: 1),
        Roughness: 1,
        Reflectance: 0
    );

    private static readonly MaterialDesc WhiteMatteMaterial = new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0);

    private static VulkanRenderer CreateRenderer(
        bool contactOcclusion,
        bool screenProbes = true,
        int contactOcclusionSlices = 2
    ) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: screenProbes,
            contactOcclusion: contactOcclusion,
            contactOcclusionSlices: contactOcclusionSlices,
            cascadedLights: 0
        );

    private static RenderInstance Slab(MeshId box, MaterialId material, Vector3 min, Vector3 max, uint entity) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: (min + max) / 2,
            scale: max - min,
            chainDepth: TestChains.CamerasFrame,
            entity: entity
        );

    private static Quaternion PitchToward(float targetY, float distance) =>
        Gpu.PitchDown(MathF.Atan2(-targetY, distance));

    private static float Luminance(float[] hdr, int pixel) =>
        0.2126f * hdr[4 * pixel] + 0.7152f * hdr[4 * pixel + 1] + 0.0722f * hdr[4 * pixel + 2];

    private static float MeanLuminance(float[] hdr, List<(int X, int Y)> pixels) =>
        pixels.Average(p => Luminance(hdr, p.Y * Width + p.X));

    private static Vector3 CameraRay(int x, int y, Quaternion look)
    {
        float halfHeight = MathF.Tan(Gpu.Fov / 2);
        float halfWidth = halfHeight * Width / Height;
        float u = (x + 0.5f) / Width * 2 - 1;
        float v = 1 - (y + 0.5f) / Height * 2;
        var local = Vector3.Normalize(new(u * halfWidth, v * halfHeight, -1));
        return Vector3.Transform(local, look);
    }

    private static List<(int X, int Y)> FloorPatch(Quaternion look, float[] dzValues, float[] xValues)
    {
        List<(int X, int Y)> pixels = [];
        foreach (float dz in dzValues)
        foreach (float x in xValues)
        {
            Vector2 p = Gpu.Project(
                point: new(x, DeckFloorY, CrateFrontZ + dz),
                cameraRotation: look,
                width: Width,
                height: Height
            );
            pixels.Add(((int)p.X, (int)p.Y));
        }
        return pixels;
    }

    private static float[] SettleScene(
        bool contactOcclusion,
        Func<VulkanRenderer, RenderSnapshot> buildScene,
        int frames = SettlingFrames,
        bool screenProbes = true,
        string? dumpRoot = null
    )
    {
        VulkanRenderer renderer = CreateRenderer(contactOcclusion, screenProbes);
        try
        {
            if (dumpRoot != null)
                renderer.SceneDump = new(dumpRoot, [frames - 1]);
            RenderSnapshot scene = buildScene(renderer);
            for (int frame = 0; frame < frames; frame++)
            {
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
            }
            return renderer.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Builds a distant rough semi-metallic bay floor lit indirectly by a bright overhead dome opening behind a flush
    /// 1.8 m bright crate at z = -26 m (camera 2.2 m above the floor, ~4.8 deg grazing angle).
    /// </summary>
    private static RenderSnapshot GrazingDeckScene(VulkanRenderer renderer, out Quaternion look)
    {
        look = PitchToward(DeckFloorY + 0.6f, -CrateFrontZ);
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
        MaterialId floor = renderer.CreateMaterial(DeckFloorMaterial);
        MaterialId crate = renderer.CreateMaterial(BrightCrateMaterial);
        MaterialId wall = renderer.CreateMaterial(DimBayWallMaterial);
        MaterialId dome = renderer.CreateMaterial(
            new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(30, 30, 30))
        );
        RenderSnapshot scene = Gpu.DarkSnapshot();
        scene.Lights.Clear();
        scene.Camera.Rotation = look;
        scene.Camera.PreviousRotation = look;
        AddDeckGeometry(scene: scene, box: box, floor: floor, crate: crate, wall: wall);
        AddDeckSkylights(scene, plane, dome);
        return scene;
    }

    private static void AddDeckGeometry(
        RenderSnapshot scene,
        MeshId box,
        MaterialId floor,
        MaterialId crate,
        MaterialId wall
    )
    {
        scene.Instances.Add(
            Slab(
                box: box,
                material: floor,
                min: new(-25, DeckFloorY - 0.2f, -45),
                max: new(25, DeckFloorY, 5),
                entity: 1
            )
        );
        scene.Instances.Add(
            Slab(
                box: box,
                material: crate,
                min: new(-0.9f, DeckFloorY, CrateFrontZ - 1.8f),
                max: new(0.9f, DeckFloorY + 1.8f, CrateFrontZ),
                entity: 2
            )
        );
        scene.Instances.Add(
            Slab(
                box: box,
                material: wall,
                min: new(-25, DeckFloorY, -45.2f),
                max: new(25, DeckFloorY + 12, -45),
                entity: 3
            )
        );
        scene.Instances.Add(
            Slab(
                box: box,
                material: wall,
                min: new(-25.2f, DeckFloorY, -45),
                max: new(-25, DeckFloorY + 12, 5),
                entity: 4
            )
        );
        scene.Instances.Add(
            Slab(
                box: box,
                material: wall,
                min: new(25, DeckFloorY, -45),
                max: new(25.2f, DeckFloorY + 12, 5),
                entity: 5
            )
        );
    }

    private static void AddDeckSkylights(RenderSnapshot scene, MeshId plane, MaterialId dome)
    {
        scene.Instances.Add(
            Gpu.Instance(
                mesh: plane,
                material: dome,
                position: new(0, DeckFloorY + 8, -36),
                scale: new(36, 1, 24),
                chainDepth: TestChains.CamerasFrame,
                rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI),
                entity: 6
            )
        );
        scene.Instances.Add(
            Gpu.Instance(
                mesh: plane,
                material: dome,
                position: new(0, DeckFloorY + 5, -44.5f),
                scale: new(36, 1, 8),
                chainDepth: TestChains.CamerasFrame,
                rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2),
                entity: 7
            )
        );
    }

    private static float[] TracePixels(string dumpRoot, List<(int X, int Y)> pixels, Quaternion look)
    {
        double[] rays = new double[6 * pixels.Count];
        int cursor = 0;
        foreach ((int x, int y) in pixels)
        {
            Vector3 d = CameraRay(x, y, look);
            rays[cursor++] = 0;
            rays[cursor++] = 0;
            rays[cursor++] = 0;
            rays[cursor++] = d.X;
            rays[cursor++] = d.Y;
            rays[cursor++] = d.Z;
        }
        string dump = SceneDump.FolderOf(root: dumpRoot, renderer: 0, frame: SettlingFrames - 1);
        byte[] raw = PathTracer.Run(dump: dump, mode: "ray", input: rays, samples: 1024);
        return System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(raw).ToArray();
    }

    /// <summary>
    /// On a distant rough semi-metallic floor (roughness 0.64, above ScreenTrace.MaxRoughness), a flush bright crate
    /// blocks grazing specular reflection and medium-range diffuse bounce right in front of its base. With bent-cone
    /// horizon occlusion over adaptive probe-footprint reach, the foot band darkens substantially toward the
    /// path-traced reference while the open floor stays close to unoccluded light.
    /// </summary>
    [Fact]
    public void AFarFlushBrightPropOnARoughGrazingFloorMatchesThePathTracesContactDarkening()
    {
        string dumpRoot = Directory.CreateTempSubdirectory("tertius-423-deck-").FullName;
        try
        {
            Quaternion look = default;
            float[] on = SettleScene(
                contactOcclusion: true,
                buildScene: r => GrazingDeckScene(r, out look),
                dumpRoot: dumpRoot
            );
            float[] off = SettleScene(contactOcclusion: false, buildScene: r => GrazingDeckScene(r, out _));

            List<(int X, int Y)> footPixels = FloorPatch(look, [0.35f, 0.65f, 0.95f], [-0.45f, 0f, 0.45f]);
            List<(int X, int Y)> openPixels = FloorPatch(look, [6.5f, 8.0f, 9.5f], [-0.45f, 0f, 0.45f]);
            float[] traced = TracePixels(dumpRoot, [.. footPixels, .. openPixels], look);

            float ptFoot = Enumerable.Range(0, footPixels.Count).Average(i => Luminance(traced, i));
            float ptOpen = Enumerable.Range(footPixels.Count, openPixels.Count).Average(i => Luminance(traced, i));
            float onFoot = MeanLuminance(on, footPixels);
            float onOpen = MeanLuminance(on, openPixels);
            float offFoot = MeanLuminance(off, footPixels);
            float offOpen = MeanLuminance(off, openPixels);

            float ptRatio = ptFoot / ptOpen;
            float onRatio = onFoot / onOpen;
            float offRatio = offFoot / offOpen;

            TestReport.Write(
                $"far flush crate foot/open luminance ratio: path trace {ptRatio:F3} ({ptFoot:F3}/{ptOpen:F3}), "
                    + $"contact occlusion on {onRatio:F3} ({onFoot:F3}/{onOpen:F3}), off {offRatio:F3} ({offFoot:F3}/{offOpen:F3})"
            );

            ptRatio
                .Should()
                .BeLessThan(0.55f, "the path trace shows a strong grazing contact shadow at the crate base");
            onRatio
                .Should()
                .BeInRange(
                    ptRatio,
                    0.85f,
                    "L-space bent-cone horizon occlusion must ground the flush bright crate without crushing past the path trace"
                );
            onRatio
                .Should()
                .BeLessThan(offRatio - 0.25f, "contact occlusion must substantially darken the crate foot over off");
            (onOpen / offOpen)
                .Should()
                .BeInRange(0.92f, 1.08f, "the open grazing floor away from the crate must keep its light");
        }
        finally
        {
            Directory.Delete(dumpRoot, recursive: true);
        }
    }

    private static RenderSnapshot WallFloorJunctionScene(
        VulkanRenderer renderer,
        MaterialDesc floorMaterial,
        MaterialDesc wallMaterial,
        Quaternion look,
        Vector3 skyColor
    )
    {
        const float floorTop = -1.5f;
        const float wallFace = 1.5f;
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId floor = renderer.CreateMaterial(floorMaterial);
        MaterialId wall = renderer.CreateMaterial(wallMaterial);
        RenderSnapshot scene = Gpu.Snapshot(Vector3.UnitY);
        scene.Lights.Clear();
        scene.Ambient = new()
        {
            SkyColor = skyColor,
            GroundColor = skyColor,
            Intensity = 1,
        };
        scene.Instances.Add(
            Slab(box: box, material: floor, min: new(-10, floorTop - 0.2f, -30), max: new(10, floorTop, 4), entity: 1)
        );
        scene.Instances.Add(
            Slab(
                box: box,
                material: wall,
                min: new(wallFace, floorTop, -30),
                max: new(wallFace + 0.2f, floorTop + 3, 4),
                entity: 2
            )
        );
        scene.Camera.Rotation = look;
        scene.Camera.PreviousRotation = look;
        return scene;
    }

    /// <summary>
    /// Under a uniform white sky (a white furnace), a 90-degree junction between a white wall and a rough specular
    /// white floor must keep its light at every pixel along the crease: specular and diffuse bent-cone occlusion must
    /// not reintroduce #308's dark line.
    /// </summary>
    [Fact]
    public void AWhiteFurnaceCornerWithRoughSpecularFloorKeepsItsLight()
    {
        Quaternion look =
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, -20 * MathF.PI / 180) * Gpu.PitchDown(12 * MathF.PI / 180);
        float[] on = SettleScene(
            contactOcclusion: true,
            buildScene: r =>
                WallFloorJunctionScene(
                    renderer: r,
                    floorMaterial: WhiteRoughFloorMaterial,
                    wallMaterial: WhiteMatteMaterial,
                    look: look,
                    skyColor: Vector3.One
                )
        );
        float[] off = SettleScene(
            contactOcclusion: false,
            buildScene: r =>
                WallFloorJunctionScene(
                    renderer: r,
                    floorMaterial: WhiteRoughFloorMaterial,
                    wallMaterial: WhiteMatteMaterial,
                    look: look,
                    skyColor: Vector3.One
                )
        );
        List<string> dark = [];
        for (float ahead = 1.5f; ahead <= 4; ahead += 0.25f)
        {
            Vector2 pixel = Gpu.Project(
                point: new(1.5f, -1.5f, -ahead),
                cameraRotation: look,
                width: Width,
                height: Height
            );
            for (int y = (int)pixel.Y - 4; y <= (int)pixel.Y + 4; y++)
            {
                int at = y * Width + (int)pixel.X;
                float ratio = Luminance(on, at) / MathF.Max(Luminance(off, at), 1e-6f);
                if (ratio < 0.92f)
                    dark.Add($"({(int)pixel.X}, {y}) keeps {ratio:F3}");
            }
        }
        Assert.True(
            dark.Count == 0,
            $"white-furnace rough-floor junction pixels below 0.92 of unoccluded light: {string.Join(", ", dark)}"
        );
    }

    /// <summary>
    /// Under a uniform white sky, a flush white matte crate on a rough white metallic floor (100 % specular) must keep
    /// its full furnace radiance at the crate foot: the blocker bounce must include both the probe's upper-hemisphere
    /// irradiance and the floor's own leaving radiance over the blocker's lower hemisphere (#423).
    /// </summary>
    [Fact]
    public void AWhiteFurnaceRoughMetallicFloorAtAFlushWhiteCrateKeepsItsLight()
    {
        Quaternion look = PitchToward(DeckFloorY + 0.6f, -CrateFrontZ);
        RenderSnapshot BuildFurnace(VulkanRenderer renderer)
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId floor = renderer.CreateMaterial(WhiteRoughMetalMaterial);
            MaterialId crate = renderer.CreateMaterial(WhiteMatteMaterial);
            RenderSnapshot scene = Gpu.Snapshot(Vector3.UnitY);
            scene.Lights.Clear();
            scene.Ambient = new()
            {
                SkyColor = Vector3.One,
                GroundColor = Vector3.One,
                Intensity = 1,
            };
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: floor,
                    min: new(-25, DeckFloorY - 0.2f, -45),
                    max: new(25, DeckFloorY, 5),
                    entity: 1
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: crate,
                    min: new(-0.9f, DeckFloorY, CrateFrontZ - 1.8f),
                    max: new(0.9f, DeckFloorY + 1.8f, CrateFrontZ),
                    entity: 2
                )
            );
            scene.Camera.Rotation = look;
            scene.Camera.PreviousRotation = look;
            return scene;
        }

        float[] on = SettleScene(contactOcclusion: true, buildScene: BuildFurnace);
        float[] off = SettleScene(contactOcclusion: false, buildScene: BuildFurnace);
        List<(int X, int Y)> footPixels = FloorPatch(look, [0.45f, 0.85f, 1.25f], [-0.45f, 0f, 0.45f]);
        float ratio = MeanLuminance(on, footPixels) / MeanLuminance(off, footPixels);
        TestReport.Write($"white-furnace rough metallic crate foot on/off: {ratio:F3}");
        ratio
            .Should()
            .BeGreaterThan(
                0.90f,
                "two-hemisphere blocker bounce must preserve white-furnace radiance on a rough metallic floor"
            );
    }

    /// <summary>
    /// At a close dark wall-floor junction on a rough metallic floor, screen probes already see the dark wall blocking
    /// the grazing reflection. Normalizing rough-specular contact occlusion by per-probe specOpen packed in the fourth
    /// fp16 slot prevents double-darkening the junction (#423).
    /// </summary>
    [Fact]
    public void ACloseDarkWallOnARoughMetallicFloorDoesNotDoubleDarkenWhatProbesAlreadySee()
    {
        Quaternion look = Gpu.PitchDown(10 * MathF.PI / 180);
        const float floorTop = -0.55f;
        const float wallZ = -2.8f;
        RenderSnapshot BuildCloseWall(VulkanRenderer renderer)
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId floor = renderer.CreateMaterial(WhiteRoughMetalMaterial);
            MaterialId wall = renderer.CreateMaterial(DarkWallMaterial);
            RenderSnapshot scene = Gpu.Snapshot(Vector3.UnitY);
            scene.Lights.Clear();
            scene.Ambient = new()
            {
                SkyColor = new(4, 4, 4),
                GroundColor = new(4, 4, 4),
                Intensity = 1,
            };
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: floor,
                    min: new(-10, floorTop - 0.2f, -12),
                    max: new(10, floorTop, 4),
                    entity: 1
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: wall,
                    min: new(-10, floorTop, wallZ - 0.2f),
                    max: new(10, floorTop + 3, wallZ),
                    entity: 2
                )
            );
            scene.Camera.Rotation = look;
            scene.Camera.PreviousRotation = look;
            return scene;
        }

        float[] on = SettleScene(contactOcclusion: true, buildScene: BuildCloseWall);
        float[] off = SettleScene(contactOcclusion: false, buildScene: BuildCloseWall);
        List<(int X, int Y)> foot = [];
        foreach (float dz in new[] { 0.05f, 0.09f, 0.13f })
        foreach (float x in new[] { -0.3f, 0f, 0.3f })
        {
            Vector2 p = Gpu.Project(
                point: new(x, floorTop, wallZ + dz),
                cameraRotation: look,
                width: Width,
                height: Height
            );
            foot.Add(((int)p.X, (int)p.Y));
        }
        float ratio = MeanLuminance(on, foot) / MeanLuminance(off, foot);
        TestReport.Write($"close dark wall on rough metal foot on/off: {ratio:F3}");
        ratio
            .Should()
            .BeGreaterThan(
                0.45f,
                "per-probe specOpen normalization must stop contact occlusion from double-darkening a probe-seen wall"
            );
    }

    private static RenderSnapshot CloseEmissiveWallScene(
        VulkanRenderer renderer,
        Quaternion look,
        float floorTop,
        float wallZ
    )
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId floor = renderer.CreateMaterial(
            new(
                BaseColor: Vector4.One,
                Roughness: 0.51f,
                Reflectance: 0.5f,
                Model: new StandardShading(Metallic: 1f)
            )
        );
        MaterialId wall = renderer.CreateMaterial(
            new(BaseColor: new(x: 0, y: 0, z: 0, w: 1), Roughness: 0.9f, Reflectance: 0, Emissive: new(6f, 6f, 6f))
        );
        RenderSnapshot scene = Gpu.Snapshot(Vector3.UnitY);
        scene.Lights.Clear();
        scene.Ambient = new()
        {
            SkyColor = new(0.2f, 0.2f, 0.2f),
            GroundColor = new(0.2f, 0.2f, 0.2f),
            Intensity = 1,
        };
        scene.Instances.Add(
            Slab(
                box: box,
                material: floor,
                min: new(-4, floorTop - 0.2f, wallZ),
                max: new(4, floorTop, wallZ + 0.05f),
                entity: 1
            )
        );
        scene.Instances.Add(
            Slab(
                box: box,
                material: wall,
                min: new(-4, floorTop, wallZ - 0.2f),
                max: new(4, floorTop + 3, wallZ),
                entity: 2
            )
        );
        scene.Camera.Rotation = look;
        scene.Camera.PreviousRotation = look;
        return scene;
    }

    /// <summary>
    /// At a close emissive wall-floor junction on a rough grazing floor, both the pixel and its probes can hit
    /// specularConeOpen == 0.0 simultaneously (when the grazing reflection cone lies completely inside the blocked
    /// hemisphere). Per-probe normalization must treat 0 / 0 as 1.0 so the foot preserves the probe reflection of
    /// the bright emissive wall instead of crushing it to black (#423).
    /// </summary>
    [Fact]
    public void ACloseEmissiveWallOnARoughGrazingFloorPreservesProbeReflectionWhenBothSpecConesClose()
    {
        Quaternion look = Gpu.PitchDown(6 * MathF.PI / 180);
        const float floorTop = -0.07f;
        const float wallZ = -0.60f;
        float[] on = SettleScene(
            contactOcclusion: true,
            buildScene: r => CloseEmissiveWallScene(renderer: r, look: look, floorTop: floorTop, wallZ: wallZ)
        );
        float[] off = SettleScene(
            contactOcclusion: false,
            buildScene: r => CloseEmissiveWallScene(renderer: r, look: look, floorTop: floorTop, wallZ: wallZ)
        );
        List<(int X, int Y)> foot = [];
        foreach (float dz in new[] { 0.015f, 0.025f, 0.035f })
        foreach (float x in new[] { -0.12f, 0f, 0.12f })
        {
            Vector2 p = Gpu.Project(
                point: new(x, floorTop, wallZ + dz),
                cameraRotation: look,
                width: Width,
                height: Height
            );
            foot.Add(((int)p.X, (int)p.Y));
        }
        float onLum = MeanLuminance(on, foot);
        float offLum = MeanLuminance(off, foot);
        float ratio = onLum / MathF.Max(offLum, 1e-6f);
        TestReport.Write(
            $"close emissive wall on rough grazing floor: on={onLum:F3}, off={offLum:F3}, ratio={ratio:F3}"
        );
        offLum.Should().BeGreaterThan(0.5f, "probes must reflect the close bright emissive wall onto the floor");
        ratio
            .Should()
            .BeGreaterThan(
                0.85f,
                "0 / 0 per-probe specular normalization must preserve probe reflection instead of crushing to black"
            );
    }

    private static RenderSnapshot EnvDeckScene(VulkanRenderer renderer, Quaternion look)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId floor = renderer.CreateMaterial(WhiteRoughMetalMaterial);
        MaterialId crate = renderer.CreateMaterial(DarkWallMaterial);
        RenderSnapshot scene = Gpu.Snapshot(Vector3.UnitY);
        scene.Lights.Clear();
        scene.Ambient = new()
        {
            SkyColor = new(6, 6, 6),
            GroundColor = new(1, 1, 1),
            Intensity = 1,
        };
        scene.Instances.Add(
            Slab(
                box: box,
                material: floor,
                min: new(-25, DeckFloorY - 0.2f, -45),
                max: new(25, DeckFloorY, 5),
                entity: 1
            )
        );
        scene.Instances.Add(
            Slab(
                box: box,
                material: crate,
                min: new(-0.9f, DeckFloorY, CrateFrontZ - 1.8f),
                max: new(0.9f, DeckFloorY + 1.8f, CrateFrontZ),
                entity: 2
            )
        );
        scene.Camera.Rotation = look;
        scene.Camera.PreviousRotation = look;
        return scene;
    }

    /// <summary>
    /// With screen probes off, the composite fallback must still apply bent-cone rough-specular occlusion to the
    /// environment reflection at a flush crate's base (#423).
    /// </summary>
    [Fact]
    public void AFlushCrateWithScreenProbesOffStillDarkensRoughGrazingReflection()
    {
        Quaternion look = PitchToward(DeckFloorY + 0.6f, -CrateFrontZ);
        float[] on = SettleScene(
            contactOcclusion: true,
            buildScene: r => EnvDeckScene(r, look),
            frames: 30,
            screenProbes: false
        );
        float[] off = SettleScene(
            contactOcclusion: false,
            buildScene: r => EnvDeckScene(r, look),
            frames: 30,
            screenProbes: false
        );
        List<(int X, int Y)> footPixels = FloorPatch(look, [0.35f, 0.65f, 0.95f], [-0.45f, 0f, 0.45f]);
        float ratio = MeanLuminance(on, footPixels) / MeanLuminance(off, footPixels);
        TestReport.Write($"probe-off rough metallic crate foot on/off: {ratio:F3}");
        ratio
            .Should()
            .BeLessThan(0.65f, "composite fallback must darken rough indirect specular when screen probes are off");
    }

    /// <summary>
    /// On a settled grazing deck, ReadOpenShare must return the packed history length in channel G (> 1 frame) and
    /// temporal bent-normal reprojection must keep the rough-specular crate foot temporally calm across frames (#423).
    /// </summary>
    [Fact]
    public void AStillFlushCrateFootStaysTemporallyCalmAndRecordsHistoryLength()
    {
        Quaternion look = PitchToward(DeckFloorY + 0.6f, -CrateFrontZ);
        VulkanRenderer renderer = CreateRenderer(contactOcclusion: true, screenProbes: false);
        try
        {
            RenderSnapshot scene = EnvDeckScene(renderer, look);
            for (int frame = 0; frame < 30; frame++)
            {
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
            }
            List<(int X, int Y)> footPixels = FloorPatch(look, [0.45f, 0.85f, 1.25f], [-0.45f, 0f, 0.45f]);
            float[] openShare = renderer.ReadOpenShare()!;
            float meanHistory = footPixels.Average(p => openShare[2 * (p.Y * Width + p.X) + 1]);
            meanHistory
                .Should()
                .BeGreaterThan(4.0f, "ReadOpenShare must extract the accumulated history length from channel G");

            float[] last = renderer.ReadHdr();
            float meanChange = 0;
            const int sampleFrames = 16;
            for (int frame = 0; frame < sampleFrames; frame++)
            {
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
                float[] next = renderer.ReadHdr();
                meanChange += footPixels.Average(p =>
                    MathF.Abs(Luminance(next, p.Y * Width + p.X) - Luminance(last, p.Y * Width + p.X))
                );
                last = next;
            }
            float relativeChange = meanChange / sampleFrames / MathF.Max(MeanLuminance(last, footPixels), 1e-4f);
            TestReport.Write($"still crate foot history={meanHistory:F2}, relative frame change={relativeChange:F4}");
            relativeChange
                .Should()
                .BeLessThan(
                    0.06f,
                    "temporal bent-normal reprojection must prevent rough-specular flicker at the crate foot"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A solid foreground block floating far in front of a distant rough floor must not cast a dark screen-space halo
    /// onto the distant floor pixels bordering its silhouette, even when contact occlusion widens its world reach on
    /// distant grazing surfaces.
    /// </summary>
    [Fact]
    public void AForegroundPropOverADistantRoughFloorLeavesNoDarkSilhouetteHalo()
    {
        Quaternion look = PitchToward(DeckFloorY + 0.4f, 26);
        RenderSnapshot BuildSilhouette(VulkanRenderer renderer)
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId floor = renderer.CreateMaterial(DeckFloorMaterial);
            MaterialId blocker = renderer.CreateMaterial(DimBayWallMaterial);
            RenderSnapshot scene = Gpu.Snapshot(Vector3.UnitY);
            scene.Lights.Clear();
            scene.Ambient = new()
            {
                SkyColor = new(10, 10, 10),
                GroundColor = new(2, 2, 2),
                Intensity = 1,
            };
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: floor,
                    min: new(-25, DeckFloorY - 0.2f, -45),
                    max: new(25, DeckFloorY, 5),
                    entity: 1
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: blocker,
                    min: new(-0.5f, DeckFloorY + 0.8f, -9f),
                    max: new(0.5f, DeckFloorY + 2.0f, -8f),
                    entity: 2
                )
            );
            scene.Camera.Rotation = look;
            scene.Camera.PreviousRotation = look;
            return scene;
        }

        float[] on = SettleScene(contactOcclusion: true, buildScene: BuildSilhouette, frames: 30);
        float[] off = SettleScene(contactOcclusion: false, buildScene: BuildSilhouette, frames: 30);
        Vector2 edge = Gpu.Project(
            point: new(0.5f, DeckFloorY + 1.1f, -8f),
            cameraRotation: look,
            width: Width,
            height: Height
        );
        List<string> halos = [];
        for (int dx = 2; dx <= 8; dx++)
        {
            int x = (int)edge.X + dx;
            int y = (int)edge.Y + 2;
            float ratio = Luminance(on, y * Width + x) / MathF.Max(Luminance(off, y * Width + x), 1e-6f);
            if (ratio < 0.94f)
                halos.Add($"({x}, {y}) keeps {ratio:F3}");
        }
        Assert.True(
            halos.Count == 0,
            $"distant floor pixels beside a foreground silhouette darkened into a halo: {string.Join(", ", halos)}"
        );
    }

    private static Vector3 OctDecode(float x, float y)
    {
        float z = 1f - MathF.Abs(x) - MathF.Abs(y);
        if (z < 0f)
        {
            float ox = (1f - MathF.Abs(y)) * (x >= 0f ? 1f : -1f);
            float oy = (1f - MathF.Abs(x)) * (y >= 0f ? 1f : -1f);
            x = ox;
            y = oy;
        }
        return Vector3.Normalize(new(x, y, z));
    }

    private static float[] ReadAlcoveOpenShareRgba(int slices, bool occluded)
    {
        VulkanRenderer renderer = CreateRenderer(
            contactOcclusion: true,
            screenProbes: false,
            contactOcclusionSlices: slices
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId floor = renderer.CreateMaterial(WhiteMatteMaterial);
            MaterialId wall = renderer.CreateMaterial(DarkWallMaterial);
            RenderSnapshot scene = Gpu.Snapshot(Vector3.UnitY);
            scene.Lights.Clear();
            scene.Instances.Add(
                Slab(box: box, material: floor, min: new(-12, -1.2f, -20), max: new(16, -1.0f, 4), entity: 1)
            );
            if (occluded)
            {
                // Low roof 0.10 m above the floor (y = -0.90..-0.40, z = -8.2..-11.5) over the right-edge floor pixel
                // (x = 7.5, y = -1.0, z = -8.9, u ~= 0.82, v ~= -0.19): the camera ray passes underneath at y = -0.921
                // while the overhang saturates slice horizons across the pixel's upper hemisphere.
                scene.Instances.Add(
                    Slab(
                        box: box,
                        material: wall,
                        min: new(5.0f, -0.90f, -11.5f),
                        max: new(10.0f, -0.4f, -8.2f),
                        entity: 2
                    )
                );
                scene.Instances.Add(
                    Slab(
                        box: box,
                        material: wall,
                        min: new(5.0f, -1.0f, -9.25f),
                        max: new(10.0f, -0.90f, -9.05f),
                        entity: 3
                    )
                );
            }
            for (int frame = 0; frame < 24; frame++)
            {
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
            }
            return renderer.ReadOpenShareRgba()!;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Near a 16:9 viewport corner, both heavily occluded grazing pixels and open flat pixels must keep bentNormal in
    /// the upper hemisphere (dot(bentNormal, normal) >= 0) at 1 and 2 slices, and open flat pixels must match normal
    /// (#423 review finding).
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(1)]
    public void AnOccludedGrazingCornerAtOneOrTwoSlicesKeepsBentNormalInTheUpperHemisphereAndOpenFloorMatchesNormal(
        int slices
    )
    {
        float[] occluded = ReadAlcoveOpenShareRgba(slices, occluded: true);
        float[] open = ReadAlcoveOpenShareRgba(slices, occluded: false);
        Vector2 p = Gpu.Project(
            point: new(7.5f, -1.0f, -8.95f),
            cameraRotation: Quaternion.Identity,
            width: Width,
            height: Height
        );
        int cx = Math.Clamp((int)p.X, 1, Width - 2);
        int cy = Math.Clamp((int)p.Y, 1, Height - 2);
        float minOccludedOpen = float.PositiveInfinity;
        float minOccludedDot = float.PositiveInfinity;
        float minOpenDot = float.PositiveInfinity;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int at = 4 * ((cy + dy) * Width + cx + dx);
            minOccludedOpen = MathF.Min(minOccludedOpen, occluded[at]);
            minOccludedDot = MathF.Min(minOccludedDot, OctDecode(occluded[at + 2], occluded[at + 3]).Y);
            minOpenDot = MathF.Min(minOpenDot, OctDecode(open[at + 2], open[at + 3]).Y);
        }
        TestReport.Write(
            $"slices={slices}: min occluded open={minOccludedOpen:F3}, min occluded dot(bent, N)={minOccludedDot:F4}, min open dot(bent, N)={minOpenDot:F4}"
        );
        minOccludedOpen.Should().BeLessThan(0.20f, "the test slot must heavily occlude the grazing floor pixel");
        minOccludedDot
            .Should()
            .BeGreaterThanOrEqualTo(0f, "bentNormal must never invert into the lower hemisphere near viewport edges");
        minOpenDot
            .Should()
            .BeGreaterThan(0.999f, "open flat surfaces must keep bentNormal aligned with the geometric normal");
    }

    private static RenderSnapshot RampBaseGrazingScene(VulkanRenderer renderer, Quaternion look)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId floor = renderer.CreateMaterial(WhiteRoughMetalMaterial);
        MaterialId ramp = renderer.CreateMaterial(DarkWallMaterial);
        RenderSnapshot scene = Gpu.Snapshot(Vector3.UnitY);
        scene.Lights.Clear();
        scene.Ambient = new()
        {
            SkyColor = new(6, 6, 6),
            GroundColor = new(1, 1, 1),
            Intensity = 1,
        };
        scene.Instances.Add(
            Slab(box: box, material: floor, min: new(-20, -2.0f, -35), max: new(20, -1.8f, 4), entity: 1)
        );
        // Wide 1.2 m dark ramp wall at z = -16 m: at 0.85 m in front of it, open ~= 0.75 (mild-to-moderate grazing
        // horizon occlusion), where an H-space cone crashes to pitch black while a true L-space GGX lobe keeps ~0.55+.
        scene.Instances.Add(
            Slab(box: box, material: ramp, min: new(-8.0f, -1.8f, -17.5f), max: new(8.0f, -0.6f, -16.0f), entity: 2)
        );
        scene.Camera.Rotation = look;
        scene.Camera.PreviousRotation = look;
        return scene;
    }

    private static (float Mean, float MaxStep) RowSmoothness(float[] hdr, int y, int x0)
    {
        const int count = 48;
        float[] row = new float[count];
        for (int i = 0; i < count; i++)
            row[i] = Luminance(hdr, y * Width + x0 + i);
        float mean = row.Average();
        float maxStep = Enumerable
            .Range(1, count - 1)
            .Max(i => MathF.Abs(row[i] - row[i - 1]) / MathF.Max(mean, 1e-4f));
        return (mean, maxStep);
    }

    /// <summary>
    /// On a rough metallic grazing floor (roughness 0.64) in front of a 1.2 m wall (open ~= 0.75, like the Blue Danube
    /// boarding ramp base), bent-cone specular occlusion must use the L-space GGX cone (half-angle 2 * atan(alpha)) so
    /// the floor attenuates smoothly instead of crushing to pitch black, and the uniform horizontal contact band must
    /// stay spatially smooth without grainy speckles (#423).
    /// </summary>
    [Fact]
    public void MildGrazingOcclusionAttenuatesRoughSpecularSmoothlyWithoutBlackCrushOrSpeckles()
    {
        Quaternion look = PitchToward(-1.3f, 16f);
        float[] on = SettleScene(
            contactOcclusion: true,
            buildScene: r => RampBaseGrazingScene(r, look),
            frames: 30,
            screenProbes: false
        );
        float[] off = SettleScene(
            contactOcclusion: false,
            buildScene: r => RampBaseGrazingScene(r, look),
            frames: 30,
            screenProbes: false
        );
        float[] frame1 = SettleScene(
            contactOcclusion: true,
            buildScene: r => RampBaseGrazingScene(r, look),
            frames: 1,
            screenProbes: false
        );
        Vector2 bandCenter = Gpu.Project(
            point: new(0f, -1.8f, -15.15f),
            cameraRotation: look,
            width: Width,
            height: Height
        );
        Vector2 tightCenter = Gpu.Project(
            point: new(0f, -1.8f, -15.50f),
            cameraRotation: look,
            width: Width,
            height: Height
        );
        int y = Math.Clamp((int)bandCenter.Y, 1, Height - 2);
        int yTight = Math.Clamp((int)tightCenter.Y, 1, Height - 2);
        int x0 = Math.Clamp((int)bandCenter.X - 24, 1, Width - 50);
        (float onMean, float maxStep) = RowSmoothness(on, y, x0);
        (float offMean, _) = RowSmoothness(off, y, x0);
        (float tightOn, _) = RowSmoothness(on, yTight, x0);
        (float tightOff, _) = RowSmoothness(off, yTight, x0);
        (_, float f1Step) = RowSmoothness(frame1, y, x0);
        float kept = onMean / MathF.Max(offMean, 1e-6f);
        float tightKept = tightOn / MathF.Max(tightOff, 1e-6f);

        TestReport.Write(
            $"ramp-base grazing band: kept={kept:F3}, tightKept={tightKept:F3}, max step={maxStep:F3}, frame1 step={f1Step:F3}"
        );
        kept.Should().BeInRange(0.55f, 0.92f, "mild grazing occlusion at 0.85 m must attenuate smoothly");
        tightKept.Should().BeInRange(0.35f, 0.80f, "moderate grazing occlusion at 0.50 m must not crush to black");
        maxStep.Should().BeLessThan(0.05f, "a uniform contact band must stay spatially smooth without speckles");
        f1Step.Should().BeLessThan(0.06f, "co-planar spatial filtering must suppress single-frame contact speckles");
    }

    private static MeshData TiltedFloorMesh(float floorY, float normalTiltZ)
    {
        var n = Vector3.Normalize(new(0f, 1f, normalTiltZ));
        Vector4 t = new(Vector3.UnitX, 1f);
        Vertex[] verts =
        [
            new()
            {
                Position = new(-20f, floorY, 2f),
                Normal = n,
                Tangent = t,
                TexCoord = new(0, 0),
            },
            new()
            {
                Position = new(20f, floorY, 2f),
                Normal = n,
                Tangent = t,
                TexCoord = new(1, 0),
            },
            new()
            {
                Position = new(20f, floorY, -35f),
                Normal = n,
                Tangent = t,
                TexCoord = new(1, 1),
            },
            new()
            {
                Position = new(-20f, floorY, -35f),
                Normal = n,
                Tangent = t,
                TexCoord = new(0, 1),
            },
        ];
        return new(verts, [0, 1, 2, 0, 2, 3]);
    }

    /// <summary>
    /// On a flat grazing floor whose smooth vertex normals tilt toward or away from the camera (like curved bay deck
    /// panels on Blue Danube), depth-reconstructed faceNormalAt and horizonCosine's frontZ guard must prevent the flat
    /// floor from self-occluding at adaptive wide radii (#423).
    /// </summary>
    [Theory]
    [InlineData(-0.14f, 17.5f)]
    [InlineData(-0.08f, 17.5f)]
    [InlineData(0.14f, 17.5f)]
    [InlineData(0.40f, 4.5f)]
    public void ASmoothTiltedFlatGrazingFloorDoesNotSelfOccludeAtWideRadius(float normalTiltZ, float distance)
    {
        VulkanRenderer renderer = CreateRenderer(contactOcclusion: true, screenProbes: false);
        try
        {
            float floorY = -0.103f * distance;
            MeshId floorMesh = renderer.CreateMesh(TiltedFloorMesh(floorY, normalTiltZ));
            MaterialId floorMat = renderer.CreateMaterial(WhiteMatteMaterial);
            Quaternion look = PitchToward(floorY * 0.78f, distance);
            RenderSnapshot scene = Gpu.Snapshot(Vector3.UnitY);
            scene.Lights.Clear();
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: floorMesh,
                    material: floorMat,
                    position: Vector3.Zero,
                    scale: Vector3.One,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            scene.Camera.Rotation = look;
            scene.Camera.PreviousRotation = look;
            for (int frame = 0; frame < 12; frame++)
            {
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
            }
            float[] rgba = renderer.ReadOpenShareRgba()!;
            Vector2 p = Gpu.Project(
                point: new(0f, floorY, -distance),
                cameraRotation: look,
                width: Width,
                height: Height
            );
            int cx = Math.Clamp((int)p.X, 4, Width - 5);
            int cy = Math.Clamp((int)p.Y, 2, Height - 3);
            float minOpen = Enumerable.Range(-4, 9).Min(dx => rgba[4 * (cy * Width + cx + dx)]);

            TestReport.Write(
                $"tilted flat grazing floor (tiltZ={normalTiltZ:F2}, z=-{distance:F1}): min open={minOpen:F4}"
            );
            minOpen
                .Should()
                .BeGreaterThan(0.99f, "a flat floor with smooth-tilted vertex normals must not self-occlude");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
