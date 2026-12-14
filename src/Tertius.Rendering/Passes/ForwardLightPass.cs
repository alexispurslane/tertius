using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>The push constants of the forward objects' own light, as forward_light.comp reads them: 104 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ForwardLightPush
{
    public ulong TopLevel;
    public ulong Instances;
    public ulong Cache;
    public ulong Claims;
    public uint FrameIndex;
    public uint ProbeCount;
    public ulong Probes;
    public ulong Light;
    public ulong PuffLight;
    public uint PuffCount;
    public uint Step;
    public ulong Partials;
    public ulong Rays;
    public ulong LastRays;
    public ulong Objects;
}

/// <summary>
/// The forward objects' own light (issue #261, forward_light.glsl): under the screen probes, light probes for each
/// instance that the transparent pass draws, for each impostor capture of the frame (issue #375) and for each lit puff,
/// which their forward shading reads as its ambient light in place of the environment map's. The map holds only the sky
/// under the probes.
/// </summary>
/// <remarks>
/// <para>An instance's object has a probe at its box's middle, whose harmonics are its diffuse light. A wide object
/// seen from close by adds a lattice of probes across its box (#383, <see cref="ForwardLattice"/>), so that each point of
/// it reflects what the probes near it see, and not what its middle sees. An object that the lattice gives one probe
/// reflects what its middle probe sees.</para>
/// <para>Two dispatches, after the screen probes, which ready the hash grid cache that the probes' hits read. The rays:
/// one cell per lane, <see cref="Groups"/> workgroups per probe, then one workgroup per puff of the frame, one ray per
/// lane. Each probe's rays start where they leave its object's box, in fixed directions, so the light holds still while
/// the scene holds still. The harmonics: one invocation per probe adds up its workgroups' shares. One workgroup per
/// object, with each lane tracing 16 rays in a row, took 1.67 ms in the exit cabin, because too few lanes ran at once.</para>
/// <para>A probe traces one of each cell's <see cref="RaysPerCell"/> rays per frame, in turn, and keeps the others from
/// the last submitted frame: the kept rays of the probe with the same <see cref="ForwardProbeKey"/>, whose slot
/// <see cref="GpuForwardProbe.Previous"/> gives. A probe new to the view, or returning after a submitted frame that
/// traced no forward probes, traces all its rays. Tracing all of them each frame took 0.33 ms on the deck. The kept rays
/// live in two buffers that change roles each traced frame.</para>
/// <para>Each frame in flight has its own buffers, so a frame's rays never write the light that an earlier frame's
/// forward passes still read.</para>
/// <para>The count of traced frames and the last submitted frame's slots and lattices change only in <see cref="Drew"/>,
/// after the frame's submission (#379). A frame that throws before it leaves them as they were, so its retry reads the
/// same kept rays and writes the same buffer.</para>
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

    /// <summary>The slots of the last submitted frame's probes, and of this frame's, which the next frame reads.</summary>
    private Dictionary<ForwardProbeKey, int> lastSlots = [];
    private Dictionary<ForwardProbeKey, int> slotsNow = [];

    /// <summary>The lattice of each object in the last submitted frame, and in this one, for the lattices' hysteresis.</summary>
    private Dictionary<ForwardObjectKey, LatticeSize> lastLattices = [];
    private Dictionary<ForwardObjectKey, LatticeSize> latticesNow = [];

    /// <summary>This frame's probes and their names, which <see cref="Prepare"/> builds from the scene's objects.</summary>
    private GpuForwardProbe[] probeList = new GpuForwardProbe[16];
    private ForwardProbeKey[] probeKeys = new ForwardProbeKey[16];
    private uint probeCount;

    // Whether this frame traced its rays, and whether it keeps none of the last traced frame's: after a cut, a turn of the
    // axes or new buffers of kept rays.
    private bool tracedNow;
    private bool forgetsLast;

    // Whether the kept rays' buffers are new since the last submitted frame, so that they hold no last frame.
    private bool raysNew;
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
    /// Gives each of this frame's objects its probes, uploads the objects and the probes, readies the records, and gives
    /// the forward passes their addresses through <see cref="GpuFrameConstants.ForwardLight"/> and
    /// <see cref="GpuFrameConstants.ForwardObjects"/>.
    /// </summary>
    public override void Prepare(FrameContext context)
    {
        PreparedScene scene = context.Scene;
        Slot slot = slots[context.Frame.Index];
        // A cut resets the lattices and the kept rays; a turn of the axes turns every cell's world direction so no kept
        // ray holds its cell's light, while the lattice size lives in the object's own box axes and keeps its hysteresis.
        tracedNow = false;
        AddProbes(scene: scene, reset: context.History.Reset);
        puffs = (uint)scene.PuffCount;
        slot.Ensure(probeCount: (int)probeCount, objectCount: scene.ForwardObjectCount, puffCount: scene.PuffCount);
        EnsureRays(probeCount: (int)probeCount, frame: context.Number);
        forgetsLast = context.History.Reset || !context.History.KeepsTheLastAxes || raysNew;
        MatchLastSlots();
        probeList.AsSpan(0, (int)probeCount).CopyTo(new Span<GpuForwardProbe>(slot.Probes.Mapped, (int)probeCount));
        scene
            .ForwardObjects.AsSpan(0, scene.ForwardObjectCount)
            .CopyTo(new Span<GpuForwardObject>(slot.Objects.Mapped, scene.ForwardObjectCount));

        ulong light = slot.Light.Address;
        ulong puffLight = slot.PuffLight.Address;
        ulong objects = slot.Objects.Address;
        scene.Constants.ForwardLight = new UInt4(
            X: (uint)light,
            Y: (uint)(light >> 32),
            Z: (uint)puffLight,
            W: (uint)(puffLight >> 32)
        );
        scene.Constants.ForwardObjects = new UInt4(X: (uint)objects, Y: (uint)(objects >> 32), Z: 0, W: 0);
    }

    /// <summary>
    /// Gives each object of <paramref name="scene"/> its middle probe and, where its lattice has more than one, the lattice's
    /// probes, and writes their slots into the object. The lattice follows the eye's distance to the object's box, with the
    /// hysteresis of <see cref="ForwardLattice.Choose"/> against the object's lattice of the last frame.
    /// </summary>
    private void AddProbes(PreparedScene scene, bool reset)
    {
        probeCount = 0;
        latticesNow.Clear();
        for (int i = 0; i < scene.ForwardObjectCount; i++)
        {
            ref GpuForwardObject o = ref scene.ForwardObjects[i];
            ForwardObjectKey key = scene.ForwardObjectKeys[i];
            var half = new Vector3(o.AxisX.W, o.AxisY.W, o.AxisZ.W);
            float distance = ForwardLattice.EyeDistance(
                middle: o.Middle,
                axisX: o.AxisX,
                axisY: o.AxisY,
                axisZ: o.AxisZ
            );
            LatticeSize lattice = ForwardLattice.Choose(
                halfExtents: half,
                eyeDistance: distance,
                last: !reset && lastLattices.TryGetValue(key, out LatticeSize last) ? last : null
            );
            latticesNow.TryAdd(key, lattice);
            o.MiddleProbe = AddProbe(center: o.Middle, objectSlot: i, key: new ForwardProbeKey(key, default, 0));
            uint first = o.MiddleProbe;
            for (int k = 0; lattice.Count > 1 && k < lattice.Count; k++)
            {
                Vector3 along = ForwardLattice.ProbeOffset(size: lattice, halfExtents: half, index: k);
                uint added = AddProbe(
                    center: o.Middle + Axis(o.AxisX) * along.X + Axis(o.AxisY) * along.Y + Axis(o.AxisZ) * along.Z,
                    objectSlot: i,
                    key: new ForwardProbeKey(key, lattice, k)
                );
                if (k == 0)
                    first = added;
            }
            o.Lattice = new UInt4(X: (uint)lattice.X, Y: (uint)lattice.Y, Z: (uint)lattice.Z, W: first);
        }
    }

    private static Vector3 Axis(Vector4 axis) => new(axis.X, axis.Y, axis.Z);

    private uint AddProbe(Vector3 center, int objectSlot, ForwardProbeKey key)
    {
        if (probeCount == probeList.Length)
        {
            Array.Resize(ref probeList, probeList.Length * 2);
            Array.Resize(ref probeKeys, probeKeys.Length * 2);
        }
        probeKeys[probeCount] = key;
        probeList[probeCount] = new GpuForwardProbe
        {
            Center = center,
            Previous = GpuForwardProbe.NoPrevious,
            Object = (uint)objectSlot,
        };
        return probeCount++;
    }

    public override void Record(FrameContext context)
    {
        if (probeCount + puffs == 0)
            return;
        Slot slot = slots[context.Frame.Index];
        RaySceneReads reads = probes.Reads;
        var push = new ForwardLightPush
        {
            TopLevel = reads.TopLevel,
            Instances = reads.Instances,
            Cache = reads.Cache,
            FrameIndex = reads.FrameIndex,
            ProbeCount = probeCount,
            Probes = slot.Probes.Address,
            Objects = slot.Objects.Address,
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
        Dispatch(context: context, push: push, groups: probeCount * Groups + puffs);
        if (probeCount > 0)
        {
            Barrier(context: context, readers: PipelineStageFlags2.ComputeShaderBit);
            Dispatch(context: context, push: push with { Step = 1 }, groups: (probeCount + 63) / 64);
        }
        tracedNow = true;
        // The vertex and fragment stages of the transparent pass and of the impostor captures read the records.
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
    /// Makes the kept rays hold <paramref name="probeCount"/> probes. New buffers hold no last frame, so every probe then
    /// traces all its rays; the old ones go once <paramref name="frame"/> is complete.
    /// </summary>
    private void EnsureRays(int probeCount, long frame)
    {
        if (probeCount <= raysCapacity)
            return;
        raysCapacity = Math.Max(probeCount, raysCapacity * 2);
        for (int i = 0; i < rays.Length; i++)
        {
            releases.Retire(rays[i], frame);
            rays[i] = RaysBuffer(device: device, allocator: allocator, count: raysCapacity, index: i);
        }
        raysNew = true;
    }

    /// <summary>
    /// The frame is submitted: this frame's probe slots and lattices become the last submitted frame's, and a traced frame
    /// advances the kept rays' parity. A submitted frame with no probes swaps in empty slots, while a thrown frame never
    /// reaches here and leaves <see cref="lastSlots"/> intact for its retry (#379).
    /// </summary>
    public override void Drew()
    {
        (lastLattices, latticesNow) = (latticesNow, lastLattices);
        (lastSlots, slotsNow) = (slotsNow, lastSlots);
        if (tracedNow)
            traced++;
        tracedNow = false;
        raysNew = false;
    }

    /// <summary>
    /// Gives each of the frame's probes its slot in the last submitted frame, or <see cref="GpuForwardProbe.NoPrevious"/>,
    /// and records this frame's slots for the next one.
    /// </summary>
    private void MatchLastSlots()
    {
        slotsNow.Clear();
        for (int i = 0; i < probeCount; i++)
        {
            ForwardProbeKey key = probeKeys[i];
            probeList[i].Previous =
                !forgetsLast && lastSlots.TryGetValue(key, out int last) ? (uint)last : GpuForwardProbe.NoPrevious;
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

    /// <summary>One frame in flight's buffers: the objects and the probes from the host, and the records that the rays write.</summary>
    private sealed class Slot(VulkanDevice device, DeviceAllocator allocator) : IDisposable
    {
        private int probeCapacity = 1;
        private int objectCapacity = 1;
        private int puffCapacity = 1;

        /// <summary>The probes, one <see cref="GpuForwardProbe"/> each, written by the host.</summary>
        public GpuBuffer Probes { get; private set; } =
            HostBuffer<GpuForwardProbe>(device: device, allocator: allocator, count: 1, name: "forward probes");

        /// <summary>The objects, one <see cref="GpuForwardObject"/> each, written by the host.</summary>
        public GpuBuffer Objects { get; private set; } =
            HostBuffer<GpuForwardObject>(device: device, allocator: allocator, count: 1, name: "forward objects");

        /// <summary>The probes' records, <see cref="RecordVectors"/> vec4 each.</summary>
        public GpuBuffer Light { get; private set; } = LightBuffer(device, allocator, 1);

        /// <summary>Each probe workgroup's share of the harmonics, 9 vec4 per workgroup.</summary>
        public GpuBuffer Partials { get; private set; } = PartialsBuffer(device, allocator, 1);

        /// <summary>The puffs' mean light, one vec4 each.</summary>
        public GpuBuffer PuffLight { get; private set; } = PuffBuffer(device, allocator, 1);

        /// <summary>
        /// Makes the buffers hold at least <paramref name="probeCount"/> probes, <paramref name="objectCount"/> objects and
        /// <paramref name="puffCount"/> puffs.
        /// </summary>
        public void Ensure(int probeCount, int objectCount, int puffCount)
        {
            if (probeCount > probeCapacity)
            {
                Probes.Dispose();
                Light.Dispose();
                Partials.Dispose();
                probeCapacity = Math.Max(probeCount, probeCapacity * 2);
                Probes = HostBuffer<GpuForwardProbe>(
                    device: device,
                    allocator: allocator,
                    count: probeCapacity,
                    name: "forward probes"
                );
                Light = LightBuffer(device, allocator, probeCapacity);
                Partials = PartialsBuffer(device, allocator, probeCapacity);
            }
            if (objectCount > objectCapacity)
            {
                Objects.Dispose();
                objectCapacity = Math.Max(objectCount, objectCapacity * 2);
                Objects = HostBuffer<GpuForwardObject>(
                    device: device,
                    allocator: allocator,
                    count: objectCapacity,
                    name: "forward objects"
                );
            }
            if (puffCount > puffCapacity)
            {
                PuffLight.Dispose();
                puffCapacity = Math.Max(puffCount, puffCapacity * 2);
                PuffLight = PuffBuffer(device, allocator, puffCapacity);
            }
        }

        private static GpuBuffer HostBuffer<T>(VulkanDevice device, DeviceAllocator allocator, int count, string name)
            where T : unmanaged =>
            GpuBuffer.Create(
                device: device,
                allocator: allocator,
                size: (ulong)(count * Unsafe.SizeOf<T>()),
                usage: BufferUsageFlags.StorageBufferBit | BufferUsageFlags.ShaderDeviceAddressBit,
                memoryUsage: MemoryUsage.Upload,
                name: name
            );

        private static GpuBuffer LightBuffer(VulkanDevice device, DeviceAllocator allocator, int count) =>
            GpuBuffer.Create(
                device: device,
                allocator: allocator,
                size: (ulong)(count * RecordVectors * 16),
                usage: BufferUsageFlags.StorageBufferBit | BufferUsageFlags.ShaderDeviceAddressBit,
                memoryUsage: MemoryUsage.GpuOnly,
                name: "forward probes' own light"
            );

        private static GpuBuffer PartialsBuffer(VulkanDevice device, DeviceAllocator allocator, int count) =>
            GpuBuffer.Create(
                device: device,
                allocator: allocator,
                size: (ulong)(count * Groups * 9 * 16),
                usage: BufferUsageFlags.StorageBufferBit | BufferUsageFlags.ShaderDeviceAddressBit,
                memoryUsage: MemoryUsage.GpuOnly,
                name: "forward probes' partial harmonics"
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
            Objects.Dispose();
            Light.Dispose();
            Partials.Dispose();
            PuffLight.Dispose();
        }
    }
}
