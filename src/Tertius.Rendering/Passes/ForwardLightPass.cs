using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>The push constants of the forward objects' own light, as forward_light.comp reads them: 88 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ForwardLightPush
{
    public ulong TopLevel;
    public ulong Instances;
    public ulong Cache;
    public ulong Claims;
    public uint FrameIndex;
    public uint Objects;
    public ulong Probes;
    public ulong Light;
    public ulong PuffLight;
    public uint PuffCount;
    public uint Step;
    public ulong Partials;
}

/// <summary>
/// The forward objects' own light (issue #261, forward_light.glsl): under the screen probes, a light probe for each
/// instance that the transparent pass draws and for each lit puff, which their forward shading reads as its ambient light
/// in place of the environment map's. The map holds only the sky under the probes.
/// </summary>
/// <remarks>
/// <para>Two dispatches, after the screen probes, which ready the hash grid cache that the probes' hits read. The rays:
/// one ray per lane, <see cref="Groups"/> workgroups per instance of <see cref="PreparedScene.ForwardProbes"/>, then one
/// workgroup per puff of the frame. Each object's rays start where they leave its box, in fixed directions, so the light
/// holds still while the scene holds still. The harmonics: one invocation per instance adds up its workgroups' shares.
/// One workgroup per object, with each lane tracing 16 rays in a row, took 1.67 ms in the exit cabin, because too few
/// lanes ran at once.</para>
/// <para>Each frame in flight has its own buffers, so a frame's rays never write the light that an earlier frame's
/// forward passes still read.</para>
/// </remarks>
internal sealed unsafe class ForwardLightPass : RenderPass
{
    /// <summary>The cells across an instance's map: forward_light.glsl's OwnCells.</summary>
    internal const int Cells = 16;

    /// <summary>The cells across a puff's map: forward_light.glsl's PuffCells.</summary>
    internal const int PuffCells = 8;

    /// <summary>
    /// The vec4 of an instance's record: its 9 rgb harmonics in 7, then its cells. forward_light.glsl's OwnRecordVectors.
    /// </summary>
    internal const int RecordVectors = 7 + Cells * Cells;

    /// <summary>The rays across each cell of an instance: forward_light.comp's OwnRaysPerCell.</summary>
    internal const int RaysPerCell = 4;

    /// <summary>The workgroups of 64 rays of one instance: forward_light.comp's OwnGroups.</summary>
    internal const int Groups = Cells * Cells * RaysPerCell / 64;

    private readonly DescriptorLayouts layouts;
    private readonly ScreenProbePass probes;
    private readonly Pipeline pipeline;
    private readonly Slot[] slots;
    private uint objects;
    private uint puffs;

    public ForwardLightPass(
        VulkanDevice device,
        DeviceAllocator allocator,
        ShaderLibrary shaders,
        DescriptorLayouts layouts,
        ShaderConstants constants,
        ScreenProbePass probes,
        int framesInFlight
    )
    {
        this.layouts = layouts;
        this.probes = probes;
        pipeline = new ComputePipelineDesc
        {
            Name = "forward objects' own light",
            Shader = "forward_light.comp",
            Layout = layouts.ScreenProbeLayout,
            Constants = constants,
        }.Get(device, shaders);
        slots = new Slot[framesInFlight];
        for (int i = 0; i < slots.Length; i++)
            slots[i] = new Slot(device, allocator);
    }

    public override string Name => "forward light";

    /// <summary>
    /// Uploads this frame's boxes, readies the records, and gives the forward passes their addresses through
    /// <see cref="GpuFrameConstants.ForwardLight"/>.
    /// </summary>
    public override void Prepare(FrameContext context)
    {
        PreparedScene scene = context.Scene;
        Slot slot = slots[context.Frame.Index];
        objects = (uint)scene.ForwardProbeCount;
        puffs = (uint)scene.PuffCount;
        slot.Ensure(objectCount: scene.ForwardProbeCount, puffCount: scene.PuffCount);
        scene
            .ForwardProbes.AsSpan(0, scene.ForwardProbeCount)
            .CopyTo(new Span<GpuForwardProbe>(slot.Probes.Mapped, scene.ForwardProbeCount));
        ulong light = slot.Light.Address;
        ulong puffLight = slot.PuffLight.Address;
        scene.Constants.ForwardLight = new UInt4(
            X: (uint)light,
            Y: (uint)(light >> 32),
            Z: (uint)puffLight,
            W: (uint)(puffLight >> 32)
        );
    }

    public override void Record(FrameContext context)
    {
        if (objects + puffs == 0)
            return;
        Slot slot = slots[context.Frame.Index];
        RaySceneReads reads = probes.Reads;
        var push = new ForwardLightPush
        {
            TopLevel = reads.TopLevel,
            Instances = reads.Instances,
            Cache = reads.Cache,
            FrameIndex = reads.FrameIndex,
            Objects = objects,
            Probes = slot.Probes.Address,
            Light = slot.Light.Address,
            PuffLight = slot.PuffLight.Address,
            PuffCount = puffs,
            Partials = slot.Partials.Address,
        };
        context.Barriers.Flush(context.Vk, context.CommandBuffer);
        context.Vk.CmdBindPipeline(context.CommandBuffer, PipelineBindPoint.Compute, pipeline);
        context.BindSceneSets(PipelineBindPoint.Compute, layouts.ScreenProbeLayout);
        Dispatch(context: context, push: push, groups: objects * Groups + puffs);
        if (objects > 0)
        {
            Barrier(context, PipelineStageFlags2.ComputeShaderBit);
            Dispatch(context: context, push: push with { Step = 1 }, groups: (objects + 63) / 64);
        }
        // The transparent pass's vertex and fragment stages read the records.
        Barrier(context, PipelineStageFlags2.VertexShaderBit | PipelineStageFlags2.FragmentShaderBit);
    }

    private void Dispatch(FrameContext context, ForwardLightPush push, uint groups)
    {
        context.Vk.CmdPushConstants(
            commandBuffer: context.CommandBuffer,
            layout: layouts.ScreenProbeLayout,
            stageFlags: ShaderStageFlags.ComputeBit,
            offset: 0,
            size: (uint)sizeof(ForwardLightPush),
            pValues: &push
        );
        context.Vk.CmdDispatch(commandBuffer: context.CommandBuffer, groupCountX: groups, groupCountY: 1, groupCountZ: 1);
    }

    /// <summary>A barrier from the compute stage's writes to the reads of <paramref name="readers"/>.</summary>
    private static void Barrier(FrameContext context, PipelineStageFlags2 readers)
    {
        var barrier = new MemoryBarrier2
        {
            SType = StructureType.MemoryBarrier2,
            SrcStageMask = PipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = AccessFlags2.ShaderWriteBit,
            DstStageMask = readers,
            DstAccessMask = AccessFlags2.ShaderReadBit,
        };
        var dependency = new DependencyInfo
        {
            SType = StructureType.DependencyInfo,
            MemoryBarrierCount = 1,
            PMemoryBarriers = &barrier,
        };
        context.Vk.CmdPipelineBarrier2(context.CommandBuffer, &dependency);
    }

    public override void Dispose()
    {
        foreach (Slot slot in slots)
            slot.Dispose();
    }

    /// <summary>One frame in flight's buffers: the boxes from the host, and the records that the rays write.</summary>
    private sealed class Slot(VulkanDevice device, DeviceAllocator allocator) : IDisposable
    {
        private int objectCapacity = 1;
        private int puffCapacity = 1;

        /// <summary>The instances' boxes, one <see cref="GpuForwardProbe"/> each, written by the host.</summary>
        public GpuBuffer Probes { get; private set; } = ProbesBuffer(device, allocator, 1);

        /// <summary>The instances' records, <see cref="RecordVectors"/> vec4 each.</summary>
        public GpuBuffer Light { get; private set; } = LightBuffer(device, allocator, 1);

        /// <summary>Each instance workgroup's share of the harmonics, 9 vec4 per workgroup.</summary>
        public GpuBuffer Partials { get; private set; } = PartialsBuffer(device, allocator, 1);

        /// <summary>The puffs' mean light, one vec4 each.</summary>
        public GpuBuffer PuffLight { get; private set; } = PuffBuffer(device, allocator, 1);

        /// <summary>Makes the buffers hold at least <paramref name="objectCount"/> instances and <paramref name="puffCount"/> puffs.</summary>
        public void Ensure(int objectCount, int puffCount)
        {
            if (objectCount > objectCapacity)
            {
                Probes.Dispose();
                Light.Dispose();
                objectCapacity = Math.Max(objectCount, objectCapacity * 2);
                Probes = ProbesBuffer(device, allocator, objectCapacity);
                Light = LightBuffer(device, allocator, objectCapacity);
                Partials.Dispose();
                Partials = PartialsBuffer(device, allocator, objectCapacity);
            }
            if (puffCount > puffCapacity)
            {
                PuffLight.Dispose();
                puffCapacity = Math.Max(puffCount, puffCapacity * 2);
                PuffLight = PuffBuffer(device, allocator, puffCapacity);
            }
        }

        private static GpuBuffer ProbesBuffer(VulkanDevice device, DeviceAllocator allocator, int count) =>
            GpuBuffer.Create(
                device: device,
                allocator: allocator,
                size: (ulong)(count * Unsafe.SizeOf<GpuForwardProbe>()),
                usage: BufferUsageFlags.StorageBufferBit | BufferUsageFlags.ShaderDeviceAddressBit,
                memoryUsage: MemoryUsage.Upload,
                name: "forward objects' boxes"
            );

        private static GpuBuffer LightBuffer(VulkanDevice device, DeviceAllocator allocator, int count) =>
            GpuBuffer.Create(
                device: device,
                allocator: allocator,
                size: (ulong)(count * RecordVectors * 16),
                usage: BufferUsageFlags.StorageBufferBit | BufferUsageFlags.ShaderDeviceAddressBit,
                memoryUsage: MemoryUsage.GpuOnly,
                name: "forward objects' own light"
            );

        private static GpuBuffer PartialsBuffer(VulkanDevice device, DeviceAllocator allocator, int count) =>
            GpuBuffer.Create(
                device: device,
                allocator: allocator,
                size: (ulong)(count * Groups * 9 * 16),
                usage: BufferUsageFlags.StorageBufferBit | BufferUsageFlags.ShaderDeviceAddressBit,
                memoryUsage: MemoryUsage.GpuOnly,
                name: "forward objects' partial harmonics"
            );

        private static GpuBuffer PuffBuffer(VulkanDevice device, DeviceAllocator allocator, int count) =>
            GpuBuffer.Create(
                device: device,
                allocator: allocator,
                size: (ulong)(count * 16),
                usage: BufferUsageFlags.StorageBufferBit | BufferUsageFlags.ShaderDeviceAddressBit,
                memoryUsage: MemoryUsage.GpuOnly,
                name: "puffs' own light"
            );

        public void Dispose()
        {
            Probes.Dispose();
            Light.Dispose();
            Partials.Dispose();
            PuffLight.Dispose();
        }
    }
}
