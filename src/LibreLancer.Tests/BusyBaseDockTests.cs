using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using LibreLancer.Data.GameData.World;
using LibreLancer.Missions;
using LibreLancer.Missions.Directives;
using LibreLancer.Net;
using LibreLancer.Net.Protocol;
using LibreLancer.Net.Protocol.RpcPackets;
using LibreLancer.Server;
using LibreLancer.Server.Components;
using LibreLancer.Utf.Cmp;
using LibreLancer.World;
using LibreLancer.World.Components;
using Xunit;
using DockSphereType = LibreLancer.Data.Schema.Solar.DockSphereType;

namespace LibreLancer.Tests;

// The dock at a base where NPC ships launch (OL-0082). Before, three faults stopped the autopilot of the player at a
// closed door. (1) The first order of a launched ship replaced its launch flight, so the ship stayed inside the base. (2)
// Its launch ended only near the end of the dock path, so its dock bay stayed busy. (3) The server gave the player a
// free dock bay or queued the request. But the client always flew to the first dock bay.
public class BusyBaseDockTests
{
    // A station at the origin with two berths. Each dock path goes from the outer point through the inner point to the
    // dock mount, along the Z axis. Only the ships of PilotedShip have a physics body.
    private static readonly float[] BayX = [-100, 100];
    private const float MountZ = 50;
    private const float InnerZ = 110;
    private const float OuterZ = 280;

    private const float Step = 0.1f;

    private sealed class PacketClient : IPacketClient
    {
        public List<IPacket> Sent { get; } = [];

        public int MaxSequencedSize => 1024;

        public bool Connected => true;

        public void SendPacket(IPacket packet, PacketDeliveryMethod method) => Sent.Add(packet);

        public void Disconnect(DisconnectReason reason)
        {
        }
    }

    private sealed class Station : IDisposable
    {
        private readonly GameWorld world;
        private readonly GameServer server;

        private readonly bool physics;

        // With physics, the world has a physics world, so that PilotedShip can give its ship a physics body. The
        // stations then also have the dock information for the dock order of the autopilot.
        public Station(bool physics = false)
        {
            this.physics = physics;
            var data = new MockData();
            world = new GameWorld(null, null, physics ? data.Resources : null, null, initPhys: physics);
            server = new GameServer(data.GameData, null!);
            // A server world without a star system. The dock component uses only its players (for the docking lights)
            // and its game server (for the end of a launch).
            var serverWorld = (ServerWorld)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(
                typeof(ServerWorld));
            serverWorld.Players = new Dictionary<Player, GameObject>();
            serverWorld.Server = server;
            typeof(ServerWorld).GetField("dockingLights", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(serverWorld, new HashSet<GameObject>());
            world.Server = serverWorld;

            Object = Dockable("ol_station", Vector3.Zero, BayX.Length);
            Dock = Object.GetComponent<SDockableComponent>()!;
            Target = Dockable("ol_target", new Vector3(0, 0, 5000), 1);
        }

        public GameWorld World => world;

        public GameObject Object { get; }

        public SDockableComponent Dock { get; }

        public GameObject Target { get; }

        private GameObject Dockable(string nickname, Vector3 position, int bays)
        {
            var root = new RigidModelPart { Name = "Root" };
            var spheres = new List<DockSphere>();
            for (var i = 0; i < bays; i++)
            {
                var letter = (char)('A' + i);
                foreach (var (name, z) in new[]
                         {
                             ($"HpDockMount{letter}", MountZ), ($"HpDockPoint{letter}01", InnerZ),
                             ($"HpDockPoint{letter}02", OuterZ)
                         })
                {
                    root.Hardpoints.Add(new Hardpoint(
                        new FixedHardpointDefinition(name) { Position = new Vector3(BayX[i], 0, z) }, root));
                }

                spheres.Add(new DockSphere
                {
                    Type = DockSphereType.berth, Hardpoint = $"HpDockMount{letter}", Radius = 4,
                    Script = $"Sc_open dock{i + 1}"
                });
            }

            var model = new RigidModel
            {
                Root = root, AllParts = [root], Parts = new(), Source = RigidModelSource.SinglePart
            };
            var station = new GameObject { Nickname = nickname, Model = new DestructibleModel(model, []) };
            station.SetTransform(new Transform3D(position, Quaternion.Identity));
            var action = new DockAction { Kind = DockKinds.Base, Target = nickname + "_base" };
            station.AddComponent(new SDockableComponent(station, action, spheres.ToArray()));
            if (physics)
            {
                // The dock information gives the autopilot the dock path. The ships of the tests without physics have no
                // physics body. So their launch flight has no dock path, and it ends after the wait for the door.
                station.AddComponent(new DockInfoComponent(station) { Action = action, Spheres = spheres.ToArray() });
            }

            Add(station);
            return station;
        }

        // The world adds and registers each object as it does for the objects of a system. An object that is not
        // registered does not exist for the dock component.
        private void Add(GameObject obj)
        {
            world.AddObject(obj);
            obj.Register(world);
        }

        // An NPC ship with the components of the autopilot and the orders, as the server spawns it.
        public GameObject Npc(string nickname)
        {
            var ship = new GameObject { Nickname = nickname };
            ship.AddComponent(new AutopilotComponent(ship));
            ship.AddComponent(new ShipSteeringComponent(ship));
            ship.AddComponent(new DirectiveRunnerComponent(ship));
            Add(ship);
            return ship;
        }

        // A ship without an autopilot on the server, as the ship of a player.
        public GameObject Plain(string nickname)
        {
            var ship = new GameObject { Nickname = nickname };
            Add(ship);
            return ship;
        }

        public (GameObject Ship, PacketClient Client) PlayerShip()
        {
            var client = new PacketClient();
            var player = new Player(client, server, Guid.Empty, default);
            var ship = new GameObject { Nickname = "ol_player" };
            ship.AddComponent(new SPlayerComponent(player, ship));
            ship.Flags |= GameObjectFlags.Player;
            Add(ship);
            return (ship, client);
        }

        // The launch of a ship from a dock bay, as the server starts it for a spawned NPC ship. The ship is at the dock
        // mount, the dock component counts the launch, and the autopilot flies the launch flight.
        public void Launch(GameObject ship, int bay)
        {
            Assert.True(Dock.TryReserveUndockIndex(bay));
            ship.SetTransform(Dock.GetSpawnPoint(bay));
            Dock.UndockShip(ship, world, bay);
            ship.GetComponent<AutopilotComponent>()?.Undock(Object, bay);
        }

        // Moves the ship near the end of the dock path, where the launch ends.
        public void FlyOut(GameObject ship, int bay) =>
            ship.SetTransform(new Transform3D(new Vector3(BayX[bay], 0, OuterZ + 10), Quaternion.Identity));

        // A ship of a client with a physics body, the steering and the autopilot. The tests read the throttle and the
        // turn of its dock order. The obstacle avoidance is off, because it reads the physics world.
        public (AutopilotComponent Autopilot, ShipSteeringComponent Steering) PilotedShip(Vector3 position)
        {
            var ship = new GameObject { Nickname = "ol_pilot" };
            var body = new PhysicsComponent(ship) { SphereRadius = 10 };
            typeof(GameObject).GetProperty(nameof(GameObject.PhysicsComponent))!.SetValue(ship, body);
            ship.AddComponent(body);
            var autopilot = new AutopilotComponent(ship) { LocalPlayer = true, AvoidanceEnabled = false };
            ship.AddComponent(autopilot);
            var steering = new ShipSteeringComponent(ship);
            ship.AddComponent(steering);
            Add(ship);
            // The ship faces -Z, to the front of the dock bays.
            ship.SetTransform(new Transform3D(position, Quaternion.Identity));
            return (autopilot, steering);
        }

        public void Update(double time = Step) => Dock.Update(time, world);

        public void Dispose() => world.Dispose();
    }

    private static (int Index, bool Waiting)[] Answers(PacketClient client) => client.Sent
        .OfType<IClientPlayer_UpdateDockRequestPacket>()
        .Select(p => (p.index, p.waiting))
        .ToArray();

    // The client of the player. The Dock button starts the dock order with the first dock bay. Then the answer of the
    // server sets the dock bay.
    private static AutopilotComponent ClientDock(GameObject station)
    {
        var ship = new GameObject();
        var autopilot = new AutopilotComponent(ship) { LocalPlayer = true };
        ship.AddComponent(autopilot);
        autopilot.StartDock(station, GotoKind.Goto);
        return autopilot;
    }

    [Theory]
    [InlineData("goto")]
    [InlineData("dock")]
    public void AnOrderThatComesDuringTheLaunchStartsWhenTheLaunchFlightEnds(string kind)
    {
        using var station = new Station();
        var ship = station.Npc("ol_npc");
        var autopilot = ship.GetComponent<AutopilotComponent>()!;
        var orders = ship.GetComponent<DirectiveRunnerComponent>()!;
        station.Launch(ship, 0);

        // The space population gives the first order in the same tick as the launch.
        MissionDirective order = kind == "goto"
            ? new GotoShipDirective { Target = "ol_target", CruiseKind = GotoKind.GotoCruise, Range = 750 }
            : new DockDirective { Target = "ol_target" };
        orders.SetDirectives([order], station.World);
        Assert.Equal(AutopilotBehaviors.Undock, autopilot.CurrentBehavior);

        // Without a door animation, the launch flight waits 1.2 seconds for the door. The station of the test has no
        // dock path for the autopilot, so the launch flight ends after that wait.
        for (var t = 0f; t < 1; t += Step)
        {
            autopilot.Update(Step, station.World);
            orders.Update(Step, station.World);
            station.Update();
            Assert.Equal(AutopilotBehaviors.Undock, autopilot.CurrentBehavior);
            Assert.False(station.Dock.IsUndockIndexAvailable(0));
        }

        for (var t = 0f; t < 1 && autopilot.CurrentBehavior == AutopilotBehaviors.Undock; t += Step)
        {
            autopilot.Update(Step, station.World);
        }

        Assert.Equal(kind == "goto" ? AutopilotBehaviors.Goto : AutopilotBehaviors.Dock, autopilot.CurrentBehavior);
        orders.Update(Step, station.World);
        Assert.True(orders.Active);
        Assert.Equal(kind == "goto" ? AutopilotBehaviors.Goto : AutopilotBehaviors.Dock, autopilot.CurrentBehavior);

        // The launch ends with the launch flight, and the door closes 10 seconds later. Then the dock bay is free.
        for (var t = 0f; t < 10.5f; t += Step)
        {
            station.Update();
        }

        Assert.True(station.Dock.IsUndockIndexAvailable(0));
    }

    [Fact]
    public void ACancelDuringTheLaunchStopsOnlyTheWaitingOrder()
    {
        using var station = new Station();
        var ship = station.Npc("ol_npc");
        var autopilot = ship.GetComponent<AutopilotComponent>()!;
        station.Launch(ship, 0);
        autopilot.GotoVec(new Vector3(0, 0, 5000), GotoKind.GotoNoCruise);

        autopilot.Cancel();
        Assert.Equal(AutopilotBehaviors.Undock, autopilot.CurrentBehavior);
        for (var t = 0f; t < 2 && autopilot.CurrentBehavior == AutopilotBehaviors.Undock; t += Step)
        {
            autopilot.Update(Step, station.World);
        }

        Assert.Equal(AutopilotBehaviors.None, autopilot.CurrentBehavior);
    }

    [Fact]
    public void APlayerGetsTheFreeDockBayWhenTheOtherDockBayIsBusy()
    {
        using var station = new Station();
        station.Launch(station.Npc("ol_npc"), 0);
        var (player, client) = station.PlayerShip();
        player.SetTransform(new Transform3D(new Vector3(-100, 0, 3000), Quaternion.Identity));

        station.Dock.StartDock(player, 0, world: station.World);

        Assert.Equal([(1, false)], Answers(client));
        var autopilot = ClientDock(station.Object);
        Assert.True(autopilot.SetDockBay(station.Object, 1, false));
        Assert.Equal(1, autopilot.DockIndex);
        Assert.False(autopilot.WaitingForDockBay);

        // A second request gives the same answer again.
        station.Dock.StartDock(player, 0, world: station.World);
        Assert.Equal([(1, false), (1, false)], Answers(client));
    }

    [Fact]
    public void APlayerWaitsWhenEachDockBayIsBusyAndGetsTheDockBayThatBecomesFree()
    {
        using var station = new Station();
        station.Launch(station.Npc("ol_npc_a"), 0);
        var launchB = station.Npc("ol_npc_b");
        station.Launch(launchB, 1);
        var (player, client) = station.PlayerShip();
        player.SetTransform(new Transform3D(new Vector3(0, 0, 3000), Quaternion.Identity));

        station.Dock.StartDock(player, 0, world: station.World);
        Assert.Equal([(-1, true)], Answers(client));
        var autopilot = ClientDock(station.Object);
        Assert.True(autopilot.SetDockBay(station.Object, -1, true));
        Assert.True(autopilot.WaitingForDockBay);

        // The answer for another object changes nothing.
        Assert.False(autopilot.SetDockBay(station.Target, 1, false));
        Assert.True(autopilot.WaitingForDockBay);

        station.Update();
        Assert.Single(Answers(client));

        // The ship of the second dock bay flies out, its launch ends, and the request of the player gets that dock bay.
        station.FlyOut(launchB, 1);
        station.Update();
        Assert.Equal([(-1, true), (1, false)], Answers(client));
        Assert.True(autopilot.SetDockBay(station.Object, 1, false));
        Assert.Equal(1, autopilot.DockIndex);
        Assert.False(autopilot.WaitingForDockBay);
    }

    [Fact]
    public void AShipWaitsOutsideTheDockPathUntilTheServerGivesADockBay()
    {
        using var station = new Station(physics: true);
        var (autopilot, steering) = station.PilotedShip(new Vector3(BayX[0], 0, OuterZ + 1000));
        autopilot.StartDock(station.Object, GotoKind.GotoNoCruise);
        Assert.True(autopilot.SetDockBay(station.Object, -1, true));

        // Far from the outer point of the dock path, the ship flies toward it.
        autopilot.Update(Step, station.World);
        Assert.Equal(1, steering.InThrottle);

        // 300 units from the outer point of the dock path, the ship stops. Nearer, it stops where it is.
        foreach (var distance in new[] { 290f, 150f })
        {
            autopilot.Parent.SetTransform(new Transform3D(new Vector3(BayX[0], 0, OuterZ + distance),
                Quaternion.Identity));
            for (var t = 0f; t < 1; t += Step)
            {
                autopilot.Update(Step, station.World);
                Assert.Equal(0, steering.InThrottle);
                Assert.Equal(AutopilotBehaviors.Dock, autopilot.CurrentBehavior);
            }
        }

        // The server gives the second dock bay, and the ship flies in.
        Assert.True(autopilot.SetDockBay(station.Object, 1, false));
        autopilot.Update(Step, station.World);
        Assert.True(steering.InThrottle > 0);
        Assert.Equal(AutopilotBehaviors.Dock, autopilot.CurrentBehavior);
    }

    [Fact]
    public void ALaunchThatCannotEndEndsAfterTheTimeLimitAndFreesItsDockBay()
    {
        using var station = new Station();
        // A ship that stays at the dock mount, without an autopilot on the server. An example is the ship of a player
        // whose client stopped its launch flight.
        station.Launch(station.Plain("ol_stuck"), 0);
        var door = station.Dock.DockPoints[0];

        var t = 0.0;
        for (; t < SDockableComponent.LAUNCH_TIME_LIMIT - 1; t += Step)
        {
            station.Update();
            // The door stays open while the ship launches.
            Assert.True(door.Open, $"The door closed during the launch at {t:0.0} s.");
            Assert.False(station.Dock.IsUndockIndexAvailable(0));
        }

        // The launch ends at the time limit, and the door closes 10 seconds later.
        for (; t < SDockableComponent.LAUNCH_TIME_LIMIT + 10.5; t += Step)
        {
            station.Update();
        }

        Assert.False(door.Open);
        Assert.True(station.Dock.IsUndockIndexAvailable(0));
    }
}
