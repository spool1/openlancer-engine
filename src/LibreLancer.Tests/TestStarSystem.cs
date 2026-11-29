using System.Numerics;
using LibreLancer.Data.GameData.World;

namespace LibreLancer.Tests;

// A star system of a test with sphere zones, for the builders of the nebulae and the asteroid fields.
internal static class TestStarSystem
{
    public static StarSystem WithZones(params string[] zones)
    {
        var system = new StarSystem { Nickname = "sample_system", SourceFile = "sample_system.ini" };
        foreach (var nickname in zones)
        {
            var zone = new Zone
            {
                Nickname = nickname,
                Shape = ShapeKind.Sphere,
                Size = new Vector3(5000),
                RotationMatrix = Matrix4x4.Identity,
            };
            system.Zones.Add(zone);
            system.ZoneDict[nickname] = zone;
        }
        return system;
    }
}
