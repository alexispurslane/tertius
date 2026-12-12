using System.Numerics;

namespace Tertius.Testing;

/// <summary>
/// The camera's chain in a hand-built render snapshot (https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame). A test names each
/// object's chain depth and each chain frame, as the snapshot builder does, so that no default stands in for them.
/// </summary>
public static class TestChains
{
    /// <summary>The chain depth of an object in the camera's frame.</summary>
    public const ushort CamerasFrame = 0;

    /// <summary>
    /// The chain depth of an object in the root, whatever chain the test gives its snapshot, even one it gives after it
    /// adds the object: the deepest depth. A depth deeper than the served chain takes map 0, as the root does.
    /// </summary>
    public const ushort Root = ushort.MaxValue;

    /// <summary>
    /// Replaces the chain of <paramref name="snapshot"/> with <paramref name="frames"/>, camera first. Each frame keeps its
    /// rotation from the previous build, as in a build that does not interpolate.
    /// </summary>
    /// <param name="frames">Each frame's id, and its axes in the axes of the camera's frame.</param>
    public static void Of(RenderSnapshot snapshot, params ReadOnlySpan<(long Id, Quaternion Rotation)> frames)
    {
        snapshot.Chain.Clear();
        foreach ((long id, Quaternion rotation) in frames)
            snapshot.Chain.Add(new(FrameId: id, Rotation: rotation, PreviousRotation: rotation));
    }

    /// <summary>
    /// Gives <paramref name="snapshot"/> the chain of a camera in a frame of id 1 whose root, of id 0, has its axes turned
    /// by <paramref name="root"/> in the camera's frame's axes.
    /// </summary>
    public static void UnderTurnedRoot(RenderSnapshot snapshot, Quaternion root) =>
        Of(snapshot, (1, Quaternion.Identity), (0, root));

    /// <summary>
    /// Turns what <paramref name="snapshot"/> places relative to the eye by <paramref name="turn"/>: each instance's place
    /// and axes and the camera's, now and at the tick before. The world keeps its look in coordinates whose axes turned, as
    /// after a hand-off into a frame whose axes are the inverse of <paramref name="turn"/> in the last frame's (#241). It
    /// turns no light, so it serves a snapshot whose light does not depend on the axes, such as one lit only by emission.
    /// Each instance's place in the home follows its turned place from the eye.
    /// </summary>
    public static void TurnTheView(RenderSnapshot snapshot, Quaternion turn)
    {
        for (int i = 0; i < snapshot.Instances.Count; i++)
        {
            RenderInstance instance = snapshot.Instances[i];
            instance.Position = Vector3.Transform(instance.Position, turn);
            instance.PreviousPosition = Vector3.Transform(instance.PreviousPosition, turn);
            instance.Rotation = turn * instance.Rotation;
            instance.PreviousRotation = turn * instance.PreviousRotation;
            instance.PositionInHome = snapshot.Home.Origin + (Double3)instance.Position;
            snapshot.Instances[i] = instance;
        }
        snapshot.Camera.Position = Vector3.Transform(snapshot.Camera.Position, turn);
        snapshot.Camera.PreviousPosition = Vector3.Transform(snapshot.Camera.PreviousPosition, turn);
        snapshot.Camera.Rotation = turn * snapshot.Camera.Rotation;
        snapshot.Camera.PreviousRotation = turn * snapshot.Camera.PreviousRotation;
    }
}
