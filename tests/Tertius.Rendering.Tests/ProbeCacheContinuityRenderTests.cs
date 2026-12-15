using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Continuity of the screen probes' hash grid cache across distance shells (issue #404): walking across a power-of-two
/// distance shell keeps warm parent-level bounce light instead of dropping to black, deterministic rendering holds
/// across shell crossings, and parent-level fallback never leaks across a thin dividing wall into a dark room.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ProbeCacheContinuityRenderTests
{
    private const int Width = 320;
    private const int Height = 180;

    private static readonly MaterialDesc White = new(
        BaseColor: new(x: 0.85f, y: 0.85f, z: 0.85f, w: 1),
        Roughness: 1,
        Reflectance: 0
    );
    private static readonly MaterialDesc Black = new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0);

    /// <summary>
    /// Walking across the 16 m distance shell from 1 m cells into brand-new 0.5 m cells must keep the warm parent
    /// level's bounce irradiance instead of dropping to black on the shell-crossing frame.
    /// </summary>
    [Fact]
    public void CrossingADistanceShellKeepsCachedBounceLightFromTheParentLevel()
    {
        VulkanRenderer renderer = Headless();
        try
        {
            renderer.ScreenProbeFilterPasses = 0;
            renderer.ScreenProbeSteering = false;
            RenderSnapshot scene = ShellCrossingRoom(renderer);
            Film(renderer: renderer, scene: scene, frames: 40);
            float beforeCrossing = MeanReceiverProbeLuminance(renderer);

            scene.Camera.PreviousPosition = scene.Camera.Position;
            scene.Camera.Position = new(0, 0, 2.0f);
            Film(renderer: renderer, scene: scene, frames: 1);
            float atCrossing = MeanReceiverProbeLuminance(renderer);

            TestContext.Current.TestOutputHelper?.WriteLine(
                $"shell crossing raw probe luminance: before={beforeCrossing:G5}, atCrossing={atCrossing:G5}"
            );
            beforeCrossing
                .Should()
                .BeGreaterThan(0.05f, "the warm 1 m cache cells on the reflector wall supply bounce light");
            atCrossing
                .Should()
                .BeGreaterThan(
                    0.6f * beforeCrossing,
                    "crossing into unanchored 0.5 m cells falls back to the warm 1 m parent cells instead of black"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Two renderers stepping across a distance shell with cascade parent fallback active produce bit-for-bit
    /// identical HDR output.
    /// </summary>
    [Fact]
    public void CrossingADistanceShellDrawsTheSameImageTwice()
    {
        float[] first = RenderShellCrossingImage();
        float[] second = RenderShellCrossingImage();

        first.Length.Should().Be(second.Length);
        int differ = 0;
        for (int at = 0; at < first.Length; at++)
            differ += BitConverter.SingleToInt32Bits(first[at]) != BitConverter.SingleToInt32Bits(second[at]) ? 1 : 0;

        differ.Should().Be(0, "cascade parent fallback stays bit-for-bit deterministic");
    }

    /// <summary>
    /// A 2 cm dividing wall sits inside a 0.5 m parent cell (x = 1.24..1.26 inside [1.0, 1.5]). After warming the lit
    /// room's 0.5 m floor cells, moving the camera into the dark room closer to the far floor puts the dark side into
    /// brand-new cold 0.25 m cells whose parent L + 1 cell is anchored on the lit side. Parent fallback must still
    /// block the leak through cacheSees and leave the dark room black.
    /// </summary>
    [Fact]
    public void ParentLevelFallbackNeverLeaksAcrossAThinWallDuringShellCrossing()
    {
        VulkanRenderer renderer = Headless();
        try
        {
            RenderSnapshot scene = CoarseRoomsAcrossAThinWall(renderer);
            Look(scene: scene, position: new(3.0f, 0, 0));
            float lit = FilmMeanLuminance(renderer: renderer, scene: scene, frames: 30);

            Look(scene: scene, position: new(0.2f, 0, -4.0f));
            Film(renderer: renderer, scene: scene, frames: 2);
            float dark = MeanAllProbeLuminance(renderer);

            lit.Should()
                .BeGreaterThan(
                    1.05f * CoarseGlowingRoomWithoutCache(),
                    "the lit room's 0.5 m floor cells carry multi-bounce cache light"
                );
            dark.Should().BeLessThan(1e-3f, "parent-level fallback never crosses the 2 cm wall into the dark room");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float[] RenderShellCrossingImage()
    {
        VulkanRenderer renderer = Headless();
        try
        {
            RenderSnapshot scene = ShellCrossingRoom(renderer);
            Film(renderer: renderer, scene: scene, frames: 20);
            scene.Camera.PreviousPosition = scene.Camera.Position;
            scene.Camera.Position = new(0, 0, 2.0f);
            Film(renderer: renderer, scene: scene, frames: 4);
            return renderer.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float CoarseGlowingRoomWithoutCache()
    {
        VulkanRenderer renderer = Headless();
        try
        {
            renderer.ScreenProbeCacheBounces = false;
            RenderSnapshot scene = CoarseRoomsAcrossAThinWall(renderer);
            Look(scene: scene, position: new(3.0f, 0, 0));
            return FilmMeanLuminance(renderer: renderer, scene: scene, frames: 30);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static VulkanRenderer Headless() =>
        Gpu.Headless(width: Width, height: Height, exposure: new FixedExposure(0), screenProbes: true);

    private static RenderInstance Slab(MeshId box, MaterialId material, Vector3 min, Vector3 max, uint entity) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: (min + max) / 2,
            scale: max - min,
            chainDepth: TestChains.CamerasFrame,
            flags: RenderFlags.CastsShadow,
            entity: entity
        );

    private static void Look(RenderSnapshot scene, Vector3 position)
    {
        scene.Camera.Position = position;
        scene.Camera.PreviousPosition = position;
        scene.Camera.Rotation = Quaternion.Identity;
        scene.Camera.PreviousRotation = Quaternion.Identity;
    }

    private static void Film(VulkanRenderer renderer, RenderSnapshot scene, int frames)
    {
        for (int frame = 0; frame < frames; frame++)
        {
            scene.Time += FrameHistoryTesting.FilmStep;
            renderer.Render(scene, 1f);
        }
    }

    private static float FilmMeanLuminance(VulkanRenderer renderer, RenderSnapshot scene, int frames)
    {
        Film(renderer: renderer, scene: scene, frames: frames);
        float[] hdr = renderer.ReadHdr();
        double sum = 0;
        for (int i = 0; i < Width * Height; i++)
            sum += Luminance(hdr, 4 * i);
        return (float)(sum / (Width * Height));
    }

    private static float MeanAllProbeLuminance(VulkanRenderer renderer)
    {
        (float[] records, float[] cells) = renderer.ReadScreenProbes();
        double sum = 0;
        int count = 0;
        for (int probe = 0; probe < records.Length / 8; probe++)
        {
            if (records[8 * probe + 3] <= 0)
                continue;
            for (int cell = 0; cell < 64; cell++)
            {
                sum += Luminance(cells, 4 * (64 * probe + cell));
                count++;
            }
        }
        return count > 0 ? (float)(sum / count) : 0;
    }

    private static float MeanReceiverProbeLuminance(VulkanRenderer renderer)
    {
        (float[] records, float[] cells) = renderer.ReadScreenProbes();
        double sum = 0;
        int count = 0;
        for (int probe = 0; probe < records.Length / 8; probe++)
        {
            bool onReceiver = records[8 * probe + 3] > 0 && records[8 * probe + 6] > 0.99f;
            if (!onReceiver)
                continue;
            for (int cell = 0; cell < 64; cell++)
            {
                sum += Luminance(cells, 4 * (64 * probe + cell));
                count++;
            }
        }
        return count > 0 ? (float)(sum / count) : 0;
    }

    private static float Luminance(float[] rgba, int at) =>
        0.2126f * rgba[at] + 0.7152f * rgba[at + 1] + 0.0722f * rgba[at + 2];

    /// <summary>
    /// A dark-walled box where the camera sees only a white receiver plate at z = -1.5 (normal +Z). Its probe rays
    /// leave along +Z and hit a white reflector wall at z = +16.5, which is lit solely by a glowing panel hidden behind
    /// the receiver plate at z = -2.5. Moving the camera from z = 0 to z = +2 pushes the whole reflector wall across
    /// the 16 m distance shell from 1 m cells into cold 0.5 m cells.
    /// </summary>
    private static RenderSnapshot ShellCrossingRoom(VulkanRenderer renderer)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId white = renderer.CreateMaterial(White);
        MaterialId black = renderer.CreateMaterial(Black);
        MaterialId glow = renderer.CreateMaterial(
            new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(40, 40, 40))
        );
        RenderSnapshot scene = Gpu.DarkSnapshot();
        uint entity = 1;
        void Add(MaterialId material, Vector3 min, Vector3 max) =>
            scene.Instances.Add(Slab(box: box, material: material, min: min, max: max, entity: entity++));

        // Black enclosing shell around the room.
        Add(black, new(-10.5f, -6.5f, -3.0f), new(-10.0f, 6.5f, 16.8f));
        Add(black, new(10.0f, -6.5f, -3.0f), new(10.5f, 6.5f, 16.8f));
        Add(black, new(-10.5f, -6.5f, -3.0f), new(10.5f, -6.0f, 16.8f));
        Add(black, new(-10.5f, 6.0f, -3.0f), new(10.5f, 6.5f, 16.8f));
        Add(black, new(-10.5f, -6.5f, -3.0f), new(10.5f, 6.5f, -2.6f));
        Add(black, new(-10.5f, -6.5f, 16.6f), new(10.5f, 6.5f, 16.8f));

        // Glowing wall behind the receiver plate, shining onto the reflector wall around the plate.
        Add(glow, new(-9.8f, -5.8f, -2.55f), new(9.8f, 5.8f, -2.45f));
        // Receiver plate filling the camera's view at both z = 0 and z = +2.
        Add(white, new(-4.0f, -2.5f, -1.6f), new(4.0f, 2.5f, -1.5f));
        // Reflector wall at z = +16.5: distance 16.5..17.65 m from z = 0 (1 m cells) and 14.5..15.79 m from z = +2 (0.5 m cells).
        Add(white, new(-5.5f, -3.0f, 16.5f), new(5.5f, 3.0f, 16.6f));

        Look(scene: scene, position: Vector3.Zero);
        return scene;
    }

    /// <summary>
    /// Two rooms spanning z = -14..1 (far floor at 8 to 14 m from z = 0, so 0.5 m cache cells) separated by a 2 cm wall
    /// at x = 1.24..1.26 sharing a continuous white floor and ceiling. The right room glows; the left room has no light.
    /// </summary>
    private static RenderSnapshot CoarseRoomsAcrossAThinWall(VulkanRenderer renderer)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId white = renderer.CreateMaterial(White);
        MaterialId glow = renderer.CreateMaterial(
            new(BaseColor: new(x: 0.8f, y: 0.8f, z: 0.8f, w: 1), Roughness: 1, Reflectance: 0, Emissive: new(4, 4, 4))
        );
        RenderSnapshot scene = Gpu.DarkSnapshot();
        const float Wall = 1.24f;
        const float Thin = 0.02f;
        const float Thick = 0.2f;
        const float Left = -3.0f;
        const float Right = Wall + Thin + 4.0f;
        const float Near = 1.0f;
        const float Far = -14.0f;
        uint entity = 1;
        void Add(MaterialId material, Vector3 min, Vector3 max) =>
            scene.Instances.Add(Slab(box: box, material: material, min: min, max: max, entity: entity++));

        // Continuous floor and ceiling across both rooms.
        Add(white, new(Left - Thick, -1 - Thick, Far - Thick), new(Right + Thick, -1, Near + Thick));
        Add(white, new(Left - Thick, 1, Far - Thick), new(Right + Thick, 1 + Thick, Near + Thick));
        // Dark room outer walls and thin dividing wall.
        Add(white, new(Left - Thick, -1, Far - Thick), new(Left, 1, Near + Thick));
        Add(white, new(Left, -1, Far - Thick), new(Wall, 1, Far));
        Add(white, new(Left, -1, Near), new(Wall, 1, Near + Thick));
        Add(white, new(Wall, -1, Far - Thick), new(Wall + Thin, 1, Near + Thick));
        // Glowing room walls and glowing panel in the 0.5 m cell zone.
        Add(glow, new(Right, -1, Far - Thick), new(Right + Thick, 1, Near + Thick));
        Add(glow, new(Wall + Thin, -1, Far - Thick), new(Right, 1, Far));
        Add(glow, new(Wall + Thin, -1, Near), new(Right, 1, Near + Thick));
        Add(glow, new(2.5f, -0.3f, -11.5f), new(3.5f, 0.3f, -10.5f));
        return scene;
    }
}
