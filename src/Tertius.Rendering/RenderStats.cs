namespace Tertius.Rendering;

/// <summary>What the last <see cref="VulkanRenderer.Render"/> drew.</summary>
public readonly record struct RenderStats
{
    /// <summary>Instances in the snapshot.</summary>
    public int SubmittedInstances { get; init; }

    /// <summary>Instances left after the visibility flag, mesh check and frustum culling, whether drawn as geometry or as impostors.</summary>
    public int VisibleInstances { get; init; }

    /// <summary>
    /// Entries in the GPU instance buffer. An opaque object that spans two depth ranges counts twice; shadow casters
    /// count once per cascade, and impostor captures and billboards are included.
    /// </summary>
    public int GpuInstances { get; init; }

    /// <summary>Opaque indirect commands in the far range (2,000 km to infinity).</summary>
    public int FarCommands { get; init; }

    /// <summary>Opaque indirect commands in the middle range (2 km to 2,000 km).</summary>
    public int MiddleCommands { get; init; }

    /// <summary>Opaque indirect commands in the near range (5 cm to 2 km).</summary>
    public int NearCommands { get; init; }

    /// <summary>Transparent indirect commands over all ranges.</summary>
    public int TransparentCommands { get; init; }

    /// <summary>Shadow caster indirect commands over all cascades.</summary>
    public int ShadowCommands { get; init; }

    /// <summary>
    /// Shadow cascades drawn: 4 for each cascade set, less the far cascades that the frame holds from the frame before (#282).
    /// 0 under ray shadows (#325), which draw none.
    /// </summary>
    public int ShadowCascades { get; init; }

    /// <summary>Cascade sets drawn: one for each far light whose slot is a cascade set.</summary>
    public int CascadeSets { get; init; }

    /// <summary>
    /// Instances selected as shadow casters: <see cref="RenderFlags.CastsShadow"/>, within 2 km and inside a cascade. A
    /// caster that only a held cascade takes counts too, because the held layer still shadows the frame with it.
    /// </summary>
    public int ShadowCasters { get; init; }

    /// <summary>
    /// Caster instances that this frame draws, over all drawn cascades. A caster in two cascades counts twice, and a held
    /// cascade adds none.
    /// </summary>
    public int ShadowInstances { get; init; }

    /// <summary>Tiles of the local shadow atlas that the frame's near lights use: 1 per spot light, 6 per point light.</summary>
    public int ShadowTilesInUse { get; init; }

    /// <summary>Tiles of the local shadow atlas that the frame draws again, because their records are stale. The others are cached.</summary>
    public int ShadowTilesDrawn { get; init; }

    /// <summary>Tiles of the local shadow atlas whose static depth the frame draws again, of <see cref="ShadowTilesDrawn"/>.</summary>
    public int StaticShadowTilesDrawn { get; init; }

    /// <summary>Objects drawn as impostor billboards instead of geometry.</summary>
    public int Impostors { get; init; }

    /// <summary>Impostor captures rendered this frame: at most 4.</summary>
    public int ImpostorCaptures { get; init; }

    /// <summary>Objects below the impostor height that still drew as geometry because they wait for a first capture.</summary>
    public int ImpostorsWaiting { get; init; }

    /// <summary>Impostor atlas tiles that hold a capture.</summary>
    public int ImpostorTilesInUse { get; init; }

    /// <summary>
    /// vkCmdDrawIndexedIndirect calls. At most one per depth range per pass, one per shadow cascade, one per drawn tile
    /// and one per impostor capture.
    /// </summary>
    public int IndirectDrawCalls { get; init; }

    /// <summary>Point and spot lights after culling.</summary>
    public int Lights { get; init; }

    /// <summary>
    /// Frame outlines that the overlay pass drew: those of the snapshot whose outline sphere has a radius above 0 and is
    /// not outside the view frustum.
    /// </summary>
    public int Outlines { get; init; }

    /// <summary>
    /// Puffs that the transparent pass drew: those of the snapshot that are alive at the render age, have a look in the
    /// snapshot's list with a shading, have a finite place and a radius above 0, and are not outside the view frustum.
    /// </summary>
    public int Puffs { get; init; }

    /// <summary>
    /// The GPU time of each pass of the last frame whose GPU work finished: this frame when it was captured, because the
    /// capture waits for it, and a few frames before otherwise. Null before one has, or on a device that writes no
    /// timestamps. A later frame rewrites the passes in place, so a reader copies what it keeps.
    /// </summary>
    public GpuTimings? GpuTimings { get; init; }

    /// <summary>
    /// The exposure that the passes of the last frame whose GPU work finished used: this frame when it was captured,
    /// because the capture waits for it, and a few frames before otherwise. Null before one has. A frame that the output
    /// skips keeps the reading that its wait found.
    /// </summary>
    public ExposureReading? Exposure { get; init; }

    /// <summary>The posed instances that drew a deformed copy of their mesh.</summary>
    public int DeformedInstances { get; init; }

    /// <summary>The vertices of every deformed copy that the deform pass wrote.</summary>
    public int DeformedVertices { get; init; }

    /// <summary>
    /// The posed instances drawn as uploaded: a rig pose that does not fit the mesh, a posed bound out of range, a full
    /// deform region, or the deformation off.
    /// </summary>
    public int UndeformedPosedInstances { get; init; }

    /// <summary>
    /// The frames of the screen probes that the frame ran: 0 with the probes off, 1 for the frame's own, and 1 + 32
    /// when the probes' cache held no light for the view and the frame warmed it first with 32 frames of the cache
    /// (ARCHITECTURE.md, "The screen probes' cache").
    /// </summary>
    public int ScreenProbeFrames { get; init; }

    /// <summary>False when the frame was skipped, for example because the swapchain was out of date.</summary>
    public bool Rendered { get; init; }

    /// <summary>
    /// The meshes, textures, materials and models that still waited in the upload queue after the frame: resources that
    /// no snapshot has named yet, which later frames upload one budget at a time (<see cref="RendererOptions.UploadBudget"/>).
    /// </summary>
    public int UploadsWaiting { get; init; }

    /// <summary>
    /// The submissions of uploads alone that the frame made before it drew: one per budget of queued resources before the
    /// last one that its snapshot names. 0 when the frame's own batch held every queued resource that its snapshot names.
    /// </summary>
    public int UploadSubmissions { get; init; }

    /// <summary>All indirect commands of the frame.</summary>
    public int IndirectCommands => FarCommands + MiddleCommands + NearCommands + TransparentCommands + ShadowCommands;
}
