using System.Globalization;

namespace Tertius.Rendering;

/// <summary>RESEARCH #197, never for merge: the prototypes' switches (research_197.glsl).</summary>
internal static class Research197
{
    public static readonly uint Read = uint.TryParse(
        s: Environment.GetEnvironmentVariable("TERTIUS_RESEARCH_READ"),
        style: NumberStyles.Integer,
        provider: CultureInfo.InvariantCulture,
        result: out uint mode
    )
        ? mode
        : 0;

    private static readonly float[] Values =
    [
        .. (Environment.GetEnvironmentVariable("TERTIUS_RESEARCH_P") ?? "")
            .Split(separator: ';', options: StringSplitOptions.RemoveEmptyEntries)
            .Select(v => float.Parse(s: v, provider: CultureInfo.InvariantCulture)),
    ];

    public static uint P(int index) =>
        BitConverter.SingleToUInt32Bits(index < Values.Length ? Values[index] : 0f);
}
