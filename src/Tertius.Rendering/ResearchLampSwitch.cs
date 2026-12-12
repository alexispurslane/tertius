using System.Globalization;
using System.Numerics;

namespace Tertius.Rendering;

/// <summary>
/// RESEARCH (issue #223): a lamp switch for the side-by-side videos, which no game state makes. TERTIUS_LAMP_SWITCH =
/// "from-to" turns the selected lights off for the renders from to to − 1, counted from 0 over every call of
/// <see cref="VulkanRenderer.Render"/>. TERTIUS_LAMP_SELECT = "x:lo:hi", "y:lo:hi" or "z:lo:hi" selects the local lights
/// whose place relative to the camera lies in that range on that axis, in the camera's frame. Without it, every light of
/// reach under 10^6 m is selected. A light that is off keeps its entity and shines with power 0, so its panel's glow stays
/// drawn and sends no bounce, as before the switch.
/// RESEARCH (issue #219): TERTIUS_SUN = "off" turns the sun off in every render: each point light of reach 10^6 m or more
/// shines with power 0. The Earth and the hull then send no light, so the orbit cabin is lit by its lamps alone.
/// </summary>
internal static class ResearchLampSwitch
{
    private const float SunReach = 1e6f;

    private static readonly bool SunOff = Environment.GetEnvironmentVariable("TERTIUS_SUN") == "off";

    private static readonly (int From, int To)? Range = ParseRange(
        Environment.GetEnvironmentVariable("TERTIUS_LAMP_SWITCH")
    );

    private static readonly (int Axis, float Low, float High)? Selection = ParseSelection(
        Environment.GetEnvironmentVariable("TERTIUS_LAMP_SELECT")
    );

    private static int renders;

    /// <summary>Counts one render and turns the selected lights of <paramref name="snapshot"/> off if it falls in the range.</summary>
    public static void Apply(RenderSnapshot snapshot)
    {
        if (SunOff)
        {
            for (int i = 0; i < snapshot.Lights.Count; i++)
                if (snapshot.Lights[i] is PointRenderLight point && IsSun(point.Position, point.Radius))
                    snapshot.Lights[i] = point with { Power = 0 };
        }

        int render = renders++;
        if (Range is not { } range || render < range.From || render >= range.To)
            return;
        Vector3 eye = snapshot.Camera.Position;
        for (int i = 0; i < snapshot.Lights.Count; i++)
            snapshot.Lights[i] = snapshot.Lights[i] switch
            {
                PointRenderLight point => Selected(point.Position - eye, point.Radius)
                    ? point with
                    {
                        Power = 0,
                    }
                    : point,
                SpotRenderLight spot => Selected(spot.Position - eye, 0) ? spot with { Power = 0 } : spot,
                TubeRenderLight tube => Selected(tube.Position - eye, 0) ? tube with { Power = 0 } : tube,
                RectRenderLight rect => Selected(rect.Position - eye, 0) ? rect with { Power = 0 } : rect,
                null => snapshot.Lights[i],
            };
    }

    private static bool IsSun(Vector3 place, float radius) => radius >= SunReach || place.Length() >= SunReach;

    private static bool Selected(Vector3 place, float radius)
    {
        if (IsSun(place, radius))
            return false;
        if (Selection is not { } s)
            return true;
        float value = s.Axis switch
        {
            0 => place.X,
            1 => place.Y,
            _ => place.Z,
        };
        return value >= s.Low && value <= s.High;
    }

    private static (int From, int To)? ParseRange(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        string[] parts = text.Split('-');
        return (int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
    }

    private static (int Axis, float Low, float High)? ParseSelection(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        string[] parts = text.Split(':');
        int axis = parts[0] switch
        {
            "x" => 0,
            "y" => 1,
            "z" => 2,
            _ => throw new InvalidOperationException($"TERTIUS_LAMP_SELECT: no axis {parts[0]}"),
        };
        return (
            axis,
            float.Parse(parts[1], CultureInfo.InvariantCulture),
            float.Parse(parts[2], CultureInfo.InvariantCulture)
        );
    }
}
