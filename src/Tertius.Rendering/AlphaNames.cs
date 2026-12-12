namespace Tertius.Rendering;

internal sealed class AlphaNames
{
    private readonly List<string> names = [];

    internal float Add(string? name)
    {
        string n = name ?? "";
        if (!names.Contains(n))
        {
            names.Add(n);
            Console.Error.WriteLine($"alpha {names.Count - 1} = {n}");
        }
        return names.IndexOf(n);
    }
}
