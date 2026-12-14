using System.Numerics;
using System.Runtime.CompilerServices;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// The anchored meshes of the store (#97, ARCHITECTURE.md, "Instances and draws"). An instance's rows are float and
/// relative to the eye, so the place of a mesh's origin rounds to a float step of its distance from the eye: 0.5 m at
/// Earth's radius. A mesh whose vertices reach past <see cref="AnchorExtent"/> from its origin, such as a planet's globe,
/// can show a surface near the eye whose origin lies millions of meters away. Such a mesh is anchored: its vertices on
/// the GPU are relative to its anchor, a point of mesh space, and every pass draws it from the place of its anchor, which
/// the batcher computes in doubles. The anchor follows the eye: it moves to the point of the mesh nearest to the eye when
/// the eye has gone farther from it than <see cref="RebaseReach"/> allows. A move, a rebase, writes the mesh's vertices
/// less the new anchor into the second of its two ranges of the vertex buffer, while the frames in flight read the first.
/// </summary>
/// <remarks>
/// The rounding of a vertex less its anchor stays fixed in the world between two rebases, so the drawn surface keeps its
/// place while the eye moves. A rebase moves it by that rounding, at most half a float step of the vertex's distance from
/// the anchor.
/// </remarks>
internal sealed unsafe partial class GeometryStore
{
    /// <summary>
    /// How far a mesh's vertices may reach from its origin before the store anchors it, in m: 2,048 m, where half a
    /// float step is 0.12 mm, about the 0.1 mm that a surface 10 m from the eye may move (#97, "Expected").
    /// </summary>
    internal const float AnchorExtent = 2048;

    /// <summary>
    /// How far the eye may go from an anchor at <see cref="AnchorExtent"/> before its mesh rebases, in m, for an eye
    /// within <see cref="NearHeight"/> of the mesh.
    /// </summary>
    private const double NearReach = 2048;

    /// <summary>
    /// The eye's distance from the mesh, in m, up to which the eye may go <see cref="NearReach"/> from the anchor. Past it,
    /// the reach grows in step with the distance, because a pixel then covers that much more of the mesh. So the rounding
    /// of the anchor's place stays a fixed share of a pixel's footprint: at 10 m, half a float step at 2,048 m is 0.12 mm,
    /// about a fiftieth of the 6 mm footprint of a pixel of a 1920-pixel image with a field of view of 60 degrees.
    /// </summary>
    private const double NearHeight = 10;

    private readonly Dictionary<int, AnchoredMesh> anchored = [];
    private readonly List<int> pendingRebases = [];

    /// <summary>One anchored mesh's own state.</summary>
    /// <param name="Source">The mesh's vertices as uploaded, relative to its origin.</param>
    /// <param name="Tree">The tree of its triangles, which finds the point nearest to the eye.</param>
    /// <param name="Ranges">The first vertex of each of its two ranges in the vertex buffer.</param>
    private sealed class AnchoredMesh(GpuVertex[] Source, TriangleTree Tree, int[] Ranges)
    {
        public GpuVertex[] Source { get; } = Source;
        public TriangleTree Tree { get; } = Tree;
        public int[] Ranges { get; } = Ranges;

        /// <summary>The frame of the last rebase.</summary>
        public long LastRebase { get; set; } = long.MinValue / 2;
    }

    /// <summary>How many rebases the store has made since it was created.</summary>
    public int Rebases { get; private set; }

    /// <summary>
    /// How many ranges of the vertex buffer <paramref name="mesh"/> takes: two for a mesh that the store anchors, a rigid
    /// mesh with triangles whose vertices reach past <see cref="AnchorExtent"/> from its origin, and one for any other.
    /// </summary>
    internal static int RangesOf(StagedMesh mesh, PackedDeform? deform) =>
        deform is null && mesh.Data.Indices.Length >= 3 && Radius(mesh.Data.Vertices) > AnchorExtent ? 2 : 1;

    /// <summary>Keeps the state of mesh <paramref name="mesh"/>, which the store anchors, with its first range at <paramref name="firstRange"/>.</summary>
    private void Anchor(int mesh, StagedMesh staged, int firstRange)
    {
        GpuVertex[] source = staged.Vertices;
        var positions = new Vector3[source.Length];
        for (int i = 0; i < source.Length; i++)
            positions[i] = source[i].Position;
        // RangesOf anchors only a mesh with a triangle, which has a tree.
        if (TriangleTree.Of(positions, staged.Data.Indices) is not { } tree)
            return;
        anchored[mesh] = new AnchoredMesh(Source: source, Tree: tree, Ranges: [firstRange, firstRange + source.Length]);
    }

    /// <summary>
    /// How far the eye may go from an anchor before its mesh rebases, in m, when the eye lies <paramref name="height"/> from
    /// the mesh: <see cref="NearReach"/>, and more in step with the height past <see cref="NearHeight"/>.
    /// </summary>
    internal static double RebaseReach(double height) => NearReach * Math.Max(1, height / NearHeight);

    /// <summary>
    /// Moves the anchor of each anchored mesh that some instance of <paramref name="instances"/> draws, at
    /// <paramref name="alpha"/>, when the eye at <paramref name="eye"/> in the camera's home has gone past the mesh's
    /// <see cref="RebaseReach"/> from it. The new anchor is the point of the mesh nearest to the eye, through the instance
    /// that lies nearest to the eye. A mesh whose last rebase is fewer than <paramref name="framesInFlight"/> frames old
    /// keeps its anchor, because a frame in flight may read the range that a rebase would write. The rebase changes the
    /// mesh's info at once; <see cref="RecordRebases"/> then writes its vertices.
    /// </summary>
    public void FollowEye(
        ReadOnlySpan<RenderInstance> instances,
        float alpha,
        Double3 eye,
        long frame,
        int framesInFlight
    )
    {
        if (anchored.Count == 0)
            return;
        foreach ((int mesh, AnchoredMesh state) in anchored)
        {
            if (frame - state.LastRebase < framesInFlight)
                continue;
            MeshInfo info = meshes[mesh];
            Double3 anchor = info.Anchor ?? default;
            double nearest = double.PositiveInfinity;
            double fromAnchor = 0;
            Double3 newAnchor = anchor;
            foreach (ref readonly RenderInstance instance in instances)
            {
                if (instance.Mesh.IsNone || instance.Mesh.Value != mesh || !SceneBatcher.MayDraw(instance))
                    continue;
                (Double3 eyeInMesh, Vector3 scale) = EyeInMesh(instance, alpha, eye);
                (Double3 point, double distance) = state.Tree.Nearest(eyeInMesh);
                double height = distance * SmallestFactor(scale);
                if (!(height < nearest))
                    continue;
                nearest = height;
                fromAnchor = ((anchor - eyeInMesh) * (Double3)scale).Length;
                newAnchor = point;
            }
            if (!double.IsFinite(nearest) || fromAnchor <= RebaseReach(nearest))
                continue;
            Rebase(mesh: mesh, state: state, anchor: newAnchor, frame: frame);
        }
    }

    /// <summary>
    /// The eye in the mesh space of <paramref name="instance"/> at <paramref name="alpha"/>, in doubles, and the instance's
    /// scale then.
    /// </summary>
    private static (Double3 Eye, Vector3 Scale) EyeInMesh(in RenderInstance instance, float alpha, Double3 eye)
    {
        Quaternion rotation = SceneBatcher.Interpolate(instance.PreviousRotation, instance.Rotation, alpha);
        Vector3 scale = SceneBatcher.InterpolatedScale(instance, alpha);
        Double3 fromOrigin = eye - SceneBatcher.PositionInHomeOf(instance: instance, alpha: alpha);
        Double3 turned = DQuaternion.FromQuaternion(Quaternion.Conjugate(rotation)).Rotate(fromOrigin);
        return (turned / (Double3)scale, scale);
    }

    private static float SmallestFactor(Vector3 scale) =>
        MathF.Min(MathF.Abs(scale.X), MathF.Min(MathF.Abs(scale.Y), MathF.Abs(scale.Z)));

    /// <summary>
    /// Moves the anchor of <paramref name="mesh"/> to <paramref name="anchor"/>: its info names its other range, which
    /// <see cref="RecordRebases"/> fills with its vertices less the anchor.
    /// </summary>
    private void Rebase(int mesh, AnchoredMesh state, Double3 anchor, long frame)
    {
        // The other range than the one that the mesh's info names now.
        int range = meshes[mesh].VertexOffset == state.Ranges[0] ? state.Ranges[1] : state.Ranges[0];
        state.LastRebase = frame;
        meshes[mesh] = meshes[mesh] with { VertexOffset = range, Anchor = anchor };
        pendingRebases.Add(mesh);
        Rebases++;
    }

    /// <summary>
    /// Records the copies of the rebased meshes' vertices, less their new anchors, into their new ranges, before any pass
    /// reads them. It writes the shifted vertices straight into the staging memory. The rebases stay pending until
    /// <see cref="Drew"/>, so a frame that throws before its submission records them again when it is retried.
    /// </summary>
    public void RecordRebases(CommandBuffer commandBuffer, StagingArena staging, BarrierBatch barriers)
    {
        if (pendingRebases.Count == 0)
            return;
        int vertexSize = Unsafe.SizeOf<GpuVertex>();
        barriers.Buffer(VertexBuffer, BufferUse.TransferDestination);
        barriers.Flush(device.Vk, commandBuffer);
        foreach (int mesh in pendingRebases)
        {
            GpuVertex[] source = anchored[mesh].Source;
            Double3 anchor = meshes[mesh].Anchor ?? default;
            StagingSlice stage = staging.Allocate((ulong)(source.Length * vertexSize));
            var vertices = new Span<GpuVertex>((GpuVertex*)stage.Pointer, source.Length);
            for (int i = 0; i < source.Length; i++)
            {
                GpuVertex vertex = source[i];
                vertex.Position = ((Double3)vertex.Position - anchor).ToVector3();
                vertices[i] = vertex;
            }
            var copy = new BufferCopy(stage.Offset, (ulong)meshes[mesh].VertexOffset * (ulong)vertexSize, stage.Size);
            device.Vk.CmdCopyBuffer(
                commandBuffer: commandBuffer,
                srcBuffer: stage.Buffer.Handle,
                dstBuffer: VertexBuffer.Handle,
                regionCount: 1,
                pRegions: &copy
            );
        }
    }

    /// <summary>
    /// Marks the rebases that <see cref="RecordRebases"/> recorded as done, after the renderer submitted their frame.
    /// </summary>
    public void Drew() => pendingRebases.Clear();

    /// <summary>
    /// Forgets the anchored meshes from <paramref name="firstDropped"/> on, whose places a thrown recording made, and their
    /// rebases. The retry anchors them again.
    /// </summary>
    private void DropAnchorsFrom(int firstDropped)
    {
        foreach (int mesh in anchored.Keys.Where(mesh => mesh >= firstDropped).ToList())
            anchored.Remove(mesh);
        pendingRebases.RemoveAll(mesh => mesh >= firstDropped);
    }
}
