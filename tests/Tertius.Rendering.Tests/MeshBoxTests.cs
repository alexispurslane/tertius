using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The box of a mesh (#383): a box in axes of its own that holds every triangle corner of the mesh, as tight as the box in
/// the mesh's axes or tighter. A pane whose mesh holds its slant, as the shuttle's panes do, gets the box of the pane, not
/// the box in the mesh's axes around it, which holds the room before the pane.
/// </summary>
public sealed class MeshBoxTests
{
    private static MeshData Turned(MeshData mesh, Vector3 scale, Quaternion turn, Vector3 place) =>
        mesh with
        {
            Vertices =
            [
                .. mesh.Vertices.Select(v =>
                    v with
                    {
                        Position = Vector3.Transform(v.Position * scale, turn) + place,
                        Normal = Vector3.Transform(v.Normal, turn),
                    }
                ),
            ],
        };

    private static Quaternion RandomTurn(Random random) =>
        Quaternion.Normalize(
            new(x: (float)Gauss(random), y: (float)Gauss(random), z: (float)Gauss(random), w: (float)Gauss(random))
        );

    private static double Gauss(Random random) =>
        Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());

    private static Vector3 RandomScale(Random random) =>
        new(Extent(random), Extent(random), random.Next(3) == 0 ? 1e-4f : Extent(random));

    private static float Extent(Random random) => MathF.Exp((float)(random.NextDouble() * 5 - 3));

    /// <summary>A random mesh: a box, a plane, or a cloud of random triangles, each scaled, turned and moved.</summary>
    private static MeshData RandomMesh(Random random)
    {
        MeshData shape = random.Next(3) switch
        {
            0 => Primitives.Box(Vector3.One),
            1 => Primitives.Plane(1),
            _ => Cloud(random),
        };
        Quaternion turn = random.Next(4) == 0 ? Quaternion.Identity : RandomTurn(random);
        Vector3 place = new Vector3((float)Gauss(random), (float)Gauss(random), (float)Gauss(random)) * 3;
        return Turned(mesh: shape, scale: RandomScale(random), turn: turn, place: place);
    }

    private static MeshData Cloud(Random random)
    {
        int triangles = random.Next(1, 12);
        var vertices = new Vertex[triangles * 3];
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = new Vertex
            {
                Position = new((float)Gauss(random), (float)Gauss(random), (float)Gauss(random)),
                Normal = Vector3.UnitY,
                Tangent = new(x: 1, y: 0, z: 0, w: 1),
            };
        return new(vertices, [.. Enumerable.Range(0, vertices.Length).Select(i => (uint)i)]);
    }

    private static Vector3 InOwnAxes(MeshBox box, Vector3 point) =>
        Vector3.Transform(point, Quaternion.Conjugate(box.Turn));

    private static float Volume(Vector3 min, Vector3 max, float floor)
    {
        Vector3 size = max - min + new Vector3(floor);
        return size.X * size.Y * size.Z;
    }

    [Fact]
    public void APaneWhoseMeshHoldsItsSlantGetsTheBoxOfThePane()
    {
        var slant = Quaternion.Concatenate(
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.9f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.6f)
        );
        MeshData pane = Turned(
            mesh: Primitives.Plane(1),
            scale: new(1.5f, 1, 0.34f),
            turn: slant,
            place: new(0.5f, -0.25f, -0.2f)
        );

        MeshBox box = StagedMesh.Of(pane).Box!.Value;

        Vector3 half = (box.Max - box.Min) / 2;
        float[] sides = [half.X, half.Y, half.Z];
        Array.Sort(sides);
        sides[0].Should().BeLessThan(1e-4f, "the pane is flat");
        sides[1].Should().BeApproximately(0.34f, 1e-3f, "the pane's short half side");
        sides[2].Should().BeApproximately(1.5f, 1e-3f, "the pane's long half side");
        var normal = Vector3.Transform(Vector3.UnitY, slant);
        Vector3 thin = Array.IndexOf([half.X, half.Y, half.Z], sides[0]) switch
        {
            0 => Vector3.UnitX,
            1 => Vector3.UnitY,
            _ => Vector3.UnitZ,
        };
        MathF
            .Abs(Vector3.Dot(Vector3.Transform(thin, box.Turn), normal))
            .Should()
            .BeApproximately(1, 1e-4f, "the box's thin axis is the pane's normal");
    }

    [Fact]
    public void AMeshInItsOwnAxesKeepsTheBoxInThoseAxes()
    {
        MeshBox box = StagedMesh.Of(Primitives.Box(new(2, 1, 0.5f))).Box!.Value;

        box.Turn.Should().Be(Quaternion.Identity);
        box.Min.Should().Be(new Vector3(-2, -1, -0.5f));
        box.Max.Should().Be(new Vector3(2, 1, 0.5f));
    }

    [Fact]
    public void TheBoxHoldsEveryTriangleCorner()
    {
        var random = new Random(383);
        for (int i = 0; i < 3000; i++)
        {
            MeshData mesh = RandomMesh(random);
            MeshBox box = StagedMesh.Of(mesh).Box!.Value;
            float size = (box.Max - box.Min).Length();
            foreach (uint index in mesh.Indices)
            {
                Vector3 corner = InOwnAxes(box, mesh.Vertices[index].Position);
                Vector3
                    .Max(box.Min - corner, corner - box.Max)
                    .Should()
                    .Match<Vector3>(
                        v => v.X <= 1e-4f * size + 1e-6f && v.Y <= 1e-4f * size + 1e-6f && v.Z <= 1e-4f * size + 1e-6f,
                        "case {0}: corner {1} lies inside the box",
                        i,
                        index
                    );
            }
        }
    }

    [Fact]
    public void TheBoxIsNoBiggerThanTheBoxInTheMeshsAxes()
    {
        var random = new Random(261);
        for (int i = 0; i < 3000; i++)
        {
            MeshData mesh = RandomMesh(random);
            MeshBox box = StagedMesh.Of(mesh).Box!.Value;
            var min = new Vector3(float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity);
            foreach (uint index in mesh.Indices)
            {
                min = Vector3.Min(min, mesh.Vertices[index].Position);
                max = Vector3.Max(max, mesh.Vertices[index].Position);
            }
            const float floor = 1e-3f;
            Volume(box.Min, box.Max, floor)
                .Should()
                .BeLessThanOrEqualTo(Volume(min, max, floor) * 1.0001f, "case {0}", i);
            box.Turn.Length().Should().BeApproximately(1, 1e-5f, "case {0}: the turn is a rotation", i);
        }
    }

    [Fact]
    public void AFlatMeshTurnedAnyhowGetsABoxWithoutThickness()
    {
        var random = new Random(97);
        for (int i = 0; i < 2000; i++)
        {
            Quaternion turn = RandomTurn(random);
            var scale = new Vector3(Extent(random), 1, Extent(random));
            MeshData pane = Turned(mesh: Primitives.Plane(1), scale: scale, turn: turn, place: Vector3.Zero);
            MeshBox box = StagedMesh.Of(pane).Box!.Value;
            Vector3 size = box.Max - box.Min;
            float thinnest = MathF.Min(size.X, MathF.Min(size.Y, size.Z));
            thinnest.Should().BeLessThan(1e-3f * MathF.Max(scale.X, scale.Z), "case {0}: a flat mesh's box is flat", i);
        }
    }

    /// <summary>
    /// Scaling a turned box by any uniform, non-uniform or mirrored scale keeps every scaled triangle corner inside the
    /// returned box, including a mixed-sign mirror such as (-1, 1, 1) on a slanted pane (#383).
    /// </summary>
    [Fact]
    public void TheScaledBoxHoldsEveryScaledTriangleCorner()
    {
        MeshData slantedPane = Turned(
            mesh: Primitives.Plane(1),
            scale: new(1.2f, 1, 0.7f),
            turn: Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 4),
            place: new(0.3f, -0.2f, 0.5f)
        );
        AssertScaledContainsAllCorners(slantedPane, new(-1, 1, 1), label: "slanted pane mirrored in X");
        AssertScaledContainsAllCorners(slantedPane, new(1, -1, 1), label: "slanted pane mirrored in Y");
        AssertScaledContainsAllCorners(slantedPane, new(-2, -2, -2), label: "slanted pane inverted uniformly");

        var random = new Random(3837);
        for (int i = 0; i < 2000; i++)
        {
            MeshData mesh = RandomMesh(random);
            float u = Extent(random);
            Vector3 scale = (i % 5) switch
            {
                0 => new(u, u, u),
                1 => new(-u, -u, -u),
                2 => new(-u, u, u),
                3 => new(u, -u, -u),
                _ => new(
                    (random.Next(2) == 0 ? 1 : -1) * Extent(random),
                    (random.Next(2) == 0 ? 1 : -1) * Extent(random),
                    (random.Next(2) == 0 ? 1 : -1) * Extent(random)
                ),
            };
            AssertScaledContainsAllCorners(mesh, scale, label: $"case {i} scale {scale}");
        }
    }

    private static void AssertScaledContainsAllCorners(MeshData mesh, Vector3 scale, string label)
    {
        MeshBox box = StagedMesh.Of(mesh).Box!.Value;
        (Vector3 middle, Quaternion turn, Vector3 half) = box.Scaled(scale);
        var back = Quaternion.Conjugate(turn);
        float reach = half.Length();
        foreach (uint index in mesh.Indices)
        {
            Vector3 scaled = mesh.Vertices[index].Position * scale;
            var local = Vector3.Abs(Vector3.Transform(scaled - middle, back));
            Vector3 over = local - half;
            over.Should()
                .Match<Vector3>(
                    v => v.X <= 1e-4f * reach + 1e-5f && v.Y <= 1e-4f * reach + 1e-5f && v.Z <= 1e-4f * reach + 1e-5f,
                    "{0}: corner {1} lies inside the scaled box",
                    label,
                    index
                );
        }
    }
}
