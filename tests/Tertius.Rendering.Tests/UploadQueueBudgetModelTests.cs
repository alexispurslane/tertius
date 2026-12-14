using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A model check of the upload queue under a staging budget (issue #359). Random runs of Add calls and takes go to the
/// queue and to a naive model: one list of every resource in the order of its Add call, and the count of the resources
/// that takes handed over. After each step the queue must agree with the model:
/// <list type="bullet">
/// <item>a take hands over the next resources of the list: the longest run whose staging bytes fit in the budget, and at
/// least one when any waits;</item>
/// <item>the batch holds each kind of resource in id order, so every resource arrives once, in a deterministic order;</item>
/// <item>a resource is queued exactly when the queue made it and no take has handed it over;</item>
/// <item>a material arrives with or after its textures, and a model with or after its meshes and materials.</item>
/// </list>
/// No GPU needed.
/// </summary>
public sealed class UploadQueueBudgetModelTests
{
    private enum Kind
    {
        Texture,
        Mesh,
        Material,
        Model,
    }

    /// <summary>
    /// A resource of the model: its kind, its id, the bytes that it stages, and for a mesh the vertex slots and the indices
    /// that it takes in the geometry store.
    /// </summary>
    [SuppressMessage(
        "Tertius.Unions",
        "TU0005",
        Justification = "The kind says which id space the id counts in. The id and the bytes mean something for every kind, the slots and the indices are 0 but for a mesh."
    )]
    private sealed record Entry(Kind Kind, int Id, long Bytes, long VertexSlots = 0, long Indices = 0);

    /// <summary>The most padding that a staging slice's alignment of 16 bytes adds, which a take counts for each slice.</summary>
    private const long SlicePadding = 15;

    /// <summary>The naive model: every resource in Add order, and how many of them takes have handed over.</summary>
    private sealed class Model
    {
        public readonly List<Entry> Added = [];
        public int Taken;

        public int Count(Kind kind) => Added.Count(entry => entry.Kind == kind);

        public bool IsQueued(Kind kind, int id) =>
            Added.FindIndex(entry => entry.Kind == kind && entry.Id == id) is var at && at >= Taken;

        /// <summary>The next take: from the first waiting resource on, while the bytes fit, and at least one.</summary>
        public List<Entry> Take(long budget)
        {
            var batch = new List<Entry>();
            long bytes = 0;
            while (Taken < Added.Count)
            {
                Entry next = Added[Taken];
                if (batch.Count > 0 && bytes + next.Bytes > budget)
                    break;
                batch.Add(next);
                bytes += next.Bytes;
                Taken++;
            }

            return batch;
        }
    }

    private static UploadQueue NewQueue() => new(maxTextureSize: 256, deformBytesLimit: 1L << 27);

    public static TheoryData<int> Seeds => new(1, 2, 3, 5, 8, 13, 21, 34);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void TheQueueHandsOverEveryResourceInAddOrderWithinTheBudget(int seed)
    {
        var random = new Random(seed);
        UploadQueue queue = NewQueue();
        var model = new Model();
        for (int step = 0; step < 400; step++)
        {
            switch (random.Next(10))
            {
                case 0 or 1:
                    AddTexture(queue, model, random);
                    break;
                case 2 or 3:
                    AddMesh(queue, model, random);
                    break;
                case 4:
                    AddMaterial(queue, model, random);
                    break;
                case 5:
                    AddModel(queue, model, random);
                    break;
                default:
                    Take(queue: queue, model: model, budget: BudgetOf(random), step: step);
                    break;
            }

            CheckQueued(queue, model, step);
        }

        // Takes empty the queue: no resource is lost.
        while (model.Taken < model.Added.Count)
            Take(queue: queue, model: model, budget: 1, step: -1);
        CheckQueued(queue, model, step: -1);
        queue.Take(long.MaxValue).IsEmpty.Should().BeTrue("every resource was handed over once");
    }

    /// <summary>A budget from 1 byte to past the whole queue, so that takes hand over one, some or all.</summary>
    private static long BudgetOf(Random random) =>
        random.Next(4) switch
        {
            0 => 1,
            1 => random.Next(1, 4096),
            2 => random.Next(4096, 1 << 18),
            _ => long.MaxValue,
        };

    /// <summary>
    /// Adds an RGBA8 texture of one level or a block-compressed texture of one to its full chain of levels (issue #360).
    /// A take counts the texels that the texture stages, so a compressed texture counts its blocks, not RGBA8's bytes.
    /// </summary>
    private static void AddTexture(UploadQueue queue, Model model, Random random)
    {
        int width = 1 << random.Next(0, 8);
        int height = 1 << random.Next(0, 8);
        if (random.Next(2) == 0)
        {
            TextureId plain = queue.AddTexture(new(Width: width, Height: height, Texels: new byte[width * height * 4]));
            model.Added.Add(new(Kind: Kind.Texture, Id: plain.Value, Bytes: (long)width * height * 4 + SlicePadding));
            return;
        }

        TextureFormat format = random.Next(2) == 0 ? TextureFormat.Bc7Srgb : TextureFormat.Bc5Unorm;
        int fullChain = 1 + (int)Math.Log2(Math.Max(width, height));
        int levels = random.Next(1, fullChain + 1);
        // Each level is rows of 4 × 4 blocks of 16 bytes, and the edge blocks reach past a side that 4 does not divide.
        long bytes = 0;
        for (int level = 0; level < levels; level++)
        {
            int levelWidth = Math.Max(1, width >> level);
            int levelHeight = Math.Max(1, height >> level);
            bytes += 16L * ((levelWidth + 3) / 4) * ((levelHeight + 3) / 4);
        }

        TextureId id = queue.AddTexture(
            new(Width: width, Height: height, Texels: new byte[bytes], Format: format, Levels: levels)
        );
        model.Added.Add(new(Kind: Kind.Texture, Id: id.Value, Bytes: bytes + SlicePadding));
    }

    private static void AddMesh(UploadQueue queue, Model model, Random random)
    {
        MeshData mesh =
            random.Next(2) == 0
                ? Primitives.Box(new(0.5f))
                : Primitives.Sphere(radius: 0.5f, segments: random.Next(3, 40), rings: random.Next(2, 20));
        MeshId id = queue.AddMesh(mesh);
        // A rigid mesh this small takes one range of the vertex buffer (GeometryStore.RangesOf). Its vertices and its
        // indices take a slice each.
        long bytes =
            (long)mesh.Vertices.Length * Unsafe.SizeOf<GpuVertex>()
            + (long)mesh.Indices.Length * sizeof(uint)
            + 2 * SlicePadding;
        model.Added.Add(
            new(
                Kind: Kind.Mesh,
                Id: id.Value,
                Bytes: bytes,
                VertexSlots: mesh.Vertices.Length,
                Indices: mesh.Indices.Length
            )
        );
    }

    private static void AddMaterial(UploadQueue queue, Model model, Random random)
    {
        int textures = model.Count(Kind.Texture);
        TextureId map = textures > 0 && random.Next(3) > 0 ? new(random.Next(textures)) : TextureId.None;
        MaterialId id = queue.AddMaterial(MaterialDesc.Color(Vector4.One, 0.5f) with { BaseColorMap = map });
        model.Added.Add(new(Kind: Kind.Material, Id: id.Value, Bytes: Unsafe.SizeOf<GpuMaterial>() + SlicePadding));
    }

    private static void AddModel(UploadQueue queue, Model model, Random random)
    {
        int meshes = model.Count(Kind.Mesh);
        if (meshes == 0)
            return;
        int materials = model.Count(Kind.Material);
        var parts = new ModelPart[random.Next(1, 4)];
        for (int part = 0; part < parts.Length; part++)
        {
            var mesh = new MeshId(random.Next(meshes));
            MaterialId material = materials > 0 && random.Next(2) == 0 ? new(random.Next(materials)) : MaterialId.None;
            parts[part] = new(
                Mesh: mesh,
                Material: material,
                Offset: Pose.Identity,
                Scale: Vector3.One,
                BoundingRadius: 1
            );
        }

        ModelId id = queue.AddModel(new([.. parts]));
        model.Added.Add(new(Kind: Kind.Model, Id: id.Value, Bytes: 0));
    }

    private static void Take(UploadQueue queue, Model model, long budget, int step)
    {
        List<Entry> expected = model.Take(budget);

        UploadQueue.Pending batch = queue.Take(budget);

        string because = $"step {step} took with a budget of {budget} bytes";
        batch.Textures.Select(t => t.Id.Value).Should().Equal(IdsOf(expected, Kind.Texture), because);
        batch.Meshes.Select(m => m.Id.Value).Should().Equal(IdsOf(expected, Kind.Mesh), because);
        batch.Materials.Select(m => m.Id.Value).Should().Equal(IdsOf(expected, Kind.Material), because);
        batch.Models.Select(m => m.Id.Value).Should().Equal(IdsOf(expected, Kind.Model), because);
        batch.Deforms.Should().HaveCount(batch.Meshes.Count, because);
        // The safety of the order, read from the queue itself: what a handed-over resource names has left the queue
        // with it or before it.
        foreach ((MaterialId id, MaterialDesc desc) in batch.Materials)
        foreach (TextureId texture in (TextureId[])[desc.BaseColorMap, desc.NormalMap, desc.MetallicRoughnessMap])
            queue
                .IsQueued(texture)
                .Should()
                .BeFalse($"{because}, and material {id.Value} names texture {texture.Value}");
        foreach ((ModelId id, ModelDesc desc) in batch.Models)
        foreach (ModelPart part in desc.Parts)
        {
            queue.IsQueued(part.Mesh).Should().BeFalse($"{because}, and model {id.Value} names mesh {part.Mesh.Value}");
            queue
                .IsQueued(part.Material)
                .Should()
                .BeFalse($"{because}, and model {id.Value} names material {part.Material.Value}");
        }
    }

    private static IEnumerable<int> IdsOf(List<Entry> entries, Kind kind) =>
        entries.Where(entry => entry.Kind == kind).Select(entry => entry.Id);

    /// <summary>Every id that the queue made, one past them and None: queued exactly when the model says so.</summary>
    private static void CheckQueued(UploadQueue queue, Model model, int step)
    {
        queue.Waiting.Should().Be(model.Added.Count - model.Taken, "after step {0}", step);
        // The rigid meshes of the model take one range each and deform not.
        List<Entry> waiting = [.. model.Added.Skip(model.Taken)];
        queue
            .WaitingGeometry()
            .Should()
            .Be(
                new QueuedGeometry(
                    VertexSlots: waiting.Sum(entry => entry.VertexSlots),
                    Indices: waiting.Sum(entry => entry.Indices),
                    DeformVertices: 0
                ),
                "after step {0}",
                step
            );
        foreach (Kind kind in Enum.GetValues<Kind>())
        {
            for (int id = 0; id <= model.Count(kind); id++)
                IsQueued(queue, kind, id)
                    .Should()
                    .Be(model.IsQueued(kind, id), "{0} {1} after step {2}", kind, id, step);
            IsQueued(queue, kind, -1).Should().BeFalse("None is never queued");
        }
    }

    private static bool IsQueued(UploadQueue queue, Kind kind, int id) =>
        kind switch
        {
            Kind.Texture => queue.IsQueued(id < 0 ? TextureId.None : new TextureId(id)),
            Kind.Mesh => queue.IsQueued(id < 0 ? MeshId.None : new MeshId(id)),
            Kind.Material => queue.IsQueued(id < 0 ? MaterialId.None : new MaterialId(id)),
            Kind.Model => queue.IsQueued(id < 0 ? ModelId.None : new ModelId(id)),
        };
}
