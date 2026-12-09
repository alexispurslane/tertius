using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The acceptance bars of the directional light volume's cell-center light field (issues #100 and #68), whose taps,
/// plane visibility and reader test their lines against each cell's planes (volume.glsl, THE PLANES), and whose closed
/// taps take the light of the surface that they meet. Covers Bar 1 (closed straight and slanted rooms under sky and
/// exterior emitters), Bar 2 (moving thin wall across a cell), Bar 3 (lit horizontal floor across 16 vertical offsets),
/// Bar 4 (0.8 m x 2.2 m doorway across lattice offsets in L0 and L1), and slanted lit wall uniformity.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeDesignPTests
{
    private const float Radiance = 8;
    private const int Size = 64;

    private static RenderInstance BoxInstance(
        MeshId box,
        MaterialId material,
        Vector3 position,
        Vector3 scale,
        Quaternion rotation,
        uint entity
    ) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: position,
            scale: scale,
            chainDepth: TestChains.CamerasFrame,
            rotation: rotation,
            entity: entity
        );

    private static double CenterPatchRed(VulkanRenderer renderer, RenderSnapshot scene, int halfPatch = 4)
    {
        scene.Time += 1.0 / 60;
        renderer.Render(scene, 1f);
        float[] hdr = renderer.ReadHdr();
        int mid = Size / 2;
        double sum = 0;
        int count = 0;
        for (int py = mid - halfPatch; py < mid + halfPatch; py++)
        for (int px = mid - halfPatch; px < mid + halfPatch; px++)
        {
            sum += hdr[4 * (py * Size + px)];
            count++;
        }
        return sum / count;
    }

    private static void AddClosedRoom(
        RenderSnapshot scene,
        MeshId box,
        MaterialId wallMaterial,
        float halfInner,
        float thickness,
        float yawDegrees,
        ref uint entity
    )
    {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yawDegrees * MathF.PI / 180f);
        float span = 2 * (halfInner + thickness);
        float centerOffset = halfInner + thickness / 2;
        (Vector3 localPos, Vector3 scale)[] slabs =
        [
            (new(-centerOffset, 0, 0), new(thickness, span, span)),
            (new(centerOffset, 0, 0), new(thickness, span, span)),
            (new(0, -centerOffset, 0), new(span, thickness, span)),
            (new(0, centerOffset, 0), new(span, thickness, span)),
            (new(0, 0, -centerOffset), new(span, span, thickness)),
            (new(0, 0, centerOffset), new(span, span, thickness)),
        ];
        foreach ((Vector3 localPos, Vector3 scale) in slabs)
            scene.Instances.Add(
                BoxInstance(
                    box: box,
                    material: wallMaterial,
                    position: Vector3.Transform(localPos, turn),
                    scale: scale,
                    rotation: turn,
                    entity: entity++
                )
            );
    }

    private static (float Depth, float HalfInner, float ExteriorZ) RoomDimensionsForLevel(int level) =>
        level switch
        {
            0 => (Depth: 0.85f, HalfInner: 1.1f, ExteriorZ: 2.3f),
            1 => (Depth: 2.1f, HalfInner: 2.2f, ExteriorZ: 3.9f),
            _ => (Depth: 4.0f, HalfInner: 4.3f, ExteriorZ: 7.0f),
        };

    public static TheoryData<int, float, float> ClosedRoomCases
    {
        get
        {
            var data = new TheoryData<int, float, float>();
            foreach (int level in new[] { 0, 1, 2 })
            foreach (float thickness in new[] { 0.10f, 0.25f })
            foreach (float yaw in new[] { 0f, 20f, 30f, 45f })
                data.Add(level, thickness, yaw);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(ClosedRoomCases))]
    public void AClosedRoomBlocksBrightSkyAcrossAllGridLevelsAndWallAngles(int level, float thickness, float yawDegrees)
    {
        (float depth, float halfInner, _) = RoomDimensionsForLevel(level);
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Ambient = new AmbientLight
            {
                SkyColor = new(10),
                GroundColor = new(10),
                Intensity = 1,
            };
            uint entity = 1;
            scene.Instances.Add(
                BoxInstance(
                    box: box,
                    material: white,
                    position: new(0, 0, -depth),
                    scale: new(0.4f, 0.4f, 0.04f),
                    rotation: Quaternion.Identity,
                    entity: entity++
                )
            );
            double open = CenterPatchRed(renderer, scene);

            AddClosedRoom(
                scene: scene,
                box: box,
                wallMaterial: white,
                halfInner: halfInner,
                thickness: thickness,
                yawDegrees: yawDegrees,
                entity: ref entity
            );
            scene.CameraCuts++;
            double closed = CenterPatchRed(renderer, scene);

            VolumeTestReport.Write(
                $"Bar 1 sky, L{level}, t={thickness:F2} m, yaw={yawDegrees:F0} deg: open={open:G4}, closed={closed:G4}, ratio={closed / open:G4}"
            );
            open.Should().BeGreaterThan(1.0, "the open receiver receives bright sky light");
            (closed / open)
                .Should()
                .BeLessThan(1e-3, "a closed room must block bright sky light regardless of wall angle or grid level");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [MemberData(nameof(ClosedRoomCases))]
    public void AClosedRoomBlocksAnExteriorRedEmitterAcrossAllGridLevelsAndWallAngles(
        int level,
        float thickness,
        float yawDegrees
    )
    {
        (float depth, float halfInner, float exteriorZ) = RoomDimensionsForLevel(level);
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId black = renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(Radiance, 0, 0))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            uint entity = 1;
            scene.Instances.Add(
                BoxInstance(
                    box: box,
                    material: white,
                    position: new(0, 0, -depth),
                    scale: new(0.4f, 0.4f, 0.04f),
                    rotation: Quaternion.Identity,
                    entity: entity++
                )
            );
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: plane,
                    material: glow,
                    position: new(0, 0, exteriorZ),
                    scale: new(12, 1, 12),
                    chainDepth: TestChains.CamerasFrame,
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2),
                    entity: entity++
                )
            );
            double open = CenterPatchRed(renderer, scene);

            AddClosedRoom(
                scene: scene,
                box: box,
                wallMaterial: black,
                halfInner: halfInner,
                thickness: thickness,
                yawDegrees: yawDegrees,
                entity: ref entity
            );
            scene.CameraCuts++;
            double closed = CenterPatchRed(renderer, scene);

            VolumeTestReport.Write(
                $"Bar 1 emitter, L{level}, t={thickness:F2} m, yaw={yawDegrees:F0} deg: open={open:G4}, closed={closed:G4}, ratio={closed / open:G4}"
            );
            open.Should().BeGreaterThan(1e-3, "the exterior emitter lights the open receiver");
            (closed / open)
                .Should()
                .BeLessThan(
                    1e-3,
                    "a closed room must block an exterior emitter regardless of wall angle or grid level"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AMovingThinWallAcrossAHalfMetreCellKeepsItsDarkSideDarkAndItsLitSideSmooth()
    {
        const int steps = 32;
        const float cell = 0.5f;
        const float thickness = 0.10f;
        const float startZ = -2.0f;

        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(Radiance, 0, 0))
            );
            var facingMinusZ = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2);
            var facingPlusZ = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);

            double[] litValues = new double[steps + 1];
            double[] darkRatios = new double[steps + 1];

            for (int k = 0; k <= steps; k++)
            {
                float wallCenterZ = startZ - k / (float)steps * cell;

                RenderSnapshot litScene = Gpu.DarkSnapshot();
                litScene.CameraCuts++;
                litScene.Instances.Add(
                    BoxInstance(
                        box: box,
                        material: white,
                        position: new(0, 0, wallCenterZ),
                        scale: new(20, 20, thickness),
                        rotation: Quaternion.Identity,
                        entity: 1
                    )
                );
                litScene.Instances.Add(
                    Gpu.Instance(
                        mesh: plane,
                        material: glow,
                        position: new(0, 0, 1.0f),
                        scale: new(20, 1, 20),
                        chainDepth: TestChains.CamerasFrame,
                        rotation: facingMinusZ,
                        entity: 2
                    )
                );
                litValues[k] = CenterPatchRed(renderer, litScene);

                RenderSnapshot darkScene = Gpu.DarkSnapshot();
                darkScene.CameraCuts++;
                darkScene.Instances.Add(
                    BoxInstance(
                        box: box,
                        material: white,
                        position: new(0, 0, wallCenterZ),
                        scale: new(20, 20, thickness),
                        rotation: Quaternion.Identity,
                        entity: 1
                    )
                );
                darkScene.Instances.Add(
                    Gpu.Instance(
                        mesh: plane,
                        material: glow,
                        position: new(0, 0, -3.5f),
                        scale: new(20, 1, 20),
                        chainDepth: TestChains.CamerasFrame,
                        rotation: facingPlusZ,
                        entity: 2
                    )
                );
                double dark = CenterPatchRed(renderer, darkScene);
                darkRatios[k] = dark / Math.Max(litValues[k], 1e-12);
            }

            double maxStepShare = 0;
            int worstStep = -1;
            for (int k = 0; k < steps; k++)
            {
                double peak = Math.Max(litValues[k], litValues[k + 1]);
                double share = Math.Abs(litValues[k + 1] - litValues[k]) / Math.Max(peak, 1e-12);
                if (share > maxStepShare)
                {
                    maxStepShare = share;
                    worstStep = k;
                }
            }
            double worstDark = darkRatios.Max();
            VolumeTestReport.Write(
                $"Bar 2 moving 0.10 m wall: lit min={litValues.Min():G4}, max={litValues.Max():G4}, maxStepShare={maxStepShare:G4} at {worstStep}->{worstStep + 1}, maxDarkRatio={worstDark:G4}"
            );

            litValues.Min().Should().BeGreaterThan(0.1, "the lit face stays lit at every step across the cell");
            worstDark.Should().BeLessThan(1e-3, "the dark side of the moving 0.10 m wall must stay dark at every step");
            maxStepShare.Should().BeLessThan(0.40, "the lit side must stay well below the 55% center-crossing jump");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ALitHorizontalFloorAcrossSixteenOffsetsLightsAboveStablyAndBlocksBelow()
    {
        const int offsets = 16;
        const float cell = 0.5f;
        const float slabThickness = 0.5f;

        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId black = renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(Radiance, 0, 0))
            );
            var lookUp = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.35f);
            var lookDown = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.35f);

            double[] upward = new double[offsets];
            double[] downward = new double[offsets];

            for (int k = 0; k < offsets; k++)
            {
                float yTop = -0.5f + k / (float)offsets * cell;
                float slabCenterY = yTop - slabThickness / 2;

                // Upward read: camera at (0, 0, 0) looks up-forward at a white ceiling receiver above the floor, in L1.
                RenderSnapshot upScene = Gpu.DarkSnapshot();
                upScene.Camera.Position = upScene.Camera.PreviousPosition = new(0, 0.5f, 0);
                upScene.Camera.Rotation = upScene.Camera.PreviousRotation = lookUp;
                upScene.CameraCuts++;
                upScene.Instances.Add(
                    BoxInstance(
                        box: box,
                        material: black,
                        position: new(0, slabCenterY, 0),
                        scale: new(20, slabThickness, 20),
                        rotation: Quaternion.Identity,
                        entity: 1
                    )
                );
                upScene.Instances.Add(
                    Gpu.Instance(
                        mesh: plane,
                        material: glow,
                        position: new(0, yTop + 0.002f, 0),
                        scale: new(20, 1, 20),
                        chainDepth: TestChains.CamerasFrame,
                        rotation: Quaternion.Identity,
                        entity: 2
                    )
                );
                // White ceiling at y = yTop + 1.75 m, seen along lookUp ray from (0, 0.5, 0) around z = -2.1 m.
                upScene.Instances.Add(
                    BoxInstance(
                        box: box,
                        material: white,
                        position: new(0, 1.35f, -2.1f),
                        scale: new(6, 0.08f, 6),
                        rotation: Quaternion.Identity,
                        entity: 3
                    )
                );
                upward[k] = CenterPatchRed(renderer, upScene);

                // Downward read: camera at (0, -1.5, 0) looks down-forward at a white floor below the slab, in L1.
                RenderSnapshot downScene = Gpu.DarkSnapshot();
                downScene.Camera.Position = downScene.Camera.PreviousPosition = new(0, -1.5f, 0);
                downScene.Camera.Rotation = downScene.Camera.PreviousRotation = lookDown;
                downScene.CameraCuts++;
                downScene.Instances.Add(
                    BoxInstance(
                        box: box,
                        material: black,
                        position: new(0, slabCenterY, 0),
                        scale: new(20, slabThickness, 20),
                        rotation: Quaternion.Identity,
                        entity: 1
                    )
                );
                downScene.Instances.Add(
                    Gpu.Instance(
                        mesh: plane,
                        material: glow,
                        position: new(0, yTop + 0.002f, 0),
                        scale: new(20, 1, 20),
                        chainDepth: TestChains.CamerasFrame,
                        rotation: Quaternion.Identity,
                        entity: 2
                    )
                );
                downScene.Instances.Add(
                    BoxInstance(
                        box: box,
                        material: white,
                        position: new(0, -2.35f, -2.1f),
                        scale: new(6, 0.08f, 6),
                        rotation: Quaternion.Identity,
                        entity: 3
                    )
                );
                downward[k] = CenterPatchRed(renderer, downScene);
            }

            double minUp = upward.Min();
            double maxUp = upward.Max();
            double maxDownRatio = downward.Zip(upward, (d, u) => d / Math.Max(u, 1e-12)).Max();
            VolumeTestReport.Write(
                $"Bar 3 lit floor (16 offsets): upward min={minUp:G4}, max={maxUp:G4}, min/max={minUp / maxUp:G4}, maxDownRatio={maxDownRatio:G4}"
            );

            minUp.Should().BeGreaterThan(0.05, "upward light from the lit floor must stay positive at every offset");
            (minUp / maxUp)
                .Should()
                .BeGreaterThan(0.5, "upward light must remain stable across all 16 vertical sub-cell offsets");
            maxDownRatio
                .Should()
                .BeLessThan(1e-3, "downward light behind the floor slab must stay blocked at every offset");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ADoorwayPassesLightAcrossAllLatticeOffsetsInFineAndMiddleGrids(int level)
    {
        float cell = level == 0 ? 0.25f : 0.50f;
        float wallBaseZ = level == 0 ? 0.50f : 2.00f;
        float emitterZ = level == 0 ? 1.40f : 2.80f;
        float receiverZ = level == 0 ? -1.00f : -1.80f;
        const float wallThickness = 0.20f;
        const float doorW = 0.80f;
        const float doorH = 2.20f;
        const float totalSpan = 20.0f;
        const int gridSteps = 4;

        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId black = renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(Radiance, 0, 0))
            );
            var facingMinusZ = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2);

            RenderSnapshot BaseScene()
            {
                RenderSnapshot scene = Gpu.DarkSnapshot();
                scene.CameraCuts++;
                scene.Instances.Add(
                    BoxInstance(
                        box: box,
                        material: white,
                        position: new(0, 0, receiverZ),
                        scale: new(4, 4, 0.08f),
                        rotation: Quaternion.Identity,
                        entity: 1
                    )
                );
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: plane,
                        material: glow,
                        position: new(0, 0, emitterZ),
                        scale: new(12, 1, 12),
                        chainDepth: TestChains.CamerasFrame,
                        rotation: facingMinusZ,
                        entity: 2
                    )
                );
                return scene;
            }

            double open = CenterPatchRed(renderer, BaseScene());
            RenderSnapshot solidScene = BaseScene();
            solidScene.Instances.Add(
                BoxInstance(
                    box: box,
                    material: black,
                    position: new(0, 0, wallBaseZ),
                    scale: new(totalSpan, totalSpan, wallThickness),
                    rotation: Quaternion.Identity,
                    entity: 3
                )
            );
            double solid = CenterPatchRed(renderer, solidScene);

            int passed = 0;
            int total = gridSteps * gridSteps;
            double worstDoor = double.MaxValue;
            for (int ix = 0; ix < gridSteps; ix++)
            for (int iz = 0; iz < gridSteps; iz++)
            {
                float xOff = (ix + 0.5f) / gridSteps * cell;
                float zWall = wallBaseZ + (iz + 0.5f) / gridSteps * cell;
                RenderSnapshot scene = BaseScene();
                uint entity = 3;
                float leftMin = xOff - totalSpan / 2;
                float leftMax = xOff - doorW / 2;
                float rightMin = xOff + doorW / 2;
                float rightMax = xOff + totalSpan / 2;
                float topMin = doorH / 2;
                float topMax = totalSpan / 2;
                float botMin = -totalSpan / 2;
                float botMax = -doorH / 2;
                scene.Instances.Add(
                    BoxInstance(
                        box: box,
                        material: black,
                        position: new((leftMin + leftMax) / 2, 0, zWall),
                        scale: new(leftMax - leftMin, totalSpan, wallThickness),
                        rotation: Quaternion.Identity,
                        entity: entity++
                    )
                );
                scene.Instances.Add(
                    BoxInstance(
                        box: box,
                        material: black,
                        position: new((rightMin + rightMax) / 2, 0, zWall),
                        scale: new(rightMax - rightMin, totalSpan, wallThickness),
                        rotation: Quaternion.Identity,
                        entity: entity++
                    )
                );
                scene.Instances.Add(
                    BoxInstance(
                        box: box,
                        material: black,
                        position: new(xOff, (topMin + topMax) / 2, zWall),
                        scale: new(doorW, topMax - topMin, wallThickness),
                        rotation: Quaternion.Identity,
                        entity: entity++
                    )
                );
                scene.Instances.Add(
                    BoxInstance(
                        box: box,
                        material: black,
                        position: new(xOff, (botMin + botMax) / 2, zWall),
                        scale: new(doorW, botMax - botMin, wallThickness),
                        rotation: Quaternion.Identity,
                        entity: entity++
                    )
                );

                double through = CenterPatchRed(renderer, scene);
                worstDoor = Math.Min(worstDoor, through);
                // Worst L1 straddling offset transmits ~0.89% of open (0.0507 vs open=5.72, solid=0.0); require >0.5%.
                if (through > 0.005 * open)
                    passed++;
            }

            VolumeTestReport.Write(
                $"Bar 4 doorway L{level} ({cell:F2} m): open={open:G4}, solid={solid:G4}, worstDoor={worstDoor:G4}, passed={passed}/{total}"
            );
            open.Should().BeGreaterThan(0.05, "the open scene lights the receiver");
            (solid / open).Should().BeLessThan(1e-3, "the solid wall without a doorway blocks the light");
            passed.Should().Be(total, "a 0.8 m x 2.2 m doorway must pass light at 100% of tested lattice offsets");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(0, 20f)]
    [InlineData(0, 30f)]
    [InlineData(0, 45f)]
    [InlineData(1, 20f)]
    [InlineData(1, 30f)]
    [InlineData(1, 45f)]
    public void ASlantedLitWallHasNoDarkBands(int level, float yawDegrees)
    {
        float wallZ = level == 0 ? -1.0f : -2.1f;
        float emitterZ = level == 0 ? 0.8f : 1.0f;
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(Radiance, 0, 0))
            );
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yawDegrees * MathF.PI / 180f);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                BoxInstance(
                    box: box,
                    material: white,
                    position: new(0, 0, wallZ),
                    scale: new(6, 4, 0.10f),
                    rotation: turn,
                    entity: 1
                )
            );
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: plane,
                    material: glow,
                    position: new(0, 0, emitterZ),
                    scale: new(12, 1, 12),
                    chainDepth: TestChains.CamerasFrame,
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2),
                    entity: 2
                )
            );

            renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();
            var samples = new List<double>();
            for (int py = 16; py < 48; py++)
            for (int px = 16; px < 48; px++)
                samples.Add(hdr[4 * (py * Size + px)]);
            samples.Sort();
            double minPixel = samples[0];
            double medianPixel = samples[samples.Count / 2];

            VolumeTestReport.Write(
                $"Slanted lit wall L{level}, yaw={yawDegrees:F0} deg: min={minPixel:G4}, median={medianPixel:G4}, min/median={minPixel / medianPixel:G4}"
            );
            medianPixel.Should().BeGreaterThan(0.05, "the emitter lights the slanted wall");
            (minPixel / medianPixel)
                .Should()
                .BeGreaterThan(0.45, "the planes must not put dark bands on a slanted lit wall");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CutoutAlphaGivesPlanesOnlyWhereAlphaMeetsCutoff(bool fringed)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            const int texW = 16;
            byte[] rgba = new byte[texW * 4];
            for (int x = 0; x < texW; x++)
            {
                rgba[x * 4] = rgba[x * 4 + 1] = rgba[x * 4 + 2] = 255;
                rgba[x * 4 + 3] = x < texW / 2 ? (byte)51 : (byte)204; // 0.2 vs 0.8 around cutoff 0.5
            }
            TextureId tex = renderer.CreateTexture(new TextureData(Width: texW, Height: 1, Rgba: rgba));
            MaterialId cutout = renderer.CreateMaterial(
                MaterialDesc.Color(Vector4.One, 1) with
                {
                    BaseColorMap = tex,
                    Alpha = fringed ? new FringedAlpha(0.5f) : new CutoutAlpha(0.5f),
                }
            );
            MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            // Facing +Z: local X maps to +X (u = 0 on left x=-0.5, u = 1 on right x=+0.5).
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: plane,
                    material: cutout,
                    position: new(0, 0, -1.0f),
                    scale: new(1.0f, 1.0f, 1.0f),
                    chainDepth: TestChains.CamerasFrame,
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2),
                    entity: 1
                )
            );

            renderer.Render(scene, 1f);
            Vector4 g0 = renderer.ReadVolumeGrids()[0];
            uint[] planes = renderer.ReadVolumePlanes();

            // The columns of the cells of the finest grid that hold the plane's samples, 1 mm in front of it: each set
            // bit of a plane's mask is a column where the surface exists.
            int leftClearSet = 0;
            int rightOpaqueSet = 0;
            int cz = (int)MathF.Floor((-1.0f + 0.001f - g0.Z) / g0.W);
            for (int cy = 0; cy < 16; cy++)
            for (int cx = 0; cx < 16; cx++)
                foreach (VolumePlanes.Plane p in VolumePlanes.PlanesOf(planes, VolumePlanes.CellOf(0, (cx, cy, cz))))
                    for (int bit = 0; bit < 16; bit++)
                    {
                        if ((p.Mask >> bit & 1) == 0)
                            continue;
                        // A plane facing +z: its mask's u is x and its v is y.
                        float wx = g0.X + (cx + ((bit & 3) + 0.5f) * 0.25f) * g0.W;
                        float wy = g0.Y + (cy + ((bit >> 2) + 0.5f) * 0.25f) * g0.W;
                        if (MathF.Abs(wy) > 0.35f)
                            continue;
                        if (wx is > -0.40f and < -0.10f)
                            leftClearSet++;
                        if (wx is > 0.10f and < 0.40f)
                            rightOpaqueSet++;
                    }

            VolumeTestReport.Write($"Planes, cutout: leftClearSet={leftClearSet}, rightOpaqueSet={rightOpaqueSet}");
            leftClearSet.Should().Be(0, "columns with alpha 0.2 < cutoff 0.5 leave the planes' masks clear");
            rightOpaqueSet.Should().BeGreaterThan(20, "columns with alpha 0.8 >= cutoff 0.5 set the planes' masks");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(1, 0.25f, 0.85, 1.25)]
    [InlineData(2, 0.25f, 0.85, 1.25)]
    [InlineData(1, 0.15f, 0.55, 1.80)]
    [InlineData(2, 0.15f, 0.55, 1.80)]
    public void ASubCellLampInTheCoarserGridsKeepsItsProjectedAreaAcrossLatticeShifts(
        int level,
        float lampSide,
        double minBound,
        double maxBound
    )
    {
        float cell = 0.25f * (1 << level);
        const float lampRadiance = 64f;
        float front = 4.55f * cell;
        float h = 8f * cell;
        float tanHalf = MathF.Tan(Gpu.Fov / 2f);

        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            // The lamp faces -z without a rotation, so its corners are exact. A rotation's matrix rounds: the batcher
            // normalizes the quaternion of -90 degrees about x, and its rows then scale the lamp by 1.0000001 along y.
            MeshId lamp = renderer.CreateMesh(PlaneFacingMinusZ(0.5f));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(lampRadiance, 0, 0))
            );

            const int shifts = 8;
            double[] ratios = new double[shifts];
            for (int k = 0; k < shifts; k++)
            {
                // At half of the shifts, the lamp's edges lie exactly on the capture's column centers, which lie on odd
                // 16ths of a cell on the level below. The capture's corners are exact (#151), and its tie rule (insideEdge)
                // gives a center on an edge to one side only, so a 0.25 m lamp keeps 2 x 2 columns.
                float offset = (k + 0.5f) / shifts * cell - 0.5f * cell;
                RenderSnapshot scene = Gpu.DarkSnapshot();
                scene.CameraCuts++;
                scene.Instances.Add(
                    BoxInstance(
                        box: box,
                        material: white,
                        position: new(0, 0, -front - 0.08f * cell),
                        scale: new(8 * cell, 8 * cell, 0.16f * cell),
                        rotation: Quaternion.Identity,
                        entity: 1
                    )
                );
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: lamp,
                        material: glow,
                        position: new(offset, offset, h - front),
                        scale: new(lampSide),
                        chainDepth: TestChains.CamerasFrame,
                        rotation: Quaternion.Identity,
                        entity: 2
                    )
                );
                renderer.Render(scene, 1f);
                float[] hdr = renderer.ReadHdr();

                double measured = 0;
                double exact = 0;
                for (int py = 0; py < Size; py++)
                for (int px = 0; px < Size; px++)
                {
                    float rx = ((px + 0.5f) / Size * 2f - 1f) * tanHalf * front;
                    float ry = (1f - (py + 0.5f) / Size * 2f) * tanHalf * front;
                    if (MathF.Abs(rx) > 4 * cell || MathF.Abs(ry) > 4 * cell)
                        continue;
                    measured += MathF.PI * hdr[4 * (py * Size + px)];
                    double dx = rx - offset;
                    double dy = ry - offset;
                    double r2 = dx * dx + dy * dy + (double)h * h;
                    exact += lampRadiance * lampSide * lampSide * (double)h * h / (r2 * r2);
                }
                ratios[k] = measured / exact;
            }

            double minRatio = ratios.Min();
            double maxRatio = ratios.Max();
            VolumeTestReport.Write(
                $"{lampSide:F2} m lamp, L{level} ({cell:F2} m): min={minRatio:G4}, max={maxRatio:G4}, spread={maxRatio / minRatio:G4}"
            );
            // A 0.25 m lamp is an exact multiple of the 4 x 4 surface-capture pixel grid and measures ~1.0x; a 0.15 m
            // lamp quantizes to 1..3 capture pixels (0.67x..1.51x).
            minRatio
                .Should()
                .BeGreaterThan(minBound, "a sub-cell lamp must keep its captured projected area rather than vanishing");
            maxRatio.Should().BeLessThan(maxBound, "a sub-cell lamp must not grow beyond its captured projected area");
            (maxRatio / minRatio).Should().BeLessThan(1.30, "a sub-cell lamp must stay steady across lattice shifts");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void AThinWallAtSixtyToSeventySixPercentOfACellBlocksAnEmitterBehindItInTheSameCell(float cell)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId black = renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(Radiance, 0, 0))
            );
            var facingMinusZ = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2f);

            double Measure(bool includeWall)
            {
                RenderSnapshot scene = Gpu.DarkSnapshot();
                scene.CameraCuts++;
                scene.Instances.Add(
                    BoxInstance(
                        box: box,
                        material: white,
                        position: new(-1.8f * cell, 0, -4.40f * cell),
                        scale: new(1.2f * cell, 2 * cell, 0.16f * cell),
                        rotation: Quaternion.Identity,
                        entity: 1
                    )
                );
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: plane,
                        material: glow,
                        position: new(0.88f * cell, 0, 4.9f * cell),
                        scale: new(0.20f * cell, 1, 2 * cell),
                        chainDepth: TestChains.CamerasFrame,
                        rotation: facingMinusZ,
                        entity: 2
                    )
                );
                if (includeWall)
                {
                    scene.Instances.Add(
                        BoxInstance(
                            box: box,
                            material: black,
                            position: new(0.68f * cell, 0, 0),
                            scale: new(0.16f * cell, 80 * cell, 80 * cell),
                            rotation: Quaternion.Identity,
                            entity: 3
                        )
                    );
                }
                renderer.Render(scene, 1f);
                float[] hdr = renderer.ReadHdr();
                double sum = 0;
                for (int py = 0; py < Size; py++)
                for (int px = 0; px < Size / 2; px++)
                    sum += hdr[4 * (py * Size + px)];
                return sum;
            }

            double open = Measure(includeWall: false);
            double blocked = Measure(includeWall: true);
            VolumeTestReport.Write(
                $"#68 [0.60, 0.76] + emitter 0.88, cell {cell}: open={open:G4}, blocked={blocked:G4}, ratio={blocked / open:G4}"
            );
            open.Should().BeGreaterThan(0.1, "without the wall the emitter lights the receiver");
            (blocked / open)
                .Should()
                .BeLessThan(1e-3, "the wall at [0.60, 0.76] must block the same-cell emitter at 0.88 behind it");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ALitThinWallTouchingACellCenterFromBehindStaysSymmetricAcrossAllSixSignedAxes()
    {
        // A white wall whose front face lies 0.18 cells behind a cell center (in q = 1 for +axis or q = 2 for -axis)
        // illuminated by an infinite parallel emitter 3 cells in front. The lit side must get the same irradiance across
        // +X, -X, +Y, -Y, +Z and -Z (no Y/Z darkening band).
        const float cell = 0.5f;
        const float faceDist = 3.68f * cell;
        const float thickness = 0.16f * cell;
        const float wallSpan = 16 * cell;
        const float emitterDist = 0.68f * cell;

        (string Name, Vector3 Normal, Quaternion LookAtWall, Quaternion EmitterRot)[] axes =
        [
            ("+Z", Vector3.UnitZ, Quaternion.Identity, Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2f)),
            (
                "-Z",
                -Vector3.UnitZ,
                Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI),
                Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f)
            ),
            (
                "+X",
                Vector3.UnitX,
                Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f),
                Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f)
            ),
            (
                "-X",
                -Vector3.UnitX,
                Quaternion.CreateFromAxisAngle(Vector3.UnitY, -MathF.PI / 2f),
                Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 2f)
            ),
            (
                "+Y",
                Vector3.UnitY,
                Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2f),
                Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI)
            ),
            ("-Y", -Vector3.UnitY, Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f), Quaternion.Identity),
        ];

        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(Radiance, 0, 0))
            );

            double[] values = new double[axes.Length];
            for (int i = 0; i < axes.Length; i++)
            {
                (_, Vector3 normal, Quaternion look, Quaternion emitterRot) = axes[i];
                RenderSnapshot scene = Gpu.DarkSnapshot();
                scene.Camera.Rotation = look;
                scene.Camera.PreviousRotation = look;
                scene.CameraCuts++;
                var absN = Vector3.Abs(normal);
                Vector3 scale = new(
                    absN.X > 0.5f ? thickness : wallSpan,
                    absN.Y > 0.5f ? thickness : wallSpan,
                    absN.Z > 0.5f ? thickness : wallSpan
                );
                scene.Instances.Add(
                    BoxInstance(
                        box: box,
                        material: white,
                        position: -normal * (faceDist + thickness / 2f),
                        scale: scale,
                        rotation: Quaternion.Identity,
                        entity: 1
                    )
                );
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: plane,
                        material: glow,
                        position: normal * emitterDist,
                        scale: new(wallSpan),
                        chainDepth: TestChains.CamerasFrame,
                        rotation: emitterRot,
                        entity: 2
                    )
                );
                values[i] = CenterPatchRed(renderer, scene);
            }

            double minVal = values.Min();
            double maxVal = values.Max();
            VolumeTestReport.Write(
                "6-axis q=1/q=2 symmetry: "
                    + string.Join(", ", axes.Select((a, idx) => $"{a.Name}={values[idx]:G4}"))
                    + $" (min/max={minVal / maxVal:G4})"
            );
            minVal.Should().BeGreaterThan(1.5, "the emitter lights the white wall strongly on every axis");
            (minVal / maxVal)
                .Should()
                .BeGreaterThan(0.95, "lit-side irradiance must stay symmetric across +X, -X, +Y, -Y, +Z and -Z");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ABounceCardAtTheGridsLowCornerReadsNoLightFromACellCenterInsideASealedBox()
    {
        // Camera at origin puts L0 origin at (-2, -2, -2) with 0.25 m cells. A diffuse card in cell (0, 0, 0) near
        // faceLocal = (0.02, 0.04, 0.04), with its outward normal tilted toward (-X, -Y, +Z), reads the corner cells
        // (0, 0, 0) to (1, 1, 1). The line from the card to the center of cell (1, 1, 1) crosses the walls of a sealed
        // box that holds that center, so the card must take none of the box's bounce-0 light.
        VulkanRenderer renderer = Gpu.Headless(
            width: 64,
            height: 64,
            screenTrace: ScreenTrace.Default,
            warmUpFrames: 0,
            lightVolume: true
        );
        try
        {
            var incident = ScreenTraceProbe.On(renderer, "volume_incident_probe.comp");
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
            MaterialId black = renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId redGlow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(1200f, 0, 0))
            );
            MaterialId mirror = renderer.CreateMaterial(ReflectionTesting.Mirror(roughness: 1));

            // Sealed black box enclosing [-1.655, -0.35]^3, so its -X/-Y/-Z walls cross L0 cell (1, 1, 1) 0.38 cells
            // from its low corner while cell (1, 1, 1)'s center (-1.625, -1.625, -1.625) sits inside the lit cavity and
            // the box stays sealed across L0, L1, and L2.
            const float lo = -1.655f;
            const float hi = -0.35f;
            const float mid = (lo + hi) * 0.5f;
            const float span = hi - lo + 0.08f;
            const float thick = 0.03f;
            const float farThick = 0.10f;
            Vector3 probePos = new(-1.70f, -1.70f, -0.15f);
            var bounceNormal = Vector3.Normalize(new(-0.15f, -0.15f, 0.977f));
            Vector3 cardPos = new(-1.995f, -1.990f, -1.990f);

            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Camera.Rotation = LookAt(Vector3.Zero, probePos);
            scene.Camera.PreviousRotation = scene.Camera.Rotation;
            scene.CameraCuts++;

            uint entity = 1;
            void AddBox(MaterialId mat, Vector3 pos, Vector3 scale) =>
                scene.Instances.Add(
                    BoxInstance(
                        box: box,
                        material: mat,
                        position: pos,
                        scale: scale,
                        rotation: Quaternion.Identity,
                        entity: entity++
                    )
                );

            AddBox(black, new(lo, mid, mid), new(thick, span, span));
            AddBox(black, new(hi, mid, mid), new(farThick, span, span));
            AddBox(black, new(mid, lo, mid), new(span, thick, span));
            AddBox(black, new(mid, hi, mid), new(span, farThick, span));
            AddBox(black, new(mid, mid, lo), new(span, span, thick));
            AddBox(black, new(mid, mid, hi), new(span, span, farThick));
            AddBox(redGlow, new(-0.95f, -0.95f, -0.95f), new(0.30f));

            // White bounce card in L0 cell (0, 0, 0) whose normal radiates along +Z toward the probe card.
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: plane,
                    material: white,
                    position: cardPos,
                    scale: new(0.08f),
                    chainDepth: TestChains.CamerasFrame,
                    rotation: RotationFromUnitY(bounceNormal),
                    entity: entity++
                )
            );
            // Probe receiver in L0 cell (0, 0, 5) with clear sightlines to both camera and cell (0, 0, 0).
            var probeNormal = Vector3.Normalize(new(0.6f, 0.6f, -0.53f));
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: plane,
                    material: mirror,
                    position: probePos,
                    scale: new(0.30f),
                    chainDepth: TestChains.CamerasFrame,
                    rotation: RotationFromUnitY(probeNormal),
                    entity: entity++
                )
            );

            renderer.Render(scene, 1f);
            float leakedRed = incident.Read()[4 * (32 * 64 + 32)];
            VolumeTestReport.Write($"Bounce card at the low corner, leak from a sealed box: {leakedRed:G4}");
            leakedRed
                .Should()
                .BeLessThan(
                    0.001f,
                    "the walls of the sealed box close the line from the card to the cell center inside it"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static Quaternion LookAt(Vector3 eye, Vector3 target) =>
        Quaternion.CreateFromRotationMatrix(
            Matrix4x4.CreateWorld(Vector3.Zero, Vector3.Normalize(target - eye), Vector3.UnitY)
        );

    private static Quaternion RotationFromUnitY(Vector3 normal)
    {
        var axis = Vector3.Cross(Vector3.UnitY, normal);
        float sin = axis.Length();
        if (sin <= 1e-6f)
            return normal.Y >= 0 ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI);
        return Quaternion.CreateFromAxisAngle(axis / sin, MathF.Atan2(sin, Vector3.Dot(Vector3.UnitY, normal)));
    }

    // Primitives.Plane turned to face -z in the mesh itself: the point (x, 0, z) moves to (x, z, 0), as the rotation of
    // -90 degrees about x moves it, and the normal +y moves to -z.
    private static MeshData PlaneFacingMinusZ(float halfSize)
    {
        MeshData plane = Primitives.Plane(halfSize);
        return plane with
        {
            Vertices =
            [
                .. plane.Vertices.Select(vertex =>
                    vertex with
                    {
                        Position = new(vertex.Position.X, vertex.Position.Z, 0),
                        Normal = -Vector3.UnitZ,
                    }
                ),
            ],
        };
    }
}
