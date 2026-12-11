using System;
using System.Runtime.CompilerServices;
using LibreLancer.Missions;
using LibreLancer.Missions.Actions;
using LibreLancer.Server;
using LibreLancer.Server.Components;
using LibreLancer.World;
using Xunit;

namespace LibreLancer.Tests;

// Retail keeps the hull of the player ship from all loss while a mission cutscene plays in space, from Act_CallThorn
// until Act_RevertCam. Before the change, the player ship took damage during the cutscene.
[Collection(nameof(LogCapture))]
public class CutscenePlayerProtectionTests
{
    // A player in a space world with a ship of 100 hull points. The actions read only the game world of that space
    // world, so the server world has no star system. CallThornAnchorTests and SpaceEntryWaitTests use it too.
    internal sealed class Space : IDisposable
    {
        private readonly GameWorld world = new(null, null, null, null, initPhys: false);

        private readonly MissionScript script;

        public MissionDialogTests.Client Client { get; } = new();

        public MissionRuntime Runtime { get; }

        public SHealthComponent Health { get; }

        // The runtime gets the triggers of the script text and gives their changes to the observer.
        public Space(string scriptText = "", IMissionObserver? observer = null)
        {
            script = MissionDialogTests.Build(scriptText);
            var server = (ServerWorld)RuntimeHelpers.GetUninitializedObject(typeof(ServerWorld));
            server.GameWorld = world;
            var player = new Player(Client, null!, Guid.Empty, default);
            player.Space = new SpacePlayer(server, player);
            Runtime = new MissionRuntime(script, player, [], observer);
            // The server world gives the player ship this nickname for the mission script.
            var ship = new GameObject { Nickname = "Player" };
            Health = new SHealthComponent(ship) { MaxHealth = 100, CurrentHealth = 100 };
            ship.AddComponent(Health);
            world.AddObject(ship);
        }

        // Adds a mission object to the space world.
        public void Add(GameObject obj) => world.AddObject(obj);

        // Runs the action and then the queued world actions, as the server does in one tick.
        public void Run(ScriptedAction action)
        {
            action.Invoke(Runtime, script);
            Runtime.Player.UpdateMissionRuntime(0);
        }

        // Gives the hull points after a hit of 10 points.
        public float Hit()
        {
            Health.DamageZone(10, world);
            return Health.CurrentHealth;
        }

        public void Dispose() => world.Dispose();
    }

    private static Act_CallThorn CallThorn() => new() { Thorn = @"missions\sample\sample.thn", MainObject = null };

    [Fact]
    public void ThePlayerTakesNoDamageFromCallThornUntilRevertCam()
    {
        using var log = new LogCapture();
        using var space = new Space();

        Assert.Equal(90, space.Hit());
        space.Run(CallThorn());
        Assert.True(space.Health.CutsceneInvincible);
        Assert.Equal(90, space.Hit());

        space.Run(new Act_RevertCam());
        Assert.False(space.Health.CutsceneInvincible);
        Assert.Equal(80, space.Hit());
    }

    // The cutscene uses its own flag. So Act_RevertCam does not end an Act_Invulnerable of the mission.
    [Fact]
    public void RevertCamKeepsAnInvulnerableOfTheMission()
    {
        using var log = new LogCapture();
        using var space = new Space();

        space.Run(new Act_Invulnerable { Object = "Player", Invulnerable = true });
        space.Run(CallThorn());
        space.Run(new Act_RevertCam());

        Assert.True(space.Health.Invulnerable);
        Assert.False(space.Health.CutsceneInvincible);
    }
}
