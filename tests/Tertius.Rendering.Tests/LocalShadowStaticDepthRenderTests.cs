using System.Numerics;
using System.Runtime.InteropServices;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The static depth of a tile on the GPU (#254): a tile that starts from its static depth and draws its moving casters
/// over it holds the same depth, bit for bit, as a tile that draws every caster from nothing. The reference is a fresh
/// renderer that draws only the last frame of each sequence.
/// </summary>
public sealed partial class LocalShadowRenderTests
{
    private const uint DoorEntity = 8;
    private const uint WalkerEntity = 9;

    /// <summary>
    /// The frames of each sequence, and how many static depths its last frame draws: a sequence that keeps the static
    /// depth shows that the depth comes from the static copy and the moving draw.
    /// </summary>
    public static TheoryData<string, int> StaticDepthSequences =>
        new()
        {
            { "walker", 0 },
            { "door opens", 1 },
            { "door stops", 0 },
            { "still caster removed", 1 },
            { "caster added", 0 },
            { "light moves", 1 },
            { "cone widens", 1 },
            { "light comes back on another layer", 2 },
            { "hand-off keeps places", 0 },
            { "hand-off turns axes", 1 },
        };

    [Theory]
    [MemberData(nameof(StaticDepthSequences))]
    public void ATileOverItsStaticDepthHoldsWhatADrawFromNothingHoldsBitForBit(string sequence, int staticDraws)
    {
        VulkanRenderer renderer = Renderer();
        VulkanRenderer fresh = Renderer();
        try
        {
            var kit = Kit.Create(renderer);
            RenderSnapshot[] frames = StaticDepthFrames(kit, sequence);
            foreach (RenderSnapshot frame in frames)
                renderer.Render(frame, 1f);
            RenderStats stats = renderer.LastFrameStats;

            var freshKit = Kit.Create(fresh);
            fresh.Render(StaticDepthFrames(freshKit, sequence)[^1], 1f);

            stats
                .ShadowTilesDrawn.Should()
                .BeGreaterThan(0, "the last frame of every sequence moves a caster or the light");
            stats.StaticShadowTilesDrawn.Should().Be(staticDraws);
            for (int layer = 0; layer < fresh.LastFrameStats.ShadowTilesInUse; layer++)
            {
                uint[] kept = Bits(renderer.ReadShadowTile(layer));
                uint[] drawn = Bits(fresh.ReadShadowTile(layer));
                kept.Where((bits, texel) => bits != drawn[texel])
                    .Count()
                    .Should()
                    .Be(0, "layer {0} after the sequence {1} holds what a draw from nothing holds", layer, sequence);
                drawn.Distinct().Count().Should().BeGreaterThan(1, "layer {0} sees some caster", layer);
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(fresh);
            Gpu.DisposeAndAssertClean(renderer);
        }

        static uint[] Bits(float[] depth) => MemoryMarshal.Cast<float, uint>(depth).ToArray();
    }

    /// <summary>
    /// The frames of <paramref name="sequence"/> under the spot light of <see cref="SpotOverABox"/>: a box and a door that
    /// stay, and a walker that takes a step of 0.3 m along +X in every frame from the second on.
    /// </summary>
    private static RenderSnapshot[] StaticDepthFrames(Kit kit, string sequence)
    {
        var quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
        var open = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f);
        SpotRenderLight spot = ShadowingSpot(position: SpotPlace, direction: -Vector3.UnitY);
        SpotRenderLight other = ShadowingSpot(position: SpotPlace, direction: -Vector3.UnitY, entity: SecondLampEntity);
        return sequence switch
        {
            "walker" => [Scene(steps: 0), Scene(steps: 1), Scene(steps: 2)],
            "door opens" => [Scene(steps: 0), Scene(steps: 1), Scene(steps: 2, door: open)],
            "door stops" =>
            [
                Scene(steps: 0),
                Scene(steps: 1),
                Scene(steps: 2, door: open),
                Scene(steps: 3, door: open),
            ],
            "still caster removed" => [Scene(steps: 0), Scene(steps: 1), Scene(steps: 2, withDoor: false)],
            "caster added" => [Scene(steps: 0, withDoor: false), Scene(steps: 1, withDoor: false), Scene(steps: 2)],
            "light moves" =>
            [
                Scene(steps: 0),
                Scene(steps: 1),
                Scene(steps: 2, lights: [spot with { Position = SpotPlace + new Vector3(0.3f, 0, 0) }]),
            ],
            "cone widens" =>
            [
                Scene(steps: 0),
                Scene(steps: 1),
                Scene(steps: 2, lights: [spot with { OuterConeAngle = 0.62f }]),
            ],
            // The second light takes the first one's layer while it is away, then the first comes back on layer 1.
            "light comes back on another layer" =>
            [
                Scene(steps: 0),
                Scene(steps: 1),
                Scene(steps: 1, lights: [other]),
                Scene(steps: 2, lights: [other, spot]),
            ],
            // Every place moves by the same exact offset, as a hand-off of the camera into a frame of the same axes.
            "hand-off keeps places" => [Scene(steps: 0), Scene(steps: 1), Scene(steps: 2, shift: new(0.5f, 0.25f, -1))],
            // Everything turns a quarter about +Y with the camera, as a hand-off into turned axes.
            "hand-off turns axes" => [Scene(steps: 0), Scene(steps: 1), Scene(steps: 2, turn: quarter)],
            _ => throw new ArgumentOutOfRangeException(nameof(sequence), sequence, null),
        };

        RenderSnapshot Scene(
            int steps,
            Quaternion? door = null,
            bool withDoor = true,
            SpotRenderLight[]? lights = null,
            Vector3 shift = default,
            Quaternion? turn = null
        )
        {
            Quaternion axes = turn ?? Quaternion.Identity;
            Vector3 Place(Vector3 point) => Vector3.Transform(point + shift, axes);
            RenderSnapshot snapshot = Dark(camera: axes);
            snapshot.Instances.Add(kit.Floor(center: Place(new(0, -2, -7)), halfSize: 8));
            snapshot.Instances.Add(kit.Caster(center: Place(new(-1, -1.5f, -7)), size: new(0.5f), rotation: axes));
            if (withDoor)
                snapshot.Instances.Add(
                    kit.Caster(
                        center: Place(new(1, -1.5f, -7)),
                        size: new(0.2f, 1, 0.8f),
                        entity: DoorEntity,
                        rotation: axes * (door ?? Quaternion.Identity)
                    )
                );
            snapshot.Instances.Add(
                kit.Caster(
                    center: Place(new(-0.5f + 0.3f * steps, -1.2f, -6.5f)),
                    size: new(0.3f, 0.8f, 0.3f),
                    entity: WalkerEntity,
                    rotation: axes
                )
            );
            foreach (SpotRenderLight light in lights ?? [spot])
                snapshot.Lights.Add(
                    light with
                    {
                        Position = Place(light.Position),
                        PreviousPosition = Place(light.Position),
                        Direction = Vector3.Transform(light.Direction, axes),
                        PreviousDirection = Vector3.Transform(light.Direction, axes),
                    }
                );
            return snapshot;
        }
    }
}
