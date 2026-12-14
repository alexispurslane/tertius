using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Tertius;

/// <summary>A renderer mesh handle. <c>default</c> is <see cref="None"/>.</summary>
public readonly record struct MeshId
{
    public static MeshId None => default;

    // Stored as value + 1, so that a zeroed struct means "none" rather than id 0.
    private readonly int raw;

    public MeshId(int value)
    {
        raw = value + 1;
    }

    public int Value => raw - 1;
    public bool IsNone => raw == 0;

    public override string ToString() => IsNone ? "MeshId(none)" : $"MeshId({Value})";
}

/// <summary>A renderer material handle. <c>default</c> is <see cref="None"/>.</summary>
public readonly record struct MaterialId
{
    public static MaterialId None => default;

    // Stored as value + 1, so that a zeroed struct means "none" rather than id 0.
    private readonly int raw;

    public MaterialId(int value)
    {
        raw = value + 1;
    }

    public int Value => raw - 1;
    public bool IsNone => raw == 0;

    public override string ToString() => IsNone ? "MaterialId(none)" : $"MaterialId({Value})";
}

/// <summary>A renderer texture handle. <c>default</c> is <see cref="None"/>.</summary>
public readonly record struct TextureId
{
    public static TextureId None => default;

    // Stored as value + 1, so that a zeroed struct means "none" rather than id 0.
    private readonly int raw;

    public TextureId(int value)
    {
        raw = value + 1;
    }

    public int Value => raw - 1;
    public bool IsNone => raw == 0;

    public override string ToString() => IsNone ? "TextureId(none)" : $"TextureId({Value})";
}

/// <summary>
/// A renderer model handle: mesh and material parts drawn with one entity transform (https://github.com/alexispurslane/tertius/wiki/asset-pipeline,
/// "Models: nodes and pieces"). <c>default</c> is <see cref="None"/>.
/// </summary>
public readonly record struct ModelId
{
    public static ModelId None => default;

    // Stored as value + 1, so that a zeroed struct means "none" rather than id 0.
    private readonly int raw;

    public ModelId(int value)
    {
        raw = value + 1;
    }

    public int Value => raw - 1;
    public bool IsNone => raw == 0;

    public override string ToString() => IsNone ? "ModelId(none)" : $"ModelId({Value})";
}

/// <summary>One mesh with one material, placed in the axes of the entity that draws the model.</summary>
/// <param name="Mesh">The part's mesh.</param>
/// <param name="Material">The part's material.</param>
/// <param name="Offset">The pose of the part's origin relative to the entity, before the entity's scale.</param>
/// <param name="Scale">The part's own scale, applied in the part's axes before <paramref name="Offset"/>.</param>
/// <param name="BoundingRadius">The radius around the part's origin that holds its scaled mesh, in m, before the entity's scale.</param>
public readonly record struct ModelPart(
    MeshId Mesh,
    MaterialId Material,
    Pose Offset,
    Vector3 Scale,
    float BoundingRadius
);

/// <summary>
/// The parts of one rigid model piece, in their order: the index of a part is its <see cref="RenderInstance.Part"/>. Model
/// lights, LODs and model-wide bounds are later work (https://github.com/alexispurslane/tertius/wiki/asset-pipeline, "Engine changes").
/// </summary>
public sealed record ModelDesc(ImmutableArray<ModelPart> Parts);

[Flags]
public enum RenderFlags : uint
{
    None = 0,
    Visible = 1 << 0,

    /// <summary>
    /// Casts shadows from every light that casts shadows, whether or not the instance is <see cref="Visible"/>, and onto
    /// objects in any frame. For a far light with a cascade set, a caster whose bounding sphere comes within 2 km of the
    /// camera casts shadow-map shadows, which have its real shape, onto what is within 2 km. Every caster also shadows as an
    /// analytic sphere of its bounding radius, a far shadow of a far light, where the maps do not reach, when it is big
    /// enough to notice. A sphere never shadows what lies inside it, so a caster never shadows itself. For a near light with
    /// tiles of the local shadow atlas, a caster within the light's reach casts shadows of its real shape. Leave it off a
    /// light's own emitter, such as a lamp's bulb or panel, so that it does not darken its own light.
    /// </summary>
    CastsShadow = 1 << 1,

    // 1 << 2 was Transparent. A material's alpha mode says that now (https://github.com/alexispurslane/tertius/wiki/skin-and-hair, decision 8).

    /// <summary>
    /// Never replace this object with an impostor. Use it for objects that must receive shadow-map shadows or that
    /// change every frame.
    /// </summary>
    NoImpostor = 1 << 3,

    /// <summary>A sky object such as a star or planet. It is never an impostor.</summary>
    Celestial = 1 << 4,
}

/// <summary>
/// One object to draw. Positions are relative to the render origin, in the axes of the camera's frame.
/// The previous transform is the transform at the build of the tick before: builds of one tick count as one build, so
/// a second build of the same tick gives the same previous transforms, whatever changed outside a tick. It uses the same
/// origin, so the render thread can interpolate. A zeroed instance is not
/// drawable (zero scale and zero rotations), so build instances with <see cref="Create"/>.
/// Below 200 px of projected height, the renderer may draw the object from a baked capture (an impostor). An
/// impostor keeps its lights, ambient light and far shadows, but receives no shadow-map shadows.
/// </summary>
public struct RenderInstance
{
    /// <summary>The entity slot. With <see cref="EntityGeneration"/> and <see cref="Part"/>, it identifies the object from tick to tick.</summary>
    public uint EntityIndex;

    /// <summary>
    /// The generation of the entity in <see cref="EntityIndex"/>, so that a new entity in a reused slot is a new object to
    /// the renderer, with no history of the old one (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, "The key of an object").
    /// </summary>
    public uint EntityGeneration;

    /// <summary>
    /// The entity of the object: <see cref="EntityIndex"/> with <see cref="EntityGeneration"/>. The renderer follows the
    /// object from frame to frame by it, never by the slot alone.
    /// </summary>
    public readonly Entity Entity => new(Index: EntityIndex, Generation: EntityGeneration);

    /// <summary>Which of the entity's render parts this is, 0 for the first. The renderer keys impostor state on <see cref="Entity"/>, Part, Mesh and Material, so a part that changes its mesh or material gets a new capture.</summary>
    public ushort Part;

    /// <summary>
    /// The depth of the object's chain frame: the nearest frame of <see cref="RenderSnapshot.Chain"/> at or above the frame
    /// that holds it, 0 for the camera's frame (https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame).
    /// The frame that holds the owner of a frame is the frame that it owns, and so it is for every entity attached to the
    /// owner, directly or through other attached entities (bug #86).
    /// </summary>
    public ushort ChainDepth;

    public MeshId Mesh;
    public MaterialId Material;

    /// <summary>
    /// The model to draw, or <see cref="ModelId.None"/>. With a model, <see cref="Mesh"/> and <see cref="Material"/> are
    /// None, and the renderer draws each part of the model as an object of its own, with the part's index as its
    /// <see cref="Part"/>.
    /// </summary>
    public ModelId Model;

    public RenderFlags Flags;

    /// <summary>The place of the object's origin relative to the render origin, in the axes of the camera's frame.</summary>
    public Vector3 Position;

    /// <summary>
    /// The same place as <see cref="Position"/> in the coordinates of the camera's physics home, in doubles: the place
    /// before the builder subtracts the render origin (<see cref="RenderHome.Origin"/>). The render origin moves with the
    /// eye from tick to tick, so <see cref="Position"/> of a still object rounds differently at each tick, and this place
    /// does not. The home lies near the camera, so this place is exact near the camera however far the camera's frame
    /// reaches.
    /// </summary>
    public Double3 PositionInHome;

    public Quaternion Rotation;
    public Vector3 Scale;
    public Vector3 PreviousPosition;
    public Quaternion PreviousRotation;

    /// <summary>
    /// <see cref="Scale"/> at the tick before, by the rule of the previous transforms. A scale with no volume, such as
    /// the zero of an unset field, counts as <see cref="Scale"/>.
    /// </summary>
    public Vector3 PreviousScale;

    /// <summary>The world-space radius around <see cref="Position"/>, scale included. 0 means "derive it from the mesh".</summary>
    public float BoundingRadius;

    /// <summary>
    /// Which way is up for the object's hemisphere ambient light. The simulation takes it from the gravity of the object's
    /// own frame, so it does not depend on the frame that the camera rides in. It is not interpolated.
    /// </summary>
    public HemisphereUp Hemisphere;

    /// <summary>
    /// An instance that is not moving: the previous transform equals the current one. Its place in the camera's home is
    /// <paramref name="positionInHome"/>, or <paramref name="position"/> when that is null, which is right for a snapshot
    /// whose render origin is the home's origin.
    /// </summary>
    public static RenderInstance Create(
        MeshId mesh,
        MaterialId material,
        Vector3 position,
        Quaternion rotation,
        Vector3 scale,
        float boundingRadius,
        HemisphereUp hemisphere,
        ushort chainDepth,
        RenderFlags flags = RenderFlags.Visible,
        uint entityIndex = 0,
        ushort part = 0,
        uint entityGeneration = 0,
        Double3? positionInHome = null
    ) =>
        new()
        {
            EntityIndex = entityIndex,
            EntityGeneration = entityGeneration,
            Part = part,
            ChainDepth = chainDepth,
            Mesh = mesh,
            Material = material,
            Flags = flags,
            Position = position,
            PositionInHome = positionInHome ?? (Double3)position,
            Rotation = rotation,
            Scale = scale,
            PreviousPosition = position,
            PreviousRotation = rotation,
            PreviousScale = scale,
            BoundingRadius = boundingRadius,
            Hemisphere = hemisphere,
        };
}

/// <summary>
/// A frame of the camera's chain (https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame): its id, and its axes and origin in the
/// axes of the camera's frame. The renderer relates the eyes of two draws in different frames of the camera through a
/// frame that both chains hold.
/// </summary>
/// <param name="FrameId">The frame's generation in the high 32 bits and its index in the low 32 bits.</param>
/// <param name="Rotation">
/// The frame's axes in the axes of the camera's frame: it turns a direction in the frame's axes into world axes. In doubles,
/// because the renderer turns the frame's origin by it, and a far frame's origin lies millions of meters away.
/// </param>
/// <param name="PreviousRotation"><paramref name="Rotation"/> at the tick before, or the same rotation when the build does not interpolate.</param>
public readonly record struct RenderChainFrame(long FrameId, DQuaternion Rotation, DQuaternion PreviousRotation)
{
    /// <summary>
    /// The frame's origin relative to the render origin, in the axes of the camera's frame, in m, in doubles: a far frame's
    /// origin lies millions of meters away. Zero where a build gives none, such as a test's.
    /// </summary>
    public Double3 Origin { get; init; }

    /// <summary>
    /// <see cref="Origin"/> at the tick before, relative to the same render origin, as an instance's previous position, or
    /// the same origin when the build does not interpolate.
    /// </summary>
    public Double3 PreviousOrigin { get; init; }
}

/// <summary>
/// The air that the camera looks through (https://github.com/alexispurslane/tertius/wiki/atmosphere): the planet medium of the nearest frame of
/// <see cref="RenderSnapshot.Chain"/> that has one, or, when no chain frame has one, of the planet frame that is densest at
/// the eye; where the frame's origin is; and which light is the planet's sun.
/// </summary>
/// <param name="Center">
/// The origin of the medium's frame, the planet's center, relative to the render origin, in the axes of the camera's frame,
/// in m, as an instance's position.
/// </param>
/// <param name="PreviousCenter">The center at the tick before, relative to the same origin, as an instance's previous position.</param>
/// <param name="Medium">The planet's air and its look.</param>
/// <param name="Sun">
/// The index in <see cref="RenderSnapshot.Lights"/> of the planet's sun: the point light that gives the planet's center the
/// most light. Null when no point light gives the planet's center any light.
/// </param>
public readonly record struct RenderAtmosphere(Vector3 Center, Vector3 PreviousCenter, PlanetMedium Medium, int? Sun);

/// <summary>The camera. Its current position is the render origin, so <see cref="Position"/> is zero.</summary>
public struct RenderCamera
{
    public Vector3 Position;
    public Quaternion Rotation;
    public Vector3 PreviousPosition;
    public Quaternion PreviousRotation;

    /// <summary>Vertical field of view in radians.</summary>
    public float VerticalFov;
}

public struct AmbientLight
{
    public Vector3 SkyColor;
    public Vector3 GroundColor;
    public float Intensity;
}

/// <summary>
/// The camera's physics home in a <see cref="RenderSnapshot"/>: the frame that the builder places everything in. It has the
/// axes of the camera's frame and lies near the camera, so places in it are exact near the camera. A numeric home moves its
/// origin now and then (a recenter or the jump of a following frame), and its contents' coordinates lose the move: the
/// count of those shifts tells the renderer that a place that it holds needs a carry (the screen probes' cache).
/// </summary>
public struct RenderHome
{
    /// <summary>The home's frame id (FrameHandle.Id). 0 without a camera.</summary>
    public long Id;

    /// <summary>The render origin, the camera's place at this tick, in the home's coordinates.</summary>
    public Double3 Origin;

    /// <summary>How many times the home's origin has moved since the home was made.</summary>
    public long Shifts;
}

/// <summary>Everything the renderer needs for one simulation tick. Built at the sync point.</summary>
public sealed class RenderSnapshot
{
    public long Tick;
    public double Time;

    /// <summary>The <see cref="System.Diagnostics.Stopwatch"/> timestamp at publication. The render thread uses it to interpolate.</summary>
    public long PublishedAt;

    public RenderCamera Camera;

    /// <summary>
    /// The render origin (the camera position at this tick) in the coordinates of the camera's reference frame.
    /// The renderer anchors world-fixed grids, such as the shadow texel grid, to the frame's origin.
    /// </summary>
    public Double3 OriginInFrame;

    /// <summary>The camera's physics home: its id, the render origin in its coordinates and the shifts of its origin.</summary>
    public RenderHome Home;

    public AmbientLight Ambient;

    /// <summary>
    /// How many camera discontinuities occurred: a first build, another camera entity, or a camera after a missing build.
    /// A count preserves cuts across skipped snapshots. Continuous reference-frame handoffs keep the count and change
    /// <see cref="OriginFrameId"/>. A build without a camera keeps the count.
    /// </summary>
    public long CameraCuts;

    /// <summary>The air that the camera looks through, or null for none: no sky, no haze and no tint.</summary>
    public RenderAtmosphere? Atmosphere;

    /// <summary>
    /// The chain: the camera's frame first, then each semantic parent up to the root of its tree. Empty without a camera.
    /// </summary>
    public readonly List<RenderChainFrame> Chain = [];

    /// <summary>The id of the camera's frame, the first of <see cref="Chain"/>. 0 without a camera.</summary>
    public long OriginFrameId => Chain.Count > 0 ? Chain[0].FrameId : 0;

    /// <summary>
    /// The axes of the root frame of the camera's frame tree, the last of <see cref="Chain"/>, in the axes of the camera's
    /// frame. The star field is fixed to the root's axes. Identity without a camera.
    /// </summary>
    public Quaternion RootRotation => Chain.Count > 0 ? (Quaternion)Chain[^1].Rotation : Quaternion.Identity;

    /// <summary><see cref="RootRotation"/> at the tick before, by the rule of <see cref="RenderChainFrame.PreviousRotation"/>.</summary>
    public Quaternion PreviousRootRotation =>
        Chain.Count > 0 ? (Quaternion)Chain[^1].PreviousRotation : Quaternion.Identity;

    public readonly List<RenderInstance> Instances = [];
    public readonly List<RenderLight> Lights = [];
    public readonly List<FrameOutline> Outlines = [];

    /// <summary>The live puffs, in the order of the rows of the simulation's puff table.</summary>
    public readonly List<RenderPuff> Puffs = [];

    /// <summary>
    /// The look table at the build, by index, with its free entries. <see cref="RenderPuff.Look"/> indexes it. A free
    /// entry is one that no live puff uses.
    /// </summary>
    public readonly List<PuffLook> PuffLooks = [];

    /// <summary>
    /// The age, in s, that every puff gained since the tick before: the step when this build interpolates and the tick
    /// before had a build, and 0 otherwise. A puff's age at the tick before is its
    /// <see cref="RenderPuff.Age"/> less this step.
    /// </summary>
    public float PuffAgeStep;

    /// <summary>
    /// The rig poses of the posed instances, sorted by instance (https://github.com/alexispurslane/tertius/wiki/skinning-and-morphs, "The rig pose in the
    /// snapshot"). <see cref="AddRigPose"/> is the one writer of this list and of the two below.
    /// </summary>
    public readonly List<RenderRigPose> RigPoses = [];

    /// <summary>The joint poses of every entry of <see cref="RigPoses"/>, in the entries' order.</summary>
    public readonly List<Pose> JointPoses = [];

    /// <summary>The morph weights of every entry of <see cref="RigPoses"/>, in the entries' order.</summary>
    public readonly List<float> MorphWeights = [];

    /// <summary>
    /// Empties the lists of the snapshot, the chain and the rig poses among them, sets <see cref="PuffAgeStep"/> to 0, and
    /// removes the <see cref="Atmosphere"/>, so that a builder can fill it again.
    /// </summary>
    public void Clear()
    {
        Atmosphere = null;
        PuffAgeStep = 0;

        Chain.Clear();
        Instances.Clear();
        Lights.Clear();
        Outlines.Clear();
        Puffs.Clear();
        PuffLooks.Clear();
        RigPoses.Clear();
        JointPoses.Clear();
        MorphWeights.Clear();
    }

    /// <summary>Appends the rig pose of the posed instance <paramref name="instance"/>, after every entry of <see cref="RigPoses"/>.</summary>
    /// <param name="instance">The index in <see cref="Instances"/> of the posed instance, above the last entry's.</param>
    /// <param name="joints">The current joint poses.</param>
    /// <param name="previousJoints">The joint poses at the tick before, as many as <paramref name="joints"/>.</param>
    /// <param name="weights">The current morph weights.</param>
    /// <param name="previousWeights">The morph weights at the tick before, as many as <paramref name="weights"/>.</param>
    /// <exception cref="ArgumentException">
    /// An instance that is not above the last entry's or not in <see cref="Instances"/>, or a span whose length differs
    /// from its partner's.
    /// </exception>
    public void AddRigPose(
        int instance,
        ReadOnlySpan<Pose> joints,
        ReadOnlySpan<Pose> previousJoints,
        ReadOnlySpan<float> weights,
        ReadOnlySpan<float> previousWeights
    )
    {
        // Without an entry, the last instance is −1, so a negative instance is never after it.
        int lastInstance = RigPoses.Count > 0 ? RigPoses[^1].Instance : -1;
        bool afterTheLast = instance > lastInstance;
        bool inInstances = instance < Instances.Count;
        if (!afterTheLast || !inInstances)
            throw new ArgumentException(
                $"A rig pose needs an instance after {lastInstance} and below {Instances.Count}, not {instance}.",
                nameof(instance)
            );
        if (previousJoints.Length != joints.Length)
            throw new ArgumentException(
                $"The previous joint poses number {previousJoints.Length}, not {joints.Length} as the current ones do.",
                nameof(previousJoints)
            );
        if (previousWeights.Length != weights.Length)
            throw new ArgumentException(
                $"The previous weights number {previousWeights.Length}, not {weights.Length} as the current ones do.",
                nameof(previousWeights)
            );

        RigPoses.Add(
            new(
                Instance: instance,
                JointStart: JointPoses.Count,
                JointCount: joints.Length,
                WeightStart: MorphWeights.Count,
                WeightCount: weights.Length
            )
        );
        JointPoses.AddRange(joints);
        JointPoses.AddRange(previousJoints);
        MorphWeights.AddRange(weights);
        MorphWeights.AddRange(previousWeights);
    }

    /// <summary>The current joint poses of an entry of <see cref="RigPoses"/>.</summary>
    public ReadOnlySpan<Pose> JointsOf(in RenderRigPose pose) =>
        CollectionsMarshal.AsSpan(JointPoses).Slice(pose.JointStart, pose.JointCount);

    /// <summary>The joint poses at the tick before of an entry of <see cref="RigPoses"/>.</summary>
    public ReadOnlySpan<Pose> PreviousJointsOf(in RenderRigPose pose) =>
        CollectionsMarshal.AsSpan(JointPoses).Slice(pose.JointStart + pose.JointCount, pose.JointCount);

    /// <summary>The current morph weights of an entry of <see cref="RigPoses"/>.</summary>
    public ReadOnlySpan<float> WeightsOf(in RenderRigPose pose) =>
        CollectionsMarshal.AsSpan(MorphWeights).Slice(pose.WeightStart, pose.WeightCount);

    /// <summary>The morph weights at the tick before of an entry of <see cref="RigPoses"/>.</summary>
    public ReadOnlySpan<float> PreviousWeightsOf(in RenderRigPose pose) =>
        CollectionsMarshal.AsSpan(MorphWeights).Slice(pose.WeightStart + pose.WeightCount, pose.WeightCount);
}

// The renderer copies vertices into a GPU buffer, so the field order is the memory layout. The cleanup's member layout
// leaves a type with StructLayout alone.
[StructLayout(LayoutKind.Sequential)]
public struct Vertex
{
    public Vector3 Position;
    public Vector3 Normal;

    /// <summary>Tangent in xyz, bitangent sign in w.</summary>
    public Vector4 Tangent;

    public Vector2 TexCoord;
}

public sealed record MeshData(Vertex[] Vertices, uint[] Indices)
{
    /// <summary>The mesh's rig, skin and morph targets, or null for a rigid mesh (https://github.com/alexispurslane/tertius/wiki/skinning-and-morphs).</summary>
    public MeshRigging? Rigging { get; init; }
}

/// <summary>
/// The rig pose of one posed instance of a <see cref="RenderSnapshot"/>: ranges into
/// <see cref="RenderSnapshot.JointPoses"/> and <see cref="RenderSnapshot.MorphWeights"/>, each of the current values and
/// then as many previous ones. Read its spans with <see cref="RenderSnapshot.JointsOf"/> and the three reads beside it.
/// </summary>
/// <param name="Instance">The index in <see cref="RenderSnapshot.Instances"/> of the posed instance.</param>
/// <param name="JointStart">The entry's first joint pose in <see cref="RenderSnapshot.JointPoses"/>.</param>
/// <param name="JointCount">The rig's joint count: the entry holds twice as many joint poses.</param>
/// <param name="WeightStart">The entry's first weight in <see cref="RenderSnapshot.MorphWeights"/>.</param>
/// <param name="WeightCount">The rig's morph count: the entry holds twice as many weights.</param>
public readonly record struct RenderRigPose(
    int Instance,
    int JointStart,
    int JointCount,
    int WeightStart,
    int WeightCount
);

/// <summary>How the texels of a <see cref="TextureData"/> lie in its bytes, and their color space.</summary>
public enum TextureFormat
{
    /// <summary>Four bytes per texel, red, green, blue and alpha, with the color in sRGB: a color map.</summary>
    Rgba8Srgb,

    /// <summary>Four bytes per texel, red, green, blue and alpha, linear: a data map, such as a normal map.</summary>
    Rgba8Unorm,

    /// <summary>BC7: 16 bytes per block of 4 × 4 texels, with red, green, blue and alpha, the color in sRGB.</summary>
    Bc7Srgb,

    /// <summary>BC7: 16 bytes per block of 4 × 4 texels, with red, green, blue and alpha, linear.</summary>
    Bc7Unorm,

    /// <summary>BC5: 16 bytes per block of 4 × 4 texels, with red and green only, linear. BC5 has no sRGB form.</summary>
    Bc5Unorm,
}

/// <summary>
/// A texture's texels (ARCHITECTURE.md, "Material textures"): <paramref name="Levels"/> mip levels from
/// <paramref name="Width"/> × <paramref name="Height"/> down, each side halved and rounded down to at least 1, one after
/// another in <paramref name="Texels"/>. A level is row-major with its top row first. In a block format a level is rows
/// of 4 × 4 blocks, and the blocks at its right and bottom edges reach past it. The renderer makes the rest of the chain
/// of an RGBA8 texture of one level. Nothing can make the levels of a block format on the GPU, so a block-compressed
/// texture brings every level that it has.
/// </summary>
public sealed record TextureData(
    int Width,
    int Height,
    byte[] Texels,
    TextureFormat Format = TextureFormat.Rgba8Srgb,
    int Levels = 1
)
{
    /// <summary>Whether the format holds the color in sRGB, so that a sample turns it linear.</summary>
    public bool Srgb =>
        Format switch
        {
            TextureFormat.Rgba8Srgb or TextureFormat.Bc7Srgb => true,
            TextureFormat.Rgba8Unorm or TextureFormat.Bc7Unorm or TextureFormat.Bc5Unorm => false,
        };

    /// <summary>Whether the format holds blocks of 4 × 4 texels, whose levels nothing on the GPU can make.</summary>
    public static bool IsBlockCompressed(TextureFormat format) =>
        format switch
        {
            TextureFormat.Rgba8Srgb or TextureFormat.Rgba8Unorm => false,
            TextureFormat.Bc7Srgb or TextureFormat.Bc7Unorm or TextureFormat.Bc5Unorm => true,
        };

    /// <summary>The levels of a full chain from <paramref name="width"/> × <paramref name="height"/> down to 1 × 1.</summary>
    public static int FullChain(int width, int height) => BitOperations.Log2((uint)Math.Max(width, height)) + 1;

    /// <summary>The bytes of a level of <paramref name="width"/> × <paramref name="height"/> texels in <paramref name="format"/>.</summary>
    public static long LevelBytes(TextureFormat format, int width, int height) =>
        IsBlockCompressed(format) ? 16L * ((width + 3) / 4) * ((height + 3) / 4) : 4L * width * height;

    /// <summary>The bytes that <see cref="Levels"/> levels of this size and format take.</summary>
    public long ExpectedBytes()
    {
        long bytes = 0;
        for (int level = 0; level < Levels; level++)
            bytes += LevelBytes(
                format: Format,
                width: Math.Max(1, Width >> level),
                height: Math.Max(1, Height >> level)
            );
        return bytes;
    }
}

/// <summary>
/// A metallic-roughness material (https://github.com/alexispurslane/tertius/wiki/pbr-brdf). Colors are linear RGB. A map left at its default is no map.
/// The metallic-roughness map has glTF's layout: roughness in G, metallic in B, which only the standard model reads. Each
/// map channel multiplies its factor.
/// </summary>
/// <param name="Model">How the surface sends light. The default is a standard non-metal.</param>
/// <param name="Alpha">
/// How the alpha draws. The default is opaque. BaseColor.W is the coverage under a cutout or fringed mode, the opacity
/// under glass, and unread under opaque.
/// </param>
public sealed record MaterialDesc(
    Vector4 BaseColor,
    float Roughness,
    float Reflectance = 0.5f,
    Vector3 Emissive = default,
    TextureId BaseColorMap = default,
    TextureId NormalMap = default,
    TextureId MetallicRoughnessMap = default,
    ShadingModel Model = default,
    AlphaMode Alpha = default
)
{
    public static MaterialDesc Color(Vector4 color, float roughness) => new(BaseColor: color, Roughness: roughness);
}

/// <summary>
/// The resource half of the renderer: what a scene needs to make the meshes, textures, materials and models that its
/// render rows name. The Create methods are thread-safe. Uploads happen on the render thread before the next frame.
/// </summary>
public interface IRenderResources
{
    MeshId CreateMesh(MeshData mesh);
    TextureId CreateTexture(TextureData texture);
    MaterialId CreateMaterial(MaterialDesc material);

    /// <summary>
    /// Makes a model of meshes and materials that this owner created. One id serves every entity that draws the model, so
    /// they share its meshes and materials.
    /// </summary>
    ModelId CreateModel(ModelDesc model);
}

/// <summary>
/// The renderer as the host sees it. <see cref="Render"/> runs only on the render thread.
/// </summary>
public interface IRenderer : IRenderResources, IDisposable
{
    void Resize(int width, int height);

    /// <summary>Draws one frame, interpolated between the previous and current transforms by <paramref name="alpha"/>.</summary>
    void Render(RenderSnapshot snapshot, float alpha);

    /// <summary>
    /// Asks for the pixels of the next frame that <see cref="Render"/> draws. Any thread may call it. That
    /// <c>Render</c> call waits for the frame on the GPU and hands its pixels to <paramref name="sink"/> before it
    /// returns, on its own thread, once. A renderer that keeps its captures in flight hands them over later instead, on
    /// the thread of a later <c>Render</c> or of <see cref="FinishCaptures"/>, in the order drawn. A frame that the output
    /// skips (a minimized window) hands nothing, and the request waits for the next frame that draws. A second request
    /// before the frame replaces the first.
    /// </summary>
    void CaptureNextFrame(ICaptureSink sink);

    /// <summary>
    /// Waits for every drawn frame whose capture the renderer still holds, and hands each to its sink, oldest first, on
    /// the calling thread. A renderer whose captures wait for their frames holds none.
    /// </summary>
    void FinishCaptures();
}
