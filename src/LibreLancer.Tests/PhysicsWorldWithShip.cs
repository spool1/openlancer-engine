using System;
using System.Collections.Concurrent;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using LibreLancer.Data.GameData.World;
using LibreLancer.Physics;
using LibreLancer.Resources;
using LibreLancer.Server;
using LibreLancer.Server.Components;
using LibreLancer.World;
using LibreLancer.World.Components;
using Xunit;

namespace LibreLancer.Tests;

// A physics world with an asteroid field and a ship, by default 100 units from the center of the field zone. With
// player, the ship is the ship of a player. With player or resources, the world has a server world that keeps only its
// actions. The field then reads the collision models of its cube asteroids from the resources of that server world.
internal sealed class PhysicsWorldWithShip : IDisposable
{
    public PhysicsWorldWithShip(AsteroidField field, bool player, Vector3? shipPosition = null,
        ResourceManager? resources = null)
    {
        var serverResources = resources ?? new MockData().Resources;
        World = new GameWorld(null, null, serverResources, null, initPhys: true);
        if (player || resources != null)
        {
            ServerActions = new ConcurrentQueue<Action>();
            var server = (ServerWorld) RuntimeHelpers.GetUninitializedObject(typeof(ServerWorld));
            typeof(ServerWorld).GetField("actions", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(server, ServerActions);
            server.Server = (GameServer) RuntimeHelpers.GetUninitializedObject(typeof(GameServer));
            server.Server.Resources = serverResources;
            World.Server = server;
        }

        var fieldObject = new GameObject { Nickname = "sample_field" };
        Field = new AsteroidFieldComponent(field, serverResources, fieldObject);
        fieldObject.AddComponent(Field);
        Add(fieldObject);

        var ship = new GameObject { Nickname = "sample_ship", Kind = GameObjectKind.Ship };
        var body = new PhysicsComponent(ship) { SphereRadius = 10, Mass = 1 };
        typeof(GameObject).GetProperty(nameof(GameObject.PhysicsComponent))!.SetValue(ship, body);
        ship.AddComponent(body);
        if (player)
        {
            ship.AddComponent(new SPlayerComponent(new Player(null!, null!, Guid.Empty, default), ship));
        }

        ship.SetTransform(new Transform3D(shipPosition ?? new Vector3(100, 0, 0), Quaternion.Identity));
        Add(ship);
        Ship = Assert.Single(World.Physics!.DynamicObjects);
    }

    public GameWorld World { get; }

    public AsteroidFieldComponent Field { get; }

    public PhysicsObject Ship { get; }

    public ConcurrentQueue<Action>? ServerActions { get; }

    public void Dispose() => World.Dispose();

    private void Add(GameObject obj)
    {
        World.AddObject(obj);
        obj.Register(World);
    }
}
