using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using LibreLancer.Client;
using LibreLancer.Missions;
using LibreLancer.Net;
using LibreLancer.Net.Protocol;
using LibreLancer.Net.Protocol.RpcPackets;
using LibreLancer.Server;
using LibreLancer.World;
using Xunit;

namespace LibreLancer.Tests;

// The space entry waits for the report of the client (OL-0103). Retail fires the launch and space-entry events only
// after the client loaded the system and made its ship. The mission clock stops during the load. Before the change, the
// server fired the events at the spawn and ran the clock during the load. So the client got the cutscene of a launch
// trigger late, and the end timer of the cutscene cut it short.
[Collection(nameof(LogCapture))]
public class SpaceEntryWaitTests
{
    private const string Thorn = @"missions\sample\sample.thn";

    // sample_wait starts with the load and runs after 1 s of the clock. sample_launch runs at the launch event, calls
    // the cutscene and starts sample_end. sample_end ends the cutscene after 2 s of the clock. sample_jump runs at the
    // jump-in event of sample_system. sample_enter runs when the player enters sample_system and starts sample_escort.
    // sample_escort runs when the player and the NPC sample_jumper are in sample_system. Retail story missions use this
    // pair for the NPCs that jump with the player.
    private const string Script = $"""
        [Trigger]
        nickname = sample_wait
        InitState = ACTIVE
        Cnd_Timer = 1

        [Trigger]
        nickname = sample_launch
        InitState = ACTIVE
        Cnd_PlayerLaunch = no_params
        Act_CallThorn = {Thorn}
        Act_ActTrig = sample_end

        [Trigger]
        nickname = sample_end
        Cnd_Timer = 2
        Act_RevertCam = no_params

        [Trigger]
        nickname = sample_jump
        InitState = ACTIVE
        Cnd_JumpInComplete = sample_system

        [Trigger]
        nickname = sample_enter
        InitState = ACTIVE
        Cnd_SystemEnter = sample_system
        Act_ActTrig = sample_escort

        [Trigger]
        nickname = sample_escort
        Cnd_NPCSystemEnter = sample_system, sample_jumper, Player
        """;

    // The time of one server update. A binary fraction, so that the sums of the clock are exact.
    private const double Step = 0.25;

    // The number of updates in 10 s.
    private const int TenSeconds = 40;

    // A player in space with the runtime of the script.
    private sealed class Entry : IDisposable
    {
        private readonly MissionObserverTests.Recorder observer = new();

        private readonly CutscenePlayerProtectionTests.Space space;

        public Entry()
        {
            space = new CutscenePlayerProtectionTests.Space(Script, observer);
            // A player gets its runtime from the load of a story or a random mission. That load needs game data.
            var field = typeof(Player).GetField("msnRuntime", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(field);
            field.SetValue(Player, space.Runtime);
        }

        public Player Player => space.Runtime.Player;

        public MissionRuntime Runtime => space.Runtime;

        // The server time. The world runs also while an entry waits.
        private double time;

        // The action that waits for its time, as ServerWorld.DelayAction keeps it.
        private (double At, Action Run)? delayed;

        // Runs the action after the delay of server time, as ServerWorld.DelayAction does.
        public void Delay(Action action, double delay) => delayed = (time + delay, action);

        // Runs one tick of the server for each count: the mission update, then the world with its delayed action, as
        // GameServer.Process does.
        public void Update(int count = 1)
        {
            for (var i = 0; i < count; i++)
            {
                Player.UpdateMissionRuntime(Step);
                time += Step;
                if (delayed is { } action && time >= action.At)
                {
                    delayed = null;
                    action.Run();
                }
            }
        }

        // Sends the report of the client, as CGameSession.WorldReady does.
        public void Report() => ((IServerPlayer)Player).SpaceLoaded();

        // The number of runs of the trigger.
        public int Ran(string trigger) => observer.Changes.Count(c => c == $"Ran {trigger}");

        public int Changes => observer.Changes.Count;

        // The scripts of the cutscene calls that the client got. Act_RevertCam sends a call with no script, which
        // shows as an empty text.
        public string[] Calls() =>
            space.Client.Sent.OfType<IClientPlayer_CallThornPacket>().Select(p => p.script ?? "").ToArray();

        public void Dispose() => space.Dispose();
    }

    // Starts an entry that waits, and runs the server for 10 s while the client loads the system.
    private static Entry LoadFor10Seconds()
    {
        var entry = new Entry();
        entry.Player.WaitForSpaceLoad();
        entry.Update(TenSeconds);
        return entry;
    }

    [Fact]
    public void NoTriggerRunsAndNoCutsceneGoesOutWhileTheClientLoads()
    {
        using var log = new LogCapture();
        using var entry = LoadFor10Seconds();

        Assert.Equal(0, entry.Ran("sample_wait"));
        Assert.Equal(0, entry.Ran("sample_launch"));
        Assert.Empty(entry.Calls());
        Assert.True(entry.Player.SpaceEntryWaits);
    }

    [Fact]
    public void TheLaunchRunsAtTheReportAndTheCutsceneGoesOutAtTheNextUpdate()
    {
        using var log = new LogCapture();
        using var entry = LoadFor10Seconds();

        entry.Report();
        Assert.False(entry.Player.SpaceEntryWaits);
        Assert.Equal(1, entry.Ran("sample_launch"));
        // The cutscene call is a world action, so it goes to the client at the next update.
        Assert.Empty(entry.Calls());

        entry.Update();
        Assert.Equal([Thorn], entry.Calls());
        Assert.Equal(1, entry.Ran("sample_launch"));
    }

    [Fact]
    public void TheEndOfTheCutsceneRuns2SecondsAfterTheReport()
    {
        using var log = new LogCapture();
        using var entry = LoadFor10Seconds();
        entry.Report();

        // 1.75 s after the report: the timer of the load ran at 1 s, and the end of the cutscene did not run.
        entry.Update(7);
        Assert.Equal(1, entry.Ran("sample_wait"));
        Assert.Equal(0, entry.Ran("sample_end"));
        Assert.Equal([Thorn], entry.Calls());

        // 2 s after the report.
        entry.Update();
        Assert.Equal(1, entry.Ran("sample_end"));
        Assert.Equal([Thorn, ""], entry.Calls());
    }

    [Fact]
    public void ASecondReportChangesNothing()
    {
        using var log = new LogCapture();
        using var entry = new Entry();
        entry.Player.WaitForSpaceLoad();
        entry.Report();
        entry.Update();
        var changes = entry.Changes;

        entry.Report();
        Assert.Equal(changes, entry.Changes);
        entry.Update(6);
        Assert.Equal(1, entry.Ran("sample_launch"));
        Assert.Equal([Thorn], entry.Calls());
        Assert.False(entry.Player.SpaceEntryWaits);

        // The clock did not stop or start again. The end of the cutscene runs 2 s after the first report.
        entry.Update();
        Assert.Equal(1, entry.Ran("sample_end"));

        // The extra report does not count for a later entry.
        entry.Player.WaitForSpaceLoad("sample_system");
        entry.Update(TenSeconds);
        Assert.True(entry.Player.SpaceEntryWaits);
        Assert.Equal(0, entry.Ran("sample_jump"));
    }

    [Fact]
    public void APlayerWithNoEntryThatWaitsWorksAsBefore()
    {
        using var log = new LogCapture();
        using var entry = new Entry();

        // A report with no entry that waits fires no launch event.
        entry.Report();
        Assert.Equal(0, entry.Ran("sample_launch"));
        Assert.False(entry.Player.SpaceEntryWaits);

        // The clock and the world actions run at each update.
        var worldActionRan = false;
        entry.Player.MissionWorldAction(() => worldActionRan = true);
        entry.Update(4);
        Assert.True(worldActionRan);
        Assert.Equal(1, entry.Ran("sample_wait"));
    }

    [Fact]
    public void TheJumpInEventOfAJumpWaitsForTheReport()
    {
        using var log = new LogCapture();
        using var entry = new Entry();
        entry.Player.WaitForSpaceLoad("sample_system");

        entry.Update(TenSeconds);
        Assert.Equal(0, entry.Ran("sample_jump"));
        Assert.Equal(0, entry.Ran("sample_launch"));

        // Retail fires no launch event on a jump. The fork fires one, also before OL-0103, so the test does not check
        // the launch after the report.
        entry.Report();
        Assert.Equal(1, entry.Ran("sample_jump"));
    }

    // An NPC that jumps with the player enters 4 s after the start of its delay, and the world runs during the load. When
    // the delay starts with the world, a load of more than 4 s makes the NPC enter first. Then sample_escort is not
    // active yet, misses the NPC and never runs.
    [Fact]
    public void AnNpcThatJumpsWithThePlayerEntersAfterThePlayerAlsoAfterASlowLoad()
    {
        using var log = new LogCapture();
        using var entry = new Entry();
        entry.Player.WaitForSpaceLoad("sample_system",
            () => entry.Delay(() => entry.Runtime.SystemEnter("sample_system", "sample_jumper"), 4));

        // The client loads for 10 s, longer than the delay of the NPC.
        entry.Update(TenSeconds);
        Assert.Equal(0, entry.Ran("sample_enter"));

        entry.Report();
        Assert.Equal(1, entry.Ran("sample_enter"));
        Assert.Equal(0, entry.Ran("sample_escort"));

        // 4 s after the report, the NPC enters.
        entry.Update(TenSeconds * 4 / 10);
        Assert.Equal(1, entry.Ran("sample_escort"));
    }

    // CGameSession needs a running game for its constructor. So the test makes it without the constructor. It sets only
    // the parts that WorldReady reads: the queue of the spawn actions, the space state with its world, and the server.
    [Fact]
    public void TheClientReportsTheLoadAfterItsQueuedSpawnActions()
    {
        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        var sender = new Sender();
        var queue = new ConcurrentQueue<Action>();
        var game = (SpaceGameplay)RuntimeHelpers.GetUninitializedObject(typeof(SpaceGameplay));
        game.world = new GameWorld(null, null, null, null, initPhys: false);
        var session = (CGameSession)RuntimeHelpers.GetUninitializedObject(typeof(CGameSession));
        typeof(CGameSession).GetField("gameplayActions", hidden)!.SetValue(session, queue);
        typeof(CGameSession).GetField("crcMap", hidden)!.SetValue(session, Array.Empty<CrcIdMap>());
        typeof(CGameSession).GetField("spaceGameplay", hidden)!.SetValue(session, game);
        typeof(CGameSession).GetField($"<{nameof(CGameSession.RpcServer)}>k__BackingField", hidden)!
            .SetValue(session, new RemoteServerPlayer(sender, new NetResponseHandler()));
        var sentBeforeTheAction = -1;
        queue.Enqueue(() => sentBeforeTheAction = sender.Sent.Count);

        session.WorldReady();

        Assert.Equal(0, sentBeforeTheAction);
        Assert.IsType<IServerPlayer_SpaceLoadedPacket>(Assert.Single(sender.Sent));
    }

    // Keeps each packet that the client sends to the server.
    private sealed class Sender : IPacketSender
    {
        public List<IPacket> Sent { get; } = [];

        public int MaxSequencedSize => int.MaxValue;

        public bool Connected => true;

        public void SendPacket(IPacket packet, PacketDeliveryMethod method) => Sent.Add(packet);
    }
}
