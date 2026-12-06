using System;
using System.Linq;
using System.Runtime.CompilerServices;
using LibreLancer.Data;
using LibreLancer.Missions;
using LibreLancer.Missions.Actions;
using LibreLancer.Net.Protocol.RpcPackets;
using LibreLancer.Server;
using LibreLancer.World;
using Xunit;

namespace LibreLancer.Tests;

// The comm lines of a trigger that spawns their speaker (OL-0095). Retail runs the actions of a trigger in order, and a
// spawn action makes its ship at once. So a comm line after Act_SpawnShip finds the new ship, and the comm window shows
// its face. The engine queues the spawn as a world action. Before the change, the comm actions looked for the ship
// before the queue ran, and the line went out with no source ship.
[Collection(nameof(LogCapture))]
public class CommSpawnOrderTests
{
    private const string Script = """
        [Dialog]
        nickname = sample_dialog
        system = sample_system
        line = sample_ship, Player, sample_line_1
        line = Player, sample_ship, sample_line_2
        """;

    private const int ShipId = 7;

    // A player in a space world. The comm actions read only the game world of that space world, so the server world has
    // no star system.
    private sealed class Space : IDisposable
    {
        private readonly GameWorld world = new(null, null, null, null, initPhys: false);

        public MissionDialogTests.Client Client { get; } = new();

        public MissionScript Script { get; } = MissionDialogTests.Build(CommSpawnOrderTests.Script);

        public MissionRuntime Runtime { get; }

        public Space()
        {
            var server = (ServerWorld)RuntimeHelpers.GetUninitializedObject(typeof(ServerWorld));
            server.GameWorld = world;
            var player = new Player(Client, null!, Guid.Empty, default);
            player.Space = new SpacePlayer(server, player);
            Runtime = new MissionRuntime(Script, player, []);
        }

        // Queues the spawn of the ship as Act_SpawnShip does: as a world action of the player.
        public void QueueSpawn() => Runtime.Player.MissionWorldAction(() =>
            world.AddObject(new GameObject { Nickname = "sample_ship", NetID = ShipId }));

        public void Invoke(ScriptedAction action) => action.Invoke(Runtime, Script);

        // Runs the queued world actions, as the server does after the mission update of each tick.
        public void RunWorldActions() => Runtime.Player.UpdateMissionRuntime(0);

        public IClientPlayer_RunMissionDialogPacket[] Sent() =>
            Client.Sent.OfType<IClientPlayer_RunMissionDialogPacket>().ToArray();

        public void Dispose() => world.Dispose();
    }

    [Fact]
    public void StartDialogFindsTheShipOfAnEarlierSpawnOfTheTrigger()
    {
        using var log = new LogCapture();
        using var space = new Space();

        space.QueueSpawn();
        space.Invoke(new Act_StartDialog { Dialog = "sample_dialog" });
        Assert.Empty(space.Sent());
        space.RunWorldActions();

        var packet = Assert.Single(space.Sent());
        Assert.Equal(2, packet.lines.Length);
        Assert.Equal(ShipId, packet.lines[0].Source);
        Assert.Equal(0, packet.lines[1].Source);
        Assert.Equal(FLHash.CreateID("sample_line_1"), packet.lines[0].Hash);
    }

    [Fact]
    public void SendCommFindsTheShipOfAnEarlierSpawnOfTheTrigger()
    {
        using var log = new LogCapture();
        using var space = new Space();

        space.QueueSpawn();
        space.Invoke(new Act_SendComm { Source = "sample_ship", Destination = "Player", Line = "sample_line_3" });
        Assert.Empty(space.Sent());
        space.RunWorldActions();

        var line = Assert.Single(Assert.Single(space.Sent()).lines);
        Assert.Equal(ShipId, line.Source);
        Assert.True(line.TargetIsPlayer);
    }

    // The comm lines of one trigger reach the client in the order of their actions, also with Act_EtherComm.
    [Fact]
    public void TheLinesOfATriggerGoOutInOrder()
    {
        using var log = new LogCapture();
        using var space = new Space();

        space.Invoke(new Act_SendComm { Source = "sample_ship", Destination = "Player", Line = "sample_line_3" });
        space.Invoke(new Act_EtherComm { Voice = "sample_voice", Target = "Player", Line = "sample_line_4" });
        space.Invoke(new Act_StartDialog { Dialog = "sample_dialog" });
        space.RunWorldActions();

        Assert.Equal(new[] { "sample_line_3", "sample_line_4", "sample_line_1" }.Select(FLHash.CreateID),
            space.Sent().Select(p => p.lines[0].Hash));
    }
}
