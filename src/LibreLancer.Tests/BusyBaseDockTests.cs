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
        // stations then also have the dock information for the dock order of the autopilot. With ring, the first dock
        // bay of the station is a docking ring.
        public Station(bool physics = false, bool ring = false)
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

            Object = Dockable("ol_station", Vector3.Zero, BayX.Length, ring);
            Dock = Object.GetComponent<SDockableComponent>()!;
            Target = Dockable("ol_target", new Vector3(0, 0, 5000), 1);
        }

        public GameWorld World => world;

        public GameObject Object { get; }

        public SDockableComponent Dock { get; }

        public GameObject Target { get; }

        private GameObject Dockable(string nickname, Vector3 position, int bays, bool ring = false)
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
                    Type = ring && i == 0 ? DockSphereType.ring : DockSphereType.berth,
                    Hardpoint = $"HpDockMount{letter}", Radius = 4,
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
        public (AutopilotComponent Autopilot, ShipSteeringComponent Steering) PilotedShip(Vector3 position,
            Quaternion? orientation = null)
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
            // Without an orientation, the ship faces -Z, to the front of the dock bays.
            ship.SetTransform(new Transform3D(position, orientation ?? Quaternion.Identity));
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

    // The autopilot does not avoid its dock target (OL-0083). Before, a ship that flew straight to a dock bay on the
    // far side of the station came to the hull, and it stayed there. A boot of OpenLancer Play at Li01_13 showed it
    // when the server gave the second dock bay. The station of the next tests is at the origin, and the dock bay faces
    // -Z.
    private static readonly Vector3 Center = Vector3.Zero;
    private static readonly Vector3 OuterPoint = new(0, 0, -300);
    private static readonly Vector3 InnerPoint = new(0, 0, -140);

    [Theory]
    [InlineData(0, 0, -3000)]
    [InlineData(0, 0, -400)]
    [InlineData(3000, 0, 0)]
    [InlineData(600, 0, -600)]
    public void AShipInFrontOfTheDockBayFliesStraightToTheOuterPoint(float x, float y, float z)
    {
        Assert.False(DockBehavior.TryGetDetourPoint(new Vector3(x, y, z), Center, OuterPoint, out var point));
        Assert.Equal(OuterPoint, point);
    }

    [Fact]
    public void AShipAtTheHullOnTheFarSideFliesAroundTheStation()
    {
        var ship = new Vector3(0, -15, 95);

        Assert.True(DockBehavior.TryGetDetourPoint(ship, Center, OuterPoint, out var point));

        // The point is 300 units beyond the outer point of the dock path, and 45 degrees around the station from the
        // ship.
        Assert.Equal(600, Vector3.Distance(point, Center), 1);
        var turn = MathF.Acos(Vector3.Dot(Vector3.Normalize(ship), Vector3.Normalize(point))) * 180 / MathF.PI;
        Assert.Equal(45, turn, 1);
    }

    [Theory]
    [InlineData(0, 0, 3000)]
    [InlineData(0, 0, 95)]
    [InlineData(-200, 300, 400)]
    public void AFlightAroundTheStationComesToTheFrontOfTheDockBay(float x, float y, float z)
    {
        var ship = new Vector3(x, y, z);
        var steps = 0;
        while (DockBehavior.TryGetDetourPoint(ship, Center, OuterPoint, out var point))
        {
            Assert.True(Vector3.Distance(point, Center) >= 599, $"Step {steps} goes near the station.");
            ship = point;
            Assert.True(++steps <= 4, "The flight around the station does not end.");
        }

        Assert.True(steps > 0);
        Assert.True(Vector3.Dot(ship, OuterPoint) > 0, "The flight ends on the far side of the station.");

        // Then the ship flies to the line of the dock path, 300 units out, and from there to the outer point.
        Assert.True(DockBehavior.TryGetAlignPoint(ship, OuterPoint, InnerPoint, out var align));
        Assert.Equal(new Vector3(0, 0, -600), align);
        Assert.False(DockBehavior.TryGetDetourPoint(align, Center, OuterPoint, out _));
        Assert.False(DockBehavior.TryGetAlignPoint(align, OuterPoint, InnerPoint, out _));
    }

    // A ship that comes to the outer point from the side hit the walls of the dock bay. A ship on the line of the dock
    // path, or near it, flies straight to the outer point. So does a ship that is nearer than 100 units to the outer
    // point, because there a small side offset is a large angle.
    [Theory]
    [InlineData(0, 0, -3000, false)]
    [InlineData(400, 0, -3000, false)]
    [InlineData(0, 20, -400, false)]
    [InlineData(300, 0, -400, true)]
    [InlineData(-600, -100, -500, true)]
    [InlineData(40, 0, -350, false)]
    public void AShipFromTheSideFliesToTheLineOfTheDockPathFirst(float x, float y, float z, bool align)
    {
        Assert.Equal(align, DockBehavior.TryGetAlignPoint(new Vector3(x, y, z), OuterPoint, InnerPoint, out var point));
        Assert.Equal(align ? new Vector3(0, 0, -600) : OuterPoint, point);
    }

    // Gets the turn of the dock order of a ship at the test station. It also gets the turns of goto orders of other
    // ships at the same place. One goto order flies to the outer point of the first dock bay, the other to the point.
    // The ships face the outer point, so the turn to the outer point is zero.
    private static (float ToOuter, float ToPoint, float Dock) DockTurn(bool ring, bool waiting, Vector3 position,
        Vector3 point)
    {
        using var station = new Station(physics: true, ring: ring);
        var outer = new Vector3(BayX[0], 0, OuterZ);
        var face = Vector3.Normalize(outer - position);
        var orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(-face.X, -face.Z));

        float TurnTo(Vector3 target)
        {
            var (pilot, _) = station.PilotedShip(position, orientation);
            pilot.GotoVec(target, GotoKind.GotoNoCruise);
            pilot.Update(Step, station.World);
            return pilot.OutYaw;
        }

        var toOuter = TurnTo(outer);
        var toPoint = TurnTo(point);
        Assert.True(MathF.Abs(toOuter - toPoint) > 0.5f);

        var (autopilot, _) = station.PilotedShip(position, orientation);
        autopilot.StartDock(station.Object, GotoKind.GotoNoCruise);
        if (waiting)
        {
            Assert.True(autopilot.SetDockBay(station.Object, -1, true));
        }

        autopilot.Update(Step, station.World);
        Assert.Equal(AutopilotBehaviors.Dock, autopilot.CurrentBehavior);
        return (toOuter, toPoint, autopilot.OutYaw);
    }

    // A ship on the far side of the station flies around the station to the dock bay of a base. A ship that waits for
    // a dock bay of a base also flies around the station. A docking ring has no flight around the station.
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    public void TheDockOrderFliesAroundTheStationOnlyToTheDockBayOfABase(bool ring, bool waiting, bool around)
    {
        var position = new Vector3(BayX[0], 0, -1500);
        var outer = new Vector3(BayX[0], 0, OuterZ);
        Assert.True(DockBehavior.TryGetDetourPoint(position, Vector3.Zero, outer, out var detour));

        var turn = DockTurn(ring, waiting, position, detour);

        Assert.Equal(around ? turn.ToPoint : turn.ToOuter, turn.Dock, 3);
    }

    // A ship in front of the station but far off the line of the dock path flies to the line of the dock path first.
    [Fact]
    public void TheDockOrderOfAShipFromTheSideFliesToTheLineOfTheDockPath()
    {
        var position = new Vector3(500, 0, 400);
        var outer = new Vector3(BayX[0], 0, OuterZ);
        var inner = new Vector3(BayX[0], 0, InnerZ);
        Assert.False(DockBehavior.TryGetDetourPoint(position, Vector3.Zero, outer, out _));
        Assert.True(DockBehavior.TryGetAlignPoint(position, outer, inner, out var align));

        var turn = DockTurn(false, false, position, align);

        Assert.Equal(turn.ToPoint, turn.Dock, 3);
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
