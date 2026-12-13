using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Tertius.Rendering;

/// <summary>A spot light's tile looks along its cone.</summary>
internal readonly record struct ConeAim;

/// <summary>One of a point light's six tiles looks along a cube face.</summary>
internal readonly record struct FaceAim(CubeFace Face);

/// <summary>Where a tile looks. A generated union; its zero value is <see cref="ConeAim"/>.</summary>
[GeneratedUnion(typeof(ConeAim), typeof(FaceAim), ZeroCase = typeof(ConeAim))]
internal readonly partial struct TileAim;

/// <summary>One tile of a frame: its layer, the index of its light in PreparedScene.Lights, and its aim.</summary>
internal readonly record struct TileView(int Layer, int Light, TileAim Aim);

/// <summary>A run of casters of a frame's draws: CasterIndices[First] to CasterIndices[First + Count − 1].</summary>
internal readonly record struct CasterRun(int First, int Count);

/// <summary>
/// A tile view to draw this frame. When <paramref name="Static"/> names a run, the frame first draws those casters into the
/// layer's static depth. The layer then starts from its static depth and takes the <paramref name="Moving"/> casters over
/// it.
/// </summary>
internal readonly record struct TileDraw(int View, CasterRun? Static, CasterRun Moving);

/// <summary>
/// The CPU side of the local shadow atlas (https://github.com/alexispurslane/tertius/wiki/local-light-shadows, "The budget", "The cache"): which light holds
/// which layer, and what each layer holds, as of the last submitted frame. <see cref="Update"/> chooses a frame's layers
/// and draws; <see cref="Drew"/> keeps them once the frame is submitted. Each layer also keeps a static depth (#254): the
/// depth of only its still casters, those that stayed unchanged from their anchor through the last
/// <see cref="JoinFrames"/> frames that drew the layer. A stale layer starts from its static depth and draws its moving
/// casters over it. Depth testing keeps the nearest depth of each texel whatever the order of the draws, so the layer
/// holds what a draw of every caster from nothing holds, bit for bit. The static depth is drawn again when the set of
/// still casters differs from its casters, when one of them changed since it was drawn, or when the lens of the tile
/// changed. A cached layer stays within a quarter of a texel of both: of the frame that drew it and of its static depth.
/// Invariants, checked by AssertInvariants after Drew:
/// <list type="bullet">
/// <item>A layer belongs to at most one light.</item>
/// <item>A light holds 1 or 6 layers.</item>
/// <item>A layer's record names the entity of the light whose view holds it, and that light's tier in the last submitted frame.</item>
/// <item>No two views of a frame share a layer.</item>
/// <item>A layer without a view of the last submitted frame holds no record.</item>
/// <item>A record's casters' pose ranges follow one another in caster order from 0 and end at the end of its pose rows.</item>
/// <item>A layer holds a static record exactly when it holds a record, and both name the same light's entity.</item>
/// <item>The still casters of a layer's record are its static record's casters, in order, each anchored where the static
/// depth drew it.</item>
/// </list>
/// </summary>
internal sealed class ShadowTiles
{
    /// <summary>
    /// Texels kept free on every side of a tile's view, rounded up to whole texels: half a texel, the filter's reach
    /// (<see cref="ShadowBias.FilterClearanceTexels"/>) and the normal offset (<see cref="ShadowBias.TileNormalOffsetTexels"/>)
    /// stay inside the tile. 4 for today's bias model.
    /// </summary>
    public const int MarginTexels = (int)MarginReachTexels + ((int)MarginReachTexels < MarginReachTexels ? 1 : 0);

    private const float MarginReachTexels = 0.5f + ShadowBias.FilterClearanceTexels + ShadowBias.TileNormalOffsetTexels;
    public const float StaleTexels = 0.25f;

    /// <summary>
    /// How many frames that draw a layer in a row a caster must stay unchanged through to join the layer's static depth.
    /// A caster that changes only in some frames, such as one that follows a slower clock than the frames, stays out of
    /// it, so the static depth is not drawn again each time it holds still.
    /// </summary>
    public const int JoinFrames = 8;
    public const float WidestCone = MathF.PI / 3;

    /// <summary>
    /// How many times as strong as its light a holder, a light whose entity holds layers in <see cref="records"/>,
    /// ranks for tiles: a challenger, a light that holds none, takes the layers only with more than this many times the
    /// holder's rank irradiance in the holder's tier, or with exactly this many times when it comes first in the list,
    /// or from a higher tier than the holder reaches even at <see cref="HolderReachGrowth"/> times its reach
    /// (https://github.com/alexispurslane/tertius/wiki/local-light-shadows, settled fork 2). The margin spans tiers only inside the light list, and only
    /// inside the main view's tiers. A holder that the batcher drops from the list, because its own reach misses the
    /// view and no drawn face keeps it (SceneBatcher.Reaches), loses its layers at once, a holder that only a face
    /// keeps ranks at <see cref="MainViewTier.FaceOnly"/>, and a light that took its layers while only a face kept it
    /// ranks as a challenger once it is in the main view (<see cref="RanksAsHolder"/>). So today the margin spans a
    /// change of tier only for a spot lamp between <see cref="MainViewTier.AxisMissesView"/> and
    /// <see cref="MainViewTier.InView"/>, and a point lamp gets it inside its tier only. NOTE: if a scene shows a point
    /// lamp's shadows that pop at the view's edge, the known follow-up is design B of the fork in ter-4xw0: keep a
    /// holder in the light list while √<see cref="HolderMargin"/> times its reach meets the view.
    /// </summary>
    public const float HolderMargin = 2;

    /// <summary>The value of a layer of no light in <see cref="layerLights"/>.</summary>
    private const int NoLight = -1;

    /// <summary>
    /// How far float rounding of a caster's camera-relative pose can move it, as a share of its largest input: 8 × 2⁻²³
    /// (https://github.com/alexispurslane/tertius/wiki/local-light-shadows, "The cache").
    /// </summary>
    private const float RoundingShare = 8f / (1 << 23);

    /// <summary>
    /// How many times its reach a holder's tier is computed at: √<see cref="HolderMargin"/>, because the reach is
    /// √(peak intensity / cutoff irradiance) (<see cref="LightUnits.Reach"/>), so a light <see cref="HolderMargin"/> times as
    /// strong reaches √<see cref="HolderMargin"/> times as far.
    /// </summary>
    private static readonly float HolderReachGrowth = MathF.Sqrt(HolderMargin);

    /// <summary>What each layer holds, from the submitted frame that drew it, or null for a free layer.</summary>
    private readonly TileRecord?[] records;

    /// <summary>What each layer's static depth holds, from the submitted frame that drew it, or null for a free layer.</summary>
    private readonly TileRecord?[] staticRecords;

    /// <summary>Records of freed layers, kept so that a layer taken again allocates nothing.</summary>
    private readonly Stack<TileRecord> spareRecords = new();

    private readonly List<int> casterIndices = [];

    // The scratch of one Update: none of it outlives the call.
    private readonly List<Candidate> candidates = [];
    private readonly List<int> tileCounts = [];
    private readonly List<int> reachable = [];
    private readonly List<int> tileCasters = [];
    private readonly List<(int Mesh, int Caster)> meshOrder = [];
    private readonly List<int> stillCasters = [];
    private readonly List<int> movingCasters = [];
    private readonly List<int> stillness = [];
    private readonly List<CasterPlace> anchors = [];

    // The frame in flight: what the last Update chose, which Drew keeps once the frame is submitted, and the next Update
    // drops when no Drew came (https://github.com/alexispurslane/tertius/wiki/local-light-shadows, "The cache").

    /// <summary>The light of each layer in the frame in flight, an index into its lights, or <see cref="NoLight"/>.</summary>
    private readonly int[] layerLights;

    /// <summary>The records of the views that the frame in flight draws, by layer.</summary>
    private readonly List<(int Layer, TileRecord Record)> drawnRecords = [];

    /// <summary>The static records of the views whose static depth the frame in flight draws again, by layer.</summary>
    private readonly List<(int Layer, TileRecord Record)> drawnStaticRecords = [];

    /// <summary>The layer of each view of the frame in flight, its light's entity, and its light's tier.</summary>
    private readonly List<(int Layer, Entity LightEntity, MainViewTier Tier)> frameTiles = [];

    /// <summary>The layer of each view of the last submitted frame, its light's entity and tier, for AssertInvariants.</summary>
    private readonly List<(int Layer, Entity LightEntity, MainViewTier Tier)> drawnTiles = [];

    public ShadowTiles(int layers, int tileSize)
    {
        Contract.Requires(layers > 0 && tileSize > 2 * MarginTexels);
        Layers = layers;
        TileSize = tileSize;
        records = new TileRecord?[layers];
        staticRecords = new TileRecord?[layers];
        layerLights = new int[layers];
        Array.Fill(layerLights, NoLight);
    }

    public int Layers { get; }
    public int TileSize { get; }

    /// <summary>The casters of the frame's draws, as indices into its placed instances, in mesh order within each draw.</summary>
    public IReadOnlyList<int> CasterIndices => casterIndices;

    /// <summary>
    /// The choke point of a frame: ranks the near lights that cast shadows, gives the top ones layers within the budget,
    /// writes their AtlasTiles slots, fills <paramref name="views"/> in slot order, and adds a draw for each view whose
    /// record is stale, with its casters. It only reads the records and the layers' owners: <see cref="Drew"/> keeps the
    /// frame's.
    /// </summary>
    /// <param name="camera">The frame's camera, with which the batcher computed each light's tier.</param>
    /// <param name="placed">The frame's placed instances, whose casters are those that cast shadows, in the snapshot's order.</param>
    /// <param name="deformed">The frame meshes that the casters name, which tell a posed caster's static mesh and pose rows.</param>
    public void Update(
        Span<PreparedLight> lights,
        in CameraView camera,
        ReadOnlySpan<PreparedInstance> placed,
        DeformedMeshes deformed,
        List<TileView> views,
        List<TileDraw> draws
    )
    {
        views.Clear();
        draws.Clear();
        casterIndices.Clear();
        frameTiles.Clear();
        // A frame that was never submitted drew nothing, so its records go back unused.
        ReturnUnsubmitted(drawnRecords);
        ReturnUnsubmitted(drawnStaticRecords);
        Grant(lights: lights, camera: camera);
        Allot(lights);

        // The views follow the list, the snapshot's order, which every run shares.
        for (int light = 0; light < lights.Length; light++)
        {
            if (tileCounts[light] == 0)
                continue;
            lights[light].Shadow = new(new AtlasTiles(First: views.Count, Count: tileCounts[light]));
            CollectReachable(light: lights[light], placed: placed);
            AddViews(light: light, lights: lights, placed: placed, deformed: deformed, views: views, draws: draws);
        }
    }

    /// <summary>
    /// Keeps what the frame of the last <see cref="Update"/> chose, once that frame is submitted: the layers of its lights,
    /// the records of the views that it drew, and the tier of each light in the records of its layers. A layer of no
    /// light of the frame becomes free.
    /// </summary>
    public void Drew()
    {
        for (int layer = 0; layer < Layers; layer++)
        {
            if (layerLights[layer] != NoLight)
                continue;
            Free(layerRecords: records, layer: layer);
            Free(layerRecords: staticRecords, layer: layer);
        }

        KeepDrawn(layerRecords: records, drawn: drawnRecords);
        KeepDrawn(layerRecords: staticRecords, drawn: drawnStaticRecords);

        // Every view's layer now holds a record, a kept one or the one that the frame drew (AssertInvariants).
        foreach ((int layer, Entity _, MainViewTier tier) in frameTiles)
            if (records[layer] is { } kept)
                kept.Tier = tier;

        drawnTiles.Clear();
        drawnTiles.AddRange(frameTiles);
    }

    /// <summary>Gives the records of a frame that was never submitted back unused: it drew nothing.</summary>
    private void ReturnUnsubmitted(List<(int Layer, TileRecord Record)> drawn)
    {
        foreach ((int _, TileRecord record) in drawn)
            spareRecords.Push(record);
        drawn.Clear();
    }

    /// <summary>Frees the record of <paramref name="layer"/> in <paramref name="layerRecords"/>, if it holds one.</summary>
    private void Free(TileRecord?[] layerRecords, int layer)
    {
        if (layerRecords[layer] is not { } freed)
            return;
        spareRecords.Push(freed);
        layerRecords[layer] = null;
    }

    /// <summary>Puts the records that a submitted frame drew in their layers, in place of the ones they replace.</summary>
    private void KeepDrawn(TileRecord?[] layerRecords, List<(int Layer, TileRecord Record)> drawn)
    {
        foreach ((int layer, TileRecord record) in drawn)
        {
            if (layerRecords[layer] is { } replaced)
                spareRecords.Push(replaced);
            layerRecords[layer] = record;
        }

        drawn.Clear();
    }

    /// <summary>The near plane of every tile of <paramref name="light"/>, in m from it: max(radius, <see cref="DepthRanges.NearPlane"/>).</summary>
    internal static float NearPlane(in PreparedLight light) => MathF.Max(light.Radius, DepthRanges.NearPlane);

    /// <summary>The tiles that a near light takes: 1 for a spot light of outer half-angle up to WidestCone, else 6.</summary>
    internal static int TilesOf(in PreparedLight light) =>
        light.Spread switch
        {
            Cone { OuterAngle: <= WidestCone } => 1,
            // A rectangle light's shadow falls from its center into its whole front, which no one cone holds.
            Cone or EveryDirection or RectFace => CubeFaces.Count,
        };

    /// <summary>Camera-relative world space to the tile's clip space, row-vector form: reversed-Z, infinite far plane.</summary>
    /// <exception cref="ArgumentException">A cone aim for a point light or a spot light wider than WidestCone.</exception>
    internal static Matrix4x4 ViewProjection(in PreparedLight light, TileAim aim, int tileSize)
    {
        var frustum = TileFrustum.Of(light: light, aim: aim, tileSize: tileSize);
        LightBasis basis = frustum.Basis;
        // View space looks down −Z, along the tile's forward axis, as CubeFaces.View does.
        var view = new Matrix4x4(
            m11: basis.X.X,
            m12: basis.Y.X,
            m13: basis.Z.X,
            m14: 0,
            m21: basis.X.Y,
            m22: basis.Y.Y,
            m23: basis.Z.Y,
            m24: 0,
            m31: basis.X.Z,
            m32: basis.Y.Z,
            m33: basis.Z.Z,
            m34: 0,
            m41: 0,
            m42: 0,
            m43: 0,
            m44: 1
        );
        Matrix4x4 projection = DepthRanges.Projection(
            verticalFov: 2 * MathF.Atan(frustum.TanHalf),
            aspect: 1,
            near: frustum.Near,
            far: float.PositiveInfinity
        );
        return Matrix4x4.CreateTranslation(-light.Position) * view * projection;
    }

    /// <summary>The world size of one texel at 1 m from the light along the view axis: 2 tan(half-angle) / tileSize.</summary>
    /// <exception cref="ArgumentException">A cone aim for a point light or a spot light wider than WidestCone.</exception>
    internal static float TexelPerMeter(in PreparedLight light, TileAim aim, int tileSize) =>
        TileFrustum.Of(light: light, aim: aim, tileSize: tileSize).TexelPerMeter(tileSize);

    internal void AssertInvariants()
    {
        // One record per layer, so a layer belongs to at most one light by the form of the array.
        foreach (
            IGrouping<Entity, TileRecord> held in records.OfType<TileRecord>().GroupBy(record => record.LightEntity)
        )
            Contract.Invariant(held.Count() is 1 or CubeFaces.Count);

        Contract.Invariant(drawnTiles.Select(tile => tile.Layer).Distinct().Count() == drawnTiles.Count);
        foreach ((int layer, Entity lightEntity, MainViewTier tier) in drawnTiles)
            Contract.Invariant(
                records[layer] is { } record && record.LightEntity == lightEntity && record.Tier == tier
            );

        // Each view's layer holds a record, so as many records as views leave none on a layer without a view.
        Contract.Invariant(drawnTiles.Count == records.Count(record => record is not null));

        foreach (TileRecord record in records.OfType<TileRecord>())
            Contract.Invariant(PoseRangesTile(record));

        for (int layer = 0; layer < Layers; layer++)
            Contract.Invariant(
                staticRecords[layer] is { } kept
                    ? records[layer]?.LightEntity == kept.LightEntity && PoseRangesTile(kept)
                    : records[layer] is null
            );

        // The still casters of a layer's record are its static depth's casters, in order, each anchored where the static
        // depth drew it.
        for (int layer = 0; layer < Layers; layer++)
            if (records[layer] is { } record && staticRecords[layer] is { } kept)
                Contract.Invariant(
                    record
                        .Casters.Where(caster => caster.Stillness >= JoinFrames)
                        .Select(caster => (caster.Entity, caster.Part, Place: caster.Anchor))
                        .SequenceEqual(kept.Casters.Select(caster => (caster.Entity, caster.Part, caster.Place)))
                );
    }

    /// <summary>Whether the record's casters' pose ranges lie end to end from 0 to the end of its pose rows, in caster order.</summary>
    private static bool PoseRangesTile(TileRecord record)
    {
        int next = 0;
        foreach (RecordedCaster caster in record.Casters)
        {
            if (caster.PoseStart != next || caster.PoseCount < 0)
                return false;
            next += caster.PoseCount;
        }

        return next == record.Poses.Count;
    }

    /// <summary>How far the farthest axis of one basis lies from its counterpart in the other: the chord, about the angle.</summary>
    private static float Turn(in LightBasis from, in LightBasis to) =>
        MathF.Max(
            MathF.Max(Vector3.Distance(from.X, to.X), Vector3.Distance(from.Y, to.Y)),
            Vector3.Distance(from.Z, to.Z)
        );

    /// <summary>
    /// The farthest that a caster moved from the place <paramref name="was"/> moves a point of its bounding sphere: by
    /// its offset from the light, by its turn at its radius, or by its scale.
    /// </summary>
    private static float Movement(in CasterPlace was, in PreparedInstance now, Vector3 offset)
    {
        float shift = Vector3.Distance(was.Offset, offset);
        // The vector part of the relative rotation is sin(θ / 2), so the chord at the radius is 2 r sin(θ / 2).
        Quaternion relative = now.Rotation * Quaternion.Conjugate(was.Rotation);
        float turn = 2 * now.Radius * new Vector3(relative.X, relative.Y, relative.Z).Length();
        float growth = MathF.Max(
            MathF.Max(Growth(was.Scale.X, now.Scale.X), Growth(was.Scale.Y, now.Scale.Y)),
            Growth(was.Scale.Z, now.Scale.Z)
        );
        return MathF.Max(MathF.Max(shift, turn), now.Radius * growth);
    }

    /// <summary>
    /// The change of a scale factor as a share of the old one, which is never 0: the batcher drops a caster without
    /// volume (SceneBatcher.HasVolume).
    /// </summary>
    private static float Growth(float was, float now) => MathF.Abs(now - was) / MathF.Abs(was);

    /// <summary>
    /// Ranks the near lights that cast shadows by tier, each tier by <see cref="LightUnits.RankIrradiance"/>, ties in
    /// list order, and gives each its tiles while they fit. A challenger ranks at its <see cref="PreparedLight.Tier"/>,
    /// and a holder (<see cref="RanksAsHolder"/>) as if its light were <see cref="HolderMargin"/> times as strong
    /// (<see cref="Candidate.Holder"/>), so a ranking that swings by less than the margin keeps one owner. So a
    /// challenger spot lamp whose axis misses the view takes only the layers that the lights whose light falls in view
    /// leave free, and a light that only a face keeps, holder or challenger, only the layers that the main view's lights
    /// leave free (https://github.com/alexispurslane/tertius/wiki/environment-map, decision 20). A holder that the batcher dropped from <paramref name="lights"/>
    /// is not ranked, so it loses its layers at once (<see cref="HolderMargin"/>). Clears every near light's slot.
    /// </summary>
    private void Grant(Span<PreparedLight> lights, in CameraView camera)
    {
        candidates.Clear();
        tileCounts.Clear();
        for (int i = 0; i < lights.Length; i++)
        {
            tileCounts.Add(0);
            ref PreparedLight light = ref lights[i];
            if (LightUnits.IsFar(light.Distance))
                continue;
            light.Shadow = default;
            if (!light.CastsShadow)
                continue;
            // The holders come from the records, the layers of the last submitted frame.
            candidates.Add(
                RanksAsHolder(light)
                    ? Candidate.Holder(light: i, prepared: light, camera: camera)
                    : Candidate.Challenger(light: i, prepared: light)
            );
        }

        candidates.Sort(Candidate.Ranked);
        int free = Layers;
        foreach (Candidate candidate in candidates)
        {
            int count = TilesOf(lights[candidate.Light]);
            // A light that does not fit is skipped, so that a later one that fits still gets its tiles.
            if (count > free)
                continue;
            tileCounts[candidate.Light] = count;
            free -= count;
        }
    }

    /// <summary>
    /// Gives each light with tiles its layers: a light keeps the layers that it held with the same count, and the others
    /// take the lowest layers that no light of the frame holds.
    /// </summary>
    private void Allot(ReadOnlySpan<PreparedLight> lights)
    {
        Array.Fill(layerLights, NoLight);
        for (int light = 0; light < lights.Length; light++)
            if (tileCounts[light] > 0)
                Keep(light: light, entity: lights[light].Entity);

        // New lights take layers in list order, the snapshot's order, which every run shares.
        for (int light = 0; light < lights.Length; light++)
            if (tileCounts[light] > 0 && Array.IndexOf(layerLights, light) < 0)
                Take(light);
    }

    /// <summary>Gives <paramref name="light"/> the layers that its entity held, when they are as many as its tiles now.</summary>
    private void Keep(int light, Entity entity)
    {
        if (Held(entity) != tileCounts[light])
            return;
        for (int layer = 0; layer < Layers; layer++)
            if (records[layer]?.LightEntity == entity)
                layerLights[layer] = light;
    }

    /// <summary>
    /// Whether <paramref name="light"/> ranks as a holder: its entity holds layers in <see cref="records"/>, and either
    /// it held them from a tier of the main view in the last submitted frame, or only a face still keeps it. So a light
    /// that took the layers that the main view's lights left free, while only a face kept it, ranks as a challenger once
    /// it is in the main view, and the faces that a map drew never decide which light of the main view keeps a layer
    /// (https://github.com/alexispurslane/tertius/wiki/environment-map, decision 20).
    /// </summary>
    private bool RanksAsHolder(in PreparedLight light)
    {
        // All the records of one light name its one tier of the last submitted frame.
        foreach (TileRecord? record in records)
            if (record?.LightEntity == light.Entity)
                return record.Tier is not MainViewTier.FaceOnly || light.Tier is MainViewTier.FaceOnly;
        return false;
    }

    /// <summary>How many layers the light of <paramref name="entity"/> holds in <see cref="records"/>.</summary>
    private int Held(Entity entity)
    {
        int held = 0;
        foreach (TileRecord? record in records)
            if (record?.LightEntity == entity)
                held++;
        return held;
    }

    /// <summary>
    /// Gives <paramref name="light"/> the lowest layers that no light of the frame holds. Such a layer can still hold the
    /// record of a light that lost its tiles, which <see cref="IsStale"/> tells apart by its entity and aim.
    /// </summary>
    private void Take(int light)
    {
        int taken = 0;
        for (int layer = 0; layer < Layers && taken < tileCounts[light]; layer++)
        {
            if (layerLights[layer] != NoLight)
                continue;
            layerLights[layer] = light;
            taken++;
        }

        Contract.Assert(taken == tileCounts[light]);
    }

    /// <summary>The casters whose bounding spheres come within the light's reach, in list order, into <see cref="reachable"/>.</summary>
    private void CollectReachable(in PreparedLight light, ReadOnlySpan<PreparedInstance> placed)
    {
        reachable.Clear();
        for (int i = 0; i < placed.Length; i++)
        {
            ref readonly PreparedInstance caster = ref placed[i];
            if (caster.CastsShadow && Vector3.Distance(caster.Position, light.Position) - caster.Radius < light.Reach)
                reachable.Add(i);
        }
    }

    /// <summary>Adds a view for each layer of <paramref name="light"/>, in layer order, and a draw for each stale one.</summary>
    private void AddViews(
        int light,
        ReadOnlySpan<PreparedLight> lights,
        ReadOnlySpan<PreparedInstance> placed,
        DeformedMeshes deformed,
        List<TileView> views,
        List<TileDraw> draws
    )
    {
        bool cone = tileCounts[light] == 1;
        int face = 0;
        for (int layer = 0; layer < Layers; layer++)
        {
            if (layerLights[layer] != light)
                continue;
            // The faces take the light's layers in ascending order, so a light that keeps its layers keeps its faces.
            TileAim aim = cone ? new(new ConeAim()) : new(new FaceAim((CubeFace)face++));
            views.Add(new(Layer: layer, Light: light, Aim: aim));
            frameTiles.Add((layer, LightEntity: lights[light].Entity, lights[light].Tier));
            var frustum = TileFrustum.Of(light: lights[light], aim: aim, tileSize: TileSize);
            CollectSeen(frustum: frustum, light: lights[light], placed: placed);
            ReadOnlySpan<int> seen = CollectionsMarshal.AsSpan(tileCasters);
            // The still casters were drawn through the static depth's lens, which the record's may differ from by
            // less than a quarter of a texel, so the cache measures the aim from both.
            bool cached =
                records[layer] is { } record
                && staticRecords[layer] is { } kept
                && SameLens(record: kept, frustum: frustum, light: lights[light], tileSize: TileSize)
                && !IsStale(
                    record: record,
                    frustum: frustum,
                    light: lights[light],
                    placed: placed,
                    deformed: deformed,
                    seen: seen,
                    tileSize: TileSize
                );
            if (cached)
                continue;
            draws.Add(
                DrawStale(
                    view: views.Count - 1,
                    layer: layer,
                    frustum: frustum,
                    light: lights[light],
                    placed: placed,
                    deformed: deformed,
                    seen: seen
                )
            );
        }
    }

    /// <summary>
    /// The draw of the stale view <paramref name="view"/> on <paramref name="layer"/>: its static depth again, if it no
    /// longer holds the still casters, and its moving casters. Records both for <see cref="Drew"/>.
    /// </summary>
    private TileDraw DrawStale(
        int view,
        int layer,
        in TileFrustum frustum,
        in PreparedLight light,
        ReadOnlySpan<PreparedInstance> placed,
        DeformedMeshes deformed,
        ReadOnlySpan<int> seen
    )
    {
        SortStill(
            record: records[layer],
            frustum: frustum,
            light: light,
            placed: placed,
            deformed: deformed,
            seen: seen
        );
        CasterRun? staticRun = null;
        TileRecord? held = staticRecords[layer];
        if (!KeepsStaticDepth(kept: held, frustum: frustum, light: light, placed: placed, deformed: deformed))
        {
            Record(
                into: drawnStaticRecords,
                layer: layer,
                frustum: frustum,
                light: light,
                placed: placed,
                deformed: deformed,
                casters: CollectionsMarshal.AsSpan(stillCasters),
                stillFrames: [],
                anchors: []
            );
            held = drawnStaticRecords[^1].Record;
            staticRun = AppendInMeshOrder(placed: placed, casters: CollectionsMarshal.AsSpan(stillCasters));
        }

        AnchorWhereHeld(held);

        Record(
            into: drawnRecords,
            layer: layer,
            frustum: frustum,
            light: light,
            placed: placed,
            deformed: deformed,
            casters: seen,
            stillFrames: CollectionsMarshal.AsSpan(stillness),
            anchors: CollectionsMarshal.AsSpan(anchors)
        );
        CasterRun moving = AppendInMeshOrder(placed: placed, casters: CollectionsMarshal.AsSpan(movingCasters));
        return new(View: view, Static: staticRun, Moving: moving);
    }

    /// <summary>
    /// Sorts the <paramref name="seen"/> casters, in list order, into <see cref="stillCasters"/>, those that stayed
    /// unchanged from their anchor through the last <see cref="JoinFrames"/> frames that drew the layer, by the
    /// <paramref name="record"/> of the frame that last drew it, and <see cref="movingCasters"/>, the others. It writes
    /// how many such frames each stayed through, at most <see cref="JoinFrames"/>, into <see cref="stillness"/>, and its
    /// anchor into <see cref="anchors"/>: the recorded anchor while it stays, or its place now when it moved. With no
    /// record, or one drawn through another lens, nothing tells the casters apart, so all count as still, anchored where
    /// they are: the first frame that moves one takes it out of the static depth.
    /// </summary>
    private void SortStill(
        TileRecord? record,
        in TileFrustum frustum,
        in PreparedLight light,
        ReadOnlySpan<PreparedInstance> placed,
        DeformedMeshes deformed,
        ReadOnlySpan<int> seen
    )
    {
        stillCasters.Clear();
        movingCasters.Clear();
        stillness.Clear();
        anchors.Clear();
        if (record is null || !SameLens(record: record, frustum: frustum, light: light, tileSize: TileSize))
        {
            stillCasters.AddRange(seen);
            foreach (int index in seen)
            {
                stillness.Add(JoinFrames);
                anchors.Add(CasterPlace.Of(caster: placed[index], light: light));
            }
            return;
        }

        // Both lists follow the snapshot's order, so each caster is looked for after the last one found.
        int next = 0;
        foreach (int index in seen)
        {
            ref readonly PreparedInstance now = ref placed[index];
            int at = next;
            while (
                at < record.Casters.Count
                && (record.Casters[at].Entity != now.Entity || record.Casters[at].Part != now.Part)
            )
                at++;
            bool unchanged =
                at < record.Casters.Count
                && Unchanged(
                    record: record,
                    was: record.Casters[at],
                    from: record.Casters[at].Anchor,
                    now: now,
                    frustum: frustum,
                    light: light,
                    deformed: deformed,
                    tileSize: TileSize
                );
            int frames = unchanged ? Math.Min(record.Casters[at].Stillness + 1, JoinFrames) : 0;
            if (at < record.Casters.Count)
                next = at + 1;
            stillness.Add(frames);
            anchors.Add(unchanged ? record.Casters[at].Anchor : CasterPlace.Of(caster: now, light: light));
            (frames >= JoinFrames ? stillCasters : movingCasters).Add(index);
        }
    }

    /// <summary>
    /// Anchors each still caster where the static depth <paramref name="held"/>, kept or drawn this frame, holds it, so
    /// that its stillness, the static depth and the cache measure its movement from the place where the layer holds it.
    /// The static record holds the still casters in the order of <see cref="stillness"/>.
    /// </summary>
    private void AnchorWhereHeld(TileRecord held)
    {
        int next = 0;
        for (int i = 0; i < stillness.Count; i++)
            if (stillness[i] >= JoinFrames)
                anchors[i] = held.Casters[next++].Place;
    }

    /// <summary>
    /// Whether the layer's static depth, drawn with the casters of <paramref name="kept"/>, still holds the depth of
    /// <see cref="stillCasters"/>: the same lens, the same casters in the same order, and each one unchanged.
    /// </summary>
    private bool KeepsStaticDepth(
        [NotNullWhen(true)] TileRecord? kept,
        in TileFrustum frustum,
        in PreparedLight light,
        ReadOnlySpan<PreparedInstance> placed,
        DeformedMeshes deformed
    )
    {
        if (
            kept is null
            || !SameLens(record: kept, frustum: frustum, light: light, tileSize: TileSize)
            || kept.Casters.Count != stillCasters.Count
        )
            return false;
        for (int i = 0; i < stillCasters.Count; i++)
            if (
                !Unchanged(
                    record: kept,
                    was: kept.Casters[i],
                    from: kept.Casters[i].Place,
                    now: placed[stillCasters[i]],
                    frustum: frustum,
                    light: light,
                    deformed: deformed,
                    tileSize: TileSize
                )
            )
                return false;
        return true;
    }

    /// <summary>The reachable casters that the tile's frustum holds, in list order, into <see cref="tileCasters"/>.</summary>
    private void CollectSeen(in TileFrustum frustum, in PreparedLight light, ReadOnlySpan<PreparedInstance> placed)
    {
        tileCasters.Clear();
        foreach (int index in reachable)
            if (frustum.Holds(offset: placed[index].Position - light.Position, radius: placed[index].Radius))
                tileCasters.Add(index);
    }

    /// <summary>
    /// True when the record no longer matches the tile (https://github.com/alexispurslane/tertius/wiki/local-light-shadows, decision 34, "The cache"):
    /// another light or aim, another projection, a turn of the aim, other casters or materials, or a caster that moved by
    /// a quarter of a texel where it shows, or by more than float rounding of its pose, or a caster of another static mesh
    /// or other pose rows (https://github.com/alexispurslane/tertius/wiki/skinning-and-morphs, fork 1). The record names no camera frame: the aim and
    /// the casters relative to the light decide every texel, so a hand-off of the camera that keeps them keeps the tile
    /// (#240), and one into turned axes turns the casters, which the record finds.
    /// </summary>
    private static bool IsStale(
        TileRecord record,
        in TileFrustum frustum,
        in PreparedLight light,
        ReadOnlySpan<PreparedInstance> placed,
        DeformedMeshes deformed,
        ReadOnlySpan<int> seen,
        int tileSize
    )
    {
        if (
            !SameLens(record: record, frustum: frustum, light: light, tileSize: tileSize)
            || record.Casters.Count != seen.Length
        )
            return true;
        for (int i = 0; i < seen.Length; i++)
            if (
                !Unchanged(
                    record: record,
                    was: record.Casters[i],
                    from: record.Casters[i].Place,
                    now: placed[seen[i]],
                    frustum: frustum,
                    light: light,
                    deformed: deformed,
                    tileSize: tileSize
                )
            )
                return true;
        return false;
    }

    /// <summary>
    /// Whether the record was drawn through the tile's lens: the same light and aim, the same projection, and an aim
    /// turned by less than a quarter of a texel at the tile's edge.
    /// </summary>
    private static bool SameLens(TileRecord record, in TileFrustum frustum, in PreparedLight light, int tileSize)
    {
        bool sameTile = record.LightEntity == light.Entity && record.Frustum.Aim == frustum.Aim;
        bool sameProjection = record.Frustum.Near == frustum.Near && record.Frustum.TanHalf == frustum.TanHalf;
        if (!sameTile || !sameProjection)
            return false;
        // A turn of the aim moves the image at the tile's edge the most.
        return Turn(record.Frustum.Basis, frustum.Basis) < AxisQuarter(frustum, tileSize) * frustum.EdgeTexelShare;
    }

    /// <summary>A quarter of a texel at 1 m from the light along the axis, which is also a quarter of a texel's angle there.</summary>
    private static float AxisQuarter(in TileFrustum frustum, int tileSize) =>
        StaleTexels * frustum.TexelPerMeter(tileSize);

    /// <summary>
    /// Whether the caster <paramref name="now"/> is the recorded caster <paramref name="was"/>, unchanged: the same entity,
    /// part, static mesh, material and pose rows, moved from the place <paramref name="from"/>, where it was drawn or its
    /// anchor, by less than a quarter of a texel where it shows and by no more than float rounding of its pose.
    /// </summary>
    private static bool Unchanged(
        TileRecord record,
        in RecordedCaster was,
        in CasterPlace from,
        in PreparedInstance now,
        in TileFrustum frustum,
        in PreparedLight light,
        DeformedMeshes deformed,
        int tileSize
    )
    {
        // A deformed copy's frame mesh changes with the jobs before it, so the record names its static mesh. The
        // material decides which texels cast: a cutout casts only its core.
        bool sameCaster =
            was.Entity == now.Entity
            && was.Part == now.Part
            && was.Mesh == deformed.SourceOf(now.Mesh)
            && was.Material == now.Material;
        if (!sameCaster || !SamePose(record: record, was: was, now: deformed.PoseOf(now.Mesh)))
            return false;
        Vector3 offset = now.Position - light.Position;
        float nearest = MathF.Max(offset.Length() - now.Radius, frustum.Near);
        float quarter =
            AxisQuarter(frustum, tileSize) * nearest * frustum.TexelShareOver(offset: offset, radius: now.Radius);
        float largestInput = MathF.Max(MathF.Max(now.Position.Length(), light.Position.Length()), now.Radius);
        float rounding = RoundingShare * largestInput;
        return Movement(was: from, now: now, offset: offset) < MathF.Max(quarter, rounding);
    }

    /// <summary>
    /// Whether a caster's pose rows <paramref name="now"/> are the recorded caster's, bit for bit: an empty span for a
    /// static mesh on both sides, or the same rows of a still rig (https://github.com/alexispurslane/tertius/wiki/skinning-and-morphs, decision 21).
    /// </summary>
    private static bool SamePose(TileRecord record, in RecordedCaster was, ReadOnlySpan<Vector4> now)
    {
        ReadOnlySpan<Vector4> recorded = CollectionsMarshal.AsSpan(record.Poses).Slice(was.PoseStart, was.PoseCount);
        // Bits, not values: a NaN equals itself here, and −0 differs from +0.
        return MemoryMarshal.Cast<Vector4, uint>(recorded).SequenceEqual(MemoryMarshal.Cast<Vector4, uint>(now));
    }

    /// <summary>
    /// Writes a record of the layer's tile in this frame, with <paramref name="casters"/> and the pose rows of the posed
    /// ones, into <paramref name="into"/>, <see cref="drawnRecords"/> or <see cref="drawnStaticRecords"/>, which
    /// <see cref="Drew"/> keeps.
    /// </summary>
    private void Record(
        List<(int Layer, TileRecord Record)> into,
        int layer,
        in TileFrustum frustum,
        in PreparedLight light,
        ReadOnlySpan<PreparedInstance> placed,
        DeformedMeshes deformed,
        ReadOnlySpan<int> casters,
        ReadOnlySpan<int> stillFrames,
        ReadOnlySpan<CasterPlace> anchors
    )
    {
        TileRecord record = spareRecords.TryPop(out TileRecord? spare) ? spare : new();
        record.LightEntity = light.Entity;
        record.Frustum = frustum;
        record.Casters.Clear();
        record.Poses.Clear();
        for (int i = 0; i < casters.Length; i++)
        {
            ref readonly PreparedInstance caster = ref placed[casters[i]];
            ReadOnlySpan<Vector4> pose = deformed.PoseOf(caster.Mesh);
            var place = CasterPlace.Of(caster: caster, light: light);
            // A still caster's depth comes from the static depth, which holds it at its anchor.
            bool still = !stillFrames.IsEmpty && stillFrames[i] >= JoinFrames;
            record.Casters.Add(
                new(
                    Entity: caster.Entity,
                    Part: caster.Part,
                    Mesh: deformed.SourceOf(caster.Mesh),
                    Material: caster.Material,
                    Place: still ? anchors[i] : place,
                    PoseStart: record.Poses.Count,
                    PoseCount: pose.Length,
                    Stillness: stillFrames.IsEmpty ? 0 : stillFrames[i],
                    Anchor: anchors.IsEmpty ? place : anchors[i]
                )
            );
            record.Poses.AddRange(pose);
        }

        into.Add((layer, record));
    }

    /// <summary>
    /// Appends <paramref name="casters"/> to <see cref="casterIndices"/> by mesh, and in list order within a mesh, and
    /// returns their run.
    /// </summary>
    private CasterRun AppendInMeshOrder(ReadOnlySpan<PreparedInstance> placed, ReadOnlySpan<int> casters)
    {
        int first = casterIndices.Count;
        meshOrder.Clear();
        foreach (int index in casters)
            meshOrder.Add((placed[index].Mesh, Caster: index));
        // A tuple sorts by mesh, then by index, so the order is total and the same in every run.
        meshOrder.Sort();
        foreach ((int _, int caster) in meshOrder)
            casterIndices.Add(caster);
        return new(First: first, Count: casters.Length);
    }

    /// <summary>A near light that casts shadows, the tier and the rank irradiance, in W/m², at which it ranks for tiles.</summary>
    private readonly record struct Candidate(int Light, MainViewTier Tier, float Irradiance)
    {
        /// <summary>A light that holds no layers: it ranks at its own tier and rank irradiance.</summary>
        public static Candidate Challenger(int light, in PreparedLight prepared) =>
            new(Light: light, Tier: prepared.Tier, Irradiance: LightUnits.RankIrradiance(prepared));

        /// <summary>
        /// A light that holds layers: it ranks as if its light were <see cref="HolderMargin"/> times as strong, at
        /// <see cref="HolderMargin"/> times its rank irradiance, in the tier that the one tier rule
        /// (<see cref="CameraView.TierAndRankDistance"/>) gives at <see cref="HolderReachGrowth"/> times its reach. A
        /// holder that only a face keeps (<see cref="MainViewTier.FaceOnly"/>) stays in that tier. With
        /// <see cref="RanksAsHolder"/>, which makes a light that held its layers only for a face a challenger in the main
        /// view, this keeps the main view's shadow slots from ever depending on the faces that a map draws
        /// (https://github.com/alexispurslane/tertius/wiki/environment-map, decision 20).
        /// The grown tier is an input of this ranking only: <see cref="PreparedLight.Tier"/>, which decides the direct
        /// pass's lights, stays as the batcher set it.
        /// </summary>
        public static Candidate Holder(int light, in PreparedLight prepared, in CameraView camera)
        {
            MainViewTier grown =
                prepared.Tier is MainViewTier.FaceOnly
                    ? MainViewTier.FaceOnly
                    : camera.TierAndRankDistance(light: prepared, reach: prepared.Reach * HolderReachGrowth).Tier;
            return new(Light: light, Tier: grown, Irradiance: HolderMargin * LightUnits.RankIrradiance(prepared));
        }

        /// <summary>
        /// The higher tier first (<see cref="MainViewTier"/>), then the brighter first, and of equal ones the first in the
        /// list (https://github.com/alexispurslane/tertius/wiki/local-light-shadows, decision 24).
        /// </summary>
        public static readonly Comparison<Candidate> Ranked = static (a, b) =>
        {
            // NOTE: not Tier.CompareTo, which is Enum.CompareTo(object) and boxes both tiers on every comparison.
            if (a.Tier != b.Tier)
                return a.Tier > b.Tier ? -1 : 1;
            return a.Irradiance != b.Irradiance ? b.Irradiance.CompareTo(a.Irradiance) : a.Light.CompareTo(b.Light);
        };
    }

    /// <summary>
    /// A caster as a tile record holds it: its static mesh, its material, which decides which texels cast, the place where
    /// the tile drew it, and its pose rows, TileRecord.Poses from PoseStart, PoseCount of them, none for a static mesh.
    /// Stillness counts the frames that drew the layer in a row through which it stayed unchanged from its anchor, up to
    /// <see cref="JoinFrames"/>. The anchor is the place where that run began, or, for a caster in the static depth, the
    /// place where the static depth drew it: so a caster that creeps by less than a quarter of a texel a frame still
    /// counts as moving once it has crept a quarter of a texel. A full record's casters carry both, and a static record's
    /// hold 0 and their place.
    /// </summary>
    private readonly record struct RecordedCaster(
        Entity Entity,
        ushort Part,
        int Mesh,
        uint Material,
        CasterPlace Place,
        int PoseStart,
        int PoseCount,
        int Stillness,
        CasterPlace Anchor
    );

    /// <summary>A caster's place as a tile sees it: its offset from the light, its rotation and its scale.</summary>
    private readonly record struct CasterPlace(Vector3 Offset, Quaternion Rotation, Vector3 Scale)
    {
        /// <summary>The place of <paramref name="caster"/> relative to <paramref name="light"/>.</summary>
        public static CasterPlace Of(in PreparedInstance caster, in PreparedLight light) =>
            new(Offset: caster.Position - light.Position, Rotation: caster.Rotation, Scale: caster.Scale);
    }

    /// <summary>
    /// The lens of a tile: its axes, with <see cref="LightBasis.Z"/> pointing back toward the light, its near plane, the
    /// tangent of its half-angle widened by the margin, and its aim, which says whether it holds a cone or a square.
    /// </summary>
    private readonly record struct TileFrustum(LightBasis Basis, float Near, float TanHalf, TileAim Aim)
    {
        /// <summary>The frustum of the tile of <paramref name="light"/> that looks along <paramref name="aim"/>.</summary>
        /// <exception cref="ArgumentException">A cone aim for a point light or a spot light wider than WidestCone.</exception>
        public static TileFrustum Of(in PreparedLight light, TileAim aim, int tileSize)
        {
            float widening = (float)tileSize / (tileSize - 2 * MarginTexels);
            float near = NearPlane(light);
            return (aim, light.Spread) switch
            {
                (FaceAim(var face), _) => new(Basis: FaceBasisOf(face), Near: near, TanHalf: widening, Aim: aim),
                (ConeAim, Cone { OuterAngle: <= WidestCone } cone) => new(
                    Basis: LightBasis.FromDirection(-cone.Axis),
                    Near: near,
                    TanHalf: MathF.Tan(cone.OuterAngle) * widening,
                    Aim: aim
                ),
                (ConeAim, Cone) => throw new ArgumentException(
                    "A spot light wider than WidestCone takes six faces, not a cone.",
                    nameof(aim)
                ),
                (ConeAim, EveryDirection) => throw new ArgumentException("A point light has no cone.", nameof(aim)),
                (ConeAim, RectFace) => throw new ArgumentException("A rectangle light has no cone.", nameof(aim)),
            };
        }

        /// <summary>The tangent of the widest angle off the axis that the tile shows: its cone's rim, or a face's corner.</summary>
        public float EdgeTan =>
            Aim switch
            {
                ConeAim => TanHalf,
                FaceAim => MathF.Sqrt(2) * TanHalf,
            };

        /// <summary>The share of a texel on the axis that a texel at the tile's edge spans at the same distance: cos² of the edge.</summary>
        public float EdgeTexelShare => 1 / (1 + EdgeTan * EdgeTan);

        /// <summary>The world size of one texel at 1 m from the light along the axis.</summary>
        public float TexelPerMeter(int tileSize) => 2 * TanHalf / tileSize;

        /// <summary>
        /// The share of a texel on the axis that a texel spans at the same distance, cos² of the angle off the axis, at
        /// the widest angle at which the sphere at <paramref name="offset"/> from the light shows in the tile.
        /// </summary>
        public float TexelShareOver(Vector3 offset, float radius)
        {
            float distance = offset.Length();
            // A sphere that holds the light shows out to the tile's edge.
            if (radius >= distance)
                return EdgeTexelShare;
            float depth = -Vector3.Dot(offset, Basis.Z);
            float center = MathF.Acos(Math.Clamp(depth / distance, -1, 1));
            float widest = MathF.Min(center + MathF.Asin(radius / distance), MathF.Atan(EdgeTan));
            float cos = MathF.Cos(widest);
            return cos * cos;
        }

        /// <summary>
        /// False when the sphere at <paramref name="offset"/> from the light lies wholly behind the light, or outside the
        /// widened cone or square. Depth clamping draws a sphere nearer than the near plane, so it holds one.
        /// </summary>
        public bool Holds(Vector3 offset, float radius)
        {
            float depth = -Vector3.Dot(offset, Basis.Z);
            if (depth + radius <= 0)
                return false;
            float cos = 1 / MathF.Sqrt(1 + TanHalf * TanHalf);
            return Aim switch
            {
                ConeAim => ConeHolds(offset: offset, radius: radius, depth: depth, cos: cos),
                FaceAim => SquareHolds(offset: offset, radius: radius, depth: depth, cos: cos),
            };
        }

        /// <summary>A cube face's axes as a light basis: X right, Y up, Z back toward the light.</summary>
        private static LightBasis FaceBasisOf(CubeFace face)
        {
            FaceBasis basis = CubeFaces.Basis(face);
            return new(X: basis.Right, Y: basis.Up, Z: -basis.Forward);
        }

        /// <summary>True when the sphere comes within the cone of half-angle atan(TanHalf), whose cosine is <paramref name="cos"/>.</summary>
        private bool ConeHolds(Vector3 offset, float radius, float depth, float cos)
        {
            // The distance from the center to the cone's side. Behind the apex it is shorter than the distance to the
            // apex, so the test holds more there, never less.
            float across = MathF.Sqrt(MathF.Max(offset.LengthSquared() - depth * depth, 0));
            return cos * (across - TanHalf * depth) <= radius;
        }

        /// <summary>True when the sphere is inside or touches each of the four side planes |side| = TanHalf · depth.</summary>
        private bool SquareHolds(Vector3 offset, float radius, float depth, float cos)
        {
            // The distance to a side plane is (TanHalf · depth − |side|) · cos, so the sphere's radius allows radius / cos.
            float room = TanHalf * depth + radius / cos;
            return MathF.Abs(Vector3.Dot(offset, Basis.X)) <= room && MathF.Abs(Vector3.Dot(offset, Basis.Y)) <= room;
        }
    }

    /// <summary>What a layer holds: the tile of the frame that drew it, and its casters in list order.</summary>
    private sealed class TileRecord
    {
        public Entity LightEntity;

        /// <summary>The tier of the light of <see cref="LightEntity"/> in the last submitted frame, which Drew sets.</summary>
        public MainViewTier Tier;

        public TileFrustum Frustum;
        public readonly List<RecordedCaster> Casters = [];

        /// <summary>The pose rows of the posed casters, which they name.</summary>
        public readonly List<Vector4> Poses = [];
    }
}
