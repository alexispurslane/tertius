using System.Numerics;

namespace Tertius.Rendering;

/// <summary>
/// One window of a frame after interpolation (ARCHITECTURE.md, "Window lights"): a flat convex quad, camera-relative, in
/// world axes, whose light is what lies behind it. Its corners go counterclockwise seen from its front, the side that
/// faces the room it lights.
/// </summary>
/// <param name="Entity">The entity that carries the window, its pane. It names the window from frame to frame.</param>
/// <param name="Corner0">The first corner, in m.</param>
/// <param name="Corner1">The second corner, counterclockwise from the first seen from the front.</param>
/// <param name="Corner2">The third corner.</param>
/// <param name="Corner3">The fourth corner.</param>
/// <param name="Front">The unit normal of the quad's plane toward the room.</param>
internal readonly record struct PreparedWindow(
    Entity Entity,
    Vector3 Corner0,
    Vector3 Corner1,
    Vector3 Corner2,
    Vector3 Corner3,
    Vector3 Front
);
