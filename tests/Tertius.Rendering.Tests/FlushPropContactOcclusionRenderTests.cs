using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Bent-cone contact occlusion for distant flush bright props on rough grazing floors (#423): verifies that a flush
/// bright crate on a distant rough semi-metallic floor recovers its path-traced grazing specular and medium-range
/// diffuse contact shadow without over-darkening open floors, white-furnace junctions (#308), or distant backgrounds
/// behind foreground silhouettes.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class FlushPropContactOcclusionRenderTests
{
    private const int Width = 640;
    private const int Height = 360;
    private const int SettlingFrames = 90;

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

    private static readonly MaterialDesc WhiteMatteMaterial = new(
        BaseColor: Vector4.One,
        Roughness: 1,
        Reflectance: 0
    );

    private static VulkanRenderer CreateRenderer(bool contactOcclusion) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            contactOcclusion: contactOcclusion,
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

    private static Vector3 CameraRay(int x, int y, Quaternion look)
    {
        float halfHeight = MathF.Tan(Gpu.Fov / 2);
        float halfWidth = halfHeight * Width / Height;
        float u = (x + 0.5f) / Width * 2 - 1;
        float v = 1 - (y + 0.5f) / Height * 2;
        Vector3 local = Vector3.Normalize(new(u * halfWidth, v * halfHeight, -1));
        return Vector3.Transform(local, look);
    }

    /// <summary>
    /// Builds a distant rough semi-metallic bay floor lit indirectly by a bright overhead dome opening behind a flush
    /// 1.8 m bright crate at z = -26 m (camera 2.2 m above the floor, ~4.8 deg grazing angle).
    /// </summary>
    private static RenderSnapshot GrazingDeckScene(VulkanRenderer renderer, out Quaternion look)
    {
        const float floorY = -2.2f;
        const float crateFrontZ = -26f;
        look = PitchToward(floorY + 0.6f, -crateFrontZ);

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

        scene.Instances.Add(
            Slab(box: box, material: floor, min: new(-25, floorY - 0.2f, -45), max: new(25, floorY, 5), entity: 1)
        );
        // Flush 1.8 m bright crate sitting on the deck at z = -26..-27.8 m.
        scene.Instances.Add(
            Slab(
                box: box,
                material: crate,
                min: new(-0.9f, floorY, crateFrontZ - 1.8f),
                max: new(0.9f, floorY + 1.8f, crateFrontZ),
                entity: 2
            )
        );
        // Dim side and rear bay walls so the crate's vertical face receives much less light than the bright dome.
        scene.Instances.Add(
            Slab(box: box, material: wall, min: new(-25, floorY, -45.2f), max: new(25, floorY + 12, -45), entity: 3)
        );
        scene.Instances.Add(
            Slab(box: box, material: wall, min: new(-25.2f, floorY, -45), max: new(-25, floorY + 12, 5), entity: 4)
        );
        scene.Instances.Add(
            Slab(box: box, material: wall, min: new(25, floorY, -45), max: new(25.2f, floorY + 12, 5), entity: 5)
        );
        // Bright overhead skylight behind and above the crate (facing down and forward into the grazing reflection lobe).
        scene.Instances.Add(
            Gpu.Instance(
                mesh: plane,
                material: dome,
                position: new(0, floorY + 8, -36),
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
                position: new(0, floorY + 5, -44.5f),
                scale: new(36, 1, 8),
                chainDepth: TestChains.CamerasFrame,
                rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2),
                entity: 7
            )
        );
        return scene;
    }

    private static float[] SettleDeck(bool contactOcclusion, out Quaternion look, string? dumpRoot = null)
    {
        VulkanRenderer renderer = CreateRenderer(contactOcclusion);
        try
        {
            if (dumpRoot != null)
                renderer.SceneDump = new(dumpRoot, [SettlingFrames - 1]);
            RenderSnapshot scene = GrazingDeckScene(renderer, out look);
            for (int frame = 0; frame < SettlingFrames; frame++)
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
            float[] on = SettleDeck(contactOcclusion: true, out Quaternion look, dumpRoot: dumpRoot);
            float[] off = SettleDeck(contactOcclusion: false, out _);

            const float floorY = -2.2f;
            const float crateFrontZ = -26f;

            List<(int X, int Y)> footPixels = [];
            foreach (float dz in new[] { 0.45f, 0.85f, 1.25f })
            foreach (float x in new[] { -0.45f, 0f, 0.45f })
            {
                Vector2 p = Gpu.Project(
                    point: new(x, floorY, crateFrontZ + dz),
                    cameraRotation: look,
                    width: Width,
                    height: Height
                );
                footPixels.Add(((int)p.X, (int)p.Y));
            }

            List<(int X, int Y)> openPixels = [];
            foreach (float dz in new[] { 6.5f, 8.0f, 9.5f })
            foreach (float x in new[] { -0.45f, 0f, 0.45f })
            {
                Vector2 p = Gpu.Project(
                    point: new(x, floorY, crateFrontZ + dz),
                    cameraRotation: look,
                    width: Width,
                    height: Height
                );
                openPixels.Add(((int)p.X, (int)p.Y));
            }

            double[] rays = new double[6 * (footPixels.Count + openPixels.Count)];
            int cursor = 0;
            foreach ((int x, int y) in footPixels.Concat(openPixels))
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
            float[] traced = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(raw).ToArray();

            float MeanLuminance(float[] image, List<(int X, int Y)> pixels) =>
                pixels.Average(p => Luminance(image, p.Y * Width + p.X));

            float ptFoot = Enumerable.Range(0, footPixels.Count).Average(i => Luminance(traced, i));
            float ptOpen = Enumerable
                .Range(footPixels.Count, openPixels.Count)
                .Average(i => Luminance(traced, i));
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

            ptRatio.Should().BeLessThan(0.55f, "the path trace shows a strong grazing contact shadow at the crate base");
            onRatio
                .Should()
                .BeLessThan(0.65f, "bent-cone horizon occlusion must ground the flush bright crate on the rough floor");
            onRatio
                .Should()
                .BeLessThan(offRatio - 0.20f, "contact occlusion must substantially darken the crate foot over off");
            (onOpen / offOpen)
                .Should()
                .BeInRange(0.92f, 1.08f, "the open grazing floor away from the crate must keep its light");
        }
        finally
        {
            Directory.Delete(dumpRoot, recursive: true);
        }
    }

    /// <summary>
    /// Under a uniform white sky (a white furnace), a 90-degree junction between a white wall and a rough specular
    /// white floor must keep its light at every pixel along the crease: specular and diffuse bent-cone occlusion must
    /// not reintroduce #308's dark line.
    /// </summary>
    [Fact]
    public void AWhiteFurnaceCornerWithRoughSpecularFloorKeepsItsLight()
    {
        const float floorTop = -1.5f;
        const float wallFace = 1.5f;
        Quaternion look =
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, -20 * MathF.PI / 180) * Gpu.PitchDown(12 * MathF.PI / 180);

        float[] RenderJunction(bool contactOcclusion)
        {
            VulkanRenderer renderer = CreateRenderer(contactOcclusion);
            try
            {
                MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
                MaterialId floor = renderer.CreateMaterial(WhiteRoughFloorMaterial);
                MaterialId wall = renderer.CreateMaterial(WhiteMatteMaterial);
                RenderSnapshot scene = Gpu.Snapshot(Vector3.UnitY);
                scene.Lights.Clear();
                scene.Ambient = new() { SkyColor = Vector3.One, GroundColor = Vector3.One, Intensity = 1 };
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
                for (int frame = 0; frame < SettlingFrames; frame++)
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

        float[] on = RenderJunction(contactOcclusion: true);
        float[] off = RenderJunction(contactOcclusion: false);
        List<string> dark = [];
        for (float ahead = 1.5f; ahead <= 4; ahead += 0.25f)
        {
            Vector2 pixel = Gpu.Project(
                point: new(wallFace, floorTop, -ahead),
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
    /// A solid foreground block floating far in front of a distant rough floor must not cast a dark screen-space halo
    /// onto the distant floor pixels bordering its silhouette, even when contact occlusion widens its world reach on
    /// distant grazing surfaces.
    /// </summary>
    [Fact]
    public void AForegroundPropOverADistantRoughFloorLeavesNoDarkSilhouetteHalo()
    {
        const float floorY = -2.2f;
        Quaternion look = PitchToward(floorY + 0.4f, 26);

        float[] RenderSilhouette(bool contactOcclusion)
        {
            VulkanRenderer renderer = CreateRenderer(contactOcclusion);
            try
            {
                MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
                MaterialId floor = renderer.CreateMaterial(DeckFloorMaterial);
                MaterialId blocker = renderer.CreateMaterial(DimBayWallMaterial);
                RenderSnapshot scene = Gpu.Snapshot(Vector3.UnitY);
                scene.Lights.Clear();
                scene.Ambient = new() { SkyColor = new(10, 10, 10), GroundColor = new(2, 2, 2), Intensity = 1 };
                scene.Instances.Add(
                    Slab(box: box, material: floor, min: new(-25, floorY - 0.2f, -45), max: new(25, floorY, 5), entity: 1)
                );
                // Foreground solid block at z = -8..-9 m, floating 0.8 m above the floor in front of the z = -26 m background floor.
                scene.Instances.Add(
                    Slab(
                        box: box,
                        material: blocker,
                        min: new(-0.5f, floorY + 0.8f, -9f),
                        max: new(0.5f, floorY + 2.0f, -8f),
                        entity: 2
                    )
                );
                scene.Camera.Rotation = look;
                scene.Camera.PreviousRotation = look;
                for (int frame = 0; frame < 30; frame++)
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

        float[] on = RenderSilhouette(contactOcclusion: true);
        float[] off = RenderSilhouette(contactOcclusion: false);
        // Sample the distant floor at z = -26 m just outside the foreground block's projected left/right silhouette.
        Vector2 edge = Gpu.Project(point: new(0.5f, floorY + 1.1f, -8f), cameraRotation: look, width: Width, height: Height);
        List<string> halos = [];
        for (int dx = 2; dx <= 8; dx++)
        {
            int x = (int)edge.X + dx;
            int y = (int)edge.Y + 2;
            int at = y * Width + x;
            float ratio = Luminance(on, at) / MathF.Max(Luminance(off, at), 1e-6f);
            if (ratio < 0.94f)
                halos.Add($"({x}, {y}) keeps {ratio:F3}");
        }
        Assert.True(
            halos.Count == 0,
            $"distant floor pixels beside a foreground silhouette darkened into a halo: {string.Join(", ", halos)}"
        );
    }
}
