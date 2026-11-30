using System.Collections.Concurrent;

namespace Tertius.Simulation;

/// <summary>
/// RESEARCH #74, never for merge: TERTIUS_OWNER_DEPTH = 1 gives an entity attached to a frame's owner the chain depth of
/// the frame that its chain root owns, so that the shuttle's art takes the cabin's map (bug #86). The snapshot builder logs
/// each entity whose depth the switch changes.
/// </summary>
public static class OwnerDepthResearch
{
    /// <summary>Whether the switch is on.</summary>
    public static readonly bool On = Environment.GetEnvironmentVariable("TERTIUS_OWNER_DEPTH") == "1";

    /// <summary>Each (entity, depth without the switch, depth with it) that a build changed since the last clear.</summary>
    public static ConcurrentDictionary<(Entity Entity, int Old, int New), byte> Changes { get; } = new();
}
