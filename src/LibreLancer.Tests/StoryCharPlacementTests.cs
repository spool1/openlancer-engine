using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.GameData;
using LibreLancer.Data.Schema.Missions;
using Xunit;

namespace LibreLancer.Tests;

// The spots and the costumes of the [Char] sections of a base scene (OL-0094). Retail keeps a [Reserve] spot only
// when the room has it. Before OL-0094 the engine stopped on an unknown spot, on too few spots and on an unknown NPC.
[Collection(nameof(LogCapture))]
public class StoryCharPlacementTests
{
    private const string Scene = "sample_scene.ini";
    private const string SpotA = "Zg/NPC/A/Stand";
    private const string SpotB = "Zg/NPC/B/Stand";
    private const string MissingSpot = "Zg/NPC/Missing/Stand";

    private static readonly HashSet<string> RoomSpots = new(StringComparer.OrdinalIgnoreCase) { SpotA, SpotB };

    private static readonly Dictionary<string, Costume> Costumes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sample_npc"] = new Costume { Nickname = "sample_costume", Body = null! },
        ["other_npc"] = new Costume { Nickname = "other_costume", Body = null! },
    };

    private static StoryChar Char(string? actor, string? npc, string? spot = null) =>
        new() { Actor = actor, Npc = npc, Spot = spot, Fidget = "sample_fidget.thn" };

    private static List<StoryCharPlacement> Place(IEnumerable<string> reserveSpots, params StoryChar[] chars) =>
        StoryCharPlacements.Place(Scene, chars, reserveSpots, RoomSpots.Contains,
            npc => Costumes.GetValueOrDefault(npc));

    [Fact]
    public void AValidSceneKeepsEachCharInOrder()
    {
        using var log = new LogCapture();

        var placed = Place([SpotA], Char("first_actor", "sample_npc"), Char("second_actor", "other_npc", SpotB));

        Assert.Equal(
        [
            new StoryCharPlacement("first_actor", "sample_npc", SpotA, Costumes["sample_npc"], "sample_fidget.thn"),
            new StoryCharPlacement("second_actor", "other_npc", SpotB, Costumes["other_npc"], "sample_fidget.thn"),
        ], placed);
        Assert.Empty(log.Lines(Scene));
    }

    [Fact]
    public void AnUnknownReserveSpotIsDroppedWithNoWarning()
    {
        using var log = new LogCapture();

        var placed = Place([MissingSpot, SpotA], Char("sample_actor", "sample_npc"));

        Assert.Equal(SpotA, Assert.Single(placed).Spot);
        Assert.Empty(log.Lines(Scene));
    }

    [Fact]
    public void TooFewReserveSpotsDropTheLaterCharWithAWarning()
    {
        using var log = new LogCapture();

        var placed = Place([SpotA], Char("first_actor", "sample_npc"), Char("second_actor", "sample_npc"));

        Assert.Equal("first_actor", Assert.Single(placed).Actor);
        Assert.Contains("no free [Reserve] spot is left for the [Char] second_actor", Assert.Single(log.Lines(Scene)));
    }

    [Fact]
    public void ACharWithoutASpotInASceneWithoutAReserveIsDroppedWithAWarning()
    {
        using var log = new LogCapture();

        Assert.Empty(Place([], Char("sample_actor", "sample_npc")));
        Assert.Contains("no free [Reserve] spot is left for the [Char] sample_actor", Assert.Single(log.Lines(Scene)));
    }

    [Fact]
    public void AnUnknownNpcDropsTheCharWithAWarningAndKeepsItsSpotFree()
    {
        using var log = new LogCapture();

        var placed = Place([SpotA], Char("missing_actor", "missing_npc"), Char("sample_actor", "sample_npc"));

        // The first [Char] that the room shows is the one that the player clicks.
        var first = Assert.Single(placed);
        Assert.Equal("sample_actor", first.Actor);
        Assert.Equal(SpotA, first.Spot);
        Assert.Contains("the [Char] missing_actor has the NPC 'missing_npc'", Assert.Single(log.Lines(Scene)));
    }

    [Fact]
    public void ACharWithoutAnActorIsDroppedWithAWarning()
    {
        using var log = new LogCapture();

        Assert.Empty(Place([SpotA], Char(null, "sample_npc")));
        Assert.Contains("a [Char] has no actor", Assert.Single(log.Lines(Scene)));
    }

    [Fact]
    public void ACharWithItsOwnUnknownSpotTakesAReserveSpotWithAWarning()
    {
        using var log = new LogCapture();

        var placed = Place([SpotA], Char("sample_actor", "sample_npc", MissingSpot));

        Assert.Equal(SpotA, Assert.Single(placed).Spot);
        Assert.Contains($"the room has no spot {MissingSpot} for the [Char] sample_actor",
            Assert.Single(log.Lines(Scene)));
    }

    [Fact]
    public void ACharWithItsOwnUnknownSpotAndNoFreeReserveSpotIsDropped()
    {
        using var log = new LogCapture();

        Assert.Empty(Place([MissingSpot], Char("sample_actor", "sample_npc", MissingSpot)));
        var lines = log.Lines(Scene);
        Assert.Equal(2, lines.Count);
        Assert.Contains(lines, line => line.Contains("no free [Reserve] spot is left for the [Char] sample_actor"));
    }

    [Fact]
    public void TheNpcValueWinsAndTheActorNameNamesTheNpcWhenTheNpcValueIsNotKnown()
    {
        using var log = new LogCapture();

        var placed = Place([],
            Char("other_npc", "sample_npc", SpotA),
            Char("sample_npc", "missing_npc", SpotB),
            Char("other_npc", null, SpotA));

        Assert.Equal(["sample_npc", "sample_npc", "other_npc"], placed.Select(x => x.Npc));
        Assert.Equal([Costumes["sample_npc"], Costumes["sample_npc"], Costumes["other_npc"]],
            placed.Select(x => x.Costume));
        Assert.Empty(log.Lines(Scene));
    }
}
