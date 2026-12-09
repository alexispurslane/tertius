namespace Tertius.Rendering;

internal sealed class DiagProbe(VulkanRenderer renderer, string shader) : RenderPass
{
    private ScreenTraceKernel? kernel;

    public override string Name => "diag probe";

    public static DiagProbe On(VulkanRenderer renderer, string shader)
    {
        var probe = new DiagProbe(renderer, shader);
        renderer.Graph.Add(FrameGraph.Stage.ScreenTrace, probe);
        return probe;
    }

    public float[] Read() => renderer.ReadImage(renderer.ScreenTraceImages.Specular.Sample(0));

    public void InvalidateImages()
    {
        kernel?.Dispose();
        kernel = null;
    }

    public override void Prepare(FrameContext context)
    {
        if (kernel is not null)
            return;
        ShaderLibrary shaders = context.Device.Objects.Shaders(typeof(DiagProbe).Assembly);
        kernel = new(
            device: context.Device,
            shaders: shaders,
            layouts: context.Layouts,
            images: renderer.ScreenTraceImages,
            setting: ScreenTrace.Default,
            constants: renderer.ShadingConstants,
            name: Name,
            shader: shader
        );
    }

    public override void Record(FrameContext context)
    {
        ScreenTraceKernel.DeclareSurfaces(context);
        if (context.Targets.Pyramid is not { } pyramid)
            return;
        context.Barriers.Image(pyramid.Finest, ImageUse.SampledComputeGeneral);
        context.Barriers.Image(pyramid.Image, ImageUse.SampledComputeGeneral);
        if (kernel is not { } k)
            return;
        foreach (GpuImage image in renderer.ScreenTraceImages.Records)
            context.Barriers.Image(image, ImageUse.StorageCompute);
        context.Barriers.Image(renderer.ScreenTraceImages.HitLight, ImageUse.StorageCompute);
        context.Barriers.Image(renderer.ScreenTraceImages.ReflectionShare, ImageUse.StorageCompute);
        context.Barriers.Image(renderer.ScreenTraceImages.BlockGuide, ImageUse.StorageCompute);
        // A probe of a miss reads the light volume's corners that the plan wrote at its pixel.
        if (renderer.ScreenTraceImages.VolumeCorners is { } volumeCorners)
            context.Barriers.Image(volumeCorners, ImageUse.StorageCompute);
        context.Barriers.Image(renderer.ScreenTraceImages.Specular.Sample(0), ImageUse.StorageCompute);
        // A probe of the resolve writes FSR's mask from the records around each pixel, as the resolve does.
        if (renderer.ScreenTraceImages.LightAge(context.History.Parity) is { } lightAge)
            context.Barriers.Image(lightAge, ImageUse.StorageCompute);
        if (renderer.ScreenTraceImages.LightChangeMask is { } mask)
            context.Barriers.Image(mask, ImageUse.StorageCompute);
        k.DeclareHistories(context.Barriers, context.History.Parity, slow: true);
        k.DeclareHistories(context.Barriers, context.History.Parity, slow: false);
        k.Record(context, side: 1);
    }

    public override void Dispose()
    {
        kernel?.Dispose();
        base.Dispose();
    }
}
