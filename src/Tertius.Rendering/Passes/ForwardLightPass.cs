using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>The push constants of the forward objects' own light, as forward_light.comp reads them: 96 bytes.</summary>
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
    public ulong Rays;
    public ulong LastRays;
}

/// <summary>
/// The forward objects' own light (issue #261, forward_light.glsl): under the screen probes, a light probe for each
/// instance that the transparent pass draws and for each lit puff, which their forward shading reads as its ambient light
/// in place of the environment map's. The map holds only the sky under the probes.
/// </summary>
/// <remarks>
/// <para>Two dispatches, after the screen probes, which ready the hash grid cache that the probes' hits read. The rays:
/// one cell per lane, <see cref="Groups"/> workgroups per instance of <see cref="PreparedScene.ForwardProbes"/>, then one
/// workgroup per puff of the frame, one ray per lane. Each object's rays start where they leave its box, in fixed
/// directions, so the light holds still while the scene holds still. The harmonics: one invocation per instance adds up
/// its workgroups' shares. One workgroup per object, with each lane tracing 16 rays in a row, took 1.67 ms in the exit
/// cabin, because too few lanes ran at once.</para>
/// <para>An instance traces one of each cell's <see cref="RaysPerCell"/> rays per frame, in turn, and keeps the others
/// from the last traced frame: the kept rays of the object with the same <see cref="ForwardProbeKey"/>, whose slot
/// <see cref="GpuForwardProbe.Previous"/> gives. An object new to the view traces all its rays. Tracing all of them each
/// frame took 0.33 ms on the deck. The kept rays live in two buffers that change roles each traced frame.</para>
/// <para>Each frame in flight has its own buffers, so a frame's rays never write the light that an earlier frame's
/// forward passes still read.</para>
/// <para>The count of traced frames and the last traced frame's slots change only in <see cref="Drew"/>, after the
/// frame's submission (#379). A frame that throws before it leaves them as they were, so its retry reads the same kept
/// rays and writes the same buffer.</para>
/// </remarks>
internal sealed unsafe class ForwardLightPass : RenderPass
{
    /// <summary>The cells across an instance's map: forward_light.glsl's OwnCells.</summary>
    internal const int Cells = 16;

    /// <summary>
    /// The vec4 of an instance's record: its 9 rgb harmonics in 7, then its cells. forward_light.glsl's OwnRecordVectors.
    /// </summary>
    internal const int RecordVectors = 7 + Cells * Cells;

    /// <summary>The rays across each cell of an instance: forward_light.comp's OwnRaysPerCell.</summary>
    internal const int RaysPerCell = 4;

    /// <summary>The workgroups of 64 cells of one instance: forward_light.comp's OwnGroups.</summary>
    internal const int Groups = Cells * Cells / 64;

    private readonly DescriptorLayouts layouts;
    private readonly ScreenProbePass probes;
    private readonly Pipeline pipeline;
    private readonly Slot[] slots;
    private readonly DeviceAllocator allocator;
    private readonly VulkanDevice device;
    private readonly DeferredReleases releases;

    /// <summary>The kept rays: <c>rays[traced &amp; 1]</c> takes this frame's, the other holds the last traced frame's.</summary>
    private readonly GpuBuffer[] rays = new GpuBuffer[2];
    private int raysCapacity = 1;

    /// <summary>The traced frames that were submitted.</summary>
    private long traced;

    /// <summary>The slots of the last submitted traced frame's objects, and of this frame's, which the next frame reads.</summary>
    private Dictionary<ForwardProbeKey, int> lastSlots = [];
    private Dictionary<ForwardProbeKey, int> slotsNow = [];

    // Whether this frame traced its rays, and whether it keeps none of the last traced frame's: after a cut, a turn of the
    // axes or new buffers of kept rays.
    private bool tracedNow;
    private bool forgetsLast;

    // Whether the kept rays' buffers are new since the last submitted frame, so that they hold no last frame.
    private bool raysNew;
    private uint objects;
    private uint puffs;

    public ForwardLightPass(
        VulkanDevice device,
        DeviceAllocator allocator,
        ShaderLibrary shaders,
        DescriptorLayouts layouts,
        ShaderConstants constants,
        ScreenProbePass probes,
        DeferredReleases releases,
        int framesInFlight
    )
    {
        this.layouts = layouts;
        this.device = device;
        this.allocator = allocator;
        this.releases = releases;
        for (int i = 0; i < rays.Length; i++)
            rays[i] = RaysBuffer(device: device, allocator: allocator, count: raysCapacity, index: i);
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
        EnsureRays(objectCount: scene.ForwardProbeCount, frame: context.Number);

        // A cut moves the eye, and a turn of the axes turns every cell's direction: no kept ray then holds its cell's light.
        tracedNow = false;
        forgetsLast = context.History.Reset || !context.History.KeepsTheLastAxes || raysNew;
        MatchLastSlots(scene);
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
            Rays = rays[(int)(traced & 1)].Address,
            LastRays = rays[(int)((traced + 1) & 1)].Address,
        };
        context.Barriers.Flush(context.Vk, context.CommandBuffer);
        context.Vk.CmdBindPipeline(context.CommandBuffer, PipelineBindPoint.Compute, pipeline);
        context.BindSceneSets(PipelineBindPoint.Compute, layouts.ScreenProbeLayout);
        // The last traced frame wrote the kept rays that this frame reads, and read those that it overwrites.
        Barrier(context: context, readers: PipelineStageFlags2.ComputeShaderBit, writes: true);
        Dispatch(context: context, push: push, groups: objects * Groups + puffs);
        if (objects > 0)
        {
            Barrier(context: context, readers: PipelineStageFlags2.ComputeShaderBit);
            Dispatch(context: context, push: push with { Step = 1 }, groups: (objects + 63) / 64);
        }
        tracedNow = true;
        // The transparent pass's vertex and fragment stages read the records.
        Barrier(context: context, readers: PipelineStageFlags2.VertexShaderBit | PipelineStageFlags2.FragmentShaderBit);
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
        context.Vk.CmdDispatch(
            commandBuffer: context.CommandBuffer,
            groupCountX: groups,
            groupCountY: 1,
            groupCountZ: 1
        );
    }

    /// <summary>
    /// A barrier from the compute stage's writes to the reads of <paramref name="readers"/>, and with
    /// <paramref name="writes"/> to their writes too.
    /// </summary>
    private static void Barrier(FrameContext context, PipelineStageFlags2 readers, bool writes = false)
    {
        var barrier = new MemoryBarrier2
        {
            SType = StructureType.MemoryBarrier2,
            SrcStageMask = PipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = AccessFlags2.ShaderWriteBit,
            DstStageMask = readers,
            DstAccessMask = AccessFlags2.ShaderReadBit | (writes ? AccessFlags2.ShaderWriteBit : AccessFlags2.None),
        };
        var dependency = new DependencyInfo
        {
            SType = StructureType.DependencyInfo,
            MemoryBarrierCount = 1,
            PMemoryBarriers = &barrier,
        };
        context.Vk.CmdPipelineBarrier2(context.CommandBuffer, &dependency);
    }

    /// <summary>
    /// Makes the kept rays hold <paramref name="objectCount"/> instances. New buffers hold no last frame, so every object
    /// then traces all its rays; the old ones go once <paramref name="frame"/> is complete.
    /// </summary>
    private void EnsureRays(int objectCount, long frame)
    {
        if (objectCount <= raysCapacity)
            return;
        raysCapacity = Math.Max(objectCount, raysCapacity * 2);
        for (int i = 0; i < rays.Length; i++)
        {
            releases.Retire(rays[i], frame);
            rays[i] = RaysBuffer(device: device, allocator: allocator, count: raysCapacity, index: i);
        }
        raysNew = true;
    }

    /// <summary>
    /// The frame is submitted: a traced frame's slots become the last traced frame's, and its kept rays the ones that the
    /// next traced frame reads.
    /// </summary>
    public override void Drew()
    {
        if (tracedNow)
        {
            traced++;
            (lastSlots, slotsNow) = (slotsNow, lastSlots);
        }
        else if (forgetsLast)
            lastSlots.Clear();
        tracedNow = false;
        raysNew = false;
    }

    /// <summary>
    /// Gives each of the frame's probes the slot of its object in the last traced frame, or
    /// <see cref="GpuForwardProbe.NoPrevious"/>, and records this frame's slots for the next one.
    /// </summary>
    private void MatchLastSlots(PreparedScene scene)
    {
        slotsNow.Clear();
        for (int i = 0; i < scene.ForwardProbeCount; i++)
        {
            ForwardProbeKey key = scene.ForwardProbeKeys[i];
            scene.ForwardProbes[i].Previous = !forgetsLast && lastSlots.TryGetValue(key, out int last)
                ? (uint)last
                : GpuForwardProbe.NoPrevious;
            slotsNow.TryAdd(key, i);
        }
    }

    private static GpuBuffer RaysBuffer(VulkanDevice device, DeviceAllocator allocator, int count, int index) =>
        GpuBuffer.Create(
            device: device,
            allocator: allocator,
            size: (ulong)(count * Cells * Cells * RaysPerCell * 16),
            usage: BufferUsageFlags.StorageBufferBit | BufferUsageFlags.ShaderDeviceAddressBit,
            memoryUsage: MemoryUsage.GpuOnly,
            name: $"forward objects' kept rays {index}"
        );

    public override void Dispose()
    {
        foreach (Slot slot in slots)
            slot.Dispose();
        foreach (GpuBuffer buffer in rays)
            buffer.Dispose();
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
