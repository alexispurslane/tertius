namespace Tertius.Rendering.Tests;

/// <summary>
/// Takes from the upload queue under a staging budget (issue #359): the oldest resources that fit, and a resource larger
/// than the budget alone. No GPU needed. <see cref="UploadQueueBudgetModelTests"/> checks random runs against a model.
/// </summary>
public sealed class UploadQueueBudgetTests
{
    private const int Side = 16;

    /// <summary>
    /// The staging bytes of one texture of <see cref="Side"/> × <see cref="Side"/> RGBA8 texels, with the most padding that
    /// the alignment of its slice, 16 bytes, adds.
    /// </summary>
    private const long TextureBytes = Side * Side * 4 + 15;

    private static UploadQueue NewQueue() => new(maxTextureSize: 256, deformBytesLimit: 1L << 27);

    private static TextureId AddTexture(UploadQueue queue, int side = Side) =>
        queue.AddTexture(new(Width: side, Height: side, Texels: new byte[side * side * 4]));

    [Fact]
    public void ATakeHandsOverTheOldestResourcesThatFitAndTheNextTakeGoesOnFromThere()
    {
        UploadQueue queue = NewQueue();
        TextureId[] textures = [AddTexture(queue), AddTexture(queue), AddTexture(queue)];

        TextureId[] first = [.. queue.Take(2 * TextureBytes).Textures.Select(t => t.Id)];
        bool thirdWaits = queue.IsQueued(textures[2]);
        TextureId[] second = [.. queue.Take(2 * TextureBytes).Textures.Select(t => t.Id)];

        first.Should().Equal(textures[0], textures[1]);
        thirdWaits.Should().BeTrue("the third texture did not fit in the first take");
        second.Should().Equal(textures[2]);
        queue.Waiting.Should().Be(0);
    }

    [Fact]
    public void AResourceLargerThanTheBudgetIsHandedOverAlone()
    {
        UploadQueue queue = NewQueue();
        TextureId large = AddTexture(queue, side: 4 * Side);
        TextureId small = AddTexture(queue);

        UploadQueue.Pending batch = queue.Take(TextureBytes);

        batch.Textures.Select(t => t.Id).Should().Equal([large], "a take hands over at least one resource");
        queue.IsQueued(small).Should().BeTrue();
    }
}
