using System.Numerics;
using LibreLancer.Thn;
using LibreLancer.Thorn;
using LibreLancer.World;
using Xunit;

namespace LibreLancer.Tests;

// The view and the player lock of a mission cutscene in space (OL-0098). Retail gives the view back to the game camera
// when the script ends, and the player lock stays until Act_RevertCam. Before the change, the engine showed the last
// frame of the script until Act_RevertCam, because Cutscene.Running stays true after the end.
public class SpaceCutsceneViewTests
{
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

    [Fact]
    public void TheGameCameraComesBackAtTheEndOfTheScriptAndTheLockStays()
    {
        var view = new SpaceCutsceneView();
        var cutscene = Space();

        view.Play(cutscene, Script());
        Assert.True(view.ShowsScript);
        Assert.Same(cutscene.CameraHandle, view.ScriptCamera);
        Assert.True(view.LocksPlayer);

        cutscene._Update(0.6);
        Assert.Same(cutscene.CameraHandle, view.ScriptCamera);
        cutscene._Update(0.6);

        Assert.False(view.ShowsScript);
        Assert.Null(view.ScriptCamera);
        Assert.True(view.LocksPlayer);
        Assert.Same(cutscene, view.Cutscene);

        // Act_RevertCam frees the player.
        view.Stop();
        Assert.False(view.LocksPlayer);
        Assert.Null(view.Cutscene);
    }

    [Fact]
    public void ANewScriptShowsItsViewAfterAnEndedScript()
    {
        var view = new SpaceCutsceneView();
        var first = Space();
        view.Play(first, Script());
        first._Update(1.5);
        Assert.Null(view.ScriptCamera);

        var second = Space();
        view.Play(second, Script());

        Assert.Same(second, view.Cutscene);
        Assert.Same(second.CameraHandle, view.ScriptCamera);
        Assert.True(view.LocksPlayer);
    }

    [Fact]
    public void WithNoCutsceneTheGameShowsItsOwnCameraAndThePlayerFlies()
    {
        var view = new SpaceCutsceneView();

        Assert.False(view.ShowsScript);
        Assert.Null(view.ScriptCamera);
        Assert.False(view.LocksPlayer);
        view.Stop();
        Assert.Null(view.Cutscene);
    }
}
