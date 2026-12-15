using System.Numerics;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

public sealed partial class GlossyFloorRenderTests
{
    // ---------------------------------------------------------------------------------------------------------------
    // Lamps that hold lights: the analytic lobe's streak against the path trace (#328, #329).
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The walk's frame whose pose the lamp measures read: the lamps' streaks lie long on the floor ahead, below the
    /// mirror images of the bulbs (docs/research/issue-290, the frame of its streak measures).
    /// </summary>
    private const int LampFrame = 79;

    /// <summary>The radius of a lamp's bulb, in m.</summary>
    private const float BulbRadius = 0.075f;

    /// <summary>The light that a bulb's surface sends, in each channel: the cube lamps' glow.</summary>
    private const float BulbRadiance = 40;

    /// <summary>
    /// The doorway walk of <see cref="DoorwayOverAFloor"/> with its two cube lamps replaced by bulbs that hold lights, as
    /// the demo's lamps do: a glowing sphere of <see cref="BulbRadius"/> whose entity also owns a sphere light of the same
    /// place, radius and radiance. By the rule that an entity sends its power once (glowSent), the rays and the probes
    /// read the bulb as dark, and the sphere light's lobe alone draws its reflection.
    /// </summary>
    private static RenderSnapshot DoorwayWithLampLights(VulkanRenderer renderer, float roughness)
    {
        RenderSnapshot scene = DoorwayOverAFloor(renderer, roughness);
        scene.Instances.RemoveRange(scene.Instances.Count - LampSides.Length, LampSides.Length);
        MeshId sphere = renderer.CreateMesh(Primitives.Sphere(BulbRadius));
        MaterialId glow = Glow(renderer, new(BulbRadiance));
        // A sphere light of power Φ shows the radiance Φ / (4π² r²) on its surface.
        float power = BulbRadiance * 4 * MathF.PI * MathF.PI * BulbRadius * BulbRadius;
        uint entity = 2_000_001;
        foreach (float side in LampSides)
        {
            Vector3 center = DoorFoot + new Vector3(side, BulbRadius, 0);
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: sphere,
                    material: glow,
                    position: center,
                    scale: Vector3.One,
                    chainDepth: TestChains.CamerasFrame,
                    radius: BulbRadius,
                    entity: entity
                )
            );
            scene.Lights.Add(
                new PointRenderLight(
                    EntityIndex: entity,
                    EntityGeneration: 0,
                    Position: center,
                    PreviousPosition: center,
                    Color: Vector3.One,
                    Power: power,
                    Radius: BulbRadius,
                    CastsShadow: true,
                    ChainDepth: TestChains.CamerasFrame
                )
            );
            entity++;
        }
        return scene;
    }

    /// <summary>The luminance of the lit image at the pose of <see cref="LampFrame"/>, walked there and then held still.</summary>
    private sealed record LampImages(float[,] Walked, float[,] Still);

    /// <summary>The <see cref="LampImages"/> of <see cref="DoorwayWithLampLights"/> at <paramref name="roughness"/> and seed <paramref name="seed"/>.</summary>
    private static LampImages LampImagesAt(float roughness, int seed)
    {
        VulkanRenderer renderer = Demo(seed);
        try
        {
            RenderSnapshot scene = DoorwayWithLampLights(renderer, roughness);
            Vector3 previous = EyeAt(0);
            for (int frame = 0; frame <= LampFrame; frame++)
            {
                Place(scene, EyeAt(frame), previous);
                previous = EyeAt(frame);
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            float[,] walked = LuminanceOf(renderer.ReadHdr());
            for (int still = 0; still < SharpnessStillFrames; still++)
            {
                Place(scene, EyeAt(LampFrame), EyeAt(LampFrame));
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            return new(Walked: walked, Still: LuminanceOf(renderer.ReadHdr()));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A lamp's reflection at the pose of <see cref="LampFrame"/>: the column of the mirror image of the bulb's middle, and
    /// the row of the mirror image of its top, the bottom of the mirror image on screen.
    /// </summary>
    private static (int Column, float MirrorBottom) LampReflectionAt(float side)
    {
        Vector2 middle = Gpu.Project(
            point: DoorFoot + new Vector3(side, -BulbRadius, BulbRadius) - EyeAt(LampFrame),
            cameraRotation: WalkerLook,
            width: Width,
            height: Height
        );
        Vector2 bottom = Gpu.Project(
            point: DoorFoot + new Vector3(side, -2 * BulbRadius, BulbRadius) - EyeAt(LampFrame),
            cameraRotation: WalkerLook,
            width: Width,
            height: Height
        );
        return ((int)MathF.Round(middle.X), bottom.Y);
    }

    /// <summary>
    /// The lamps' streak peak in <paramref name="image"/>: in the band of 14 rows that starts 5 rows below a lamp's mirror
    /// image, the brightest column mean within <see cref="LampHalfWidth"/> columns of the reflection's middle, averaged
    /// over both lamps. It reads the glossy tail that the lobe draws below the bulb's sharp mirror image (#329).
    /// </summary>
    private static float LampStreakOf(float[,] image) =>
        LampSides.Average(side =>
        {
            (int column, float mirrorBottom) = LampReflectionAt(side);
            int top = (int)MathF.Round(mirrorBottom) + 5;
            float peak = 0;
            for (int x = column - LampHalfWidth; x <= column + LampHalfWidth; x++)
            {
                float sum = 0;
                for (int y = top; y <= top + 13; y++)
                    sum += image[y, x];
                peak = MathF.Max(peak, sum / 14);
            }
            return peak;
        });

    /// <summary>The rows of the floor below the lamps whose light <see cref="LampStripOf"/> reads: the far part of the tails.</summary>
    private const int StripTop = 208,
        StripBottom = 240;

    /// <summary>
    /// The lamps' strip ratio in <paramref name="image"/>: the mean light of the 7 columns under each lamp's reflection
    /// over the mean light 12 to 30 columns to its sides, in the rows from <see cref="StripTop"/> to
    /// <see cref="StripBottom"/>. A long, narrow streak reads well above 1, and a round glow that spreads the tail to the
    /// sides reads near 1 (#328).
    /// </summary>
    private static float LampStripOf(float[,] image)
    {
        float under = 0,
            beside = 0;
        foreach (float side in LampSides)
        {
            int column = LampReflectionAt(side).Column;
            float underSum = 0,
                besideSum = 0;
            for (int y = StripTop; y <= StripBottom; y++)
            {
                for (int x = column - 3; x <= column + 3; x++)
                    underSum += image[y, x];
                for (int offset = 12; offset <= 30; offset++)
                    besideSum += image[y, column - offset] + image[y, column + offset];
            }
            int rows = StripBottom - StripTop + 1;
            under += underSum / (7 * rows);
            beside += besideSum / (38 * rows);
        }
        return under / beside;
    }

    /// <summary>The first row of the windows around the lamps' reflections at the pose of <see cref="LampFrame"/>.</summary>
    private const int LampHaloTop = 174;

    /// <summary>
    /// The lamps' 10 % halo in <paramref name="image"/> at the pose of <see cref="LampFrame"/>: the floor pixels of the rows
    /// from <see cref="LampHaloTop"/> to <see cref="LampBottom"/>, within <see cref="LampHalfWidth"/> columns of a lamp
    /// reflection's middle, whose light passes 10 % of the brightest such pixel around that lamp, summed over both lamps.
    /// </summary>
    private static int LampLightHaloOf(float[,] image)
    {
        int halo = 0;
        foreach (float side in LampSides)
        {
            int column = LampReflectionAt(side).Column;
            List<(int X, int Y)> window = [];
            for (int y = LampHaloTop; y <= LampBottom; y++)
            for (int x = column - LampHalfWidth; x <= column + LampHalfWidth; x++)
                if (ShowsFloor(x, y, LampFrame))
                    window.Add((x, y));
            float peak = window.Max(p => image[p.Y, p.X]);
            halo += window.Count(p => image[p.Y, p.X] > 0.1f * peak);
        }
        return halo;
    }

    /// <summary>
    /// The path trace of the lamp walk's pose at <see cref="LampFrame"/> (16384 rays per pixel, the renderer's GGX model,
    /// the bulbs as bare glowing spheres, which send the same light as a bulb that holds a light), at roughness 0.1, 0.2
    /// and 0.25: the streak peak (<see cref="LampStreakOf"/>), the strip ratio (<see cref="LampStripOf"/>) and the 10 %
    /// halo (<see cref="LampLightHaloOf"/>).
    /// </summary>
    private static (float Streak, float Strip, int Halo) PathTraceLampsOf(int roughness255) =>
        roughness255 switch
        {
            26 => (0.0572f, 3.55f, 98),
            51 => (0.5819f, 3.05f, 132),
            64 => (0.9277f, 2.53f, 147),
            _ => throw new ArgumentOutOfRangeException(nameof(roughness255)),
        };

    /// <summary>
    /// The shares of the path trace's streak peak between which the lamps' streak must lie (#329). Main's sphere light
    /// drew 0.11 of it at roughness 0.1: its lobe shrank the tail by the sphere's normalization.
    /// </summary>
    private const float LeastStreakShare = 0.68f,
        MostStreakShare = 1.5f;

    /// <summary>The share of the path trace's strip ratio that the lamps' strip ratio must reach at least (#328).</summary>
    private const float LeastStripShare = 0.5f;

    /// <summary>The share of the path trace's halo by which the lamps' halo may differ from it.</summary>
    private const float LampHaloSlack = 0.25f;

    /// <summary>The lamps that hold lights against the path trace (tests/STYLE.md, "Long tests").</summary>
    [Collection(GpuCollection.Name)]
    public sealed class LampLightsAgainstThePathTrace
    {
        /// <summary>
        /// The eye walks toward the glowing doorway over a floor of roughness 0.1, 0.2 or 0.25, past two bulbs that hold
        /// sphere lights, then stands still. On the walk and on the still pose, each lamp's reflection keeps the path
        /// trace's long, narrow streak: the streak peak lies between <see cref="LeastStreakShare"/> and
        /// <see cref="MostStreakShare"/> of the path trace's, the strip ratio reaches <see cref="LeastStripShare"/> of the
        /// path trace's, and the 10 % halo lies within <see cref="LampHaloSlack"/> of the path trace's pixels (#328,
        /// #329). Main's lobe drew the streak at 0.11 of the path trace's peak at roughness 0.1, and its strip ratio at
        /// 0.65 against the path trace's 3.55.
        /// </summary>
        [Theory]
        [InlineData(26)]
        [InlineData(51)]
        [InlineData(64)]
        public void ALampThatHoldsALightKeepsThePathTracesStreak(int roughness255)
        {
            (float streak, float strip, int halo) = PathTraceLampsOf(roughness255);
            IReadOnlyList<(int Seed, (string Pose, float Streak, float Strip, int Halo)[] Value)> readings =
                NoisePhases.Read(seed =>
                {
                    LampImages images = LampImagesAt(roughness255 / 255f, seed);
                    return new (string Pose, float[,] Image)[] { ("walk", images.Walked), ("still", images.Still) }
                        .Select(p => (p.Pose, LampStreakOf(p.Image), LampStripOf(p.Image), LampLightHaloOf(p.Image)))
                        .ToArray();
                });
            foreach ((int seed, (string Pose, float Streak, float Strip, int Halo)[]? poses) in readings)
            foreach ((string pose, float lit, float ratio, int pixels) in poses)
                TestReport.Write(
                    $"{pose} at roughness {roughness255 / 255f:F2}, seed {seed}: streak {lit:F4} ({lit / streak:F2} of the "
                        + $"path trace's {streak}), strip {ratio:F2} (path trace {strip}), halo {pixels} (path trace {halo})"
                );
            foreach ((int seed, (string Pose, float Streak, float Strip, int Halo)[]? poses) in readings)
            foreach ((string pose, float lit, float ratio, int pixels) in poses)
            {
                string because =
                    $"the path trace reads streak {streak}, strip {strip}, halo {halo} ({pose}, seed {seed})";
                lit.Should().BeInRange(LeastStreakShare * streak, MostStreakShare * streak, because);
                ratio.Should().BeGreaterThanOrEqualTo(LeastStripShare * strip, because);
                ((float)pixels).Should().BeInRange(halo * (1 - LampHaloSlack), halo * (1 + LampHaloSlack), because);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Tube lamps that hold lights: the analytic lobe's streak against the path trace (#355).
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The radius and segment length of a vertical tube lamp beside the doorway, in m.</summary>
    private const float TubeLampRadius = 0.05f,
        TubeLampLength = 0.20f;

    /// <summary>A UV capsule along Y of <paramref name="radius"/> and segment <paramref name="length"/>, outward normals.</summary>
    private static MeshData CapsuleMesh(float radius, float length)
    {
        const int segments = 48,
            capRings = 12;
        float half = length * 0.5f;
        int totalRings = 2 * capRings + 1;
        var vertices = new List<Vertex>((segments + 1) * (totalRings + 1));
        var indices = new List<uint>(segments * totalRings * 6);
        for (int r = 0; r <= totalRings; r++)
        {
            float phi,
                yOffset;
            if (r <= capRings)
            {
                phi = (float)r / capRings * (MathF.PI * 0.5f);
                yOffset = half;
            }
            else
            {
                phi = MathF.PI * 0.5f + (float)(r - capRings - 1) / capRings * (MathF.PI * 0.5f);
                yOffset = -half;
            }
            float v = (float)r / totalRings;
            for (int s = 0; s <= segments; s++)
            {
                float u = (float)s / segments;
                float theta = u * MathF.Tau;
                var n = new Vector3(
                    MathF.Sin(phi) * MathF.Cos(theta),
                    MathF.Cos(phi),
                    -MathF.Sin(phi) * MathF.Sin(theta)
                );
                var tangent = new Vector3(-MathF.Sin(theta), 0, -MathF.Cos(theta));
                vertices.Add(
                    new()
                    {
                        Position = n * radius + new Vector3(0, yOffset, 0),
                        Normal = n,
                        Tangent = new(tangent, 1),
                        TexCoord = new(u, v),
                    }
                );
            }
        }
        uint stride = (uint)segments + 1;
        for (uint r = 0; r < totalRings; r++)
        for (uint s = 0; s < segments; s++)
        {
            uint a = r * stride + s,
                b = a + stride;
            indices.AddRange([a, b, a + 1, a + 1, b, b + 1]);
        }
        return new([.. vertices], [.. indices]);
    }

    /// <summary>
    /// The doorway walk of <see cref="DoorwayOverAFloor"/> with its two cube lamps replaced by vertical glowing capsules
    /// that optionally hold tube lights of the same place, size and surface radiance (#355).
    /// </summary>
    private static RenderSnapshot DoorwayWithTubeLights(VulkanRenderer renderer, float roughness, bool holdLight = true)
    {
        RenderSnapshot scene = DoorwayOverAFloor(renderer, roughness);
        scene.Instances.RemoveRange(scene.Instances.Count - LampSides.Length, LampSides.Length);
        MeshId capsule = renderer.CreateMesh(CapsuleMesh(TubeLampRadius, TubeLampLength));
        MaterialId glow = Glow(renderer, new(BulbRadiance));
        float power = BulbRadiance * MathF.PI * 2 * MathF.PI * TubeLampRadius * (TubeLampLength + 2 * TubeLampRadius);
        float centerHeight = TubeLampRadius + TubeLampLength * 0.5f;
        uint entity = 2_000_001;
        foreach (float side in LampSides)
        {
            Vector3 center = DoorFoot + new Vector3(side, centerHeight, 0);
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: capsule,
                    material: glow,
                    position: center,
                    scale: Vector3.One,
                    chainDepth: TestChains.CamerasFrame,
                    radius: centerHeight,
                    entity: holdLight ? entity : 0
                )
            );
            if (holdLight)
            {
                scene.Lights.Add(
                    new TubeRenderLight(
                        EntityIndex: entity,
                        EntityGeneration: 0,
                        Position: center,
                        PreviousPosition: center,
                        Axis: Vector3.UnitY,
                        PreviousAxis: Vector3.UnitY,
                        Color: Vector3.One,
                        Power: power,
                        Radius: TubeLampRadius,
                        Length: TubeLampLength,
                        CastsShadow: true,
                        ChainDepth: TestChains.CamerasFrame
                    )
                );
            }
            entity++;
        }
        return scene;
    }

    private static LampImages TubeImagesAt(float roughness, int seed)
    {
        VulkanRenderer renderer = Demo(seed);
        try
        {
            RenderSnapshot scene = DoorwayWithTubeLights(renderer, roughness);
            Vector3 previous = EyeAt(0);
            for (int frame = 0; frame <= LampFrame; frame++)
            {
                Place(scene, EyeAt(frame), previous);
                previous = EyeAt(frame);
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            float[,] walked = LuminanceOf(renderer.ReadHdr());
            for (int still = 0; still < SharpnessStillFrames; still++)
            {
                Place(scene, EyeAt(LampFrame), EyeAt(LampFrame));
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            return new(Walked: walked, Still: LuminanceOf(renderer.ReadHdr()));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static (int Column, float MirrorBottom) TubeReflectionAt(float side)
    {
        float height = 2 * TubeLampRadius + TubeLampLength;
        Vector2 middle = Gpu.Project(
            point: DoorFoot + new Vector3(side, -height * 0.5f, TubeLampRadius) - EyeAt(LampFrame),
            cameraRotation: WalkerLook,
            width: Width,
            height: Height
        );
        Vector2 bottom = Gpu.Project(
            point: DoorFoot + new Vector3(side, -height, TubeLampRadius) - EyeAt(LampFrame),
            cameraRotation: WalkerLook,
            width: Width,
            height: Height
        );
        return ((int)MathF.Round(middle.X), bottom.Y);
    }

    private static float TubeStreakOf(float[,] image) =>
        LampSides.Average(side =>
        {
            (int column, float mirrorBottom) = TubeReflectionAt(side);
            int top = (int)MathF.Round(mirrorBottom) + 5;
            float peak = 0;
            for (int x = column - LampHalfWidth; x <= column + LampHalfWidth; x++)
            {
                float sum = 0;
                for (int y = top; y <= top + 13; y++)
                    sum += image[y, x];
                peak = MathF.Max(peak, sum / 14);
            }
            return peak;
        });

    private const int TubeStripTop = 212,
        TubeStripBottom = 244;

    private static float TubeStripOf(float[,] image)
    {
        float under = 0,
            beside = 0;
        foreach (float side in LampSides)
        {
            int column = TubeReflectionAt(side).Column;
            float underSum = 0,
                besideSum = 0;
            for (int y = TubeStripTop; y <= TubeStripBottom; y++)
            {
                for (int x = column - 3; x <= column + 3; x++)
                    underSum += image[y, x];
                for (int offset = 12; offset <= 30; offset++)
                    besideSum += image[y, column - offset] + image[y, column + offset];
            }
            int rows = TubeStripBottom - TubeStripTop + 1;
            under += underSum / (7 * rows);
            beside += besideSum / (38 * rows);
        }
        return under / beside;
    }

    /// <summary>
    /// The path trace of the tube-lamp walk's pose at <see cref="LampFrame"/> (16384 rays per pixel, the renderer's GGX
    /// model, the capsules as bare glowing meshes, which send the same light as a capsule that holds a tube light), at
    /// roughness 0.1, 0.2 and 0.25: the streak peak (<see cref="TubeStreakOf"/>) and the strip ratio
    /// (<see cref="TubeStripOf"/>) (#355).
    /// </summary>
    private static (float Streak, float Strip) PathTraceTubesOf(int roughness255) =>
        roughness255 switch
        {
            26 => (0.1231f, 4.98f),
            51 => (1.0899f, 4.50f),
            64 => (1.5734f, 3.92f),
            _ => throw new ArgumentOutOfRangeException(nameof(roughness255)),
        };

    /// <summary>The tube lamps that hold lights against the path trace (tests/STYLE.md, "Long tests").</summary>
    [Collection(GpuCollection.Name)]
    public sealed class TubeLightsAgainstThePathTrace
    {
        /// <summary>
        /// The eye walks toward the glowing doorway over a floor of roughness 0.1, 0.2 or 0.25, past two vertical glowing
        /// capsules that hold tube lights, then stands still. On the walk and on the still pose, each tube's reflection
        /// keeps the path trace's glossy tail: the streak peak lies between <see cref="LeastStreakShare"/> and
        /// <see cref="MostStreakShare"/> of the path trace's, and the strip ratio reaches <see cref="LeastStripShare"/>
        /// of the path trace's across all five noise seeds (#355). Karis's representative point drew the streak at 0.17
        /// of the path trace's peak at roughness 0.1 and its strip ratio at 0.92 against 4.98.
        /// </summary>
        [Theory]
        [InlineData(26)]
        [InlineData(51)]
        [InlineData(64)]
        public void ATubeLightHoldingItsCapsuleKeepsThePathTracesStreak(int roughness255)
        {
            (float streak, float strip) = PathTraceTubesOf(roughness255);
            IReadOnlyList<(int Seed, (string Pose, float Streak, float Strip)[] Value)> readings = NoisePhases.Read(
                seed =>
                {
                    LampImages images = TubeImagesAt(roughness255 / 255f, seed);
                    return new (string Pose, float[,] Image)[] { ("walk", images.Walked), ("still", images.Still) }
                        .Select(p => (p.Pose, TubeStreakOf(p.Image), TubeStripOf(p.Image)))
                        .ToArray();
                }
            );
            foreach ((int seed, (string Pose, float Streak, float Strip)[]? poses) in readings)
            foreach ((string pose, float lit, float ratio) in poses)
                TestReport.Write(
                    $"tube {pose} at roughness {roughness255 / 255f:F2}, seed {seed}: streak {lit:F4} ({lit / streak:F2} "
                        + $"of path trace's {streak}), strip {ratio:F2} (path trace {strip})"
                );
            foreach ((int seed, (string Pose, float Streak, float Strip)[]? poses) in readings)
            foreach ((string pose, float lit, float ratio) in poses)
            {
                string because = $"the path trace reads streak {streak}, strip {strip} ({pose}, seed {seed})";
                lit.Should().BeInRange(LeastStreakShare * streak, MostStreakShare * streak, because);
                ratio.Should().BeGreaterThanOrEqualTo(LeastStripShare * strip, because);
            }
        }
    }
}
