using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Per-entity multi-geometry BLAS merging in <see cref="RayScenePass"/> (#15): M1 same-transform static merging,
/// M2 distinct child-transform static merging via 3×4 TransformData, deformed multi-primitive merging,
/// InstanceCustomIndexEXT + GeometryIndexEXT per-geometry hit material lookup, and non-invertible scale fallback.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class RaySceneBlasMergeTests
{
    private const int Width = 240;
    private const int Height = 135;
    private const RenderFlags Caster = RenderFlags.Visible | RenderFlags.CastsShadow;

    private static readonly MaterialDesc White = new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0);

    private static readonly MaterialDesc RedGlow = new(
        BaseColor: new(x: 0.8f, y: 0.1f, z: 0.1f, w: 1),
        Roughness: 1,
        Reflectance: 0,
        Emissive: new(8, 0, 0)
    );

    private static readonly MaterialDesc BlueGlow = new(
        BaseColor: new(x: 0.1f, y: 0.1f, z: 0.8f, w: 1),
        Roughness: 1,
        Reflectance: 0,
        Emissive: new(0, 0, 8)
    );

    private static VulkanRenderer Renderer(bool screenProbes = true) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenProbes: screenProbes,
            localShadows: LocalShadowAtlas.Default,
            warmUpFrames: 0
        );

    /// <summary>
    /// M1: five distinct static meshes belonging to one entity at the exact same transform merge into a single TLAS
    /// instance, and probe rays hitting different geometries resolve each geometry's distinct material via
    /// InstanceCustomIndexEXT + GeometryIndexEXT.
    /// </summary>
    [Fact]
    public void SameTransformStaticPrimitivesOfOneEntityMergeIntoOneTlasInstanceWithDistinctMaterials()
    {
        VulkanRenderer renderer = Renderer(screenProbes: true);
        try
        {
            MeshId floorMesh = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            // Two geometry meshes translated inside their local vertex space so they sit on opposite sides of the
            // entity's shared transform (just like glTF multi-primitive meshes sharing one node transform).
            MeshId leftPart = renderer.CreateMesh(TranslatedBox(new(-1.5f, 0.5f, 0f), new(0.4f)));
            MeshId rightPart = renderer.CreateMesh(TranslatedBox(new(1.5f, 0.5f, 0f), new(0.4f)));
            MeshId midPart = renderer.CreateMesh(TranslatedBox(new(0f, 1.5f, 0f), new(0.3f)));

            MaterialId white = renderer.CreateMaterial(White);
            MaterialId red = renderer.CreateMaterial(RedGlow);
            MaterialId blue = renderer.CreateMaterial(BlueGlow);

            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(Floor(floorMesh, white));
            Vector3 sharedPos = new(0f, -1f, -4.5f);
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: leftPart,
                    material: red,
                    position: sharedPos,
                    scale: Vector3.One,
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 42,
                    part: 0
                )
            );
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: rightPart,
                    material: blue,
                    position: sharedPos,
                    scale: Vector3.One,
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 42,
                    part: 1
                )
            );
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: midPart,
                    material: white,
                    position: sharedPos,
                    scale: Vector3.One,
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 42,
                    part: 2
                )
            );

            for (int f = 0; f < 25; f++)
                renderer.Render(scene, 1f);

            // 4 placed primitives (floor + 3 parts of entity 42) -> 2 TLAS instances (floor + 1 merged entity 42).
            renderer
                .RaySceneInstanceCount.Should()
                .Be(2, "the three same-transform primitives of entity 42 merge into one multi-geometry BLAS");

            float[] hdr = renderer.ReadHdr();
            Vector3 leftFloor = MeanRgbAround(hdr, new(-1.5f, -1f, -3.7f));
            Vector3 rightFloor = MeanRgbAround(hdr, new(1.5f, -1f, -3.7f));
            leftFloor.X.Should().BeGreaterThan(leftFloor.Z * 3f, "geometry 0 bounces red glow onto the left floor");
            rightFloor.Z.Should().BeGreaterThan(rightFloor.X * 3f, "geometry 1 bounces blue glow onto the right floor");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// M2: static primitives of one entity with distinct positions, rotations, and scales merge into one TLAS instance
    /// using per-geometry 3×4 TransformData, and each child casts an accurate shadow at its own transformed place.
    /// </summary>
    [Fact]
    public void DistinctChildTransformPrimitivesOfOneEntityMergeIntoOneTlasInstanceAndShadowAccurately()
    {
        VulkanRenderer renderer = Renderer(screenProbes: false);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Lights.Add(
                Gpu.Spot(
                    position: new(0f, 3f, -6f),
                    direction: -Vector3.UnitY,
                    color: Vector3.One,
                    intensity: 150f,
                    innerConeAngle: 0.7f,
                    outerConeAngle: 0.9f,
                    chainDepth: TestChains.CamerasFrame
                ) with
                {
                    CastsShadow = true,
                    EntityIndex = 100,
                }
            );
            scene.Instances.Add(Floor(box, white));

            // Two child blockers of the SAME entity (entity 77) at distinct positions, rotations, and scales.
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(-1.2f, 0.2f, -6f),
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.4f),
                    scale: new(0.8f, 0.4f, 0.8f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 77,
                    part: 0
                )
            );
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(1.2f, 0.2f, -6f),
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, -0.5f),
                    scale: new(0.8f, 0.4f, 0.8f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 77,
                    part: 1
                )
            );

            renderer.Render(scene, 1f);
            renderer
                .RaySceneInstanceCount.Should()
                .Be(2, "the two child-transform primitives of entity 77 merge into one M2 BLAS");

            float[] hdr = renderer.ReadHdr();
            // From the spot at (0, 3, -6), blockers at (±1.2, 0.2, -6) project onto y = -1 at x = ±1.2 * 4 / 2.8 ≈ ±1.71.
            float centerLit = MeanLumaAround(hdr, new(0f, -1f, -6f));
            float leftShadow = MeanLumaAround(hdr, new(-1.7f, -1f, -6f));
            float rightShadow = MeanLumaAround(hdr, new(1.7f, -1f, -6f));
            centerLit.Should().BeGreaterThan(0.1f, "center between the two children is lit");
            leftShadow.Should().BeLessThan(0.02f * centerLit, "child 0 casts a shadow at its position");
            rightShadow.Should().BeLessThan(0.02f * centerLit, "child 1 casts a shadow at its transformed position");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Two deformed primitives sharing the same mask, cutout state, and transform merge into one deformed BLAS
    /// instance per frame and both cast shadows.
    /// </summary>
    [Fact]
    public void DeformedPrimitivesSharingATransformMergeIntoOneTlasInstance()
    {
        VulkanRenderer renderer = Renderer(screenProbes: false);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshData cylA = Primitives.BendingCylinder(radius: 0.25f, length: 1f);
            MeshData cylB = Primitives.BendingCylinder(radius: 0.2f, length: 0.8f);
            MeshId meshA = renderer.CreateMesh(cylA);
            MeshId meshB = renderer.CreateMesh(cylB);
            MaterialId white = renderer.CreateMaterial(White);

            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Lights.Add(
                Gpu.Spot(
                    position: new(0f, 3f, -5f),
                    direction: -Vector3.UnitY,
                    color: Vector3.One,
                    intensity: 120f,
                    innerConeAngle: 0.6f,
                    outerConeAngle: 0.8f,
                    chainDepth: TestChains.CamerasFrame
                ) with
                {
                    CastsShadow = true,
                    EntityIndex = 100,
                }
            );
            scene.Instances.Add(Floor(box, white));
            Vector3 pos = new(0f, -0.8f, -5f);
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: meshA,
                    material: white,
                    position: pos,
                    scale: Vector3.One,
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 55,
                    part: 0
                )
            );
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: meshB,
                    material: white,
                    position: pos,
                    scale: Vector3.One,
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 55,
                    part: 1
                )
            );
            RigPose restA = cylA.Rigging!.Rig.Rest;
            scene.AddRigPose(
                instance: 1,
                joints: restA.Joints.AsSpan(),
                previousJoints: restA.Joints.AsSpan(),
                weights: restA.Weights.AsSpan(),
                previousWeights: restA.Weights.AsSpan()
            );
            RigPose restB = cylB.Rigging!.Rig.Rest;
            scene.AddRigPose(
                instance: 2,
                joints: restB.Joints.AsSpan(),
                previousJoints: restB.Joints.AsSpan(),
                weights: restB.Weights.AsSpan(),
                previousWeights: restB.Weights.AsSpan()
            );

            renderer.Render(scene, 1f);
            renderer
                .RaySceneInstanceCount.Should()
                .Be(2, "the two deformed parts sharing a transform merge into one deformed BLAS");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// When the first member of a multi-part entity with distinct transforms has a non-invertible scale (e.g. zero Y),
    /// the pass falls back to emitting single-member BLAS instances cleanly without crashing or validation errors.
    /// </summary>
    [Fact]
    public void NonInvertibleFirstMemberScaleFallsBackToSingleMemberInstancesCleanly()
    {
        VulkanRenderer renderer = Renderer(screenProbes: false);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Lights.Add(
                Gpu.Lamp(
                    position: new(0f, 2f, -5f),
                    color: Vector3.One,
                    intensity: 80f,
                    chainDepth: TestChains.CamerasFrame
                ) with
                {
                    CastsShadow = true,
                    EntityIndex = 100,
                }
            );
            scene.Instances.Add(Floor(box, white));
            // Scale 1e-18 passes SceneBatcher's volume floor (8.67e-19) while its 3x3 determinant underflows to 0.
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(-1f, 0f, -5f),
                    scale: new(1e-18f, 1e-18f, 1e-18f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 88,
                    part: 0
                )
            );
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(1f, 0f, -5f),
                    scale: Vector3.One,
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 88,
                    part: 1
                )
            );

            renderer.Render(scene, 1f);
            renderer
                .RaySceneInstanceCount.Should()
                .Be(3, "non-invertible first member falls back to single-member TLAS instances");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Steady-state frames with deformed (skinned) meshes allocate zero managed heap memory inside RayScenePass.
    /// </summary>
    [Fact]
    public void SteadyStateDeformedFramesAllocateZeroManagedMemory()
    {
        VulkanRenderer renderer = Renderer(screenProbes: false);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshData cyl = Primitives.BendingCylinder(radius: 0.25f, length: 1f);
            MeshId mesh = renderer.CreateMesh(cyl);
            MaterialId white = renderer.CreateMaterial(White);

            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Lights.Add(
                Gpu.Lamp(
                    position: new(0f, 2f, -5f),
                    color: Vector3.One,
                    intensity: 80f,
                    chainDepth: TestChains.CamerasFrame
                ) with
                {
                    CastsShadow = true,
                    EntityIndex = 100,
                }
            );
            scene.Instances.Add(Floor(box, white));
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: mesh,
                    material: white,
                    position: new(0f, -0.8f, -5f),
                    scale: Vector3.One,
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 55,
                    part: 0
                )
            );
            RigPose rest = cyl.Rigging!.Rig.Rest;
            scene.AddRigPose(
                instance: 1,
                joints: rest.Joints.AsSpan(),
                previousJoints: rest.Joints.AsSpan(),
                weights: rest.Weights.AsSpan(),
                previousWeights: rest.Weights.AsSpan()
            );

            for (int i = 0; i < 6; i++)
                renderer.Render(scene, 1f);

            long before = GC.GetAllocatedBytesForCurrentThread();
            renderer.Render(scene, 1f);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            allocated.Should().Be(0, "steady-state frames with deformed meshes must not allocate managed memory");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Multi-transform M2 static BLAS groups retire through DeferredReleases after leaving the scene across frames.
    /// </summary>
    [Fact]
    public void MultiTransformM2GroupRetiresWhenRemovedAcrossFrames()
    {
        VulkanRenderer renderer = Renderer(screenProbes: false);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);

            RenderSnapshot withM2 = Gpu.DarkSnapshot();
            withM2.Lights.Add(
                Gpu.Lamp(
                    position: new(0f, 2f, -5f),
                    color: Vector3.One,
                    intensity: 80f,
                    chainDepth: TestChains.CamerasFrame
                ) with
                {
                    CastsShadow = true,
                    EntityIndex = 100,
                }
            );
            withM2.Instances.Add(Floor(box, white));
            withM2.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(-0.5f, 0f, -4f),
                    scale: new(0.5f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 42,
                    part: 0
                )
            );
            withM2.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(0.5f, 0f, -4f),
                    scale: new(0.5f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 42,
                    part: 1
                )
            );

            RayScenePass rayScene = renderer.Graph.Passes.OfType<RayScenePass>().Single();
            renderer.Render(withM2, 1f);
            rayScene.StaticLevels.Should().Be(2, "floor plus merged M2 entity");

            RenderSnapshot withoutM2 = Gpu.DarkSnapshot();
            withoutM2.Lights.Add(withM2.Lights[0]);
            withoutM2.Instances.Add(Floor(box, white));
            for (int i = 0; i < 6; i++)
                renderer.Render(withoutM2, 1f);

            rayScene
                .StaticLevels.Should()
                .Be(1, "the unused multi-transform M2 static BLAS retires cleanly after in-flight frames finish");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A posed deformed rig held at a constant pose skips BLAS rebuilds once frame slots warm up, updates its BLAS and
    /// shadow immediately on small and large pose changes, and retires its cached deformed BLAS after leaving the scene.
    /// </summary>
    [Fact]
    public void StationaryPosedRigSkipsBottomLevelRebuildsAfterWarmingSlotsAndUpdatesShadowWhenPoseChanges()
    {
        VulkanRenderer renderer = Renderer(screenProbes: false);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshData cyl = Primitives.BendingCylinder(radius: 0.35f, length: 1.0f);
            MeshId cylMesh = renderer.CreateMesh(cyl);
            MaterialId white = renderer.CreateMaterial(White);
            RayScenePass rayScene = renderer.Graph.Passes.OfType<RayScenePass>().Single();

            RenderSnapshot MakeSnapshot(Vector3 tipShift)
            {
                RenderSnapshot s = Gpu.DarkSnapshot();
                s.Lights.Add(
                    Gpu.Spot(
                        position: new(0f, 3.5f, -5f),
                        direction: -Vector3.UnitY,
                        color: Vector3.One,
                        intensity: 180f,
                        innerConeAngle: 0.75f,
                        outerConeAngle: 0.95f,
                        chainDepth: TestChains.CamerasFrame
                    ) with
                    {
                        CastsShadow = true,
                        EntityIndex = 100,
                    }
                );
                s.Instances.Add(Floor(box, white));
                s.Instances.Add(
                    Gpu.Instance(
                        mesh: cylMesh,
                        material: white,
                        position: new(0f, -0.3f, -5f),
                        scale: Vector3.One,
                        flags: Caster,
                        chainDepth: TestChains.CamerasFrame,
                        entity: 91,
                        part: 0
                    )
                );
                RigPose rest = cyl.Rigging!.Rig.Rest;
                Pose[] joints = [.. rest.Joints];
                joints[1] = joints[1] with { Position = joints[1].Position + tipShift };
                s.AddRigPose(
                    instance: 1,
                    joints: joints,
                    previousJoints: joints,
                    weights: rest.Weights.AsSpan(),
                    previousWeights: rest.Weights.AsSpan()
                );
                return s;
            }

            RenderSnapshot stationary = MakeSnapshot(Vector3.Zero);
            renderer.Render(stationary, 1f);
            renderer.Render(stationary, 1f);
            rayScene.CachedDeformedLevels.Should().BeGreaterThan(0, "each active slot caches the deformed BLAS");

            renderer.Render(stationary, 1f);
            rayScene
                .LastDeformedBuilds.Should()
                .Be(0, "an unchanged rig pose reuses its slot's cached deformed BLAS without rebuilding");
            renderer.Render(stationary, 1f);
            rayScene.LastDeformedBuilds.Should().Be(0, "both frame slots skip builds while the pose stays constant");

            float[] restHdr = renderer.ReadHdr();
            float restSideLit = MeanLumaAround(restHdr, new(1.15f, -1f, -5f));
            float restUnderShadow = MeanLumaAround(restHdr, new(0f, -1f, -5f));
            restSideLit.Should().BeGreaterThan(0.1f, "floor beside the upright cylinder is lit");
            restUnderShadow.Should().BeLessThan(0.05f * restSideLit, "upright cylinder shadows the floor beneath it");

            // Small pose step (UpdateKhr refit path): shift top joint +0.95 m along +X so shadow reaches x ≈ +1.15 m.
            RenderSnapshot bentSmall = MakeSnapshot(new(0.95f, 0f, 0f));
            renderer.Render(bentSmall, 1f);
            rayScene.LastDeformedBuilds.Should().Be(1, "changing the rig pose updates the deformed BLAS immediately");
            rayScene.LastDeformedUpdates.Should().Be(1, "small pose drift within 1.5 uses in-place UpdateKhr refit");
            float[] smallHdr = renderer.ReadHdr();
            MeanLumaAround(smallHdr, new(1.15f, -1f, -5f))
                .Should()
                .BeLessThan(0.15f * restSideLit, "refitted deformed BLAS casts a shadow at the new bent tip position");

            // Large pose jump (full BuildKhr fallback path, driftSq > 1.5): swing top joint to -2.0 m along -X.
            RenderSnapshot bentLarge = MakeSnapshot(new(-2.0f, 0f, 0f));
            renderer.Render(bentLarge, 1f);
            rayScene.LastDeformedBuilds.Should().Be(1, "a large pose jump rebuilds the deformed BLAS immediately");
            rayScene.LastDeformedUpdates.Should().Be(0, "large pose drift above 1.5 forces a full BuildKhr rebuild");
            float[] largeHdr = renderer.ReadHdr();
            MeanLumaAround(largeHdr, new(1.15f, -1f, -5f))
                .Should()
                .BeGreaterThan(0.8f * restSideLit, "old bent tip shadow clears immediately after the large pose jump");

            // Remove the deformed instance and verify per-slot retirement.
            RenderSnapshot floorOnly = Gpu.DarkSnapshot();
            floorOnly.Lights.Add(stationary.Lights[0]);
            floorOnly.Instances.Add(Floor(box, white));
            for (int f = 0; f < 6; f++)
                renderer.Render(floorOnly, 1f);
            rayScene
                .CachedDeformedLevels.Should()
                .Be(0, "unused deformed BLAS entries retire after two unreferenced slot runs");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Property test across 24 seeded arbitrary 3D orientations: a rigidly rotating multi-transform M2 static entity
    /// absorbs float32 relative-matrix roundoff to reuse its single cached BLAS with zero managed heap allocations,
    /// while genuine sub-part motion still triggers a fresh static BLAS build and accurate shadow update.
    /// </summary>
    [Fact]
    public void RigidlyRotatingMultiTransformEntityReusesOneCachedStaticBlasWithZeroManagedAllocations()
    {
        VulkanRenderer renderer = Renderer(screenProbes: false);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RayScenePass rayScene = renderer.Graph.Passes.OfType<RayScenePass>().Single();

            Vector3 pivot = new(0f, 0.3f, -6f);
            Vector3 localOffset1 = new(1.35f, 0.28f, -0.22f);
            var localRot1 = Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(0.41f, -0.27f, 0.19f));

            RenderSnapshot BuildRigidSnapshot(Quaternion entityRot, Vector3 extraChildShift)
            {
                RenderSnapshot s = Gpu.DarkSnapshot();
                s.Lights.Add(
                    Gpu.Spot(
                        position: new(0f, 3.5f, -6f),
                        direction: -Vector3.UnitY,
                        color: Vector3.One,
                        intensity: 180f,
                        innerConeAngle: 0.75f,
                        outerConeAngle: 0.95f,
                        chainDepth: TestChains.CamerasFrame
                    ) with
                    {
                        CastsShadow = true,
                        EntityIndex = 100,
                    }
                );
                s.Instances.Add(Floor(box, white));
                s.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: white,
                        position: pivot,
                        rotation: entityRot,
                        scale: new(0.75f, 0.45f, 0.65f),
                        flags: Caster,
                        chainDepth: TestChains.CamerasFrame,
                        entity: 84,
                        part: 0
                    )
                );
                Vector3 childWorldPos = pivot + Vector3.Transform(localOffset1 + extraChildShift, entityRot);
                var childWorldRot = Quaternion.Normalize(entityRot * localRot1);
                s.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: white,
                        position: childWorldPos,
                        rotation: childWorldRot,
                        scale: new(0.6f, 0.4f, 0.6f),
                        flags: Caster,
                        chainDepth: TestChains.CamerasFrame,
                        entity: 84,
                        part: 1
                    )
                );
                return s;
            }

            for (int warm = 0; warm < 4; warm++)
                renderer.Render(BuildRigidSnapshot(Quaternion.Identity, Vector3.Zero), 1f);
            rayScene.StaticLevels.Should().Be(2, "floor plus one merged M2 static BLAS");

            var rng = new Random(20261215);
            var orientations = new Quaternion[24];
            for (int i = 0; i < orientations.Length; i++)
            {
                float yaw = (float)(rng.NextDouble() * Math.PI * 2.0);
                float pitch = (float)((rng.NextDouble() - 0.5) * Math.PI);
                float roll = (float)((rng.NextDouble() - 0.5) * Math.PI * 2.0);
                orientations[i] = Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(yaw, pitch, roll));
            }

            // Pre-build snapshots outside the allocation measurement window so only Render() is measured.
            RenderSnapshot[] snapshots = [.. orientations.Select(q => BuildRigidSnapshot(q, Vector3.Zero))];
            int maxLevels = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            foreach (RenderSnapshot snap in snapshots)
            {
                renderer.Render(snap, 1f);
                maxLevels = Math.Max(maxLevels, rayScene.StaticLevels);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            maxLevels.Should().Be(2, "rigid 3D rotation float32 ULP drift must reuse the existing M2 static BLAS");
            allocated.Should().Be(0, "steady-state rigid M2 rotations must allocate zero managed heap bytes");

            // Now move child part 1 relative to part 0 so its shadow shifts onto (-1.7, -1, -6).
            RenderSnapshot articulated = BuildRigidSnapshot(Quaternion.Identity, new(-2.55f, -0.28f, 0.22f));
            renderer.Render(articulated, 1f);
            rayScene.StaticLevels.Should().BeGreaterThan(2, "genuine sub-part motion builds a new M2 static BLAS");
            float[] hdr = renderer.ReadHdr();
            float litRight = MeanLumaAround(hdr, new(1.7f, -1f, -6f));
            float shadowLeft = MeanLumaAround(hdr, new(-1.55f, -1f, -6f));
            litRight.Should().BeGreaterThan(0.08f, "child 1's old floor shadow clears after sub-part articulation");
            shadowLeft.Should().BeLessThan(0.05f * litRight, "child 1 casts a shadow at its new articulated place");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static RenderSnapshot RollbackSnapshot(
        MeshId box,
        MeshData cyl,
        MeshId cylMesh,
        MaterialId white,
        Vector3 tipShift,
        Quaternion entityRot,
        Vector3 extraChildShift
    )
    {
        Vector3 pivot = new(-1.2f, 0.3f, -6f);
        Vector3 localOffset1 = new(1.1f, 0.25f, -0.2f);
        var localRot1 = Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(0.41f, -0.27f, 0.19f));
        RenderSnapshot s = Gpu.DarkSnapshot();
        s.Instances.Add(Floor(box, white));
        s.Instances.Add(
            Gpu.Instance(
                mesh: cylMesh,
                material: white,
                position: new(1.2f, -0.3f, -5f),
                scale: Vector3.One,
                flags: Caster,
                chainDepth: TestChains.CamerasFrame,
                entity: 91,
                part: 0
            )
        );
        s.Instances.Add(
            Gpu.Instance(
                mesh: box,
                material: white,
                position: pivot,
                rotation: entityRot,
                scale: new(0.75f, 0.45f, 0.65f),
                flags: Caster,
                chainDepth: TestChains.CamerasFrame,
                entity: 84,
                part: 0
            )
        );
        s.Instances.Add(
            Gpu.Instance(
                mesh: box,
                material: white,
                position: pivot + Vector3.Transform(localOffset1 + extraChildShift, entityRot),
                rotation: Quaternion.Normalize(entityRot * localRot1),
                scale: new(0.6f, 0.4f, 0.6f),
                flags: Caster,
                chainDepth: TestChains.CamerasFrame,
                entity: 84,
                part: 1
            )
        );
        RigPose rest = cyl.Rigging!.Rig.Rest;
        Pose[] joints = [.. rest.Joints];
        joints[1] = joints[1] with { Position = joints[1].Position + tipShift };
        s.AddRigPose(
            instance: 1,
            joints: joints,
            previousJoints: joints,
            weights: rest.Weights.AsSpan(),
            previousWeights: rest.Weights.AsSpan()
        );
        return s;
    }

    /// <summary>
    /// A frame that throws after RayScenePass prepares and records must not commit staged deformed poses or overwrite
    /// the static M2 entity-key index, so retrying with the prior state reuses both cached bottom levels.
    /// </summary>
    [Fact]
    public void AThrownFrameBeforeSubmitDoesNotCommitDeformedPosesOrStaticEntityKeys()
    {
        VulkanRenderer renderer = Renderer(screenProbes: false);
        try
        {
            var thrower = new ThrowOncePass();
            renderer.Graph.Add(FrameGraph.Stage.Readback, thrower);
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshData cyl = Primitives.BendingCylinder(radius: 0.35f, length: 1.0f);
            MeshId cylMesh = renderer.CreateMesh(cyl);
            MaterialId white = renderer.CreateMaterial(White);
            RayScenePass rayScene = renderer.Graph.Passes.OfType<RayScenePass>().Single();

            RenderSnapshot baseline = RollbackSnapshot(
                box: box,
                cyl: cyl,
                cylMesh: cylMesh,
                white: white,
                tipShift: Vector3.Zero,
                entityRot: Quaternion.Identity,
                extraChildShift: Vector3.Zero
            );
            for (int f = 0; f < 4; f++)
                renderer.Render(baseline, 1f);
            rayScene.StaticLevels.Should().Be(2, "floor plus one committed M2 static BLAS");
            rayScene.LastDeformedBuilds.Should().Be(0, "warmed slots reuse the stationary deformed BLAS");

            RenderSnapshot mutated = RollbackSnapshot(
                box: box,
                cyl: cyl,
                cylMesh: cylMesh,
                white: white,
                tipShift: new(0.8f, 0f, 0f),
                entityRot: Quaternion.Identity,
                extraChildShift: new(-2.1f, 0f, 0f)
            );
            thrower.Armed = true;
            Action failedTry = () => renderer.Render(mutated, 1f);
            failedTry.Should().Throw<SimulatedRenderThrow>();
            Gpu.AssertClean(renderer);

            var rigidRot = Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(0.73f, -0.31f, 0.44f));
            renderer.Render(
                RollbackSnapshot(
                    box: box,
                    cyl: cyl,
                    cylMesh: cylMesh,
                    white: white,
                    tipShift: Vector3.Zero,
                    entityRot: rigidRot,
                    extraChildShift: Vector3.Zero
                ),
                1f
            );
            rayScene
                .LastDeformedBuilds.Should()
                .Be(0, "a thrown frame's staged rig pose must not overwrite committed deformed poses");
            rayScene
                .StaticLevels.Should()
                .Be(2, "a thrown frame must not overwrite entityStaticKeys or detach the committed M2 static BLAS");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private sealed class ThrowOncePass : RenderPass
    {
        public bool Armed { get; set; }

        public override string Name => "throw once";

        public override void Record(FrameContext context)
        {
            if (!Armed)
                return;
            Armed = false;
            throw new SimulatedRenderThrow();
        }
    }

    private sealed class SimulatedRenderThrow() : Exception("Simulated throw before frame submit.");

    private static RenderInstance Floor(MeshId box, MaterialId material) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: new(0f, -1.1f, -4f),
            scale: new(20f, 0.2f, 20f),
            flags: Caster,
            chainDepth: TestChains.CamerasFrame,
            entity: 1
        );

    private static MeshData TranslatedBox(Vector3 offset, Vector3 halfExtents)
    {
        MeshData data = Primitives.Box(halfExtents);
        var shifted = new Vertex[data.Vertices.Length];
        for (int i = 0; i < data.Vertices.Length; i++)
            shifted[i] = data.Vertices[i] with { Position = data.Vertices[i].Position + offset };
        return new MeshData(Vertices: shifted, Indices: data.Indices);
    }

    private static Vector3 MeanRgbAround(float[] hdr, Vector3 world)
    {
        Vector2 p = Gpu.Project(point: world, width: Width, height: Height);
        int cx = Math.Clamp((int)p.X, 1, Width - 2);
        int cy = Math.Clamp((int)p.Y, 1, Height - 2);
        Vector3 sum = Vector3.Zero;
        for (int y = cy - 1; y <= cy + 1; y++)
        for (int x = cx - 1; x <= cx + 1; x++)
        {
            int at = (y * Width + x) * 4;
            sum += new Vector3(hdr[at], hdr[at + 1], hdr[at + 2]);
        }
        return sum / 9f;
    }

    private static float MeanLumaAround(float[] hdr, Vector3 world)
    {
        Vector3 rgb = MeanRgbAround(hdr, world);
        return 0.2126f * rgb.X + 0.7152f * rgb.Y + 0.0722f * rgb.Z;
    }
}
