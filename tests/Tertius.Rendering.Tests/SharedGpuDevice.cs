namespace Tertius.Rendering.Tests;

/// <summary>
/// The one validating device that the GPU tests of this process share (ARCHITECTURE.md, "Device objects"). Each test's
/// renderer borrows it, so a pipeline, layout or sampler is made, and checked by the validation layer, once per process
/// instead of once per test (issue #136).
/// </summary>
/// <remarks>
/// <para>Only the tests of the collections that run one test at a time use it, because they share its one queue:
/// <see cref="GpuCollection"/> and <see cref="ProcessEnvironmentCollection"/>. A test of another collection that asks for
/// it fails.</para>
/// <para>The device reports every repeat of a validation message, so a test sees its own fault however often earlier
/// tests made the same one. A renderer's <see cref="VulkanRenderer.ValidationMessages"/> hold only the messages since it
/// was made. The layer reports objects that a renderer left alive only when the device is destroyed: the fixture does
/// that at the end of the process and fails the run if the layer reported anything then.</para>
/// </remarks>
public sealed class SharedGpuDevice : IDisposable
{
    private static readonly Lock Gate = new();
    private static VulkanDevice? device;

    /// <summary>The shared device, made at the first request.</summary>
    /// <exception cref="InvalidOperationException">The current test is not in a collection that runs one test at a time.</exception>
    internal static VulkanDevice Device
    {
        get
        {
            string? collection = TestContext.Current.TestCollection?.TestCollectionDisplayName;
            if (collection is not (GpuCollection.Name or ProcessEnvironmentCollection.Name))
                throw new InvalidOperationException(
                    $"A test of the collection '{collection}' asked for the shared GPU device. Only the tests of the "
                        + $"collections '{GpuCollection.Name}' and '{ProcessEnvironmentCollection.Name}' share it, "
                        + "because they run one at a time on its one queue."
                );
            lock (Gate)
                return device ??= VulkanDevice.Create(
                    validation: true,
                    surfaceExtensions: [],
                    createSurface: null,
                    everyMessage: true
                );
        }
    }

    /// <summary>Destroys the shared device, if a test made it, and fails if the layer reported anything at its end.</summary>
    public void Dispose()
    {
        VulkanDevice? made;
        int before;
        lock (Gate)
        {
            made = device;
            device = null;
        }

        if (made is null)
            return;
        before = made.Log.Count;
        made.Dispose();
        IReadOnlyList<string> atEnd = made.Log.Since(before);
        if (atEnd.Count > 0)
            throw new InvalidOperationException(
                "The validation layer reported this at the end of the shared GPU device, such as an object that a test "
                    + "left alive:\n"
                    + string.Join('\n', atEnd)
            );
    }
}
