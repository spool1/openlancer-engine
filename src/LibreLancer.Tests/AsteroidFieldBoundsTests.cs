using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using LibreLancer.Data.GameData;
using LibreLancer.Data.GameData.World;
using LibreLancer.Render;
using LibreLancer.Server;
using LibreLancer.Server.Components;
using LibreLancer.World;
using LibreLancer.World.Components;
using Xunit;

namespace LibreLancer.Tests;

// The render bounds and the guard of the cube size of the asteroid fields (OL-0086). A cube size below 1 gives no cube
// grid. So each user of the grid skips the cubes of the field, and it does not divide by 0. A fill distance below 0.5
// gives no grid for the billboards. A very small cube size gives a cube search of at most MaxCubeSteps steps on each
// side. The searches of the renderer stop at the end of their arrays. The searches and the room rule of the draw lists
// are pure members, so the tests need no GPU. The data is invented.
[Collection(nameof(LogCapture))]
public class AsteroidFieldBoundsTests
{
    private const string FieldZone = "zone_sample_field";

    [Theory]
    [InlineData(0)]
    [InlineData(-400)]
    public void ACubeSizeBelowOneGivesNoCube(int cubeSize)
    {
        Assert.False(AsteroidFieldShared.HasCubeGrid(cubeSize));
        Assert.False(AsteroidFieldShared.TryGetCloseCube(new Vector3(1000, -1000, 0), cubeSize, out _));
    }

    [Fact]
    public void ACubeSizeOfOneOrMoreGivesTheCubeOfThePoint()
    {
        Assert.True(AsteroidFieldShared.HasCubeGrid(1));
        Assert.True(AsteroidFieldShared.TryGetCloseCube(new Vector3(1000, -1000, 0), 400, out var cube));
        Assert.Equal(new Vector3(600, -600, 200), cube);
    }

    [Theory]
    [InlineData(0.4f, 0)]
    [InlineData(0.5f, 1)]
    [InlineData(1000f, 2000)]
    public void TheBillboardGridIsTwiceTheFillDistance(float fillDist, int cubeSize)
    {
        Assert.Equal(cubeSize, AsteroidFieldShared.BillboardCubeSize(fillDist));
        Assert.Equal(cubeSize >= 1, AsteroidFieldShared.HasCubeGrid(cubeSize));
    }

    [Theory]
    [InlineData(4400f, 400, 12, false)]
    [InlineData(9200f, 400, AsteroidFieldShared.MaxCubeSteps, false)]
    [InlineData(9600f, 400, AsteroidFieldShared.MaxCubeSteps, true)]
    [InlineData(600f, 2, AsteroidFieldShared.MaxCubeSteps, true)]
    [InlineData(2000f, 1, AsteroidFieldShared.MaxCubeSteps, true)]
    public void TheCubeStepsStopAtTheLimit(float distance, int cubeSize, int steps, bool limited)
    {
        Assert.Equal(steps, AsteroidFieldShared.CubeSteps(distance, cubeSize));
        Assert.Equal(limited, AsteroidFieldShared.CubeStepsAreLimited(distance, cubeSize));
    }

    [Fact]
    public void TheCubeSearchSkipsAFieldWithACubeSizeOfZero()
    {
        var cubes = new AsteroidFieldRenderer.CalculatedCube[AsteroidFieldShared.MaxDrawnCubes];

        var result = AsteroidFieldRenderer.FindCubes(Field(cubeSize: 0, fillDist: 1000), new OpenCamera(Vector3.Zero),
            100, float.MaxValue, cubes, out var found);

        Assert.Equal(AsteroidFieldRenderer.GridResult.NoGrid, result);
        Assert.Equal(0, found);
    }

    [Fact]
    public void TheCubeSearchStopsAtTheEndOfTheArray()
    {
        // A fill distance of 3000 with a cube size of 100 gives more than 100,000 cube places near the camera.
        var cubes = new AsteroidFieldRenderer.CalculatedCube[AsteroidFieldShared.MaxDrawnCubes];

        var result = AsteroidFieldRenderer.FindCubes(Field(cubeSize: 100, fillDist: 3000),
            new OpenCamera(Vector3.Zero), 100, float.MaxValue, cubes, out var found);

        Assert.Equal(AsteroidFieldRenderer.GridResult.ArrayFull, result);
        Assert.Equal(AsteroidFieldShared.MaxDrawnCubes, found);
    }

    [Fact]
    public void TheCubeSearchFindsEachPlaceOfASmallField()
    {
        var cubes = new AsteroidFieldRenderer.CalculatedCube[AsteroidFieldShared.MaxDrawnCubes];

        var result = AsteroidFieldRenderer.FindCubes(Field(cubeSize: 400, fillDist: 1200),
            new OpenCamera(Vector3.Zero), 400, float.MaxValue, cubes, out var found);

        Assert.Equal(AsteroidFieldRenderer.GridResult.Complete, result);
        Assert.InRange(found, 1, AsteroidFieldShared.MaxDrawnCubes - 1);
        Assert.Equal(found, cubes.Take(found).Select(c => c.pos).Distinct().Count());
    }

    [Fact]
    public void TheCubeSearchOfASmallCubeSizeWalksOnlyToTheStepLimit()
    {
        // A cube size of 1 with a fill distance of 60 gives 61 steps. The zone holds cube places up to 40 cubes from
        // the cube of the camera, and the array has room for each of them.
        var field = Field(cubeSize: 1, fillDist: 60, zoneRadius: 40);
        var cubes = new AsteroidFieldRenderer.CalculatedCube[300_000];
        Assert.True(AsteroidFieldShared.TryGetCloseCube(Vector3.Zero, 1, out var close));

        var result = AsteroidFieldRenderer.FindCubes(field, new OpenCamera(Vector3.Zero), 1, float.MaxValue, cubes,
            out var found);

        Assert.Equal(AsteroidFieldRenderer.GridResult.Complete, result);
        var farthest = cubes.Take(found)
            .Select(c => Vector3.Abs(c.pos - close))
            .Max(d => Math.Max(d.X, Math.Max(d.Y, d.Z)));
        Assert.Equal((float) AsteroidFieldShared.MaxCubeSteps, farthest);
    }

    [Fact]
    public void TheBillboardSearchSkipsAFieldWithAFillDistanceBelowAHalf()
    {
        var field = Field(cubeSize: 400, fillDist: 0.4f);

        var result = AsteroidFieldRenderer.FindBillboards(field, Vector3.Zero, Billboards(20),
            new AsteroidFieldRenderer.AsteroidBillboard[9000], out var found);

        Assert.Equal(AsteroidFieldRenderer.GridResult.NoGrid, result);
        Assert.Equal(0, found);
    }

    [Fact]
    public void TheBillboardSearchStopsAtTheEndOfTheBuffer()
    {
        // Each billboard is at the center of its grid cube. At this camera position, only the cube of the camera is
        // within the fill distance, so each billboard of that cube is a candidate.
        var field = Field(cubeSize: 400, fillDist: 1000);
        var camera = new Vector3(-1000);

        var full = AsteroidFieldRenderer.FindBillboards(field, camera, Billboards(20),
            new AsteroidFieldRenderer.AsteroidBillboard[10], out var kept);
        var complete = AsteroidFieldRenderer.FindBillboards(field, camera, Billboards(20),
            new AsteroidFieldRenderer.AsteroidBillboard[9000], out var found);

        Assert.Equal((AsteroidFieldRenderer.GridResult.ArrayFull, 10), (full, kept));
        Assert.Equal((AsteroidFieldRenderer.GridResult.Complete, 20), (complete, found));
    }

    [Fact]
    public void TheFillBoxOfTheCollisionsNeedsACubeGrid()
    {
        Assert.False(AsteroidFieldComponent.TryGetFillBox(Vector3.Zero, 0, out _));
        Assert.True(AsteroidFieldComponent.TryGetFillBox(new Vector3(1000, -1000, 0), 400, out var box));
        // The collisions reach 600 units: two cubes of 400 on each side of the cube of the point.
        Assert.Equal(new Vector3(-200, -1400, -600), box.Min);
        Assert.Equal(new Vector3(1400, 200, 1000), box.Max);
    }

    [Fact]
    public void TheFillBoxOfASmallCubeSizeStopsAtTheStepLimit()
    {
        Assert.True(AsteroidFieldComponent.TryGetFillBox(Vector3.Zero, 2, out var box));
        Assert.Equal(new Vector3(2 * AsteroidFieldShared.MaxCubeSteps * 2), box.Max - box.Min);
    }

    [Fact]
    public void TheCollisionsSkipAFieldWithACubeSizeOfZero()
    {
        using var log = new LogCapture();
        using var world = new PhysicsWorldWithShip(Field(cubeSize: 0, fillDist: 1000), player: false);

        world.Field.Update(0.1, world.World);
        world.Field.Update(0.1, world.World);

        Assert.Single(log.Lines("cube_size 0 is below 1"));
    }

    [Fact]
    public void TheMovingRocksOfAFieldWithACubeSizeOfZeroStillSpawn()
    {
        using var log = new LogCapture();
        var field = Field(cubeSize: 0, fillDist: 1000);
        field.DynamicAsteroids.Add(new DynamicAsteroids
        {
            Asteroid = new DynamicAsteroid { Nickname = "sample_rock" },
            Count = 2,
            PlacementRadius = 200,
            PlacementOffset = 50,
        });
        using var world = new PhysicsWorldWithShip(field, player: true);

        world.Field.Update(0.1, world.World);

        Assert.Single(log.Lines("cube_size 0 is below 1"));
        // The server world spawns each moving rock in its next update.
        Assert.Equal(2, world.ServerActions!.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(1)]
    public void TheCollisionsOfASmallCubeSizeStopAtTheStepLimit(int cubeSize)
    {
        // Before the limit, the bitmap of the fill box went on the stack: about 27 MB for a cube size of 2. The stack
        // of the process overflowed.
        using var log = new LogCapture();
        using var world = new PhysicsWorldWithShip(Field(cubeSize, fillDist: 1000), player: false);

        world.Field.Update(0.1, world.World);
        world.Field.Update(0.1, world.World);

        Assert.Single(log.Lines($"cube_size {cubeSize} is small"));
    }

    [Fact]
    public void ADrawListTakesItsLastEntryAndLogsOnceWhenItIsFull()
    {
        using var log = new LogCapture();
        var warned = 0;

        Assert.True(DrawListRoom.HasRoom(9, 10, ref warned, "The sample list is full."));
        Assert.Empty(log.Lines("The sample list is full."));
        Assert.False(DrawListRoom.HasRoom(10, 10, ref warned, "The sample list is full."));
        Assert.False(DrawListRoom.HasRoom(10, 10, ref warned, "The sample list is full."));
        Assert.Single(log.Lines("The sample list is full."));
    }

    [Fact]
    public void EachWarningFlagIsNewOnlyOnce()
    {
        var flags = 0;

        Assert.True(LogOnce.FirstTime(ref flags, 1));
        Assert.False(LogOnce.FirstTime(ref flags, 1));
        Assert.True(LogOnce.FirstTime(ref flags, 4));
        Assert.False(LogOnce.FirstTime(ref flags, 4));
        Assert.Equal(5, flags);
    }

    // A physics world with an asteroid field and a ship 100 units from the center of the field zone. With player, the
    // ship is the ship of a player, and the world has a server world. The server world keeps only its actions.
    private sealed class PhysicsWorldWithShip : IDisposable
    {
        public PhysicsWorldWithShip(AsteroidField field, bool player)
        {
            var data = new MockData();
            World = new GameWorld(null, null, data.Resources, null, initPhys: true);
            var fieldObject = new GameObject { Nickname = "sample_field" };
            Field = new AsteroidFieldComponent(field, data.Resources, fieldObject);
            fieldObject.AddComponent(Field);
            Add(fieldObject);

            var ship = new GameObject { Nickname = "sample_ship", Kind = GameObjectKind.Ship };
            var body = new PhysicsComponent(ship) { SphereRadius = 10, Mass = 1 };
            typeof(GameObject).GetProperty(nameof(GameObject.PhysicsComponent))!.SetValue(ship, body);
            ship.AddComponent(body);
            if (player)
            {
                ServerActions = new ConcurrentQueue<Action>();
                var server = (ServerWorld) RuntimeHelpers.GetUninitializedObject(typeof(ServerWorld));
                typeof(ServerWorld).GetField("actions", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .SetValue(server, ServerActions);
                World.Server = server;
                ship.AddComponent(new SPlayerComponent(new Player(null!, null!, Guid.Empty, default), ship));
            }

            ship.SetTransform(new Transform3D(new Vector3(100, 0, 0), Quaternion.Identity));
            Add(ship);
            Assert.Single(World.Physics!.DynamicObjects);
        }

        public GameWorld World { get; }

        public AsteroidFieldComponent Field { get; }

        public ConcurrentQueue<Action>? ServerActions { get; }

        public void Dispose() => World.Dispose();

        private void Add(GameObject obj)
        {
            World.AddObject(obj);
            obj.Register(World);
        }
    }

    private static AsteroidField Field(int cubeSize, float fillDist, float zoneRadius = 5000) => new()
    {
        SourceFile = @"solar\asteroids\sample_field.ini",
        Zone = new Zone
        {
            Nickname = FieldZone,
            Shape = ShapeKind.Sphere,
            Size = new Vector3(zoneRadius),
            RotationMatrix = Matrix4x4.Identity,
        },
        CubeSize = cubeSize,
        FillDist = fillDist,
        CubeRotation = AsteroidCubeRotation.Default,
        BillboardCount = 20,
        BillboardSize = Vector2.One,
    };

    private static AsteroidFieldRenderer.AsteroidBillboard[] Billboards(int count) =>
        Enumerable.Range(0, count).Select(_ => new AsteroidFieldRenderer.AsteroidBillboard { Size = 1 }).ToArray();

    // A camera that sees each sphere and each box.
    private sealed class OpenCamera(Vector3 position) : ICamera
    {
        public Matrix4x4 ViewProjection => Matrix4x4.Identity;
        public Matrix4x4 Projection => Matrix4x4.Identity;
        public Matrix4x4 View => Matrix4x4.Identity;
        public Vector3 Position => position;
        public bool FrustumCheck(BoundingSphere sphere) => true;
        public bool FrustumCheck(BoundingBox box) => true;
    }
}
