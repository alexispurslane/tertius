using System.Numerics;

namespace Tertius.Rendering.Tests;

public sealed partial class ProbeLevelRenderTests
{
    /// <summary>
    /// The room with one opening, dumped after its first frame (issue #291). The tracer of tools/pathtrace sends paths
    /// from the ceiling's points that <see cref="ExactCeilingRadiance"/> sums over, and the light of their first surfaces
    /// is the glow that the opening shows, within 3 standard errors of the trace's mean: #242's exact answer with the plain
    /// cosine. The later surfaces of the white room add their own light, which the exact answer leaves out.
    /// </summary>
    [Fact]
    public void TheTraceOfTheDumpedRoomGivesTheCeilingTheGlowThatTheOpeningShows()
    {
        (double firstSurface, double error) = TraceTheCeiling(field: 2, errorField: 4);
        double exact = ExactCeilingRadiance(Cosine);
        exact.Should().BeGreaterThan(0.01, "the glow reaches the ceiling through the opening");
        firstSurface
            .Should()
            .BeApproximately(
                exact,
                3 * error,
                $"the trace's first surfaces give {firstSurface:F4} ± {error:F4} where the glow gives {exact:F4}"
            );
    }

    /// <summary>
    /// The same trace of the room's ceiling. The tracer's field 13 weighs the light of each path's first surface by the
    /// cosine's bands 0 to 2 in place of the cosine, and it gives the glow that the opening shows to a probe's harmonics,
    /// within 3 standard errors of field 14: #242's exact answer with <see cref="BandLimitedCosine"/>. Issue #248 compares
    /// the engine's harmonics with this field.
    /// </summary>
    [Fact]
    public void TheTracesBandLimitedFieldGivesTheCeilingTheGlowThatTheHarmonicsCanHold()
    {
        (double bandLimited, double error) = TraceTheCeiling(field: 13, errorField: 14);
        double exact = ExactCeilingRadiance(BandLimitedCosine);
        bandLimited
            .Should()
            .BeApproximately(
                exact,
                3 * error,
                $"the trace's band-limited first surfaces give {bandLimited:F4} ± {error:F4} where the glow gives {exact:F4}"
            );
    }

    /// <summary>
    /// Dumps the room with one opening, seen from below its ceiling, and traces 25 points of the ceiling's patch in the
    /// tracer's mode <c>irr</c>. Returns the mean over the points of the output's <paramref name="field"/> and the
    /// standard error of that mean from <paramref name="errorField"/>.
    /// </summary>
    private (double Mean, double Error) TraceTheCeiling(int field, int errorField)
    {
        string root = Directory.CreateTempSubdirectory("tertius-dump-").FullName;
        try
        {
            Vector3 eye = CeilingPoint with { Y = RoomLow.Y + 0.1f };
            WithRenderer(renderer =>
            {
                renderer.SceneDump = new SceneDump(root: root, frames: [0]);
                RenderSnapshot scene = RoomWithAnOpening(renderer);
                LookUp(scene: scene, at: eye);
                renderer.Render(scene, 1f);
                return 0;
            });
            float height = CeilingPoint.Y - eye.Y;
            float halfWidth = height * MathF.Tan(Gpu.Fov / 2) * Patch / (Height / 2f);
            var rays = new List<double>();
            for (int i = -2; i <= 2; i++)
            for (int j = -2; j <= 2; j++)
            {
                Vector3 toward = CeilingPoint + new Vector3(i * halfWidth / 2, 0, j * halfWidth / 2) - eye;
                rays.AddRange([0, 0, 0, toward.X, toward.Y, toward.Z]);
            }
            double[] trace = PathTracer.RunDoubles(
                dump: SceneDump.FolderOf(root: root, renderer: 0, frame: 0),
                mode: "irr",
                input: [.. rays],
                samples: 65536
            );
            const int fields = 16;
            int points = rays.Count / 6;
            double mean = 0,
                variance = 0;
            for (int p = 0; p < points; p++)
            {
                mean += trace[p * fields + field] / points;
                variance += trace[p * fields + errorField] * trace[p * fields + errorField] / (points * points);
            }
            return (mean, Math.Sqrt(variance));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
