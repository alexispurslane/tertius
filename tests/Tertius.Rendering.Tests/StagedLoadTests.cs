using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A load larger than the upload budget on the GPU (issue #359). A frame never draws a snapshot that names a resource
/// still in the upload queue: it first uploads the queue up to that resource in submissions of at most the budget, then
/// draws. Resources that no snapshot names wait and arrive one budget per frame. So every drawn frame equals the frame of
/// a load without a limit.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class StagedLoadTests
{
    private const int Width = 160,
        Height = 90;

    /// <summary>The side of each texture of the scene, in texels.</summary>
    private const int Side = 32;

    /// <summary>The staging bytes of one texture of the scene, RGBA8.</summary>
    private const long TextureBytes = Side * Side * 4;

    /// <summary>A budget that holds one texture of the scene and the small resources around it, but not two textures.</summary>
    private const long Budget = TextureBytes + TextureBytes / 2;

    /// <summary>The boxes of the scene, each with a texture of its own. Half are models, half name a mesh and a material.</summary>
    private const int Boxes = 6;

    /// <summary>A texture of <see cref="Side"/> texels whose checks have a color of their own for each <paramref name="seed"/>.</summary>
    private static TextureData Checks(int seed)
    {
        byte[] rgba = new byte[Side * Side * 4];
        for (int texel = 0; texel < Side * Side; texel++)
        {
            bool dark = ((texel % Side / 4) + (texel / Side / 4)) % 2 == 0;
            rgba[texel * 4] = (byte)(dark ? 40 : 60 + 30 * seed);
            rgba[texel * 4 + 1] = (byte)(dark ? 40 : 230 - 30 * seed);
            rgba[texel * 4 + 2] = (byte)(dark ? 40 : 120 + 20 * seed);
            rgba[texel * 4 + 3] = 255;
        }

        return new(Width: Side, Height: Side, Texels: rgba);
    }

    /// <summary>
    /// Queues <paramref name="before"/> textures that no snapshot names, then the boxes of the scene, then
    /// <paramref name="after"/> more textures that no snapshot names, and gives the snapshot that draws the boxes.
    /// </summary>
    private static RenderSnapshot Scene(VulkanRenderer renderer, int before, int after)
    {
        for (int texture = 0; texture < before; texture++)
            renderer.CreateTexture(Checks(seed: 7));
        RenderSnapshot snapshot = Gpu.Snapshot(Vector3.Normalize(new(0.3f, 1, 0.6f)));
        for (int box = 0; box < Boxes; box++)
        {
            MeshId mesh = renderer.CreateMesh(Primitives.Box(new(0.4f)));
            MaterialId material = renderer.CreateMaterial(
                MaterialDesc.Color(Vector4.One, 0.6f) with
                {
                    BaseColorMap = renderer.CreateTexture(Checks(box)),
                }
            );
            Vector3 position = new(-2.5f + box, 0, -5);
            RenderInstance instance = Gpu.Instance(
                mesh: mesh,
                material: material,
                position: position,
                scale: Vector3.One,
                chainDepth: TestChains.CamerasFrame,
                rotation: Quaternion.CreateFromYawPitchRoll(0.5f, 0.4f, 0),
                radius: 0.7f,
                entity: (uint)box
            );
            if (box % 2 == 1)
                instance = instance with
                {
                    Mesh = MeshId.None,
                    Material = MaterialId.None,
                    Model = renderer.CreateModel(
                        new([
                            new(
                                Mesh: mesh,
                                Material: material,
                                Offset: Pose.Identity,
                                Scale: Vector3.One,
                                BoundingRadius: 0.7f
                            ),
                        ])
                    ),
                };
            snapshot.Instances.Add(instance);
        }

        for (int texture = 0; texture < after; texture++)
            renderer.CreateTexture(Checks(seed: 8));
        return snapshot;
    }

    /// <summary>
    /// The captures and stats of <paramref name="frames"/> frames of <see cref="Scene"/> under <paramref name="budget"/>.
    /// When <paramref name="failedAcquire"/>, a first draw of the scene throws at its acquire, after its take, and the
    /// frames follow it.
    /// </summary>
    private static (Capture[] Images, RenderStats[] Stats) Frames(
        long budget,
        int before,
        int after,
        int frames,
        bool failedAcquire = false
    )
    {
        TestOutput? output = null;
        VulkanRenderer renderer = Gpu.CreateOffscreen(
            // The settings of Gpu.Headless: no temporal signal, so each frame is one draw.
            options: new()
            {
                Validation = true,
                Width = Width,
                Height = Height,
                Impostors = false,
                Exposure = default,
                Bloom = new NoBloom(),
                Upscaling = default,
                LocalShadows = default,
                EnvironmentMap = new NoEnvironmentMap(),
                Subsurface = default,
                ScreenTrace = default,
                LightPairs = default,
                ContactOcclusion = false,
                ScreenProbes = false,
                UploadBudget = budget,
            },
            createOutput: (device, allocator, extent) =>
                output = new TestOutput(device: device, allocator: allocator, extent: extent, bgra: false)
        );
        try
        {
            RenderSnapshot snapshot = Scene(renderer, before: before, after: after);
            if (failedAcquire)
            {
                output!.AcquiresToFail = 1;
                FluentActions
                    .Invoking(() => renderer.Render(snapshot, alpha: 1f))
                    .Should()
                    .ThrowExactly<VulkanException>();
            }

            var images = new Capture[frames];
            var stats = new RenderStats[frames];
            for (int frame = 0; frame < frames; frame++)
            {
                images[frame] = Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: snapshot,
                    name: $"frame {frame} under {budget} bytes"
                );
                stats[frame] = renderer.LastFrameStats;
            }

            return (images, stats);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ALoadLargerThanTheBudgetDrawsTheSameFramesAsALoadWithoutALimit()
    {
        // Given a scene whose textures need several budgets, behind textures that no snapshot names
        const int before = 3;

        // When a renderer under the budget and one without a limit draw it for three frames
        (Capture[] limited, RenderStats[] limitedStats) = Frames(budget: Budget, before: before, after: 0, frames: 3);
        (Capture[] unlimited, RenderStats[] unlimitedStats) = Frames(
            budget: long.MaxValue,
            before: before,
            after: 0,
            frames: 3
        );

        // Then the first frame spread the load over submissions of one budget and drew the whole scene
        limitedStats[0]
            .UploadSubmissions.Should()
            .BeGreaterThanOrEqualTo(before + Boxes - 1, "each texture takes a submission of its own under the budget");
        unlimitedStats[0].UploadSubmissions.Should().Be(0, "without a limit the frame's own batch holds the load");
        limitedStats.Should().AllSatisfy(stats => stats.Rendered.Should().BeTrue());
        limitedStats.Should().AllSatisfy(stats => stats.UploadsWaiting.Should().Be(0));
        // And every frame equals the frame of the load without a limit
        for (int frame = 0; frame < limited.Length; frame++)
            limited[frame]
                .Rgba.SequenceEqual(unlimited[frame].Rgba)
                .Should()
                .BeTrue("frame {0} under the budget must equal frame {0} without a limit", frame);
    }

    [Fact]
    public void ResourcesThatNoSnapshotNamesArriveOneBudgetPerFrame()
    {
        // Given a drawn scene and four textures after it that no snapshot names, each of about one budget
        const int after = 4;

        // When five frames draw the scene
        (_, RenderStats[] stats) = Frames(budget: Budget, before: 0, after: after, frames: after + 1);

        // Then every frame drew, and the unnamed textures arrived one per frame
        stats.Select(s => s.Rendered).Should().AllSatisfy(rendered => rendered.Should().BeTrue());
        stats.Select(s => s.UploadsWaiting).Should().Equal(after, after - 1, after - 2, after - 3, 0);
    }

    [Fact]
    public void AFrameThatFailsAfterItsTakeLosesNoUpload()
    {
        // Given a scene larger than the budget, and textures after it that no snapshot names
        const int after = 2;

        // When the first draw takes its uploads and then fails at its acquire, and the game draws again
        (Capture[] retried, RenderStats[] retriedStats) = Frames(
            budget: Budget,
            before: 0,
            after: after,
            frames: after + 1,
            failedAcquire: true
        );
        (Capture[] unlimited, _) = Frames(budget: long.MaxValue, before: 0, after: after, frames: after + 1);

        // Then every resource still arrives, and each frame equals the frame of a load without a limit and a failure
        retriedStats[^1].UploadsWaiting.Should().Be(0);
        for (int frame = 0; frame < retried.Length; frame++)
            retried[frame]
                .Rgba.SequenceEqual(unlimited[frame].Rgba)
                .Should()
                .BeTrue("frame {0} after the failed draw must equal frame {0} of a load without a limit", frame);
    }

    [Fact]
    public void AnUploadBudgetBelowOneByteIsRefused() =>
        FluentActions
            .Invoking(() =>
                Gpu.CreateHeadless(
                    new()
                    {
                        Width = 64,
                        Height = 64,
                        UploadBudget = 0,
                    }
                )
            )
            .Should()
            .ThrowExactly<ArgumentOutOfRangeException>();
}
