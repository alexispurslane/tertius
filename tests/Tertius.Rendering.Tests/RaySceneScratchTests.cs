using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The build scratch of the ray scene (issue #8, <see cref="RayScenePass"/>). The builds of the static meshes' bottom
/// levels need their scratch only in the frame that builds them. The deformed meshes' bottom levels and the top level are
/// built again in every frame. The camera stands at the origin and looks down −Z.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class RaySceneScratchTests
{
    private const int Width = 160;
    private const int Height = 90;
    private const int FramesInFlight = 2;

    /// <summary>The first frames, in which the renderer uploads the meshes and builds their static levels.</summary>
    private const int BuildFrames = 1 + FramesInFlight;

    /// <summary>The frames after the first that the comparisons of the floor's light render, so the probes settle.</summary>
    private const int SettleFrames = 40;

    /// <summary>The top of the floor, in m below the eye.</summary>
    private const float Floor = -1;

    private static readonly MaterialDesc White = new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0);

    private static readonly MaterialDesc Glow = new(
        BaseColor: new(x: 0.5f, y: 0.5f, z: 0.5f, w: 1),
        Roughness: 1,
        Reflectance: 0,
        Emissive: new(4, 4, 4)
    );

    /// <summary>Seeds for the stateless property check of <see cref="RayScenePass.PlanStaticScratch"/>.</summary>
    public static TheoryData<int> PlanSeeds => new(1, 2, 3, 5, 8, 13, 21, 34);

    private static VulkanRenderer Renderer(long uploadBudget = RendererOptions.DefaultUploadBudget) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            framesInFlight: FramesInFlight,
            exposure: new FixedExposure(0),
            screenProbes: true,
            // Each draw is one frame: a still's warm-up draws would hide the frames of the build.
            warmUpFrames: 0,
            uploadBudget: uploadBudget
        );

    /// <summary>A sphere of 131,072 triangles, whose static level's build needs more than 1 MiB of scratch.</summary>
    private static MeshData DenseSphere() => Primitives.Sphere(1, segments: 512, rings: 128);

    /// <summary>A sphere of 16,384 triangles used to pack several static builds into one frame.</summary>
    private static MeshData MediumSphere() => Primitives.Sphere(0.45f, segments: 128, rings: 64);

    /// <summary>
    /// <see cref="RayScenePass.PlanStaticScratch"/> packs arbitrary builds in order into non-overlapping aligned batches
    /// within the budget or the single largest build.
    /// </summary>
    [Theory]
    [MemberData(nameof(PlanSeeds))]
    public void StaticScratchPlanPacksEveryBuildInOrderWithinTheBudgetOrLargestBuild(int seed)
    {
        const ulong alignment = 256;
        var random = new Random(seed);
        for (int trial = 0; trial < 200; trial++)
        {
            int count = random.Next(0, 20);
            ulong[] sizes = new ulong[count];
            bool allZero = random.Next(10) == 0;
            for (int i = 0; i < count; i++)
                sizes[i] = allZero || random.Next(6) == 0 ? 0ul : (ulong)random.Next(1, 50_000);
            ulong budget = random.Next(5) switch
            {
                0 => 1ul,
                1 => alignment,
                2 => alignment + 1,
                3 => (ulong)random.Next(257, 120_000),
                _ => 1ul << 24,
            };

            AssertValidPlan(sizes: sizes, budget: budget, alignment: alignment);
        }
    }

    private static void AssertValidPlan(ulong[] sizes, ulong budget, ulong alignment)
    {
        ulong[] offsets = new ulong[sizes.Length];
        var batches = new (int Start, int Count)[Math.Max(sizes.Length, 1)];
        (ulong scratchBytes, int batchCount) = RayScenePass.PlanStaticScratch(
            sizes: sizes,
            budget: budget,
            offsets: offsets,
            batches: batches
        );

        if (sizes.Length == 0)
        {
            scratchBytes.Should().Be(0);
            batchCount.Should().Be(0);
            return;
        }

        ulong maxAligned = sizes.Max(s => (s + alignment - 1) / alignment * alignment);
        if (maxAligned == 0)
        {
            scratchBytes.Should().Be(0);
            batchCount.Should().Be(1);
            batches[0].Should().Be((0, sizes.Length));
            offsets.Should().AllSatisfy(offset => offset.Should().Be(0));
            return;
        }

        ulong usableBudget = budget > alignment ? budget - alignment : 0;
        ulong limit = Math.Max(usableBudget, maxAligned);
        scratchBytes.Should().BeLessThanOrEqualTo(limit, "no batch may exceed the effective scratch limit");
        if (maxAligned + alignment <= budget)
            (scratchBytes + alignment)
                .Should()
                .BeLessThanOrEqualTo(budget, "buffer size including alignment padding must stay within the budget");
        else
            scratchBytes
                .Should()
                .Be(maxAligned, "when one build exceeds the budget, the buffer holds at most that single build");

        AssertBatchesPartitionInOrder(
            sizes: sizes,
            offsets: offsets,
            batches: batches.AsSpan(0, batchCount),
            scratchBytes: scratchBytes,
            limit: limit,
            alignment: alignment
        );
    }

    private static void AssertBatchesPartitionInOrder(
        ulong[] sizes,
        ulong[] offsets,
        ReadOnlySpan<(int Start, int Count)> batches,
        ulong scratchBytes,
        ulong limit,
        ulong alignment
    )
    {
        int cursor = 0;
        ulong maxBatchEnd = 0;
        foreach ((int start, int length) in batches)
        {
            start.Should().Be(cursor, "batches must partition the builds contiguously in order");
            length.Should().BeGreaterThan(0, "every batch must contain at least one build");
            ulong endOffset = 0;
            for (int i = start; i < start + length; i++)
            {
                ulong aligned = (sizes[i] + alignment - 1) / alignment * alignment;
                (offsets[i] % alignment).Should().Be(0, "every build offset must be scratch-aligned");
                offsets[i].Should().Be(endOffset, "builds within a batch must not overlap");
                endOffset += aligned;
            }

            endOffset.Should().BeLessThanOrEqualTo(scratchBytes);
            maxBatchEnd = Math.Max(maxBatchEnd, endOffset);
            cursor = start + length;
            if (cursor < sizes.Length)
            {
                ulong nextAligned = (sizes[cursor] + alignment - 1) / alignment * alignment;
                (endOffset + nextAligned)
                    .Should()
                    .BeGreaterThan(limit, "a new batch starts only when the next build would exceed the limit");
            }
        }

        cursor.Should().Be(sizes.Length);
        maxBatchEnd.Should().Be(scratchBytes, "the buffer is sized to the largest batch");
    }

    /// <summary>
    /// Five distinct static spheres built in one frame under a budget that holds about two spheres stay within the
    /// budget and render the exact same HDR frame as an unconstrained build.
    /// </summary>
    [Fact]
    public void StaticBuildsInOneFrameHoldAtMostTheBudgetOfScratchAndMatchTheUnconstrainedFrame()
    {
        MeshData sphere = MediumSphere();
        ulong[] single = ScratchOfTwoInstances(sphere);
        ulong steadyTop = single[^1];
        ulong singleStatic = single.Max() - steadyTop;
        singleStatic.Should().BeGreaterThan(256ul << 10, "each sphere's static build needs measurable scratch");

        // Holds two spheres' static builds per batch, forcing 3 batches for 5 spheres.
        long budget = (long)(singleStatic * 2 + 65_536);

        (ulong[] unconstrainedScratch, float[] unconstrainedFirstHdr, float[] unconstrainedFinalHdr) = MultiSphereBuild(
            sphere: sphere,
            sphereCount: 5,
            uploadBudget: RendererOptions.DefaultUploadBudget
        );
        (ulong[] boundedScratch, float[] boundedFirstHdr, float[] boundedFinalHdr) = MultiSphereBuild(
            sphere: sphere,
            sphereCount: 5,
            uploadBudget: budget
        );

        ulong unconstrainedPeakStatic = unconstrainedScratch.Max() - unconstrainedScratch[^1];
        ulong boundedPeakStatic = boundedScratch.Max() - boundedScratch[^1];

        unconstrainedPeakStatic
            .Should()
            .BeGreaterThan((ulong)budget, "without batching, five spheres exceed the test budget");
        boundedPeakStatic
            .Should()
            .BeLessThanOrEqualTo((ulong)budget, "live static scratch in one frame must stay within the budget");
        boundedScratch[^1]
            .Should()
            .Be(unconstrainedScratch[^1], "once the build slot records again, only persistent scratch stays");
        boundedFirstHdr
            .Should()
            .Equal(
                unconstrainedFirstHdr,
                "batched static builds in the first frame must render the exact same frame 0"
            );
        boundedFinalHdr
            .Should()
            .Equal(unconstrainedFinalHdr, "later frames after batched static builds must also stay identical");
    }

    /// <summary>
    /// When a single static mesh's scratch exceeds the budget, two distinct copies built in one frame share one buffer
    /// sized for a single copy rather than both copies combined, and still match the unconstrained frame.
    /// </summary>
    [Fact]
    public void StaticBuildsLargerThanTheBudgetShareOneSingleBuildScratchAndMatchTheUnconstrainedFrame()
    {
        MeshData sphere = DenseSphere();
        ulong[] single = ScratchOfTwoInstances(sphere);
        ulong singleStatic = single.Max() - single[^1];
        singleStatic.Should().BeGreaterThan(1ul << 20, "the dense sphere needs more than 1 MiB of scratch");

        long tinyBudget = 64L << 10;
        (ulong[] unconstrainedScratch, float[] unconstrainedFirstHdr, float[] unconstrainedFinalHdr) = MultiSphereBuild(
            sphere: sphere,
            sphereCount: 2,
            uploadBudget: (long)(singleStatic * 4)
        );
        (ulong[] boundedScratch, float[] boundedFirstHdr, float[] boundedFinalHdr) = MultiSphereBuild(
            sphere: sphere,
            sphereCount: 2,
            uploadBudget: tinyBudget
        );

        ulong unconstrainedPeakStatic = unconstrainedScratch.Max() - unconstrainedScratch[^1];
        ulong boundedPeakStatic = boundedScratch.Max() - boundedScratch[^1];

        boundedPeakStatic
            .Should()
            .BeLessThanOrEqualTo(
                singleStatic,
                "a single oversized static mesh sets the shared scratch size instead of summing all builds"
            );
        unconstrainedPeakStatic
            .Should()
            .BeGreaterThanOrEqualTo(
                boundedPeakStatic * 2 - 256,
                "without batching, two oversized static meshes sum their build scratch"
            );
        boundedFirstHdr.Should().Equal(unconstrainedFirstHdr);
        boundedFinalHdr.Should().Equal(unconstrainedFinalHdr);
    }

    /// <summary>
    /// Renders a floor and <paramref name="sphereCount"/> distinct static meshes of <paramref name="sphere"/> (the last
    /// one glowing so probe rays test its bottom level) for <see cref="BuildFrames"/> + <see cref="FramesInFlight"/>
    /// frames under <paramref name="uploadBudget"/>, returning each frame's scratch bytes and frame 0 and final HDR pixels.
    /// </summary>
    private static (ulong[] Scratch, float[] FirstHdr, float[] FinalHdr) MultiSphereBuild(
        MeshData sphere,
        int sphereCount,
        long uploadBudget
    )
    {
        VulkanRenderer renderer = Renderer(uploadBudget: uploadBudget);
        try
        {
            MeshId floor = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            MaterialId glow = renderer.CreateMaterial(Glow);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(FloorOf(floor, white));
            for (int i = 0; i < sphereCount; i++)
            {
                MeshId mesh = renderer.CreateMesh(sphere);
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: mesh,
                        material: i == sphereCount - 1 ? glow : white,
                        position: new(-2f + i * 1.0f, Floor + 0.6f, -5),
                        scale: Vector3.One,
                        chainDepth: TestChains.CamerasFrame,
                        flags: RenderFlags.CastsShadow,
                        entity: (uint)(i + 2)
                    )
                );
            }

            ulong[] scratch = new ulong[BuildFrames + FramesInFlight];
            float[] firstHdr = [];
            for (int frame = 0; frame < scratch.Length; frame++)
            {
                renderer.Render(scene, 1f);
                scratch[frame] = renderer.RaySceneScratchBytes;
                if (frame == 0)
                    firstHdr = renderer.ReadHdr();
            }

            return (scratch, firstHdr, renderer.ReadHdr());
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The frame that builds the dense sphere's static level can still run on the GPU until its slot records again, after
    /// <see cref="FramesInFlight"/> frames, so its scratch stays through the frames between.
    /// </summary>
    [Fact]
    public void AStaticBuildsScratchStaysUntilItsSlotRecordsAgain()
    {
        ulong[] scratch = ScratchOfTwoInstances(DenseSphere());
        int build = Array.FindIndex(scratch, bytes => bytes > 1ul << 20);

        build.Should().BeInRange(0, BuildFrames - 1, "the dense sphere's build needs more than 1 MiB of scratch");
        for (int frame = build + 1; frame < build + FramesInFlight; frame++)
            scratch[frame]
                .Should()
                .BeGreaterThanOrEqualTo(scratch[build], "the build's frame can still run until its slot records again");
    }

    /// <summary>
    /// Two scenes of two instances each, one with the dense sphere and one with a box of 12 triangles. Once the slot of the
    /// frame that built the static levels has recorded again, both keep only the scratch of the builds of every frame, the
    /// top level's, which depends on the count of instances and not on their meshes.
    /// </summary>
    [Fact]
    public void AfterItsSlotRecordsAgainTheStaticBuildsScratchIsGone()
    {
        ulong denseAfter = ScratchOfTwoInstances(DenseSphere())[^1];
        ulong boxAfter = ScratchOfTwoInstances(Primitives.Box(new(0.5f)))[^1];

        denseAfter
            .Should()
            .Be(boxAfter, "after the static build only the top level's scratch stays, which the meshes do not change");
    }

    /// <summary>
    /// The scratch that the ray scene holds after each of <see cref="BuildFrames"/> + <see cref="FramesInFlight"/> frames
    /// of a floor and one instance of <paramref name="mesh"/>. The static levels are built in one of the first
    /// <see cref="BuildFrames"/>, once their meshes have been uploaded.
    /// </summary>
    private static ulong[] ScratchOfTwoInstances(MeshData mesh)
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId shown = renderer.CreateMesh(mesh);
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = Gpu.Snapshot(Vector3.Normalize(new(0.3f, 1, 0.2f)));
            scene.Instances.Add(FloorOf(box, white));
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: shown,
                    material: white,
                    position: new(0, 0, -5),
                    scale: Vector3.One,
                    chainDepth: TestChains.CamerasFrame,
                    flags: RenderFlags.CastsShadow,
                    entity: 2
                )
            );
            ulong[] scratch = new ulong[BuildFrames + FramesInFlight];
            for (int frame = 0; frame < scratch.Length; frame++)
            {
                renderer.Render(scene, 1f);
                scratch[frame] = renderer.RaySceneScratchBytes;
            }

            return scratch;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A glowing mesh lights the floor beside it through the probes' rays, which trace its bottom level. One renderer
    /// draws the floor alone until the scratch of its static build has gone, and then the floor and the glowing mesh. A
    /// second renderer draws both from its first frame. After as many frames, the floor beside the mesh takes the same
    /// glow in both: the bottom level of a mesh that comes after the static build, a new static mesh or a deformed mesh
    /// that is built again in every frame, holds the same triangles.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGlowingMeshThatComesAfterTheStaticBuildLightsTheFloorAsOneThatWasThereFromTheStart(bool deformed)
    {
        float late = FloorLightBesideAGlow(deformed: deformed, floorAloneFrames: BuildFrames + FramesInFlight);
        float early = FloorLightBesideAGlow(deformed: deformed, floorAloneFrames: 0);

        early.Should().BeGreaterThan(0.01f, "the glowing mesh lights the floor beside it");
        late.Should().BeApproximately(early, 0.05f * early, "the late mesh's bottom level holds the same triangles");
    }

    /// <summary>
    /// The mean luminance of the floor beside a glowing mesh, after <paramref name="floorAloneFrames"/> frames of the floor
    /// alone and then 1 + <see cref="SettleFrames"/> frames of both, less the frames of the floor alone.
    /// </summary>
    private static float FloorLightBesideAGlow(bool deformed, int floorAloneFrames)
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            // Compare late vs frame-0 BLAS triangles without frame-0 guide warm-up skew: early runs WarmCache with the
            // emitter present while late warms an empty cache, which adds > 5 % single-seed variance under guiding even
            // on main (6.32 % on seed 2, 6.44 % on seed 4), whereas guiding off matches within 0.6 %.
            renderer.ScreenProbeGuiding = false;
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshData cylinder = Primitives.BendingCylinder(radius: 0.3f, length: 1);
            MeshId glowing = renderer.CreateMesh(deformed ? cylinder : Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            MaterialId glow = renderer.CreateMaterial(Glow);
            RenderSnapshot floorAlone = Gpu.DarkSnapshot();
            floorAlone.Instances.Add(FloorOf(box, white));
            for (int frame = 0; frame < floorAloneFrames; frame++)
                renderer.Render(floorAlone, 1f);

            RenderSnapshot both = Gpu.DarkSnapshot();
            both.Instances.Add(FloorOf(box, white));
            both.Instances.Add(
                Gpu.Instance(
                    mesh: glowing,
                    material: glow,
                    position: deformed ? new(0, Floor, -4) : new(0, Floor + 0.5f, -4),
                    scale: deformed ? Vector3.One : new(0.6f, 1, 0.6f),
                    chainDepth: TestChains.CamerasFrame,
                    entity: 2
                )
            );
            if (deformed)
            {
                RigPose rest = cylinder.Rigging!.Rig.Rest;
                both.AddRigPose(
                    instance: 1,
                    joints: rest.Joints.AsSpan(),
                    previousJoints: rest.Joints.AsSpan(),
                    weights: rest.Weights.AsSpan(),
                    previousWeights: rest.Weights.AsSpan()
                );
            }

            for (int frame = 0; frame < 1 + SettleFrames - floorAloneFrames; frame++)
                renderer.Render(both, 1f);
            return MeanLuminanceAround(renderer.ReadHdr(), new(0.9f, Floor, -4));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>A white floor slab 40 m wide whose top lies at <see cref="Floor"/>.</summary>
    private static RenderInstance FloorOf(MeshId box, MaterialId material) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: new(0, Floor - 0.1f, 0),
            scale: new(40, 0.2f, 40),
            chainDepth: TestChains.CamerasFrame,
            flags: RenderFlags.CastsShadow,
            entity: 1
        );

    /// <summary>The mean luminance of the 5 × 5 pixels of <paramref name="hdr"/> around the pixel of the point <paramref name="world"/>.</summary>
    private static float MeanLuminanceAround(float[] hdr, Vector3 world)
    {
        Vector2 pixel = Gpu.Project(point: world, width: Width, height: Height);
        int column = (int)pixel.X;
        int row = (int)pixel.Y;
        double sum = 0;
        for (int y = row - 2; y <= row + 2; y++)
        for (int x = column - 2; x <= column + 2; x++)
        {
            int at = (y * Width + x) * 4;
            sum += 0.2126f * hdr[at] + 0.7152f * hdr[at + 1] + 0.0722f * hdr[at + 2];
        }

        return (float)(sum / 25);
    }
}
