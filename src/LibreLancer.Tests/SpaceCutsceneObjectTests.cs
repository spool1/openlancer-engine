using System;
using System.Collections.Generic;
using System.Numerics;
using LibreLancer.Thn;
using LibreLancer.Thn.Events;
using LibreLancer.Thorn;
using LibreLancer.World;
using Xunit;

namespace LibreLancer.Tests;

// A mission cutscene in space (Act_CallThorn). Retail plays such a script without an object factory. It binds only the
// camera and the main_object entity, so it makes no sound, no effect and no character. The room scripts and the layers
// still make them. Before the change, a space cutscene made a SOUND object, and it read the game data to make the
// effect and the character.
[Collection(nameof(LogCapture))]
public class SpaceCutsceneObjectTests
{
    private const string Name = "sample_entity";

    private static ThnEntity Entity(string name, EntityTypes type) =>
        new(new ThornTable { ["entity_name"] = name, ["type"] = type })
        {
            Position = Vector3.Zero,
            Template = "sample_template",
        };

    // A script with a CAMERA, because each update reads the camera, and an entity of the type with the events that
    // start it at 0.5 s.
    private static ThnScript Script(EntityTypes type)
    {
        var script = new ThnScript { Duration = 2 };
        script.Entities["camera"] = Entity("camera", EntityTypes.Camera);
        script.Entities[Name] = Entity(Name, type);
        ThnEvent[] events = type switch
        {
            EntityTypes.Sound =>
            [
                new StartSoundEvent { Targets = [Name], Time = 0.5f, Duration = 1 },
                new StartAudioPropAnimEvent
                {
                    Targets = [Name], Time = 0.5f, Duration = 1,
                    SetFlags = StartAudioPropAnimEvent.AnimFlags.Attenuation,
                },
            ],
            EntityTypes.PSys =>
            [
                new StartPSysEvent { Targets = [Name], Time = 0.5f, Duration = 1 },
                new StartPSysPropAnimEvent { Targets = [Name], Time = 0.5f, Duration = 1, Set = true, SParam = 1 },
            ],
            _ =>
            [
                new StartMotionEvent { Targets = [Name], Time = 0.5f, Duration = 1, Animation = "sample_motion" },
                new StartFloorHeightAnimEvent { Targets = [Name], Time = 0.5f, Duration = 1 },
            ],
        };
        script.Events.AddRange(events);
        return script;
    }

    // A world without a renderer and without physics. The cutscene has no game data, so it cannot make an effect or a
    // character.
    private static GameWorld World() => new(null, null, null, null, false);

    private static Cutscene Space(GameWorld world) =>
        Cutscene.ForSpace(new ThnScriptContext(null), world, null!, null!, null, new Rectangle(0, 0, 1, 1), null!);

    [Theory]
    [InlineData(EntityTypes.Sound)]
    [InlineData(EntityTypes.PSys)]
    [InlineData(EntityTypes.Deformable)]
    public void ASpaceCutsceneMakesNoSoundEffectOrCharacter(EntityTypes type)
    {
        using var log = new LogCapture();
        var world = World();
        var cutscene = Space(world);

        cutscene.BeginScene(Script(type));
        cutscene._Update(1.0);

        Assert.True(cutscene.InSpace);
        var obj = cutscene.GetObject(Name)!;
        Assert.Null(obj.Sound);
        Assert.Null(obj.Object);
        Assert.Empty(world.Objects);
        // The events of the entity do nothing and write no log line.
        Assert.Empty(log.Lines(Name));
        cutscene.Dispose();
    }

    // Only the cutscene of a mission in space plays without objects.
    [Fact]
    public void OnlyASpaceCutsceneIsInSpace()
    {
        var room = new Cutscene(new ThnScriptContext(null), null!, null!, null, new Rectangle(0, 0, 1, 1), null!);
        var host = new Cutscene(new ThnScriptContext(null), World(), null!, null!, null, new Rectangle(0, 0, 1, 1),
            null!);

        Assert.False(room.InSpace);
        Assert.False(host.InSpace);
        Assert.True(Space(World()).InSpace);
    }

    // A room script makes its objects, as Cutscene.SceneSetup does.
    [Fact]
    public void ARoomScriptStillMakesASound()
    {
        var room = new Cutscene(new ThnScriptContext(null), null!, null!, null, new Rectangle(0, 0, 1, 1), null!);
        var instance = new ThnScriptInstance(room, Script(EntityTypes.Sound));
        var objects = new Dictionary<string, ThnSceneObject>(StringComparer.OrdinalIgnoreCase);

        instance.ConstructEntities(objects, true);

        Assert.NotNull(objects[Name].Sound);
    }

    // A layer passes false for its objects, as a space cutscene does. It still makes its sound.
    [Fact]
    public void ALayerStillMakesASound()
    {
        var world = World();
        var cutscene = new Cutscene(new ThnScriptContext(null), world, null!, null!, null, new Rectangle(0, 0, 1, 1),
            null!);
        var setScene = new ThnScript { Duration = 2 };
        setScene.Entities["camera"] = Entity("camera", EntityTypes.Camera);
        cutscene.BeginScene(setScene);

        cutscene.RunLayer(Script(EntityTypes.Sound));

        Assert.NotNull(cutscene.GetObject(Name)!.Sound);
        cutscene.Dispose();
    }
}
