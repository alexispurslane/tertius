using Silk.NET.Vulkan;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The device's store of immutable objects makes one object per description and destroys its objects with the device
/// (ARCHITECTURE.md, "Device objects"). Each test makes its own device, so that the store starts empty.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed unsafe class DeviceObjectsTests
{
    private static VulkanDevice NewDevice() =>
        VulkanDevice.Create(validation: true, surfaceExtensions: [], createSurface: null);

    /// <summary>A depth-only pipeline of the full-screen triangle, which reads no descriptor.</summary>
    private static GraphicsPipelineDesc DepthOnly(VulkanDevice device, Format[] colorFormats) =>
        new()
        {
            Name = "depth only",
            VertexShader = "fullscreen.vert",
            FragmentShader = null,
            Layout = device.Objects.PipelineLayout(sets: [], ranges: [], name: "empty layout"),
            ColorFormats = colorFormats,
            DepthFormat = Format.D32Sfloat,
            DepthTest = true,
            DepthWrite = true,
        };

    [Fact]
    public void ASecondRequestForAGraphicsPipelineOfEqualContentGivesTheFirstPipeline()
    {
        using VulkanDevice device = NewDevice();
        ShaderLibrary shaders = device.Objects.Shaders(ShaderLibrary.EngineShaders);

        // Two descriptions and two arrays of formats, equal in content.
        Pipeline first = device.Objects.Pipeline(DepthOnly(device, colorFormats: []), shaders);
        Pipeline second = device.Objects.Pipeline(DepthOnly(device, colorFormats: []), shaders);

        second.Handle.Should().Be(first.Handle);
    }

    [Fact]
    public void GraphicsPipelinesWhoseColorFormatsDifferAreDifferentPipelines()
    {
        using VulkanDevice device = NewDevice();
        ShaderLibrary shaders = device.Objects.Shaders(ShaderLibrary.EngineShaders);

        Pipeline none = device.Objects.Pipeline(DepthOnly(device, colorFormats: []), shaders);
        Pipeline one = device.Objects.Pipeline(DepthOnly(device, colorFormats: [Format.R8G8B8A8Unorm]), shaders);
        Pipeline oneAgain = device.Objects.Pipeline(DepthOnly(device, colorFormats: [Format.R8G8B8A8Unorm]), shaders);

        one.Handle.Should().NotBe(none.Handle);
        oneAgain.Handle.Should().Be(one.Handle, "the formats compare by content, not by the array that holds them");
    }

    [Fact]
    public void ASecondRequestForAComputePipelineOfEqualContentGivesTheFirstPipeline()
    {
        using VulkanDevice device = NewDevice();
        ShaderLibrary shaders = device.Objects.Shaders(typeof(DeviceObjectsTests).Assembly);
        DescriptorSetLayout set = device.Objects.SetLayout(
            bindings:
            [
                new(
                    binding: 0,
                    descriptorType: DescriptorType.StorageBuffer,
                    descriptorCount: 1,
                    stageFlags: ShaderStageFlags.ComputeBit
                ),
            ],
            bindingFlags: [],
            flags: 0,
            name: "results set"
        );
        PipelineLayout layout = device.Objects.PipelineLayout(
            sets: [set],
            ranges: [new(ShaderStageFlags.ComputeBit, 0, 16)],
            name: "calibration layout"
        );
        ComputePipelineDesc Desc() =>
            new()
            {
                Name = "calibration",
                Shader = "calibration_fma.comp",
                Layout = layout,
            };

        Pipeline first = device.Objects.Pipeline(Desc(), shaders);
        Pipeline second = device.Objects.Pipeline(Desc(), shaders);

        second.Handle.Should().Be(first.Handle);
    }

    [Fact]
    public void SamplersOfEqualContentAndNameAreOneSamplerAndOfAnotherNameAreTwo()
    {
        using VulkanDevice device = NewDevice();
        var info = new SamplerCreateInfo
        {
            SType = StructureType.SamplerCreateInfo,
            MagFilter = Filter.Linear,
            MinFilter = Filter.Linear,
        };

        Sampler first = device.Objects.Sampler(info, "linear");
        Sampler second = device.Objects.Sampler(info, "linear");
        Sampler renamed = device.Objects.Sampler(info, "other");

        second.Handle.Should().Be(first.Handle);
        renamed.Handle.Should().NotBe(first.Handle, "the debug name is part of what the creation sets");
    }

    [Fact]
    public void SetLayoutsWithOtherImmutableSamplersAreDifferentLayouts()
    {
        using VulkanDevice device = NewDevice();
        var info = new SamplerCreateInfo { SType = StructureType.SamplerCreateInfo };
        Sampler a = device.Objects.Sampler(info, "a");
        Sampler b = device.Objects.Sampler(info, "b");
        DescriptorSetLayout LayoutOf(Sampler sampler) =>
            device.Objects.SetLayout(
                bindings:
                [
                    new(
                        binding: 0,
                        descriptorType: DescriptorType.Sampler,
                        descriptorCount: 1,
                        stageFlags: ShaderStageFlags.FragmentBit,
                        pImmutableSamplers: &sampler
                    ),
                ],
                bindingFlags: [],
                flags: 0,
                name: "sampler set"
            );

        DescriptorSetLayout ofA = LayoutOf(a);
        DescriptorSetLayout ofAAgain = LayoutOf(a);
        DescriptorSetLayout ofB = LayoutOf(b);

        ofAAgain.Handle.Should().Be(ofA.Handle);
        ofB.Handle.Should().NotBe(ofA.Handle);
    }

    [Fact]
    public void DisposingTheDeviceDestroysEveryObjectOfItsStoreWithoutAValidationMessage()
    {
        VulkanDevice device = NewDevice();
        ShaderLibrary shaders = device.Objects.Shaders(ShaderLibrary.EngineShaders);
        device.Objects.Pipeline(DepthOnly(device, colorFormats: [Format.R8G8B8A8Unorm]), shaders);
        device.Objects.Sampler(new SamplerCreateInfo { SType = StructureType.SamplerCreateInfo }, "sampler");

        device.Dispose();

        // The layer reports every object still alive at vkDestroyDevice.
        device.Log.Snapshot().Should().BeEmpty();
    }

    [Fact]
    public void ADeviceForManyRenderersReportsEveryRepeatOfAMessage()
    {
        // The layer reports one message at most ten times by default (duplicate_message_limit). A device that serves
        // the tests of a whole process would then stay silent about a fault that ten earlier tests made.
        using var device = VulkanDevice.Create(
            validation: true,
            surfaceExtensions: [],
            createSurface: null,
            everyMessage: true
        );
        // A sampler whose highest level is below its lowest breaks VUID-VkSamplerCreateInfo-maxLod-01973.
        var info = new SamplerCreateInfo
        {
            SType = StructureType.SamplerCreateInfo,
            MinLod = 2,
            MaxLod = 1,
        };

        for (int i = 0; i < 12; i++)
        {
            device
                .Vk.CreateSampler(
                    device: device.Device,
                    pCreateInfo: &info,
                    pAllocator: null,
                    pSampler: out Sampler sampler
                )
                .Check("vkCreateSampler");
            device.Vk.DestroySampler(device.Device, sampler, null);
        }

        device.Log.Snapshot().Count(message => message.Contains("01973", StringComparison.Ordinal)).Should().Be(12);
    }
}
