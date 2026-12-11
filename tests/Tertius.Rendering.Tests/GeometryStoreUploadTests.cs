using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The mesh records that an upload of <see cref="GeometryStore"/> adds. A validating headless device; the recorded
/// commands are never submitted.
/// </summary>
public sealed class GeometryStoreUploadTests
{
    [Fact]
    public void AnUploadedMeshsRecordSaysWhetherTheMeshIsClosed()
    {
        using var plumbing = new RecordingPlumbing();
        using var store = new GeometryStore(plumbing.Device, plumbing.Allocator);
        using var deforms = new DeformStore(plumbing.Device, plumbing.Allocator, maxBytes: 1 << 20);
        using var staging = new StagingArena(plumbing.Device, plumbing.Allocator, "upload");

        store.Upload(
            commandBuffer: plumbing.Commands,
            pending:
            [
                (new MeshId(0), StagedMesh.Of(Primitives.Box(Vector3.One))),
                (new MeshId(1), StagedMesh.Of(Primitives.Plane(1))),
            ],
            deforms: [null, null],
            deformStore: deforms,
            staging: staging,
            barriers: plumbing.Barriers,
            releases: plumbing.Releases,
            frame: 0
        );

        store.Meshes.ToArray().Select(mesh => mesh.Closed).Should().Equal(true, false);
    }

    // The map's box takes the mesh's box (SceneBatcher.EncloseInMap), so a box of fewer triangles would cut the room.
    [Fact]
    public void AnUploadedMeshsBoxHoldsAllOfItsClusters()
    {
        using var plumbing = new RecordingPlumbing();
        using var store = new GeometryStore(plumbing.Device, plumbing.Allocator);
        using var deforms = new DeformStore(plumbing.Device, plumbing.Allocator, maxBytes: 1 << 20);
        using var staging = new StagingArena(plumbing.Device, plumbing.Allocator, "upload");
        var sphere = StagedMesh.Of(Primitives.Sphere(2f, segments: 48, rings: 24));

        store.Upload(
            commandBuffer: plumbing.Commands,
            pending: [(new MeshId(0), sphere)],
            deforms: [null],
            deformStore: deforms,
            staging: staging,
            barriers: plumbing.Barriers,
            releases: plumbing.Releases,
            frame: 0
        );

        sphere.Clusters.Length.Should().BeGreaterThan(1);
        ClusterBox box = store.Meshes[0].Box!.Value;
        Vector3.Distance(box.Min, new(-2)).Should().BeLessThan(1e-5f, $"{box.Min} is the sphere's low corner");
        Vector3.Distance(box.Max, new(2)).Should().BeLessThan(1e-5f, $"{box.Max} is the sphere's high corner");
    }

    // The sphere comes in a second upload, after a box, so its indices and its levels follow those already in the buffer.
    [Fact]
    public void AnUploadedMeshsLevelsFollowItsFullDetailIndicesInOrder()
    {
        using var plumbing = new RecordingPlumbing();
        using var store = new GeometryStore(plumbing.Device, plumbing.Allocator);
        using var deforms = new DeformStore(plumbing.Device, plumbing.Allocator, maxBytes: 1 << 20);
        using var staging = new StagingArena(plumbing.Device, plumbing.Allocator, "upload");
        var sphere = StagedMesh.Of(Primitives.Sphere(1f, segments: 48, rings: 24));
        var box = StagedMesh.Of(Primitives.Box(Vector3.One));
        void Upload(int frame, params (MeshId Id, StagedMesh Mesh)[] batch) =>
            store.Upload(
                commandBuffer: plumbing.Commands,
                pending: [.. batch],
                deforms: [.. batch.Select(_ => (PackedDeform?)null)],
                deformStore: deforms,
                staging: staging,
                barriers: plumbing.Barriers,
                releases: plumbing.Releases,
                frame: frame
            );

        Upload(0, (new MeshId(0), box));
        Upload(1, (new MeshId(1), sphere), (new MeshId(2), box));

        MeshInfo uploaded = store.Meshes[1];
        uploaded.FirstIndex.Should().Be((uint)box.Data.Indices.Length);
        sphere.Lods.Should().NotBeEmpty();
        uint first = uploaded.FirstIndex + uploaded.IndexCount;
        var expected = new List<LodRange>();
        for (int level = 0; level < sphere.Lods.Length; level++)
        {
            MeshLod lod = sphere.Lods[level];
            expected.Add(
                new(
                    FirstIndex: first,
                    IndexCount: (uint)lod.Indices.Length,
                    Error: lod.Error,
                    Clusters: sphere.LodClusters[level]
                )
            );
            first += (uint)lod.Indices.Length;
        }

        uploaded.Lods.ToArray().Should().Equal(expected);
        store.Meshes[2].FirstIndex.Should().Be(first, "the next mesh starts after the last level");
        store.IndexCount.Should().Be(first + (ulong)box.Data.Indices.Length);
    }
}
