using System.Numerics;

namespace Tertius.Simulation;

/// <summary>
/// A point light that an entity carries: a sphere that sends its power the same in every direction, in SI units
/// (https://github.com/alexispurslane/tertius/wiki/local-light-shadows, "Light data"). It sits at the entity's pose composed with <see cref="Offset"/>.
/// </summary>
/// <param name="Offset">The light's pose relative to the entity. A zeroed rotation, as in a defaulted pose, counts as the identity.</param>
/// <param name="Color">Linear RGB that scales the power per channel.</param>
/// <param name="Power">The radiant power that leaves the light, in W. A light of 0 or less adds no light.</param>
/// <param name="Radius">The radius of the emitting sphere, in m, 0 or more.</param>
/// <param name="CastsShadow">Whether the light casts shadows, within the renderer's budgets.</param>
public readonly record struct PointLightData(Pose Offset, Vector3 Color, float Power, float Radius, bool CastsShadow)
{
    /// <summary>
    /// The radiance that a sphere of <see cref="Radius"/> sends from its surface when it emits <see cref="Power"/> evenly:
    /// Color · Power / (4π² Radius²), in W/(m²·sr). A scene gives a star's sphere this emission.
    /// </summary>
    public Vector3 SurfaceRadiance => Color * (float)(Power / (4 * Math.PI * Math.PI * (double)Radius * Radius));
}

/// <summary>
/// A spot light that an entity carries: a sphere that sends its power through a cone along the local -Z axis of its pose,
/// which is the entity's pose composed with <see cref="Offset"/>, in SI units (https://github.com/alexispurslane/tertius/wiki/local-light-shadows, "Light
/// data").
/// </summary>
/// <param name="Offset">The light's pose relative to the entity. A zeroed rotation, as in a defaulted pose, counts as the identity.</param>
/// <param name="Color">Linear RGB that scales the power per channel.</param>
/// <param name="Power">The radiant power that leaves the light through its outer cone, in W. A light of 0 or less adds no light.</param>
/// <param name="Radius">The radius of the emitting sphere, in m, 0 or more.</param>
/// <param name="CastsShadow">Whether the light casts shadows, within the renderer's budgets.</param>
/// <param name="InnerConeAngle">Half-angle of the full-intensity cone, in radians.</param>
/// <param name="OuterConeAngle">Half-angle of the outer cone, in radians. The light fades to zero between the two angles.</param>
public readonly record struct SpotLightData(
    Pose Offset,
    Vector3 Color,
    float Power,
    float Radius,
    bool CastsShadow,
    float InnerConeAngle,
    float OuterConeAngle
);

/// <summary>
/// A tube light that an entity carries: a capsule, a segment of <see cref="Length"/> along the local Y axis of its pose
/// with a sphere of <see cref="Radius"/> around every point, whose surface sends its power the same in every direction,
/// in SI units (ARCHITECTURE.md, "Tube lights"). Its pose is the entity's pose composed with <see cref="Offset"/>, and
/// the segment's middle stands at it.
/// </summary>
/// <param name="Offset">The light's pose relative to the entity. A zeroed rotation, as in a defaulted pose, counts as the identity.</param>
/// <param name="Color">Linear RGB that scales the power per channel.</param>
/// <param name="Power">The radiant power that leaves the light, in W. A light of 0 or less adds no light.</param>
/// <param name="Radius">The radius of the capsule, in m, 0 or more.</param>
/// <param name="Length">The length of the segment between the centers of the capsule's two ends, in m, 0 or more.</param>
/// <param name="CastsShadow">Whether the light casts shadows from the segment's middle, within the renderer's budgets.</param>
public readonly record struct TubeLightData(
    Pose Offset,
    Vector3 Color,
    float Power,
    float Radius,
    float Length,
    bool CastsShadow
)
{
    /// <summary>
    /// The radiance that the capsule sends from its surface of area 2π Radius (Length + 2 Radius) when it emits
    /// <see cref="Power"/> evenly: Color · Power / (π · area), in W/(m²·sr). A tube of length 0 is the sphere of
    /// <see cref="PointLightData.SurfaceRadiance"/>. A scene gives the glowing body that holds the light this emission.
    /// </summary>
    public Vector3 SurfaceRadiance =>
        Color * (float)(Power / (2 * Math.PI * Math.PI * (double)Radius * ((double)Length + 2.0 * Radius)));
}

/// <summary>
/// A rectangle light that an entity carries: a one-sided face in the local XY plane of the entity's pose composed with
/// <see cref="Offset"/>, which shines toward local +Z (ARCHITECTURE.md, "Rectangle lights").
/// </summary>
/// <param name="Offset">The light's pose relative to the entity. A zeroed rotation, as in a defaulted pose, counts as the identity.</param>
/// <param name="Color">Linear RGB that scales the power per channel.</param>
/// <param name="Power">The radiant power that leaves the front face, in W. A light of 0 or less adds no light.</param>
/// <param name="Width">The rectangle's side along local X, in m, above 0.</param>
/// <param name="Height">The rectangle's side along local Y, in m, above 0.</param>
/// <param name="CastsShadow">Whether the light casts shadows from the rectangle's center, within the renderer's budgets.</param>
public readonly record struct RectLightData(
    Pose Offset,
    Vector3 Color,
    float Power,
    float Width,
    float Height,
    bool CastsShadow
)
{
    /// <summary>
    /// The radiance that the front face of area Width · Height sends when it emits <see cref="Power"/> evenly:
    /// Color · Power / (π · Width · Height), in W/(m²·sr). A scene gives the glowing panel that holds the light this
    /// emission.
    /// </summary>
    public Vector3 SurfaceRadiance => Color * (float)(Power / (Math.PI * (double)Width * Height));
}

/// <summary>
/// A window that an entity carries: an opening whose light is what lies behind it (ARCHITECTURE.md, "Window lights"). It is
/// a flat convex quad in the local XY plane of the entity's pose composed with <see cref="Offset"/>, and its front, local
/// +Z, faces the room that it lights. The renderer measures the light that reaches the quad from behind, in each
/// direction, and gives it to the surfaces in front of it, with their shadows. The entity's own mesh is the window's pane:
/// a ray from the front that meets it counts no light there, because the window's light holds what lies beyond it, as a
/// lamp's panel holds its light. The quad belongs in the outer face of the opening, so that the whole depth of the opening
/// lies in front of it: the renderer finds the shadows in front of a window exactly, and those behind it only on average.
/// </summary>
/// <param name="Offset">The window's pose relative to the entity. A zeroed rotation, as in a defaulted pose, counts as the identity.</param>
/// <param name="Corner0">The first corner of the quad in the local XY plane, in m.</param>
/// <param name="Corner1">The second corner, counterclockwise from the first seen from the front.</param>
/// <param name="Corner2">The third corner.</param>
/// <param name="Corner3">The fourth corner.</param>
public readonly record struct WindowLightData(
    Pose Offset,
    Vector2 Corner0,
    Vector2 Corner1,
    Vector2 Corner2,
    Vector2 Corner3
)
{
    /// <summary>A rectangular window of <paramref name="width"/> along local X by <paramref name="height"/> along local Y, centered on its pose.</summary>
    public static WindowLightData Rectangle(Pose offset, float width, float height) =>
        new(
            Offset: offset,
            Corner0: new(-width / 2, -height / 2),
            Corner1: new(width / 2, -height / 2),
            Corner2: new(width / 2, height / 2),
            Corner3: new(-width / 2, height / 2)
        );
}

/// <summary>
/// The dynamic light that an entity carries: a <see cref="PointLightData"/>, a <see cref="SpotLightData"/>, a
/// <see cref="TubeLightData"/>, a <see cref="RectLightData"/> or a <see cref="WindowLightData"/>. The default
/// value holds no light, so an entity whose <see cref="RenderData.Light"/> is the default carries none and puts nothing in
/// the render snapshot. To switch a light off and on again, keep the light value and write the default over it.
/// </summary>
/// <remarks>
/// This is a generated union (https://github.com/alexispurslane/tertius/wiki/union-tooling) of <see cref="PointLightData"/>,
/// <see cref="SpotLightData"/>, <see cref="TubeLightData"/>, <see cref="RectLightData"/> and <see cref="WindowLightData"/>.
/// Equality needs the same case and the same fields, and counts a NaN as equal to a NaN, as
/// <see cref="Vector3.Equals(Vector3)"/> does.
/// </remarks>
[GeneratedUnion(
    typeof(PointLightData),
    typeof(SpotLightData),
    typeof(TubeLightData),
    typeof(RectLightData),
    typeof(WindowLightData)
)]
public readonly partial struct LightData;
