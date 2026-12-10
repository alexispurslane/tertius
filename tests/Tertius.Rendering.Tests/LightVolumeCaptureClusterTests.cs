using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The capture's clusters (volume_capture.comp, #146): a mesh's triangles in runs of <see cref="MeshClusters.Triangles"/>,
/// one capture workgroup each, with the box of their corners. A job of the capture takes only the runs of clusters whose
/// boxes reach its level's grid, so a large mesh around the camera dispatches only its triangles near the grid. No GPU
/// needed.
/// </summary>
public sealed class LightVolumeCaptureClusterTests
{
    private static readonly Vector4 Row0 = new(x: 1, y: 0, z: 0, w: 0);
    private static readonly Vector4 Row1 = new(x: 0, y: 1, z: 0, w: 0);
    private static readonly Vector4 Row2 = new(x: 0, y: 0, z: 1, w: 0);

    // A strip of triangles along x: triangle t has the corners (t, 0, 0), (t + 1, 0, 0) and (t, 1, 0.5), so cluster c
    // holds x from 64 c to 64 c + 64.
    private static (GpuVertex[] Vertices, uint[] Indices) Strip(int triangles)
    {
        var vertices = new GpuVertex[3 * triangles];
        uint[] indices = new uint[3 * triangles];
        for (int t = 0; t < triangles; t++)
        {
            vertices[3 * t].Position = new(t, 0, 0);
            vertices[3 * t + 1].Position = new(t + 1, 0, 0);
            vertices[3 * t + 2].Position = new(t, 1, 0.5f);
            for (int k = 0; k < 3; k++)
                indices[3 * t + k] = (uint)(3 * t + k);
        }

        return (vertices, indices);
    }

    private static ClusterBox Box(float low, float high) => new(new(low, 0, 0), new(high, 1, 1));

    [Fact]
    public void EachClusterOfSixtyFourTrianglesHoldsTheBoxOfItsCorners()
    {
        (GpuVertex[] vertices, uint[] indices) = Strip(130);

        ClusterBox[] clusters = MeshClusters.Of(vertices, indices);

        clusters.Should().HaveCount(3, "130 triangles fill two clusters of 64 and start a third");
        clusters[1].Should().Be(new ClusterBox(new(64, 0, 0), new(128, 1, 0.5f)));
        clusters[2]
            .Should()
            .Be(new ClusterBox(new(128, 0, 0), new(130, 1, 0.5f)), "the last cluster holds 2 triangles");
    }

    [Fact]
    public void AClusterBoxHoldsTheCornersThatItsIndicesName()
    {
        // The indices reach a far vertex that no other triangle uses, so the box follows the indices, not the order of
        // the vertices.
        (GpuVertex[] vertices, uint[] indices) = Strip(2);
        vertices[5].Position = new(-7, 3, 9);

        MeshClusters.Of(vertices, indices).Should().Equal(new ClusterBox(new(-7, 0, 0), new(2, 3, 9)));
    }

    [Fact]
    public void AMeshWithoutATriangleHasNoBox()
    {
        MeshClusters.Enclosing([]).Should().BeNull();
    }

    [Fact]
    public void TheRunsSkipTheClustersOutsideTheBox()
    {
        ClusterBox[] clusters = [Box(0, 1), Box(5, 6), Box(7, 8), Box(1, 2), Box(2, 3)];
        Vector3 low = new(-1, -1, -1);
        Vector3 high = new(3, 2, 2);

        (int First, int End) first = LightVolumePass.NextReachingRun(
            clusters: clusters,
            row0: Row0,
            row1: Row1,
            row2: Row2,
            low: low,
            high: high,
            from: 0
        );
        (int First, int End) second = LightVolumePass.NextReachingRun(
            clusters: clusters,
            row0: Row0,
            row1: Row1,
            row2: Row2,
            low: low,
            high: high,
            from: first.End
        );
        (int First, int End) none = LightVolumePass.NextReachingRun(
            clusters: clusters,
            row0: Row0,
            row1: Row1,
            row2: Row2,
            low: low,
            high: high,
            from: second.End
        );

        first.Should().Be((0, 1));
        second.Should().Be((3, 5), "two clusters in a row inside the box make one run");
        none.Should().Be((5, 5), "no cluster is left");
    }

    [Fact]
    public void AClusterThatTouchesTheBoxIsKept()
    {
        ClusterBox[] clusters = [Box(3, 4)];

        LightVolumePass
            .NextReachingRun(
                clusters: clusters,
                row0: Row0,
                row1: Row1,
                row2: Row2,
                low: new(-1, -1, -1),
                high: new(3, 2, 2),
                from: 0
            )
            .Should()
            .Be((0, 1), "a cluster whose face lies on the box's face may hold a triangle on it");
    }

    [Fact]
    public void AClusterThatTouchesTheBoxsLowFaceIsKept()
    {
        ClusterBox[] clusters = [Box(-2, -1)];

        LightVolumePass
            .NextReachingRun(
                clusters: clusters,
                row0: Row0,
                row1: Row1,
                row2: Row2,
                low: new(-1, -1, -1),
                high: new(3, 2, 2),
                from: 0
            )
            .Should()
            .Be((0, 1), "a cluster whose high face lies on the box's low face may hold a triangle on it");
    }

    [Fact]
    public void TheRowsMoveAndTurnTheClusterBeforeTheTest()
    {
        // The rows turn x into z and move the mesh 10 m along x, so the cluster at x from 0 to 1 lies at x from 10 to 11
        // and z from 0 to 1.
        ClusterBox[] clusters = [Box(0, 1)];
        Vector4 row0 = new(x: 0, y: 0, z: 1, w: 10);
        Vector4 row1 = new(x: 0, y: 1, z: 0, w: 0);
        Vector4 row2 = new(x: 1, y: 0, z: 0, w: 0);

        LightVolumePass
            .NextReachingRun(
                clusters: clusters,
                row0: row0,
                row1: row1,
                row2: row2,
                low: new(9, -1, 0.5f),
                high: new(12, 2, 0.6f),
                from: 0
            )
            .Should()
            .Be((0, 1));
        LightVolumePass
            .NextReachingRun(
                clusters: clusters,
                row0: Row0,
                row1: Row1,
                row2: Row2,
                low: new(9, -1, 0.5f),
                high: new(12, 2, 0.6f),
                from: 0
            )
            .Should()
            .Be((1, 1), "the unmoved cluster lies 8 m short of the box");
    }

    // A level of detail is an index list of its own, so a capture job that reads it takes the runs of its own clusters.
    // The full mesh's boxes cover other triangles: a run of them can start past the level's last triangle.
    [Fact]
    public void EachLevelOfDetailHasTheClusterBoxesOfItsOwnTriangles()
    {
        var staged = StagedMesh.Of(Primitives.Sphere(1f, segments: 96, rings: 48));

        staged.Lods.Should().NotBeEmpty("a dense sphere gets levels");
        staged.LodClusters.Length.Should().Be(staged.Lods.Length);
        for (int level = 0; level < staged.Lods.Length; level++)
            staged
                .LodClusters[level]
                .Should()
                .Equal(
                    MeshClusters.Of(staged.Vertices, staged.Lods[level].Indices),
                    $"level {level + 1} has its own boxes"
                );
    }

    [Fact]
    public void ALevelGivesTheCaptureItsOwnClustersAndADeformedCopyGivesNone()
    {
        ClusterBox[] full = [Box(low: 0, high: 1)];
        ClusterBox[] coarse = [Box(low: 2, high: 3)];
        var mesh = new MeshInfo(
            FirstIndex: 0,
            IndexCount: 192,
            VertexOffset: 0,
            VertexCount: 100,
            Radius: 1,
            Deform: null,
            Closed: true,
            Clusters: full
        )
        {
            Lods = new LodRange[] { new(FirstIndex: 192, IndexCount: 96, Error: 0.01f, Clusters: coarse) },
        };

        mesh.ClustersOf(0).Should().BeSameAs(full);
        mesh.ClustersOf(1).Should().BeSameAs(coarse);
        (mesh with { Clusters = null })
            .ClustersOf(1)
            .Should()
            .BeNull("a deformed copy's vertices move with its pose, so no level's boxes hold them");
    }
}
