namespace Tertius.Rendering;

/// <summary>The renderer draws no map this frame.</summary>
internal readonly record struct WithoutMap;

/// <summary>
/// The faces that this frame draws of each served map, root first, and the latest irradiance reading of each, null before
/// its first (https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame, "Which faces a frame draws"). Both hold M entries, one per served
/// map.
/// </summary>
internal readonly record struct WithMap(
    ReadOnlyMemory<FaceMask> Faces,
    ReadOnlyMemory<IrradianceReading?> Irradiance,
    FaceMask DiffuseFaces = FaceMask.None
);

/// <summary>
/// What the batcher prepares for the map this frame (https://github.com/alexispurslane/tertius/wiki/environment-map, "Which faces a frame draws"). Its
/// zero value is <see cref="WithoutMap"/>. This is a generated union (https://github.com/alexispurslane/tertius/wiki/union-tooling).
/// </summary>
[GeneratedUnion(typeof(WithoutMap), typeof(WithMap), ZeroCase = typeof(WithoutMap))]
internal readonly partial struct EnvironmentDraw;

/// <summary>The hemisphere of the snapshot is the ambient light.</summary>
internal readonly record struct HemisphereAmbient(AmbientLight Light);

/// <summary>
/// The maps are the ambient light; the CPU knows the irradiance of each served map, root first, from its latest reading,
/// null before its first.
/// </summary>
internal readonly record struct MapAmbient(ReadOnlyMemory<IrradianceReading?> Irradiance);

/// <summary>
/// The ambient light of a frame as the CPU knows it (https://github.com/alexispurslane/tertius/wiki/environment-map, "Impostors"). This is a generated
/// union (https://github.com/alexispurslane/tertius/wiki/union-tooling).
/// </summary>
[GeneratedUnion(typeof(HemisphereAmbient), typeof(MapAmbient))]
internal readonly partial struct AmbientSource;

/// <summary>
/// One face of a map that this frame draws, with its axes in world axes, <see cref="CubeFaces.Basis(CubeFace, System.Numerics.Quaternion)"/>
/// of the map's axes, and its opaque commands per depth range: the solid runs and the cutout runs of each.
/// </summary>
internal readonly record struct EnvironmentFaceDraw(
    int Map,
    CubeFace Face,
    FaceBasis Basis,
    SidedRuns Far,
    SidedRuns Middle,
    SidedRuns Near,
    bool Diffuse = false
)
{
    /// <summary>The commands of depth range <paramref name="range"/>, indexed by <see cref="DepthRanges"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="range"/> is not a depth range.</exception>
    public SidedRuns this[int range] =>
        range switch
        {
            DepthRanges.Far => Far,
            DepthRanges.Middle => Middle,
            DepthRanges.Near => Near,
            _ => throw new ArgumentOutOfRangeException(nameof(range), range, "A depth range is 0, 1 or 2."),
        };
}
