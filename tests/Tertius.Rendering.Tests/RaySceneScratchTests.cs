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

    private static VulkanRenderer Renderer() =>
        Gpu.Headless(
            width: Width,
            height: Height,
            framesInFlight: FramesInFlight,
            exposure: new FixedExposure(0),
            screenProbes: true,
            // Each draw is one frame: a still's warm-up draws would hide the frames of the build.
            warmUpFrames: 0
        );

    /// <summary>A sphere of 131,072 triangles, whose static level's build needs more than 1 MiB of scratch.</summary>
    private static MeshData DenseSphere() => Primitives.Sphere(1, segments: 512, rings: 128);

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
