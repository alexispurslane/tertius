using Silk.NET.Vulkan;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The plan of a descriptor pool (issue #117): the pool's size of each descriptor type and its count of sets come from
/// the layouts of the sets that it serves. No GPU needed: a layout here is a handle and its bindings.
/// </summary>
public sealed class PoolPlanTests
{
    private static readonly DescriptorSetLayout Frame = new(1),
        Probe = new(2);

    private static DescriptorSetLayoutBinding Binding(uint binding, DescriptorType type, uint count = 1) =>
        new()
        {
            Binding = binding,
            DescriptorType = type,
            DescriptorCount = count,
            StageFlags = ShaderStageFlags.ComputeBit,
        };

    private static readonly DescriptorSetLayoutBinding[] FrameBindings =
    [
        Binding(0, DescriptorType.UniformBuffer),
        Binding(1, DescriptorType.StorageBuffer),
        Binding(2, DescriptorType.StorageBuffer),
        Binding(3, DescriptorType.SampledImage, count: 4),
    ];

    private static readonly DescriptorSetLayoutBinding[] ProbeBindings =
    [
        Binding(0, DescriptorType.StorageImage, count: 5),
        Binding(1, DescriptorType.SampledImage),
    ];

    private static PoolPlan PlanOf(DescriptorSetLayoutBinding[] frame, DescriptorSetLayoutBinding[] probe)
    {
        var plan = new PoolPlan();
        plan.Add(Frame, PoolPlan.DescriptorsOf(frame), sets: 3);
        plan.Add(Probe, PoolPlan.DescriptorsOf(probe), sets: 2);
        return plan;
    }

    private static uint SizeOf(PoolPlan plan, DescriptorType type) =>
        plan.Sizes().Where(size => size.Type == type).Select(size => size.DescriptorCount).SingleOrDefault();

    [Fact]
    public void ThePoolHoldsOfEachTypeWhatEachSetOfEachLayoutTakes()
    {
        PoolPlan plan = PlanOf(FrameBindings, ProbeBindings);

        SizeOf(plan, DescriptorType.UniformBuffer).Should().Be(3, "each of the three frame sets takes one");
        SizeOf(plan, DescriptorType.StorageBuffer).Should().Be(6, "each of the three frame sets takes two");
        SizeOf(plan, DescriptorType.SampledImage).Should().Be(3 * 4 + 2 * 1);
        SizeOf(plan, DescriptorType.StorageImage).Should().Be(2 * 5, "each of the two probe sets takes five");
        plan.Sizes().Should().HaveCount(4, "no set takes a descriptor of another type");
    }

    [Fact]
    public void ThePoolHoldsTheSetsOfEveryLayout() => PlanOf(FrameBindings, ProbeBindings).MaxSets.Should().Be(5);

    [Fact]
    public void ABindingAddedToALayoutGrowsThePoolByItsCountForEachSetOfThatLayout()
    {
        PoolPlan before = PlanOf(FrameBindings, ProbeBindings);

        PoolPlan after = PlanOf(FrameBindings, [.. ProbeBindings, Binding(2, DescriptorType.StorageImage, count: 3)]);

        SizeOf(after, DescriptorType.StorageImage)
            .Should()
            .Be(SizeOf(before, DescriptorType.StorageImage) + 2 * 3, "each of the two probe sets takes three more");
        foreach (
            DescriptorType type in new[]
            {
                DescriptorType.UniformBuffer,
                DescriptorType.StorageBuffer,
                DescriptorType.SampledImage,
            }
        )
            SizeOf(after, type).Should().Be(SizeOf(before, type), $"the binding adds no {type}");
        after.MaxSets.Should().Be(before.MaxSets, "a binding adds descriptors, not sets");
    }

    [Fact]
    public void ALayoutOutsideThePlanGetsNoSet()
    {
        PoolPlan plan = PlanOf(FrameBindings, ProbeBindings);

        plan.Holds(new DescriptorSetLayout(3)).Should().BeFalse();
        plan.SetsOf(new DescriptorSetLayout(3)).Should().Be(0);
        plan.SetsOf(Probe).Should().Be(2);
    }

    [Fact]
    public void APlanTakesEachLayoutOnce()
    {
        PoolPlan plan = PlanOf(FrameBindings, ProbeBindings);

        Action again = () => plan.Add(Probe, PoolPlan.DescriptorsOf(ProbeBindings), sets: 1);

        again.Should().Throw<ArgumentException>();
    }
}
