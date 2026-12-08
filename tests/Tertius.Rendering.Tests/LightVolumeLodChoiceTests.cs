using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The level of detail that the light volume's capture reads for a mesh on one grid level: the coarsest level whose
/// error, times the instance's largest scale axis, is at most <see cref="LightVolumePass.LodErrorShare"/> of the grid
/// level's column width, a quarter of its cell, on every grid level but the finest, which reads the full mesh. No GPU
/// needed.
/// </summary>
public sealed class LightVolumeLodChoiceTests
{
    /// <summary>A mesh of 100 triangles from index 30, with three levels after it.</summary>
    private static readonly MeshInfo Mesh = new(
        FirstIndex: 30,
        IndexCount: 300,
        VertexOffset: 0,
        VertexCount: 100,
        Radius: 1,
        Deform: null,
        Closed: true
    )
    {
        Lods = new LodRange[]
        {
            // Half the limit of a cell of 0.25 m, 0.9 of the limit of a cell of 0.5 m, and the limit of a cell of 1 m.
            new(FirstIndex: 330, IndexCount: 150, Error: Limit(0.25f) * 0.5f),
            new(FirstIndex: 480, IndexCount: 75, Error: Limit(0.5f) * 0.9f),
            new(FirstIndex: 555, IndexCount: 36, Error: Limit(1f)),
        },
    };

    [Theory]
    [InlineData(0.0625f, 0)]
    [InlineData(0.25f, 1)]
    [InlineData(0.5f, 2)]
    [InlineData(1f, 3)]
    [InlineData(4f, 3)]
    public void TheCaptureReadsTheCoarsestLevelWithinTheLimitOfItsGridLevel(float cellWidth, int level) =>
        LightVolumePass
            .CapturedLevelOf(mesh: Mesh, scale: Vector3.One, gridLevel: 1, cellWidth: cellWidth)
            .Should()
            .Be(level);

    [Fact]
    public void TheInstancesLargestScaleAxisScalesEachLevelsError() =>
        LightVolumePass
            .CapturedLevelOf(mesh: Mesh, scale: new(1f, -3f, 0.5f), gridLevel: 2, cellWidth: 1f)
            .Should()
            .Be(1, "three times the second level's error passes the limit of a cell of 1 m, and the first's fits");

    [Fact]
    public void AMeshWithoutLevelsIsReadInFullDetail() =>
        LightVolumePass
            .CapturedLevelOf(mesh: Mesh with { Lods = default }, scale: Vector3.One, gridLevel: 2, cellWidth: 4f)
            .Should()
            .Be(0);

    // The bins depend on the triangulation as well as the surface, so a level within its error can still change which
    // bins a finest-grid cell keeps, and the reader then opens or closes whole corners near the camera
    // (LightVolumePlanesTests.TheFinestGridKeepsTheFullMeshsPlanesAndOnlyTheCoarserGridsReadItsLevels).
    [Theory]
    [InlineData(0.25f)]
    [InlineData(4f)]
    public void TheFinestGridReadsTheFullMeshEvenWhenALevelFitsItsLimit(float cellWidth) =>
        LightVolumePass
            .CapturedLevelOf(mesh: Mesh, scale: Vector3.One, gridLevel: 0, cellWidth: cellWidth)
            .Should()
            .Be(0);

    [Theory]
    [InlineData(0, 30u, 300u)]
    [InlineData(1, 330u, 150u)]
    [InlineData(3, 555u, 36u)]
    public void LevelZeroIsTheMeshItselfAndLevelKItsKthCoarserLevel(int level, uint firstIndex, uint indexCount) =>
        Mesh.RangeOf(level).Should().Be((firstIndex, indexCount));

    private static float Limit(float cellWidth) => LightVolumePass.LodErrorShare * cellWidth / 4;
}
