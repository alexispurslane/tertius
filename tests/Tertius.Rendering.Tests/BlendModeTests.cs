using Silk.NET.Vulkan;

namespace Tertius.Rendering.Tests;

/// <summary>The blend state that each <see cref="BlendMode"/> gives a color attachment. No GPU needed.</summary>
public sealed class BlendModeTests
{
    private const ColorComponentFlags AllChannels =
        ColorComponentFlags.RBit | ColorComponentFlags.GBit | ColorComponentFlags.BBit | ColorComponentFlags.ABit;

    [Fact]
    public void NoBlendReplacesTheTarget()
    {
        PipelineColorBlendAttachmentState state = GraphicsPipelineDesc.BlendState(BlendMode.None);

        ((bool)state.BlendEnable).Should().BeFalse();
        state.ColorWriteMask.Should().Be(AllChannels);
    }

    [Fact]
    public void TheAlphaBlendMixesTheColorByTheSourceAlpha()
    {
        PipelineColorBlendAttachmentState state = GraphicsPipelineDesc.BlendState(BlendMode.Alpha);

        ((bool)state.BlendEnable).Should().BeTrue();
        (state.SrcColorBlendFactor, state.DstColorBlendFactor, state.ColorBlendOp)
            .Should()
            .Be((BlendFactor.SrcAlpha, BlendFactor.OneMinusSrcAlpha, BlendOp.Add));
        (state.SrcAlphaBlendFactor, state.DstAlphaBlendFactor, state.AlphaBlendOp)
            .Should()
            .Be((BlendFactor.One, BlendFactor.OneMinusSrcAlpha, BlendOp.Add));
        state.ColorWriteMask.Should().Be(AllChannels);
    }

    [Fact]
    public void TheAdditiveBlendAddsTheSourceColorAndTakesTheMaxOfTheAlphas()
    {
        PipelineColorBlendAttachmentState state = GraphicsPipelineDesc.BlendState(BlendMode.Additive);

        ((bool)state.BlendEnable).Should().BeTrue();
        (state.SrcColorBlendFactor, state.DstColorBlendFactor, state.ColorBlendOp)
            .Should()
            .Be((BlendFactor.One, BlendFactor.One, BlendOp.Add));
        (state.SrcAlphaBlendFactor, state.DstAlphaBlendFactor, state.AlphaBlendOp)
            .Should()
            .Be((BlendFactor.One, BlendFactor.One, BlendOp.Max));
        state.ColorWriteMask.Should().Be(AllChannels);
    }

    [Fact]
    public void TheTransmittanceBlendAddsTheFirstOutputToTheTargetTimesTheSecondAndTakesTheMaxOfTheAlphas()
    {
        PipelineColorBlendAttachmentState state = GraphicsPipelineDesc.BlendState(BlendMode.Transmittance);

        ((bool)state.BlendEnable).Should().BeTrue();
        (state.SrcColorBlendFactor, state.DstColorBlendFactor, state.ColorBlendOp)
            .Should()
            .Be((BlendFactor.One, BlendFactor.Src1Color, BlendOp.Add));
        (state.SrcAlphaBlendFactor, state.DstAlphaBlendFactor, state.AlphaBlendOp)
            .Should()
            .Be((BlendFactor.One, BlendFactor.One, BlendOp.Max));
        state.ColorWriteMask.Should().Be(AllChannels);
    }
}
