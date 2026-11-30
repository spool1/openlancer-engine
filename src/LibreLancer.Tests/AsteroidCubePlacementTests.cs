using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using LibreLancer.ContentEdit.Model;
using LibreLancer.Data.GameData;
using LibreLancer.Data.GameData.World;
using LibreLancer.Physics;
using LibreLancer.Render;
using LibreLancer.Resources;
using LibreLancer.Utf.Cmp;
using LibreLancer.Utf.Vms;
using LibreLancer.World.Components;
using SimpleMesh;
using Xunit;

namespace LibreLancer.Tests;

// The place of each cube asteroid in its cube (OL-0088). Retail clamps each of the three position values of an asteroid
// line of [Cube] to -1..1, and multiplies it by half the cube size. So 1 is the face of the cube, not the center of the
// next cube. Mines are asteroid lines of [Cube] too. The cube mesh of the renderer, the collision parts and the mine
// places use this rule. The data is invented.
public class AsteroidCubePlacementTests
{
    private const int CubeSize = 1000;

    [Fact]
    public void ACubeOffsetIsAShareOfHalfTheCubeSize()
    {
        Assert.Equal(new Vector3(88.75f, -44.375f, 177.5f),
            AsteroidFieldShared.CubeOffset(new Vector3(0.5f, -0.25f, 1f), 355));
    }

    [Fact]
    public void ACubeOffsetClampsEachValueToTheFaceOfTheCube()
    {
        Assert.Equal(new Vector3(-500, 500, 0), AsteroidFieldShared.CubeOffset(new Vector3(-3, 2, 0), CubeSize));
    }

    // The value 2 in a cube of 1000 puts the triangle 500 m from the cube center. Before the change, the triangle was
    // 2000 m from the cube center. The radius of the cube mesh is the distance to the farthest vertex.
    [Fact]
    public void TheCubeMeshPutsACubeAsteroidAtHalfTheCubeSizeFromTheCubeCenter()
    {
        var mesh = new AsteroidCubeMeshBuilder().Build(CubeField(Rock(), new Vector3(2, 0, 0)), _ => Triangle());

        Assert.Equal([new(500, 0, 0), new(510, 0, 0), new(500, 10, 0)], mesh.Vertices.Select(v => v.Position));
        Assert.Equal(510, mesh.Radius, 3);
    }

    // The cube centers of this grid are at odd multiples of 500 on each axis. The ship is at x = 0 or x = 500, in the
    // row of the cube at (-500, 500, 500). A mine 500 m from that center on +X is at x = 0. Before the change, a mine with
    // the value 1 was at x = 500. That place is the center of the next cube. A mine with the value 2 was 2000 m from its
    // cube center.
    [Theory]
    [InlineData(1f, 0f, true)]
    [InlineData(1f, 500f, false)]
    [InlineData(2f, 0f, true)]
    [InlineData(2f, 500f, false)]
    public void ACubeMineTriggersAtHalfTheCubeSizeFromTheCubeCenter(float value, float shipX, bool triggers)
    {
        var ship = new Vector3(shipX, 500, 500);
        using var world = new PhysicsWorldWithShip(CubeField(Mine(), new Vector3(value, 0, 0)), player: false, ship);

        world.Field.Update(0.1, world.World);

        List<Vector3> expected = triggers ? [ship] : [];
        Assert.Equal(expected, TriggeredMines(world.Field));
    }

    // The fill box of the ship holds the cubes at x = -1500, -500 and 500 in the row y = z = 500. The value 1 puts the
    // rock of each cube on its +X face, so at x = -1000, 0 and 1000. A ray down through x = 0 hits the top of the rock
    // there. Before the change, the rocks were at the cube centers x = -500, 500 and 1500. Then only the ray through
    // x = 500 hit a rock.
    [Theory]
    [InlineData(0f, true)]
    [InlineData(500f, false)]
    public void ACubeRockCollidesAtHalfTheCubeSizeFromTheCubeCenter(float rayX, bool hits)
    {
        using var resources = new BoxRockResources();
        using var world = new PhysicsWorldWithShip(CubeField(Rock(), new Vector3(1, 0, 0)), player: false,
            new Vector3(250, 250, 250), resources);

        world.Field.Update(0.1, world.World);

        Assert.Equal(hits, world.World.Physics!.PointRaycast(world.Ship, new Vector3(rayX, 700, 500), -Vector3.UnitY,
            400, false, out var contact, out _, out _));
        if (hits)
        {
            Assert.Equal(510, contact.Y, 3);
        }
    }

    // A field of one cube asteroid in each cube, with no empty cube and no cube rotation.
    private static AsteroidField CubeField(Asteroid archetype, Vector3 position) => new()
    {
        SourceFile = @"solar\asteroids\sample_field.ini",
        Zone = new Zone
        {
            Nickname = "zone_sample_field",
            Shape = ShapeKind.Sphere,
            Size = new Vector3(5000),
            RotationMatrix = Matrix4x4.Identity,
        },
        CubeSize = CubeSize,
        FillDist = 1000,
        EmptyCubeFrequency = 0,
        CubeRotation = new AsteroidCubeRotation(Vector4.Zero, Vector4.Zero, Vector4.Zero),
        Cube = [new StaticAsteroid { Archetype = archetype, Position = position, Rotation = Quaternion.Identity }],
    };

    private static Asteroid Mine() => new()
    {
        Nickname = "sample_mine",
        MineExplosion = new Explosion { Nickname = "sample_mine_explosion", Radius = 10 },
        MineDetectRadius = 20,
        MineRechargeTime = 5,
    };

    private static Asteroid Rock() => new()
    {
        Nickname = "sample_rock",
        ModelFile = new ResolvedModel { ModelFile = "sample_rock.3db", SourcePath = "sample_rock.3db" },
    };

    // The level 0 and the mesh data of a model with one triangle. Its corners are (0, 0, 0), (10, 0, 0) and (0, 10, 0).
    private static (VMeshRef Level, VMeshData Mesh) Triangle()
    {
        var vertices = new VertexArray(VertexAttributes.None, 3);
        vertices.Position[1] = new Vector3(10, 0, 0);
        vertices.Position[2] = new Vector3(0, 10, 0);
        var geometry = new Geometry(vertices, Indices.FromBuffer([0, 1, 2]))
        {
            Groups = [new TriangleGroup(new SimpleMesh.Material { Name = "sample_rock" }) { IndexCount = 3 }],
        };
        return (new VMeshRef(GeometryWriter.VMeshRef(geometry, "sample_rock.vms")),
            new VMeshData(GeometryWriter.VMeshData(geometry, false), "sample_rock.vms"));
    }

    // A mine that triggers waits for its recharge time. The component keeps that time for each mine place.
    private static List<Vector3> TriggeredMines(AsteroidFieldComponent field) =>
        ((Dictionary<Vector3, float>) typeof(AsteroidFieldComponent)
            .GetField("mineRechargeTimes", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(field)!).Keys.ToList();

    // Server resources that give each model the collision of a box with an edge of 20 m. The models have no mesh. Dispose
    // the resources after the world, because the shapes of the world come from their buffer pool.
    private sealed class BoxRockResources() : ServerResourceManager(
        new ConvexShapeCollection(_ => new BoxRock()), new MockData().VFS), IDisposable
    {
        public override ModelResource GetDrawable(string? filename, MeshLoadMode loadMode = MeshLoadMode.GPU) =>
            new(null!, new CollisionMeshHandle { FileId = ConvexCollection.UseFile(filename!) });

        public void Dispose() => ConvexCollection.Dispose();
    }

    // The convex hull of the eight corners of the box.
    private sealed class BoxRock : IConvexShapeProvider
    {
        private static readonly Vector3[] Corners =
        [
            new(10, 10, 10), new(10, 10, -10), new(10, -10, 10), new(10, -10, -10),
            new(-10, 10, 10), new(-10, 10, -10), new(-10, -10, 10), new(-10, -10, -10),
        ];

        private readonly ConvexShape[] shape = [new(new ConvexMesh(Corners, [0, 1, 2, 3, 4, 5, 6, 7, 0]))];

        public ConvexShape[] GetShape(ConvexShapeId shapeId) => shape;
    }
}
