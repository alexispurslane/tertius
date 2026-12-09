using System.Numerics;
using Tertius.Host;
using Tertius.Simulation;

namespace Tertius.Demo;

// Research scenes of #168 (the one plane model): the small glowing panels before a wall, for a walk across grid snaps,
// and a closed box with a red lamp inside, seen from outside.
public static partial class DemoScenes
{
    private static IEnumerable<Scene> TraceProbeScenes =>
        [new("trace-panels", TracePanels), new("trace-box", TraceBox)];

    /// <summary>
    /// A white wall whose front lies at z = -3.4 on a gray floor at y = 0, under a dim ambient light and no sun, and three
    /// glowing panels of 10 × 10 × 1 cm, 2.5 m up, facing the wall from 1 m (red, x = -3), 3 m (green, x = 0) and 6 m
    /// (blue, x = 3). The <c>person</c> stands at x = -6, z = 0 and faces the wall; D walks it along +X at 3 m/s, and its
    /// eye, 1.7 m up, is the camera.
    /// </summary>
    private static SceneInstance TracePanels(World world, IRenderResources resources)
    {
        var scene = new SceneInstance();
        FrameHandle ground = TraceGround(world, resources, scene);
        BounceSlab(
            world: world,
            resources: resources,
            scene: scene,
            frame: ground,
            name: "wall",
            center: new(0, 2, -3.5),
            size: new(24, 4, 0.2f),
            color: new(x: 0.8f, y: 0.8f, z: 0.8f, w: 1)
        );
        var half = new Vector3(0.05f, 0.05f, 0.005f);
        MeshId panel = resources.CreateMesh(Primitives.Box(half));
        (string Name, double X, double Distance, Vector3 Color)[] panels =
        [
            ("panel-1m", -3, 1, new(1, 0.02f, 0.02f)),
            ("panel-3m", 0, 3, new(0.02f, 1, 0.02f)),
            ("panel-6m", 3, 6, new(0.02f, 0.05f, 1)),
        ];
        foreach ((string name, double x, double distance, Vector3 color) in panels)
            scene.Add(
                name,
                world.Spawn(
                    DrawnAt(
                        ground,
                        new(x, 2.5, -3.4 + distance),
                        Shaded(
                            panel,
                            resources.CreateMaterial(new(BaseColor: new(color, 1), Roughness: 1, Emissive: 400 * color)),
                            half.Length()
                        )
                    )
                )
            );
        world.Ambient = new()
        {
            SkyColor = new(0.05f),
            GroundColor = new(0.02f),
            Intensity = 1,
        };
        Entity person = TracePerson(world: world, scene: scene, ground: ground, place: new(-6, 0.95, 0));
        world.Camera = person;
        scene.AddView("person");
        return scene;
    }

    /// <summary>
    /// A closed box of 2 cm gray walls, 1 m on a side outside, on a gray floor at y = 0, with a red lamp at its middle, under
    /// a dim ambient light and no sun. The <c>camera</c> stands outside, 2.4 m from the box's middle along +X and +Z, 1.6 m
    /// up, and looks at the box's middle.
    /// </summary>
    private static SceneInstance TraceBox(World world, IRenderResources resources)
    {
        var scene = new SceneInstance();
        FrameHandle ground = TraceGround(world, resources, scene);
        var gray = new Vector4(x: 0.6f, y: 0.6f, z: 0.6f, w: 1);
        const float t = 0.02f;
        (string Name, Double3 Center, Vector3 Size)[] walls =
        [
            ("box-bottom", new(0, t / 2, 0), new(1, t, 1)),
            ("box-top", new(0, 1 - t / 2, 0), new(1, t, 1)),
            ("box-west", new(-0.5 + t / 2, 0.5, 0), new(t, 1 - 2 * t, 1)),
            ("box-east", new(0.5 - t / 2, 0.5, 0), new(t, 1 - 2 * t, 1)),
            ("box-north", new(0, 0.5, -0.5 + t / 2), new(1 - 2 * t, 1 - 2 * t, t)),
            ("box-south", new(0, 0.5, 0.5 - t / 2), new(1 - 2 * t, 1 - 2 * t, t)),
        ];
        foreach ((string name, Double3 center, Vector3 size) in walls)
            BounceSlab(world: world, resources: resources, scene: scene, frame: ground, name: name, center: center, size: size, color: gray);
        scene.Add(
            "red-lamp",
            world.Spawn(
                new()
                {
                    Frame = ground,
                    Pose = new(new(0, 0.5, 0), DQuaternion.Identity),
                    Render = new RenderData
                    {
                        Light = new PointLightData(
                            Offset: new(Vector3.Zero, Quaternion.Identity),
                            Color: new(1, 0.02f, 0.02f),
                            Power: 20,
                            Radius: LampRadius,
                            CastsShadow: true
                        ),
                    },
                }
            )
        );
        world.Ambient = new()
        {
            SkyColor = new(0.3f),
            GroundColor = new(0.1f),
            Intensity = 1,
        };
        AddCamera(world: world, scene: scene, frame: ground, pose: LookingAt(new(2.4, 1.6, 2.4), new(0, 0.5, 0)));
        return scene;
    }

    // The root frame `ground`, with gravity, and a static gray floor 50 m wide whose top lies at y = 0.
    private static FrameHandle TraceGround(World world, IRenderResources resources, SceneInstance scene)
    {
        FrameHandle ground = world.CreateRootFrame(new(FrameBounds.Sphere(1e6f), GravityField.Uniform(new(0, -9.81f, 0))));
        scene.Add("ground", ground);
        scene.Add(
            "floor",
            world.Spawn(
                new()
                {
                    Frame = ground,
                    Pose = new(new(0, -0.5, 0), DQuaternion.Identity),
                    Body = new(Shape: new BoxShapeDesc(new(25, 0.5f, 25)), Motion: BodyMotion.Static),
                    Render = Drawn(
                        resources: resources,
                        mesh: Primitives.Box(new(25, 0.5f, 25)),
                        color: new(x: 0.4f, y: 0.4f, z: 0.38f, w: 1),
                        boundingRadius: 36
                    ),
                }
            )
        );
        return ground;
    }

    // The capsule person of the doorway at `place`, facing -Z, whose eye is the camera.
    private static Entity TracePerson(World world, SceneInstance scene, FrameHandle ground, Double3 place)
    {
        Entity person = world.Spawn(
            new()
            {
                Frame = ground,
                Pose = new(place, DQuaternion.Identity),
                Body = new(Shape: new CapsuleShapeDesc(0.6f, 0.3f), Motion: BodyMotion.Character, Mass: YardPersonMass),
                // The person draws nothing: its eye is the camera, and a body around the eye would close every ray of the
                // light volume's cells there.
                Render = new RenderData(),
                Components = [new PersonControl(new(0, 0.75f, 0))],
                Subscriptions = [Topics.Input],
            }
        );
        scene.Add("person", person);
        return person;
    }
}
