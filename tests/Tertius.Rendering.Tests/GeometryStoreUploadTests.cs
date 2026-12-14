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

    [Fact]
    public void ALoadInTwoBatchesGrowsTheBuffersOnceForTheMeshesThatStillWait()
    {
        // Given the first batch of a staged load (#359), a box, while a sphere larger than the first buffers still waits
        using var plumbing = new RecordingPlumbing();
        using var store = new GeometryStore(plumbing.Device, plumbing.Allocator);
        using var deforms = new DeformStore(plumbing.Device, plumbing.Allocator, maxBytes: 1 << 20);
        using var staging = new StagingArena(plumbing.Device, plumbing.Allocator, "upload");
        var sphere = StagedMesh.Of(Primitives.Sphere(1f, segments: 512, rings: 256));
        store.Upload(
            commandBuffer: plumbing.Commands,
            pending: [(new MeshId(0), StagedMesh.Of(Primitives.Box(Vector3.One)))],
            deforms: [null],
            deformStore: deforms,
            staging: staging,
            barriers: plumbing.Barriers,
            releases: plumbing.Releases,
            frame: 0,
            waiting: new(VertexSlots: sphere.Vertices.Length, Indices: sphere.Data.Indices.Length, DeformVertices: 0)
        );
        int retired = plumbing.Releases.Count;

        // When the second batch brings the sphere
        store.Upload(
            commandBuffer: plumbing.Commands,
            pending: [(new MeshId(1), sphere)],
            deforms: [null],
            deformStore: deforms,
            staging: staging,
            barriers: plumbing.Barriers,
            releases: plumbing.Releases,
            frame: 0
        );

        // Then the sphere fits in the buffers that the first batch made, so no buffer is replaced
        plumbing.Releases.Count.Should().Be(retired, "the first batch grew the buffers for the waiting sphere too");
    }

    [Fact]
    public void ALoadGrowsTheDeformRegionInTheSameReplacementAsTheStaticVertices()
    {
        // Given a deforming cylinder uploaded before, and a batch with a second cylinder and a sphere that outgrows the
        // first static buffers, while deforming meshes still wait (#388). The need of one copy each lies one vertex past
        // a power of two, so a reservation that left out any of the three copies would round below it.
        using var plumbing = new RecordingPlumbing();
        using var store = new GeometryStore(plumbing.Device, plumbing.Allocator);
        using var deforms = new DeformStore(plumbing.Device, plumbing.Allocator, maxBytes: 1 << 20);
        using var staging = new StagingArena(plumbing.Device, plumbing.Allocator, "upload");
        var cylinder = StagedMesh.Of(Primitives.TwistingBendingCylinder(radius: 0.2f, length: 2));
        var sphere = StagedMesh.Of(Primitives.Sphere(1f, segments: 512, rings: 256));
        store.Upload(
            commandBuffer: plumbing.Commands,
            pending: [(new MeshId(0), cylinder)],
            deforms: [MeshDeform.Pack(cylinder)],
            deformStore: deforms,
            staging: staging,
            barriers: plumbing.Barriers,
            releases: plumbing.Releases,
            frame: 0,
            reserveDeformCopies: true
        );
        long waitingDeformVertices = 2_048 + 1 - 2 * cylinder.Vertices.Length;
        store.Upload(
            commandBuffer: plumbing.Commands,
            pending: [(new MeshId(1), cylinder), (new MeshId(2), sphere)],
            deforms: [MeshDeform.Pack(cylinder), null],
            deformStore: deforms,
            staging: staging,
            barriers: plumbing.Barriers,
            releases: plumbing.Releases,
            frame: 0,
            waiting: new(VertexSlots: 0, Indices: 0, DeformVertices: waitingDeformVertices),
            reserveDeformCopies: true
        );
        int retired = plumbing.Releases.Count;

        // When the first drawn frame poses one copy of each deforming mesh
        store.ReserveDeformed(
            vertices: 2 * cylinder.Vertices.Length + (int)waitingDeformVertices,
            kept: null,
            commandBuffer: plumbing.Commands,
            barriers: plumbing.Barriers,
            releases: plumbing.Releases,
            frame: 0
        );

        // Then the region fits in the vertex buffer that the batch made, so that buffer is not replaced again
        plumbing
            .Releases.Count.Should()
            .Be(retired, "the batch's growth held one copy of every deforming mesh, uploaded, in it or waiting");
    }

    // The map's box takes the mesh's box (SceneBatcher.EncloseInMap), so a box of fewer triangles would cut the room.
    [Fact]
    public void AnUploadedMeshsBoxHoldsAllOfItsTriangles()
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

        MeshBox box = store.Meshes[0].Box!.Value;
        Vector3.Distance(box.Min, new(-2)).Should().BeLessThan(1e-5f, $"{box.Min} is the sphere's low corner");
        Vector3.Distance(box.Max, new(2)).Should().BeLessThan(1e-5f, $"{box.Max} is the sphere's high corner");
    }

    // The sphere comes in a second upload, after a box, so its indices follow those already in the buffer.
    [Fact]
    public void AnUploadedMeshsIndicesFollowThoseAlreadyInTheBuffer()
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
        uploaded.IndexCount.Should().Be((uint)sphere.Data.Indices.Length);
        uint first = uploaded.FirstIndex + uploaded.IndexCount;
        store.Meshes[2].FirstIndex.Should().Be(first, "the next mesh starts after the sphere's indices");
        store.IndexCount.Should().Be(first + (ulong)box.Data.Indices.Length);
    }
}
