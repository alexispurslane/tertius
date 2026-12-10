using System.Numerics;
using Tertius.Host;
using Tertius.Simulation;

namespace Tertius.Demo;

public static partial class DemoScenes
{
    /// <summary>
    /// Research of #112: eleven metal spheres and eleven metal floor strips of perceptual roughness 0 to 1 in steps of
    /// 0.1, from -X to +X, in a closed room 8 m wide, 8 m long and 3.2 m high with a lamp panel on its ceiling. The room
    /// shows whether the mean light of a surface steps where the reflection rays hand over to the map.
    /// </summary>
    private static SceneInstance RoughnessRow(World world, IRenderResources resources)
    {
        var scene = new SceneInstance();
        FrameHandle room = world.CreateRootFrame(new(FrameBounds.Sphere(1e4f)));
        scene.Add("room", room.Entity);
        world.Ambient = SpaceAmbient;
        var gray = new Vector4(x: 0.6f, y: 0.6f, z: 0.6f, w: 1);
        (string Name, Double3 Center, Vector3 Size, Vector4 Color)[] slabs =
        [
            ("floor", new(0, -0.5, -1), new(10, 1, 10), gray),
            ("ceiling", new(0, 3.7, -1), new(10, 1, 10), gray),
            ("back-wall", new(0, 1.6, -5.5), new(10, 4, 1), new(x: 0.7f, y: 0.35f, z: 0.15f, w: 1)),
            ("near-wall", new(0, 1.6, 3.5), new(10, 4, 1), new(x: 0.15f, y: 0.35f, z: 0.7f, w: 1)),
            ("left-wall", new(-4.5, 1.6, -1), new(1, 4, 10), gray),
            ("right-wall", new(4.5, 1.6, -1), new(1, 4, 10), gray),
        ];
        foreach ((string name, Double3 center, Vector3 size, Vector4 color) in slabs)
            BounceSlab(
                world: world,
                resources: resources,
                scene: scene,
                frame: room,
                name: name,
                center: center,
                size: size,
                color: color
            );

        var panelHalf = new Vector3(1, 0.05f, 0.5f);
        RectLightData light = PanelLight(
            offset: new(0, -panelHalf.Y, 0),
            front: -Vector3.UnitY,
            across: Vector3.UnitX,
            width: 2 * panelHalf.X,
            height: 2 * panelHalf.Z,
            power: CabinLampPower
        );
        scene.Add(
            "lamp",
            world.Spawn(
                DrawnAt(
                    frame: room,
                    position: new(0, 3.1, -1),
                    render: new()
                    {
                        Mesh = resources.CreateMesh(Primitives.Box(panelHalf)),
                        Material = LampPanelMaterial(resources: resources, light: light),
                        BoundingRadius = panelHalf.Length(),
                        Flags = RenderFlags.Visible | RenderFlags.NoImpostor,
                        Light = light,
                    }
                )
            )
        );

        const float radius = 0.24f;
        var stripHalf = new Vector3(0.24f, 0.02f, 1);
        MeshId sphere = resources.CreateMesh(Primitives.Sphere(radius, segments: 96, rings: 48));
        MeshId strip = resources.CreateMesh(Primitives.Box(stripHalf));
        for (int i = 0; i <= 10; i++)
        {
            MaterialId metal = resources.CreateMaterial(
                new(
                    BaseColor: new(x: 0.9f, y: 0.9f, z: 0.9f, w: 1),
                    Roughness: i / 10f,
                    Model: new StandardShading(Metallic: 1)
                )
            );
            double x = (i - 5) * 0.56;
            scene.Add($"sphere-{i}", world.Spawn(DrawnAt(room, new(x, 1.5, -3.5), Shaded(sphere, metal, radius))));
            scene.Add(
                $"strip-{i}",
                world.Spawn(DrawnAt(room, new(x, stripHalf.Y, -2.6), Shaded(strip, metal, stripHalf.Length())))
            );
        }

        AddCamera(world: world, scene: scene, frame: room, pose: LookingAt(new(0, 1.6, 1.5), new(0, 0.85, -3.5)));
        return scene;
    }
}
