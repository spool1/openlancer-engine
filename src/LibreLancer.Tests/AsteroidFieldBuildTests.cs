using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using Xunit;
using SchemaField = LibreLancer.Data.Schema.Universe.AsteroidField;

namespace LibreLancer.Tests;

// The public field builder (OL-0084). A tool parses the text of a field file and builds the field with
// GameItemDb.GetAsteroidField, as GameItemDb.GetNebula builds a nebula. The data is invented.
public class AsteroidFieldBuildTests
{
    private const string FieldZone = "zone_sample_field";
    private const string HoleA = "zone_sample_hole_a";
    private const string HoleB = "zone_sample_hole_b";

    private const string FieldText = """
        [Field]
        cube_size = 400
        fill_dist = 1200
        empty_cube_frequency = 0.3

        [Band]
        render_parts = 4
        shape = sample_band
        height = 2000
        offset_dist = 100
        fade = 1000, 2000, 3000, 4000
        texture_aspect = 2

        [Exclusion Zones]
        exclusion = zone_sample_hole_a
        exclude_billboards = 1
        exclusion = zone_sample_hole_b
        exclude_dynamic_asteroids = 1
        empty_cube_frequency = 0.5
        """;

    [Fact]
    public void AFieldBuildsFromTheTextOfItsFile()
    {
        var data = new MockData();
        var system = TestStarSystem.WithZones(FieldZone, HoleA, HoleB);

        var field = data.GameData.Items.GetAsteroidField(system, Parse(FieldText, FieldZone));

        Assert.NotNull(field);
        Assert.Same(system.ZoneDict[FieldZone], field.Zone);
        Assert.Equal(@"solar\asteroids\sample_field.ini", field.SourceFile);
        Assert.Equal((400, 1200f, 0.3f), (field.CubeSize, field.FillDist, field.EmptyCubeFrequency));
        Assert.NotNull(field.Band);
        Assert.Equal((4, "sample_band", 2000), (field.Band.RenderParts, field.Band.Shape, field.Band.Height));
        Assert.Equal(new Vector4(1000, 2000, 3000, 4000), field.Band.Fade);
        Assert.Equal((100f, 2f), (field.Band.OffsetDistance, field.Band.TextureAspect));
        Assert.Equal([HoleA, HoleB], field.ExclusionZones.Select(e => e.Zone!.Nickname));
        Assert.Same(system.ZoneDict[HoleB], field.ExclusionZones[1].Zone);
        Assert.Equal([true, false], field.ExclusionZones.Select(e => e.ExcludeBillboards));
        Assert.Equal([false, true], field.ExclusionZones.Select(e => e.ExcludeDynamicAsteroids));
        Assert.Equal([null, 0.5f], field.ExclusionZones.Select(e => e.EmptyCubeFrequency));
        // The text has no [AsteroidBillboards], so the field draws no billboards.
        Assert.Equal(-1, field.BillboardCount);
    }

    [Fact]
    public void AFieldWithoutItsZoneDoesNotBuild()
    {
        var data = new MockData();
        var system = TestStarSystem.WithZones(HoleA, HoleB);

        Assert.Null(data.GameData.Items.GetAsteroidField(system, Parse(FieldText, FieldZone)));
    }

    [Fact]
    public void AHoleWithoutItsZoneIsLeftOut()
    {
        var data = new MockData();
        var system = TestStarSystem.WithZones(FieldZone, HoleB);

        var field = data.GameData.Items.GetAsteroidField(system, Parse(FieldText, FieldZone));

        Assert.Equal([HoleB], field!.ExclusionZones.Select(e => e.Zone!.Nickname));
    }

    private static SchemaField Parse(string text, string zone)
    {
        var field = new SchemaField();
        field.ParseIni(new MemoryStream(Encoding.UTF8.GetBytes(text)), IniText.File);
        field.IniFile = @"solar\asteroids\sample_field.ini";
        field.ZoneName = zone;
        return field;
    }
}
