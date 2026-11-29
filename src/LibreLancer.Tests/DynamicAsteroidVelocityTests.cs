using System.IO;
using System.Linq;
using System.Text;
using LibreLancer.ContentEdit;
using LibreLancer.Data.GameData;
using Xunit;
using SchemaField = LibreLancer.Data.Schema.Universe.AsteroidField;

namespace LibreLancer.Tests;

// The velocities of the moving rocks of a field (OL-0087). Retail reads max_velocity and max_angular_velocity of
// [DynamicAsteroids] as decimal values. The fork read integers, so 0.2 gave 0. The data is invented.
public class DynamicAsteroidVelocityTests
{
    private const string FieldZone = "zone_sample_field";

    private const string FieldText = """
        [DynamicAsteroids]
        asteroid = sample_rock
        count = 4
        placement_radius = 800
        placement_offset = 100
        max_velocity = 0.2
        max_angular_velocity = 2.5
        """;

    [Fact]
    public void TheSchemaReadsDecimalVelocities()
    {
        var rocks = Assert.Single(Parse().DynamicAsteroids);
        float? velocity = rocks.MaxVelocity;
        float? angular = rocks.MaxAngularVelocity;

        Assert.Equal(0.2f, velocity);
        Assert.Equal(2.5f, angular);
    }

    [Fact]
    public void TheFieldKeepsTheDecimalVelocities()
    {
        var data = new MockData();
        data.HashAndAdd(new DynamicAsteroid { Nickname = "sample_rock" }, data.GameData.Items.DynamicAsteroids);

        var field = data.GameData.Items.GetAsteroidField(TestStarSystem.WithZones(FieldZone), Parse());

        var rocks = Assert.Single(field!.DynamicAsteroids);
        float? velocity = rocks.MaxVelocity;
        float? angular = rocks.MaxAngularVelocity;
        Assert.Equal(0.2f, velocity);
        Assert.Equal(2.5f, angular);
    }

    [Fact]
    public void TheSerializerWritesTheDecimalVelocities()
    {
        var data = new MockData();
        data.HashAndAdd(new DynamicAsteroid { Nickname = "sample_rock" }, data.GameData.Items.DynamicAsteroids);
        var field = data.GameData.Items.GetAsteroidField(TestStarSystem.WithZones(FieldZone), Parse())!;

        var section = IniSerializer.SerializeAsteroidField(field).Single(s => s.Name == "DynamicAsteroids");

        Assert.Equal(0.2f, section["max_velocity"]![0].ToSingle());
        Assert.Equal(2.5f, section["max_angular_velocity"]![0].ToSingle());
    }

    private static SchemaField Parse()
    {
        var field = new SchemaField();
        field.ParseIni(new MemoryStream(Encoding.UTF8.GetBytes(FieldText)), IniText.File);
        field.IniFile = @"solar\asteroids\sample_field.ini";
        field.ZoneName = FieldZone;
        return field;
    }
}
