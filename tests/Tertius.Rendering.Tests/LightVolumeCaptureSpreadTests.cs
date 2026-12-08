using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The capture's spread of a cluster's columns (volume_capture.comp, #162). A cluster of large triangles can reach
/// thousands of sub-voxel columns, and one workgroup walks them 64 at a time. So a job gives each cluster one workgroup
/// per 64 columns of the largest face of the cluster's placed box inside the job's box, at most
/// <see cref="LightVolumePass.MostWorkgroupsPerCluster"/>, and the cluster's workgroups share its columns. No GPU needed.
/// </summary>
public sealed class LightVolumeCaptureSpreadTests
{
    private static readonly Vector4 Row0 = new(x: 1, y: 0, z: 0, w: 0);
    private static readonly Vector4 Row1 = new(x: 0, y: 1, z: 0, w: 0);
    private static readonly Vector4 Row2 = new(x: 0, y: 0, z: 1, w: 0);

    // A job's box far larger than every cluster below.
    private static readonly Vector3 Low = new(-100);
    private static readonly Vector3 High = new(100);

    // The level of 1 m cells, whose sub-voxel columns are 0.25 m wide.
    private const float Width = 1;

    private static uint WorkgroupsOf(ClusterBox cluster, Vector3 low, Vector3 high) =>
        LightVolumePass.WorkgroupsOfCluster(
            cluster: cluster,
            row0: Row0,
            row1: Row1,
            row2: Row2,
            low: low,
            high: high,
            width: Width
        );

    [Fact]
    public void AFloorTakesOneWorkgroupPerSixtyFourColumnsOfItsLargestFace()
    {
        // From 0.1 m to 9.9 m the floor touches the columns 0 to 39 along x and z: 1,600 columns, 25 workgroups.
        var floor = new ClusterBox(new(0.1f, 0.1f, 0.1f), new(9.9f, 0.1f, 9.9f));

        WorkgroupsOf(floor, Low, High).Should().Be(25);
    }

    [Fact]
    public void ASmallClusterTakesOneWorkgroup()
    {
        var pebble = new ClusterBox(new(0.1f), new(0.4f));

        WorkgroupsOf(pebble, Low, High).Should().Be(1);
    }

    [Fact]
    public void SixtyFourColumnsTakeOneWorkgroupAndSixtyFiveTakeTwo()
    {
        // 8 × 8 columns, then 9 × 8.
        var eight = new ClusterBox(new(0.1f, 0.1f, 0.1f), new(1.9f, 0.1f, 1.9f));
        var nine = new ClusterBox(new(0.1f, 0.1f, 0.1f), new(2.1f, 0.1f, 1.9f));

        WorkgroupsOf(eight, Low, High).Should().Be(1);
        WorkgroupsOf(nine, Low, High).Should().Be(2);
    }

    [Fact]
    public void AClusterWiderThanTheCapTakesTheMostWorkgroups()
    {
        // 80 × 80 columns would take 100 workgroups.
        var field = new ClusterBox(new(0.1f, 0.1f, 0.1f), new(19.9f, 0.1f, 19.9f));

        WorkgroupsOf(field, Low, High).Should().Be(LightVolumePass.MostWorkgroupsPerCluster);
    }

    [Fact]
    public void OnlyThePartOfTheClusterInsideTheJobsBoxCounts()
    {
        // The floor runs to 19.9 m along x, and the job's box stops at 9.9 m: 40 × 40 columns.
        var floor = new ClusterBox(new(0.1f, 0.1f, 0.1f), new(19.9f, 0.1f, 9.9f));

        WorkgroupsOf(floor, Low, new Vector3(9.9f, 100, 100)).Should().Be(25);
    }

    [Fact]
    public void TheLowSideOfTheJobsBoxCutsTheCluster()
    {
        // The floor runs from -10 m, and the job's box starts at 5.1 m: the columns 20 to 39 along x, 40 along z, 800
        // columns, 13 workgroups.
        var floor = new ClusterBox(new(-10, 0.1f, 0.1f), new(9.9f, 0.1f, 9.9f));

        WorkgroupsOf(floor, new Vector3(5.1f, -100, -100), High).Should().Be(13);
    }

    [Fact]
    public void AClusterOutsideTheJobsBoxTakesOneWorkgroup()
    {
        // The cluster lies past the job's box along x and z.
        var far = new ClusterBox(new(20, 0.1f, 20), new(21, 0.1f, 21));

        WorkgroupsOf(far, Low, new Vector3(10, 100, 10)).Should().Be(1);
    }

    [Fact]
    public void TheFaceOfAWallAcrossZCounts()
    {
        // A wall in the plane z = 0.1, 40 columns wide along x and 40 high.
        var wall = new ClusterBox(new(0.1f, 0.1f, 0.1f), new(9.9f, 9.9f, 0.1f));

        WorkgroupsOf(wall, Low, High).Should().Be(25);
    }

    [Fact]
    public void TheLargestFaceOfAWallCounts()
    {
        // A wall in the plane x = 0.1, 40 columns high and 40 wide along z.
        var wall = new ClusterBox(new(0.1f, 0.1f, 0.1f), new(0.1f, 9.9f, 9.9f));

        WorkgroupsOf(wall, Low, High).Should().Be(25);
    }

    [Fact]
    public void TheRowsPlaceTheClustersBoxBeforeItCounts()
    {
        // A box 1 m wide in the mesh, scaled 9.8 times and moved by 0.1 m: the floor of the first test.
        var unit = new ClusterBox(new(0, 0, 0), new(1, 0, 1));
        var scale0 = new Vector4(x: 9.8f, y: 0, z: 0, w: 0.1f);
        var scale1 = new Vector4(x: 0, y: 1, z: 0, w: 0.1f);
        var scale2 = new Vector4(x: 0, y: 0, z: 9.8f, w: 0.1f);

        LightVolumePass
            .WorkgroupsOfCluster(
                cluster: unit,
                row0: scale0,
                row1: scale1,
                row2: scale2,
                low: Low,
                high: High,
                width: Width
            )
            .Should()
            .Be(25);
    }

    [Fact]
    public void AFinerLevelCountsItsNarrowerColumns()
    {
        // At 0.5 m cells the columns are 0.125 m wide: from 0.1 m to 1.6 m the floor touches the columns 0 to 12 along x
        // and z, 169 columns, 3 workgroups.
        var floor = new ClusterBox(new(0.1f, 0.1f, 0.1f), new(1.6f, 0.1f, 1.6f));

        LightVolumePass
            .WorkgroupsOfCluster(cluster: floor, row0: Row0, row1: Row1, row2: Row2, low: Low, high: High, width: 0.5f)
            .Should()
            .Be(3);
    }
}
