using System.Globalization;
using System.IO;
using System.Text;
using Xunit;
using SchemaNebula = LibreLancer.Data.Schema.Universe.Nebula;

namespace LibreLancer.Tests;

// The size variation of the outer puffs of a nebula (OL-0085). Retail reads bit_radius_random_variation of [Exterior]
// as a decimal value and clamps it to 0 to 0.9999. The fork read an integer, so 0.2 gave 0 and each retail nebula lost
// the variation. The data is invented.
public class NebulaBitVariationTests
{
    private const string NebulaZone = "zone_sample_nebula";

    [Fact]
    public void TheSchemaReadsADecimalVariation()
    {
        float? read = Parse(0.2f).Exterior!.BitRadiusRandomVariation;

        Assert.Equal(0.2f, read);
    }

    [Theory]
    [InlineData(0.2f, 0.2f)]
    [InlineData(0.9999f, 0.9999f)]
    [InlineData(1.5f, 0.9999f)]
    [InlineData(-1.5f, 0f)]
    public void TheNebulaClampsTheVariation(float value, float expected)
    {
        var data = new MockData();

        var nebula = data.GameData.Items.GetNebula(TestStarSystem.WithZones(NebulaZone), Parse(value));

        Assert.True(nebula.HasExteriorBits);
        Assert.Equal(expected, nebula.ExteriorBitRandomVariation);
        Assert.Equal(900f, nebula.ExteriorBitRadius);
    }

    private static SchemaNebula Parse(float variation)
    {
        var text = $"""
            [Fog]
            fog_enabled = 1
            near = 0
            distance = 1600
            color = 30, 60, 90

            [Exterior]
            shape = sample_puff
            shape_weights = 1
            min_bits = 4
            max_bits = 8
            bit_radius = 900
            bit_radius_random_variation = {variation.ToString(CultureInfo.InvariantCulture)}
            """;
        var nebula = new SchemaNebula();
        nebula.ParseIni(new MemoryStream(Encoding.UTF8.GetBytes(text)), IniText.File);
        nebula.IniFile = @"solar\nebula\sample_nebula.ini";
        nebula.ZoneName = NebulaZone;
        return nebula;
    }
}
