using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using LibreLancer.Client;
using LibreLancer.Input;
using LibreLancer.Interface;
using LibreLancer.Missions;
using LibreLancer.Thn;
using LibreLancer.Thorn;
using LibreLancer.World;
using LibreLancer.World.Components;
using Xunit;

namespace LibreLancer.Tests;

// The maneuver input of the player during a mission cutscene in space (OL-0102). Retail ignores the maneuver keys and
// the maneuver buttons of the HUD while the letterbox of the script shows. They work again when the script ends, before
// Act_RevertCam. Before the change, the cruise, Goto and engine kill keys and the cruise and Goto buttons worked during
// the script.
public class SpaceCutsceneInputTests
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

    // A script of 1 s with a CAMERA, because each update reads the camera.
    private static ThnScript Script()
    {
        var script = new ThnScript { Duration = 1 };
        script.Entities["camera"] =
            new ThnEntity(new ThornTable { ["entity_name"] = "camera", ["type"] = EntityTypes.Camera })
            {
                Position = Vector3.Zero,
            };
        return script;
    }

    // A space cutscene in a world without a renderer and without physics.
    private static Cutscene Space() => Cutscene.ForSpace(new ThnScriptContext(null),
        new GameWorld(null, null, null, null, false), null!, null!, null, new Rectangle(0, 0, 1, 1), null!);

    // SpaceGameplay needs a running game for its constructor. So the test makes it without the constructor. It sets
    // only the parts that the maneuver input reads. These are the cutscene view, the steering, the autopilot, the
    // selection, the session and the UI. The player has a target, so Goto can start.
    private static SpaceGameplay Flight(out ShipSteeringComponent steering, out AutopilotComponent pilot)
    {
        var game = (SpaceGameplay)RuntimeHelpers.GetUninitializedObject(typeof(SpaceGameplay));
        var player = new GameObject();
        steering = new ShipSteeringComponent(player);
        pilot = new AutopilotComponent(player) { LocalPlayer = true };

        var session = (CGameSession)RuntimeHelpers.GetUninitializedObject(typeof(CGameSession));
        typeof(CGameSession).GetField("disabledManeuvers", Hidden)!.SetValue(session, new HashSet<ManeuverType>());

        typeof(SpaceGameplay).GetField(nameof(SpaceGameplay.Thn))!.SetValue(game, new SpaceCutsceneView());
        typeof(SpaceGameplay).GetField("steering", Hidden)!.SetValue(game, steering);
        typeof(SpaceGameplay).GetField("session", Hidden)!.SetValue(game, session);
        typeof(SpaceGameplay).GetField("ui", Hidden)!
            .SetValue(game, RuntimeHelpers.GetUninitializedObject(typeof(UiContext)));
        game.pilotComponent = pilot;
        game.Selection = new SelectedTargetComponent(player) { Selected = new GameObject() };
        return game;
    }

    private static void KeyDown(SpaceGameplay game, InputAction action) =>
        typeof(SpaceGameplay).GetMethod("OnActionDown", Hidden)!.Invoke(game, [action]);

    private static void KeyUp(SpaceGameplay game, InputAction action) =>
        typeof(SpaceGameplay).GetMethod("OnActionUp", Hidden)!.Invoke(game, [action]);

    [Fact]
    public void TheManeuverKeysWorkOnlyAfterTheScript()
    {
        var game = Flight(out var steering, out var pilot);
        var cutscene = Space();
        game.Thn.Play(cutscene, Script());

        KeyDown(game, InputAction.USER_CRUISE);
        Assert.False(steering.Cruise);
        KeyUp(game, InputAction.USER_MANEUVER_ENGINEKILL);
        Assert.False(steering.EngineKill);
        KeyDown(game, InputAction.USER_MANEUVER_GOTO);
        Assert.Equal(AutopilotBehaviors.None, pilot.CurrentBehavior);

        // The script ends. Act_RevertCam has not stopped the cutscene yet.
        cutscene._Update(1.2);
        Assert.Same(cutscene, game.Thn.Cutscene);

        KeyDown(game, InputAction.USER_CRUISE);
        Assert.True(steering.Cruise);
        KeyUp(game, InputAction.USER_MANEUVER_ENGINEKILL);
        Assert.True(steering.EngineKill);
        Assert.False(steering.Cruise);
        KeyDown(game, InputAction.USER_MANEUVER_GOTO);
        Assert.Equal(AutopilotBehaviors.Goto, pilot.CurrentBehavior);
    }

    [Fact]
    public void TheManeuverButtonsWorkOnlyAfterTheScript()
    {
        var game = Flight(out var steering, out var pilot);
        var hud = new SpaceGameplay.LuaAPI(game);
        var cutscene = Space();
        game.Thn.Play(cutscene, Script());

        hud.HotspotPressed("Cruise");
        Assert.False(steering.Cruise);
        hud.HotspotPressed("Goto");
        Assert.Equal(AutopilotBehaviors.None, pilot.CurrentBehavior);

        // The script ends. Act_RevertCam has not stopped the cutscene yet.
        cutscene._Update(1.2);
        Assert.Same(cutscene, game.Thn.Cutscene);

        hud.HotspotPressed("Cruise");
        Assert.True(steering.Cruise);
        hud.HotspotPressed("Goto");
        Assert.Equal(AutopilotBehaviors.Goto, pilot.CurrentBehavior);
    }
}
