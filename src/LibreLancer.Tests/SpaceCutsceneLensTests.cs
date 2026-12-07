using System.Numerics;
using LibreLancer.Render;
using LibreLancer.Thn;
using LibreLancer.Thorn;
using LibreLancer.World;
using Xunit;

namespace LibreLancer.Tests;

// The lens of a mission cutscene in space (Act_CallThorn). Retail takes only the pose of the THN camera in space. The view
// uses the lens of the space camera of the game: half angle 35, near 3 and far 250,000. Before the change, a space
// cutscene used the lens of its CAMERA entity for the frustum. A camera with far 4000 then hid each model beyond 4 km.
[Collection(nameof(LogCapture))]
public class SpaceCutsceneLensTests
{
    private static readonly Rectangle Viewport = new(0, 0, 800, 600);

    // A script with one camera at the origin that looks along -Z. The camera has the base lens of a room camera.
    private static ThnScript Script()
    {
        var script = new ThnScript { Duration = 2 };
        script.Entities["camera"] =
            new ThnEntity(new ThornTable { ["entity_name"] = "camera", ["type"] = EntityTypes.Camera })
            {
                Position = Vector3.Zero,
                Template = "sample_template",
                FovH = 20,
                NearPlane = 1,
                FarPlane = 4000,
            };
        return script;
    }

    // The camera of a cutscene after one update of the script.
    private static ICamera Play(Cutscene cutscene)
    {
        cutscene.BeginScene(Script());
        cutscene._Update(0.1);
        return cutscene.CameraHandle;
    }

    // The projection of a camera that has this lens on its CAMERA entity.
    private static Matrix4x4 ProjectionOf(float fovH, float near, float far)
    {
        var camera = new ThnCamera(Viewport)
        {
            Object = new ThnSceneObject
            {
                Camera = new ThnCameraProps { FovH = fovH, Znear = near, Zfar = far },
                Translate = Vector3.Zero,
                Rotate = Quaternion.Identity,
            },
        };
        camera.Update();
        return camera.Projection;
    }

    // A sphere with a radius of 1 straight ahead of the camera.
    private static BoundingSphere Ahead(float distance) => new(new Vector3(0, 0, -distance), 1);

    private static GameWorld World() => new(null, null, null, null, false);

    [Fact]
    public void ASpaceCutsceneUsesTheSpaceLensOfTheGame()
    {
        using var log = new LogCapture();
        var cutscene = Cutscene.ForSpace(new ThnScriptContext(null), World(), null!, null!, null, Viewport, null!);

        var camera = Play(cutscene);

        Assert.Equal(new ThnLens(35, 3, 250_000), ThnLens.Space);
        Assert.Equal(ThnLens.Space, ((ThnCamera)camera).Lens);
        Assert.Equal(ProjectionOf(35, 3, 250_000), camera.Projection);
        Assert.True(camera.FrustumCheck(Ahead(10_000)));
        Assert.True(camera.FrustumCheck(Ahead(200_000)));
        Assert.False(camera.FrustumCheck(Ahead(300_000)));
        Assert.False(camera.FrustumCheck(Ahead(1.5f)));
        cutscene.Dispose();
    }

    // The cutscene of an editor preview is not in space. It keeps the field of view and the planes of its camera, as a
    // room cutscene does.
    [Fact]
    public void ACutsceneOutsideSpaceKeepsTheLensOfItsCamera()
    {
        using var log = new LogCapture();
        var cutscene = new Cutscene(new ThnScriptContext(null), World(), null!, null!, null, Viewport, null!);

        var camera = Play(cutscene);

        Assert.Null(((ThnCamera)camera).Lens);
        Assert.Equal(ProjectionOf(20, 1, 4000), camera.Projection);
        Assert.True(camera.FrustumCheck(Ahead(3000)));
        Assert.False(camera.FrustumCheck(Ahead(10_000)));
        cutscene.Dispose();
    }
}
