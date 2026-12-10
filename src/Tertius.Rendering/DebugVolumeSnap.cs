using System.Globalization;

namespace Tertius.Rendering;

/// <summary>
/// How far the camera's place at which each grid of the light volume snaps moves, in fractions of the grid's cell,
/// finest grid first: a debug switch of #75 (LightVolumePass.GridOrigin). The snap moves toward the camera frame's
/// negative axes, so a camera that walks toward -x, -y or -z keeps a grid's old placement that much longer, and one that
/// walks the other way takes the new placement that much sooner. Two placements of a grid are both legal while the
/// camera stands at a snap, so a walk with the switch against
/// a walk without it shows what the grid's placement alone changes in the picture. The grid that stands off its usual
/// place lacks the outermost layer's last part of the share's ramp on one side, so the walks also differ by that tail:
/// it grows with how far past the snap the camera stands.
/// </summary>
internal static class DebugVolumeSnap
{
    private const int Grids = LightVolumePass.Levels;

    /// <summary>
    /// The moves that TERTIUS_DEBUG_VOLUME_SNAP selects: unset and empty move no snap; otherwise up to three fractions of
    /// a cell, each at least 0 and below 1, separated by ';', finest grid first. A grid without a value does not move.
    /// </summary>
    /// <exception cref="ArgumentException">The variable holds another value.</exception>
    public static float[] Selected()
    {
        string? value = Environment.GetEnvironmentVariable("TERTIUS_DEBUG_VOLUME_SNAP");
        float[] moves = new float[Grids];
        if (string.IsNullOrEmpty(value))
            return moves;
        string[] parts = value.Split(';');
        if (parts.Length > Grids)
            throw Refused(value);
        for (int grid = 0; grid < parts.Length; grid++)
        {
            if (
                !float.TryParse(
                    s: parts[grid],
                    style: NumberStyles.Float,
                    provider: CultureInfo.InvariantCulture,
                    result: out float move
                ) || move is not (>= 0 and < 1)
            )
                throw Refused(value);
            moves[grid] = move;
        }
        return moves;
    }

    private static ArgumentException Refused(string value) =>
        new(
            $"Unknown TERTIUS_DEBUG_VOLUME_SNAP value '{value}': use up to three fractions of a cell from 0 to below 1, "
                + "separated by ';', finest grid first."
        );
}
