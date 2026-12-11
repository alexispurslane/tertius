using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The guide of issue #243 in the room with one opening. Nothing in the scene marks the opening: it is a gap between four
/// pieces of a wall, and the glow outside is an emissive floor. So what the guide knows, it learned from the rays.
/// </summary>
public sealed partial class ProbeLevelRenderTests
{
    /// <summary>
    /// After the probes settle, the cache cells of the ceiling above the camera aim their guide at the opening: the
    /// guide's mean direction lies within 15° of the direction from the cell to the opening's center, and its mean
    /// resultant length, which grows as the light comes from a narrower cone, is over a half. Only the cells that hold a
    /// probe learn: the probes stand about 0.4 m apart here, and the cells are 0.125 m wide.
    /// </summary>
    [Fact]
    public void UnderAnOpeningTheCeilingsGuideLearnsTheOpeningsDirectionFromTheRaysAlone()
    {
        Vector3 eye = CeilingPoint with { Y = RoomLow.Y + 0.1f };
        (Vector3 Place, Vector4 Guide)[] guides = WithRenderer(renderer =>
        {
            renderer.ScreenProbeCacheBounces = false;
            RenderSnapshot scene = RoomWithAnOpening(renderer);
            LookUp(scene: scene, at: eye);
            PatchMeans(renderer: renderer, scene: scene, settle: 60, frames: 1);
            return renderer.ReadScreenProbeCacheGuides();
        });
        (Vector3 Place, Vector4 Guide)[] ceiling =
        [
            .. guides.Where(g =>
            {
                Vector3 place = g.Place + eye;
                return g.Guide.W > 0
                    && MathF.Abs(place.Y - RoomHigh.Y) < 0.05f
                    && MathF.Abs(place.X - CeilingPoint.X) < 0.5f
                    && MathF.Abs(place.Z - CeilingPoint.Z) < 0.5f;
            }),
        ];
        ceiling.Should().NotBeEmpty("the probes on the ceiling above the camera teach the guides of their cells");
        foreach ((Vector3 place, Vector4 guide) in ceiling)
        {
            Vector3 mean = new(guide.X, guide.Y, guide.Z);
            Vector3 toOpening = Vector3.Normalize(OpeningCenter - (place + eye));
            float length = mean.Length();
            length.Should().BeGreaterThan(0.5f, $"the guide of the cell at {place + eye} has learned a narrow cone");
            float degrees = MathF.Acos(Math.Clamp(Vector3.Dot(mean / length, toOpening), -1, 1)) * 180 / MathF.PI;
            degrees.Should().BeLessThan(15, $"the guide of the cell at {place + eye} points at the opening");
        }
    }

    /// <summary>
    /// The same ceiling under the opening, read in each frame. Half of the rays aim where the guide learned the light,
    /// so more of them pass the opening, and the patch's light changes less from frame to frame than with plain rays.
    /// </summary>
    [Fact]
    public void UnderAnOpeningGuidedRaysQuietTheFlickerOfTheCeiling()
    {
        double guided = CeilingFlicker(reach: 2, guiding: true);
        double plain = CeilingFlicker(reach: 2, guiding: false);
        guided
            .Should()
            .BeLessThan(
                0.7 * plain,
                $"the patch's light changes by {guided:P1} with guided rays and {plain:P1} with plain rays"
            );
    }

    /// <summary>
    /// Guided and plain rays bring the ceiling one level: the balance heuristic weighs every ray by the density of both
    /// kinds, so the mean does not depend on where the guide aims.
    /// </summary>
    [Fact]
    public void UnderAnOpeningGuidedRaysGiveTheCeilingTheLevelOfPlainRays()
    {
        double guided = CeilingUnderTheOpening(steering: true, guiding: true);
        double plain = CeilingUnderTheOpening(steering: false, guiding: false);
        (guided / plain)
            .Should()
            .BeApproximately(1, 0.02, $"guided rays read {guided:F4} and plain rays {plain:F4}");
    }

    /// <summary>
    /// The opening closes after the guide has learned it. With no other light in the room, the ceiling must go dark: its
    /// light falls under 2% of the open level within <see cref="FramesToDarken"/> frames and stays there. A guide that
    /// still aims at the closed opening wastes rays, but the weights keep the mean right, so no light lasts.
    /// </summary>
    [Fact]
    public void WhenTheOpeningClosesTheCeilingDarkensWithinAFewFramesAndStaysDark()
    {
        double[] after = WithRenderer<double[]>(renderer =>
        {
            renderer.ScreenProbeCacheBounces = false;
            RenderSnapshot scene = RoomWithAnOpening(renderer);
            LookUp(scene: scene, at: CeilingPoint with { Y = RoomLow.Y + 0.1f });
            double open = PatchMeans(renderer: renderer, scene: scene, settle: 60, frames: 20).Average();
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: white,
                    min: new(RoomHigh.X, OpeningCenter.Y - OpeningHalfY, OpeningCenter.Z - OpeningHalfZ),
                    max: new(RoomHigh.X + Wall, OpeningCenter.Y + OpeningHalfY, OpeningCenter.Z + OpeningHalfZ),
                    entity: 100
                )
            );
            return [.. PatchMeans(renderer: renderer, scene: scene, settle: 0, frames: 60).Select(m => m / open)];
        });
        int dark = Array.FindIndex(after, share => share < 0.02);
        dark.Should().BeInRange(0, FramesToDarken, $"the ceiling fell to {after.Min():P2} of its open level at the least");
        after.AsSpan(dark).ToArray().Max().Should().BeLessThan(0.02, "no light of the closed opening lasts");
    }

    /// <summary>The most frames that the ceiling may take to go dark after the opening closes.</summary>
    private const int FramesToDarken = 20;
}
