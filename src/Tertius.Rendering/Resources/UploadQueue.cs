using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Tertius.Rendering;

/// <summary>
/// Receives meshes, textures, materials and models from any thread and hands them to the render thread in batches of at
/// most a staging budget (issue #359). Ids are dense and assigned under the same lock that queues the data, and a take
/// hands the resources over in the order of their Add calls. A resource names only resources that were added before it,
/// so a batch never holds a material whose textures are missing from it or from an earlier batch, nor a model whose
/// meshes or materials are.
/// </summary>
/// <remarks>
/// Each kind of id counts from 0. The built-in default textures and the default material live in slots that no id
/// names (<see cref="TextureStore.Slot"/>, <see cref="MaterialStore.Slot"/>), so the zeroed id,
/// <see cref="TextureId.None"/>, is the only way to ask for a default, and no id handed out here is ever None.
/// </remarks>
internal sealed class UploadQueue(int maxTextureSize, long deformBytesLimit)
{
    /// <summary>
    /// The most padding that the alignment of one staging slice adds. A take counts it for every slice of a resource, as
    /// <see cref="StagingArena.Needed"/> does, so that a full batch fits in one buffer of the budget's size.
    /// </summary>
    private const long SlicePadding = (long)StagingArena.SliceAlignment - 1;

    private readonly Lock gate = new();
    private Pending batch = new();
    private Pending spare = new();

    /// <summary>The kind and the staging bytes of each queued resource, in the order of its Add call.</summary>
    private readonly Queue<(UploadKind Kind, long Bytes)> order = new();

    /// <summary>The queued meshes, each with the vertex slots that it takes in the geometry store's vertex buffer.</summary>
    private readonly Queue<(MeshId Id, StagedMesh Mesh, PackedDeform? Deform, long VertexSlots)> meshes = new();

    // The vertex slots, the indices and the deformed-copy vertices of the queued meshes (WaitingGeometry).
    private long waitingVertexSlots;
    private long waitingIndices;
    private long waitingDeformVertices;
    private readonly Queue<(TextureId Id, TextureData Data)> textures = new();
    private readonly Queue<(MaterialId Id, MaterialDesc Desc)> materials = new();
    private readonly Queue<(ModelId Id, ModelDesc Desc)> models = new();

    // How many resources of each kind takes have handed over: the first id of each kind that waits.
    private int meshesTaken;
    private int texturesTaken;
    private int materialsTaken;
    private int modelsTaken;
    private int meshCount;
    private int textureCount;
    private int materialCount;
    private int modelCount;
    private readonly int maxTextureSize = maxTextureSize;
    private readonly long deformBytesLimit = deformBytesLimit;
    private long deformVertexBytes;
    private long deltaBytes;

    public MeshId AddMesh(MeshData mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(mesh.Vertices);
        ArgumentNullException.ThrowIfNull(mesh.Indices);
        if (mesh.Vertices.Length == 0 || mesh.Indices.Length == 0)
            throw new ArgumentException("A mesh needs at least one vertex and one index.", nameof(mesh));
        if (mesh.Indices.Length % 3 != 0)
            throw new ArgumentException("A triangle list needs a multiple of three indices.", nameof(mesh));
        if (mesh.Rigging is { } rigging)
            CheckRigging(rigging, mesh.Vertices.Length);
        foreach (ref readonly Vertex vertex in mesh.Vertices.AsSpan())
            if (!IsFinite(vertex))
                throw new ArgumentException($"The vertex {vertex} holds a number that is not finite.", nameof(mesh));
        uint vertexCount = (uint)mesh.Vertices.Length;
        foreach (uint index in mesh.Indices)
            if (index >= vertexCount)
                throw new ArgumentException($"Index {index} is out of range for {vertexCount} vertices.", nameof(mesh));
        // On the caller's thread and outside the lock, so the render thread never walks a mesh's triangles or vertices,
        // nor waits for a walk.
        var staged = StagedMesh.Of(mesh);
        PackedDeform? deform = MeshDeform.Pack(staged);
        long slots = (long)staged.Vertices.Length * GeometryStore.RangesOf(staged, deform);
        long bytes = StagingBytesOf(mesh: staged, deform: deform, vertexSlots: slots);
        lock (gate)
        {
            (long vertexBytes, long deltaBytesAfter) = deform is null
                ? (deformVertexBytes, deltaBytes)
                : DeformBytesWith(deform);
            var id = new MeshId(Next(ref meshCount, "meshes"));
            (deformVertexBytes, deltaBytes) = (vertexBytes, deltaBytesAfter);
            meshes.Enqueue((id, staged, deform, slots));
            order.Enqueue((UploadKind.Mesh, bytes));
            waitingVertexSlots += slots;
            waitingIndices += staged.Data.Indices.Length;
            waitingDeformVertices += deform?.Deform.VertexCount ?? 0;
            return id;
        }
    }

    /// <summary>
    /// The bytes of the deform vertices and of the deltas after <paramref name="deform"/>. Each store holds at most the
    /// device's maxStorageBufferRange (https://github.com/alexispurslane/tertius/wiki/skinning-and-morphs, "Buffers and the region").
    /// </summary>
    /// <exception cref="InvalidOperationException">The deform vertices or the deltas pass the device's limit.</exception>
    private (long VertexBytes, long DeltaBytes) DeformBytesWith(PackedDeform deform)
    {
        long vertexBytes = deformVertexBytes + (long)deform.Vertices.Length * Unsafe.SizeOf<GpuDeformVertex>();
        long deltaBytesAfter = deltaBytes + (long)deform.Deltas.Length * Unsafe.SizeOf<GpuMorphDelta>();
        if (vertexBytes > deformBytesLimit || deltaBytesAfter > deformBytesLimit)
            throw new InvalidOperationException(
                $"The deform store is full: the deforming meshes need {vertexBytes} bytes of vertices and "
                    + $"{deltaBytesAfter} bytes of morph deltas, and the device's storage buffers hold {deformBytesLimit}."
            );
        return (vertexBytes, deltaBytesAfter);
    }

    /// <summary>
    /// Refuses rigging that does not match its mesh of <paramref name="vertexCount"/> vertices, so that no shader reads
    /// past a palette, a weight row or a store, and no NaN reaches one (https://github.com/alexispurslane/tertius/wiki/skinning-and-morphs, "The mesh data").
    /// </summary>
    private static void CheckRigging(MeshRigging rigging, int vertexCount)
    {
        ArgumentNullException.ThrowIfNull(rigging.Rig, "mesh");
        if (rigging.Skin is { } skin)
            CheckSkin(skin, rigging.Rig, vertexCount);
        if (rigging.Morphs.IsDefault)
            throw new ArgumentException("The rigging's morph targets are not set.", "mesh");
        bool[] named = new bool[rigging.Rig.Morphs.Length];
        foreach (MorphTarget target in rigging.Morphs)
        {
            ArgumentNullException.ThrowIfNull(target, "mesh");
            bool inRig = target.Morph >= 0 && target.Morph < named.Length;
            if (!inRig)
                throw new ArgumentException($"A target names the morph {target.Morph}, which the rig lacks.", "mesh");
            if (named[target.Morph])
                throw new ArgumentException($"Two targets name the morph {target.Morph}.", "mesh");
            named[target.Morph] = true;
            CheckDeltas(target.Positions, vertexCount, longest: float.PositiveInfinity);
            // The longest difference of two unit vectors.
            CheckDeltas(target.Normals, vertexCount, longest: 2);
            CheckDeltas(target.Tangents, vertexCount, longest: 2);
        }
    }

    private static void CheckSkin(MeshSkin skin, Rig rig, int vertexCount)
    {
        ArgumentNullException.ThrowIfNull(skin.Vertices, "mesh");
        if (skin.Vertices.Length != vertexCount)
            throw new ArgumentException($"The skin has {skin.Vertices.Length} vertices, not {vertexCount}.", "mesh");
        if (skin.InverseBinds.IsDefault || skin.InverseBinds.Length != rig.Joints.Length)
            throw new ArgumentException($"The skin needs one inverse bind per joint, {rig.Joints.Length}.", "mesh");
        foreach (Pose bind in skin.InverseBinds)
            CheckInverseBind(bind);
        foreach (VertexSkin vertex in skin.Vertices)
            CheckVertexSkin(vertex, rig.Joints.Length);
    }

    private static void CheckInverseBind(Pose bind)
    {
        float lengthSquared = bind.Rotation.LengthSquared();
        // The rule of SceneBatcher.Interpolate: a rotation that the renderer can normalize.
        bool isRotation = float.IsFinite(lengthSquared) && lengthSquared > 1e-12f;
        if (!ShaderInput.IsFinite(bind.Position) || !isRotation)
            throw new ArgumentException($"The inverse bind {bind} is not finite or not a rotation.", "mesh");
    }

    private static void CheckVertexSkin(VertexSkin vertex, int joints)
    {
        bool inRig =
            vertex.Joint0 < joints && vertex.Joint1 < joints && vertex.Joint2 < joints && vertex.Joint3 < joints;
        if (!inRig)
            throw new ArgumentException($"The skin {vertex} names a joint past the rig's {joints}.", "mesh");
        Vector4 w = vertex.Weights;
        bool eachValid = IsWeight(w.X) && IsWeight(w.Y) && IsWeight(w.Z) && IsWeight(w.W);
        // In doubles, as MeshDeform.Pack scales them, so that large weights do not overflow.
        double sum = (double)w.X + w.Y + w.Z + w.W;
        if (!eachValid || sum <= 0)
            throw new ArgumentException(
                $"The skin {vertex} needs finite weights of at least 0, with a sum above 0.",
                "mesh"
            );
    }

    private static bool IsWeight(float weight) => float.IsFinite(weight) && weight >= 0;

    /// <summary>Refuses a delta array that is neither empty nor one per vertex, or a delta that is not finite or longer than <paramref name="longest"/>.</summary>
    private static void CheckDeltas(Vector3[] deltas, int vertexCount, float longest)
    {
        ArgumentNullException.ThrowIfNull(deltas, "mesh");
        if (deltas.Length != 0 && deltas.Length != vertexCount)
            throw new ArgumentException($"A delta array has {deltas.Length} entries, not 0 or {vertexCount}.", "mesh");
        foreach (Vector3 delta in deltas)
            if (!ShaderInput.IsFinite(delta) || delta.LengthSquared() > longest * longest)
                throw new ArgumentException($"The delta {delta} is not finite or longer than {longest}.", "mesh");
    }

    /// <summary>Whether every number of <paramref name="vertex"/> is finite. The shaders read no NaN or infinity (ShaderInput).</summary>
    private static bool IsFinite(in Vertex vertex) =>
        ShaderInput.IsFinite(vertex.Position)
        && ShaderInput.IsFinite(vertex.Normal)
        && ShaderInput.IsFinite(new(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z))
        && float.IsFinite(vertex.Tangent.W)
        && float.IsFinite(vertex.TexCoord.X)
        && float.IsFinite(vertex.TexCoord.Y);

    public TextureId AddTexture(TextureData texture)
    {
        ArgumentNullException.ThrowIfNull(texture);
        CheckTexels(texture, maxTextureSize);
        lock (gate)
        {
            if (textureCount >= TextureStore.UserCapacity)
                throw new InvalidOperationException(
                    $"The bindless texture array is full ({TextureStore.UserCapacity} textures besides the defaults)."
                );
            var id = new TextureId(Next(ref textureCount, "textures"));
            textures.Enqueue((id, texture));
            order.Enqueue((UploadKind.Texture, texture.Texels.Length + SlicePadding));
            return id;
        }
    }

    /// <summary>
    /// Throws unless <paramref name="texture"/> has a size of 1 to <paramref name="maxSize"/> texels per side, 1 to its
    /// full chain of levels, and exactly the texels of its levels.
    /// </summary>
    private static void CheckTexels(TextureData texture, int maxSize)
    {
        ArgumentNullException.ThrowIfNull(texture.Texels);
        if (texture.Width <= 0 || texture.Height <= 0 || texture.Width > maxSize || texture.Height > maxSize)
            throw new ArgumentOutOfRangeException(
                nameof(texture),
                $"Texture size must be 1 to {maxSize} pixels per side."
            );
        int chain = TextureData.FullChain(texture.Width, texture.Height);
        if (texture.Levels < 1 || texture.Levels > chain)
            throw new ArgumentException(
                $"A {texture.Width} × {texture.Height} texture has 1 to {chain} levels, not {texture.Levels}.",
                nameof(texture)
            );
        if (texture.Texels.Length != texture.ExpectedBytes())
            throw new ArgumentException(
                $"Expected {texture.ExpectedBytes()} bytes of {texture.Format} in {texture.Levels} levels, got {texture.Texels.Length}.",
                nameof(texture)
            );
    }

    public MaterialId AddMaterial(MaterialDesc material)
    {
        ArgumentNullException.ThrowIfNull(material);
        lock (gate)
        {
            CheckTexture(material.BaseColorMap, nameof(material.BaseColorMap));
            CheckTexture(material.NormalMap, nameof(material.NormalMap));
            CheckTexture(material.MetallicRoughnessMap, nameof(material.MetallicRoughnessMap));
            CheckCutoff(material.Alpha);
            var id = new MaterialId(Next(ref materialCount, "materials"));
            materials.Enqueue((id, material));
            order.Enqueue((UploadKind.Material, Unsafe.SizeOf<GpuMaterial>() + SlicePadding));
            return id;
        }
    }

    /// <summary>
    /// Queues a model. Its parts name meshes that this queue made, and materials that it made or
    /// <see cref="MaterialId.None"/>, so a batch never holds a model whose meshes are missing from it or from an earlier one.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// No parts array, more parts than a part index counts, or a part with no mesh, an id that this queue did not make, an
    /// offset that is not finite or not a rotation, a scale without volume, or a bounding radius that is negative or not
    /// finite.
    /// </exception>
    public ModelId AddModel(ModelDesc model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Parts.IsDefault)
            throw new ArgumentException("A model needs a parts array, which may be empty.", nameof(model));
        // RenderInstance.Part numbers the parts.
        if (model.Parts.Length > ushort.MaxValue + 1)
            throw new ArgumentException($"A model has at most {ushort.MaxValue + 1} parts.", nameof(model));
        foreach (ModelPart part in model.Parts)
            CheckPartShape(part);
        lock (gate)
        {
            foreach (ModelPart part in model.Parts)
                CheckPartIds(part);
            var id = new ModelId(Next(ref modelCount, "models"));
            models.Enqueue((id, model));
            // A model is a description that the renderer keeps in a list, and it stages nothing.
            order.Enqueue((UploadKind.Model, 0));
            return id;
        }
    }

    /// <summary>Refuses a part whose offset is not finite or not a rotation, whose scale has no volume, or whose radius is negative or not finite.</summary>
    private static void CheckPartShape(in ModelPart part)
    {
        bool finite = ShaderInput.IsFinite(part.Offset.Position) && float.IsFinite(part.BoundingRadius);
        if (!finite)
            throw new ArgumentException($"The part {part} holds a number that is not finite.", nameof(part));
        // The rule of a rig's bind rotation: one that the renderer can normalize. A NaN fails the comparison.
        float lengthSquared = part.Offset.Rotation.LengthSquared();
        bool isRotation = float.IsFinite(lengthSquared) && lengthSquared > 1e-12f;
        if (!isRotation)
            throw new ArgumentException($"The offset rotation of the part {part} is not a rotation.", nameof(part));
        if (!SceneBatcher.HasVolume(part.Scale))
            throw new ArgumentException(
                $"The scale of the part {part} has no volume that the batcher draws.",
                nameof(part)
            );
        if (part.BoundingRadius < 0)
            throw new ArgumentException($"The bounding radius of the part {part} is negative.", nameof(part));
    }

    /// <summary>Refuses a part with no mesh, or with a mesh or a material that this queue did not make.</summary>
    private void CheckPartIds(in ModelPart part)
    {
        bool hasMesh = !part.Mesh.IsNone && (uint)part.Mesh.Value < (uint)meshCount;
        if (!hasMesh)
            throw new ArgumentException($"A part names {part.Mesh}, which this renderer did not create.", nameof(part));
        bool hasMaterial = part.Material.IsNone || (uint)part.Material.Value < (uint)materialCount;
        if (!hasMaterial)
            throw new ArgumentException(
                $"A part names {part.Material}, which this renderer did not create.",
                nameof(part)
            );
    }

    /// <summary>
    /// Takes the next id from a counter. The counter must not wrap: after <see cref="int.MaxValue"/> it would count
    /// up through the negative numbers to −1, the value of None, and a real resource would then read as None.
    /// </summary>
    private static int Next(ref int counter, string kind) =>
        counter == int.MaxValue
            ? throw new InvalidOperationException($"This renderer has run out of ids for {kind}.")
            : counter++;

    /// <summary>Refuses a cutoff that is not above 0 and at most 1, a NaN included: at 0, every texel would be core.</summary>
    private static void CheckCutoff(AlphaMode alpha)
    {
        if (alpha.Cutoff is not { } cutoff)
            return;
        bool inRange = cutoff is > 0 and <= 1;
        if (!inRange)
            throw new ArgumentOutOfRangeException(
                nameof(MaterialDesc.Alpha),
                alpha,
                "A cutoff lies above 0 and at most 1."
            );
    }

    /// <summary>A material's texture slot is None (the default texture) or a texture this renderer created.</summary>
    private void CheckTexture(TextureId texture, string slot)
    {
        if (!texture.IsNone && (uint)texture.Value >= (uint)textureCount)
            throw new ArgumentException($"{slot} refers to {texture}, which this renderer did not create.", slot);
    }

    /// <summary>
    /// Takes the oldest queued resources, in the order of their Add calls, while their staging bytes fit in
    /// <paramref name="budget"/>, and at least one when any waits. So a resource larger than the budget goes alone. The
    /// returned batch is valid until the next call.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="budget"/> is less than 1 byte.</exception>
    public Pending Take(long budget)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(budget, 1);
        (batch, spare) = (spare, batch);
        batch.Clear();
        lock (gate)
        {
            long bytes = 0;
            int taken = 0;
            while (order.TryPeek(out (UploadKind Kind, long Bytes) next))
            {
                // Subtracted, so that a budget near long.MaxValue cannot overflow the sum.
                if (taken > 0 && next.Bytes > budget - bytes)
                    break;
                order.Dequeue();
                bytes += next.Bytes;
                taken++;
                TakeNext(next.Kind);
            }

            return batch;
        }
    }

    /// <summary>Moves the oldest queued resource of <paramref name="kind"/> into the batch. Under the lock.</summary>
    private void TakeNext(UploadKind kind)
    {
        switch (kind)
        {
            case UploadKind.Mesh:
                (MeshId id, StagedMesh mesh, PackedDeform? deform, long slots) = meshes.Dequeue();
                batch.Meshes.Add((id, mesh));
                batch.Deforms.Add(deform);
                meshesTaken++;
                waitingVertexSlots -= slots;
                waitingIndices -= mesh.Data.Indices.Length;
                waitingDeformVertices -= deform?.Deform.VertexCount ?? 0;
                break;
            case UploadKind.Texture:
                batch.Textures.Add(textures.Dequeue());
                texturesTaken++;
                break;
            case UploadKind.Material:
                batch.Materials.Add(materials.Dequeue());
                materialsTaken++;
                break;
            case UploadKind.Model:
                batch.Models.Add(models.Dequeue());
                modelsTaken++;
                break;
            default:
                throw new UnreachableException($"Upload kind {kind} has no queue.");
        }
    }

    /// <summary>The ids that wait for a take now. Ids that later Add calls make are not in it.</summary>
    public WaitingIds Waits()
    {
        lock (gate)
            return new(
                Meshes: new(First: meshesTaken, End: meshCount),
                Textures: new(First: texturesTaken, End: textureCount),
                Materials: new(First: materialsTaken, End: materialCount),
                Models: new(First: modelsTaken, End: modelCount)
            );
    }

    /// <summary>Whether this queue made <paramref name="mesh"/> and no take has handed it over yet.</summary>
    public bool IsQueued(MeshId mesh) => Waits().Holds(mesh);

    /// <summary>Whether this queue made <paramref name="texture"/> and no take has handed it over yet.</summary>
    public bool IsQueued(TextureId texture) => Waits().Holds(texture);

    /// <summary>Whether this queue made <paramref name="material"/> and no take has handed it over yet.</summary>
    public bool IsQueued(MaterialId material) => Waits().Holds(material);

    /// <summary>Whether this queue made <paramref name="model"/> and no take has handed it over yet.</summary>
    public bool IsQueued(ModelId model) => Waits().Holds(model);

    /// <summary>The resources that wait for a take.</summary>
    public int Waiting
    {
        get
        {
            lock (gate)
                return order.Count;
        }
    }

    /// <summary>
    /// What the queued meshes will take in the geometry store. A batch reserves it, so that the store grows once for a
    /// load, as for a load without a budget (issues #359 and #388).
    /// </summary>
    public QueuedGeometry WaitingGeometry()
    {
        lock (gate)
            return new(VertexSlots: waitingVertexSlots, Indices: waitingIndices, DeformVertices: waitingDeformVertices);
    }

    /// <summary>
    /// The bytes that <paramref name="mesh"/> stages: its <paramref name="vertexSlots"/>, its vertices in each range of
    /// the vertex buffer that it takes, its indices, and its packed deformation (<see cref="GeometryStore.Upload"/>,
    /// <see cref="DeformStore.Upload"/>), each with the padding of its slice.
    /// </summary>
    private static long StagingBytesOf(StagedMesh mesh, PackedDeform? deform, long vertexSlots)
    {
        long vertices = vertexSlots * Unsafe.SizeOf<GpuVertex>() + SlicePadding;
        long indices = (long)mesh.Data.Indices.Length * sizeof(uint) + SlicePadding;
        long deformBytes = deform is null
            ? 0
            : (long)deform.Vertices.Length * Unsafe.SizeOf<GpuDeformVertex>()
                + (long)deform.Deltas.Length * Unsafe.SizeOf<GpuMorphDelta>()
                + 2 * SlicePadding;
        return vertices + indices + deformBytes;
    }

    /// <summary>One batch of queued resources, each list in id order.</summary>
    public sealed class Pending
    {
        public readonly List<(MeshId Id, StagedMesh Mesh)> Meshes = [];
        public readonly List<(TextureId Id, TextureData Data)> Textures = [];
        public readonly List<(MaterialId Id, MaterialDesc Desc)> Materials = [];
        public readonly List<(ModelId Id, ModelDesc Desc)> Models = [];

        /// <summary>The packed deformation of each entry of <see cref="Meshes"/>, at the same index, or null for a rigid mesh.</summary>
        public readonly List<PackedDeform?> Deforms = [];

        public bool IsEmpty => Meshes.Count == 0 && Textures.Count == 0 && Materials.Count == 0 && Models.Count == 0;

        public void Clear()
        {
            Meshes.Clear();
            Textures.Clear();
            Materials.Clear();
            Models.Clear();
            Deforms.Clear();
        }
    }
}

/// <summary>The kinds of resource that the upload queue hands over.</summary>
internal enum UploadKind
{
    Mesh,
    Texture,
    Material,
    Model,
}

/// <summary>The ids of one kind that wait in the upload queue: from <paramref name="First"/> up to, not with, <paramref name="End"/>.</summary>
internal readonly record struct WaitingRange(int First, int End)
{
    public bool IsEmpty => First == End;

    public bool Holds(int id) => id >= First && id < End;
}

/// <summary>
/// The ids of each kind that wait in the upload queue at one moment (<see cref="UploadQueue.Waits"/>). The queue makes the
/// ids of each kind in order and hands them over in order, so the waiting ids of a kind are one range. None and an id
/// that the queue did not make never wait.
/// </summary>
internal readonly record struct WaitingIds(
    WaitingRange Meshes,
    WaitingRange Textures,
    WaitingRange Materials,
    WaitingRange Models
)
{
    public bool IsEmpty => Meshes.IsEmpty && Textures.IsEmpty && Materials.IsEmpty && Models.IsEmpty;

    public bool Holds(MeshId mesh) => !mesh.IsNone && Meshes.Holds(mesh.Value);

    public bool Holds(TextureId texture) => !texture.IsNone && Textures.Holds(texture.Value);

    public bool Holds(MaterialId material) => !material.IsNone && Materials.Holds(material.Value);

    public bool Holds(ModelId model) => !model.IsNone && Models.Holds(model.Value);
}

/// <summary>
/// What meshes take in the geometry store: <paramref name="VertexSlots"/> of the static vertex buffer, with each range of
/// an anchored mesh, <paramref name="Indices"/>, and <paramref name="DeformVertices"/>, the vertices of one deformed copy
/// of each deforming mesh among them.
/// </summary>
internal readonly record struct QueuedGeometry(long VertexSlots, long Indices, long DeformVertices);
