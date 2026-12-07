using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// The device's immutable objects: shader modules, samplers, descriptor set layouts, pipeline layouts and pipelines.
/// Each is a pure function of its description, so the store makes one object per description at its first request and
/// gives that object to every later request. The device destroys them all when it is disposed, and nobody else destroys
/// one (ARCHITECTURE.md, "Device objects").
/// </summary>
/// <remarks>
/// <para>A description is everything that the object's creation reads, its debug name included, so two requests get one
/// object only when Vulkan would make two identical objects for them. Handles inside a description, such as the immutable
/// samplers of a set layout or the set layouts of a pipeline layout, come from this store too, so equal handles mean
/// equal objects.</para>
/// <para>The validation layer checks a pipeline in full at each creation: it specializes each stage's SPIR-V with
/// spirv-opt and runs spirv-val on the result, and no cache of the layer covers that check (issue #136). One object per
/// description makes each check run once per device.</para>
/// <para>Thread-safe: renderers may be made on any thread (<see cref="VulkanRenderer"/>).</para>
/// </remarks>
internal sealed unsafe class DeviceObjects(VulkanDevice device) : IDisposable
{
    private readonly VulkanDevice device = device;
    private readonly Lock gate = new();
    private readonly Dictionary<Assembly, ShaderLibrary> libraries = [];
    private readonly Dictionary<string, Sampler> samplers = [];
    private readonly Dictionary<string, DescriptorSetLayout> setLayouts = [];
    private readonly Dictionary<string, PipelineLayout> pipelineLayouts = [];
    private readonly Dictionary<object, Pipeline> pipelines = [];

    /// <summary>How many objects the store holds, shader modules not counted.</summary>
    public int Count
    {
        get
        {
            lock (gate)
                return samplers.Count + setLayouts.Count + pipelineLayouts.Count + pipelines.Count;
        }
    }

    /// <summary>The shader modules of the SPIR-V that <paramref name="source"/> embeds.</summary>
    public ShaderLibrary Shaders(Assembly source)
    {
        lock (gate)
        {
            if (!libraries.TryGetValue(source, out ShaderLibrary? library))
            {
                library = new ShaderLibrary(device, source);
                libraries.Add(source, library);
            }

            return library;
        }
    }

    /// <summary>The sampler of <paramref name="info"/>, which must chain no other structure, named <paramref name="name"/>.</summary>
    public Sampler Sampler(in SamplerCreateInfo info, string name)
    {
        if (info.PNext != null)
            throw new ArgumentException("A stored sampler chains no other structure.", nameof(info));
        string key =
            $"{name}\n{Convert.ToHexString(MemoryMarshal.AsBytes(new ReadOnlySpan<SamplerCreateInfo>(in info)))}";
        lock (gate)
        {
            if (samplers.TryGetValue(key, out Sampler sampler))
                return sampler;
            fixed (SamplerCreateInfo* p = &info)
                device
                    .Vk.CreateSampler(device: device.Device, pCreateInfo: p, pAllocator: null, pSampler: out sampler)
                    .Check("vkCreateSampler");
            device.SetName(ObjectType.Sampler, sampler.Handle, name);
            samplers.Add(key, sampler);
            return sampler;
        }
    }

    /// <summary>
    /// The set layout of <paramref name="bindings"/>, each with its flag in <paramref name="bindingFlags"/> (empty for none),
    /// made with <paramref name="flags"/> and named <paramref name="name"/>. Immutable samplers must come from
    /// <see cref="Sampler"/>.
    /// </summary>
    public DescriptorSetLayout SetLayout(
        ReadOnlySpan<DescriptorSetLayoutBinding> bindings,
        ReadOnlySpan<DescriptorBindingFlags> bindingFlags,
        DescriptorSetLayoutCreateFlags flags,
        string name
    )
    {
        if (!bindingFlags.IsEmpty && bindingFlags.Length != bindings.Length)
            throw new ArgumentException(
                "A set layout has one binding flag per binding, or none.",
                nameof(bindingFlags)
            );
        string key = SetLayoutKey(bindings: bindings, bindingFlags: bindingFlags, flags: flags, name: name);
        lock (gate)
        {
            if (setLayouts.TryGetValue(key, out DescriptorSetLayout layout))
                return layout;
            fixed (DescriptorSetLayoutBinding* pBindings = bindings)
            fixed (DescriptorBindingFlags* pFlags = bindingFlags)
            {
                var flagsInfo = new DescriptorSetLayoutBindingFlagsCreateInfo
                {
                    SType = StructureType.DescriptorSetLayoutBindingFlagsCreateInfo,
                    BindingCount = (uint)bindingFlags.Length,
                    PBindingFlags = pFlags,
                };
                var info = new DescriptorSetLayoutCreateInfo
                {
                    SType = StructureType.DescriptorSetLayoutCreateInfo,
                    PNext = bindingFlags.IsEmpty ? null : &flagsInfo,
                    Flags = flags,
                    BindingCount = (uint)bindings.Length,
                    PBindings = pBindings,
                };
                device
                    .Vk.CreateDescriptorSetLayout(
                        device: device.Device,
                        pCreateInfo: &info,
                        pAllocator: null,
                        pSetLayout: out layout
                    )
                    .Check("vkCreateDescriptorSetLayout");
            }

            device.SetName(ObjectType.DescriptorSetLayout, layout.Handle, name);
            setLayouts.Add(key, layout);
            return layout;
        }
    }

    /// <summary>
    /// The pipeline layout of <paramref name="sets"/>, which must come from <see cref="SetLayout"/>, with the push constant
    /// <paramref name="ranges"/>, named <paramref name="name"/>.
    /// </summary>
    public PipelineLayout PipelineLayout(
        ReadOnlySpan<DescriptorSetLayout> sets,
        ReadOnlySpan<PushConstantRange> ranges,
        string name
    )
    {
        var key = new StringBuilder(name);
        foreach (DescriptorSetLayout set in sets)
            key.Append($"\nset {set.Handle}");
        foreach (PushConstantRange range in ranges)
            key.Append($"\npush {range.StageFlags} {range.Offset} {range.Size}");
        string text = key.ToString();
        lock (gate)
        {
            if (pipelineLayouts.TryGetValue(text, out PipelineLayout layout))
                return layout;
            fixed (DescriptorSetLayout* pSets = sets)
            fixed (PushConstantRange* pRanges = ranges)
            {
                var info = new PipelineLayoutCreateInfo
                {
                    SType = StructureType.PipelineLayoutCreateInfo,
                    SetLayoutCount = (uint)sets.Length,
                    PSetLayouts = pSets,
                    PushConstantRangeCount = (uint)ranges.Length,
                    PPushConstantRanges = pRanges,
                };
                device
                    .Vk.CreatePipelineLayout(
                        device: device.Device,
                        pCreateInfo: &info,
                        pAllocator: null,
                        pPipelineLayout: out layout
                    )
                    .Check("vkCreatePipelineLayout");
            }

            device.SetName(ObjectType.PipelineLayout, layout.Handle, name);
            pipelineLayouts.Add(text, layout);
            return layout;
        }
    }

    /// <summary>The pipeline of <paramref name="desc"/> with the modules of <paramref name="shaders"/>.</summary>
    /// <exception cref="ArgumentException">The pipeline blends into a color attachment of an integer format.</exception>
    public Pipeline Pipeline(GraphicsPipelineDesc desc, ShaderLibrary shaders) =>
        PipelineOf(key: (desc.Key, shaders), create: () => desc.Create(device, shaders));

    /// <summary>The pipeline of <paramref name="desc"/> with the module of <paramref name="shaders"/>.</summary>
    public Pipeline Pipeline(ComputePipelineDesc desc, ShaderLibrary shaders) =>
        PipelineOf(key: (desc, shaders), create: () => desc.Create(device, shaders));

    private Pipeline PipelineOf(object key, Func<Pipeline> create)
    {
        lock (gate)
        {
            if (pipelines.TryGetValue(key, out Pipeline pipeline))
                return pipeline;
            pipeline = create();
            pipelines.Add(key, pipeline);
            return pipeline;
        }
    }

    /// <summary>The text that names every field of a set layout's creation, the immutable samplers' handles included.</summary>
    private static string SetLayoutKey(
        ReadOnlySpan<DescriptorSetLayoutBinding> bindings,
        ReadOnlySpan<DescriptorBindingFlags> bindingFlags,
        DescriptorSetLayoutCreateFlags flags,
        string name
    )
    {
        StringBuilder key = new StringBuilder(name).Append($"\nflags {flags}");
        for (int i = 0; i < bindings.Length; i++)
        {
            DescriptorSetLayoutBinding binding = bindings[i];
            key.Append($"\n{binding.Binding} {binding.DescriptorType} {binding.DescriptorCount} {binding.StageFlags}");
            if (!bindingFlags.IsEmpty)
                key.Append($" {bindingFlags[i]}");
            if (binding.PImmutableSamplers != null)
                for (int s = 0; s < binding.DescriptorCount; s++)
                    key.Append($" sampler {binding.PImmutableSamplers[s].Handle}");
        }

        return key.ToString();
    }

    /// <summary>Destroys every object, pipelines first, then the layouts, the samplers and the shader modules.</summary>
    public void Dispose()
    {
        lock (gate)
        {
            Vk vk = device.Vk;
            foreach (Pipeline pipeline in pipelines.Values)
                vk.DestroyPipeline(device.Device, pipeline, null);
            foreach (PipelineLayout layout in pipelineLayouts.Values)
                vk.DestroyPipelineLayout(device.Device, layout, null);
            foreach (DescriptorSetLayout layout in setLayouts.Values)
                vk.DestroyDescriptorSetLayout(device.Device, layout, null);
            foreach (Sampler sampler in samplers.Values)
                vk.DestroySampler(device.Device, sampler, null);
            foreach (ShaderLibrary library in libraries.Values)
                library.Dispose();
            pipelines.Clear();
            pipelineLayouts.Clear();
            setLayouts.Clear();
            samplers.Clear();
            libraries.Clear();
        }
    }
}
