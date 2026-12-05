using System;
using System.Linq;
using LibreLancer.Data;
using LibreLancer.Data.GameData;
using LibreLancer.Data.Ini;
using LibreLancer.Missions;
using LibreLancer.Missions.Actions;
using LibreLancer.Net.Protocol.RpcPackets;
using LibreLancer.Server;
using Xunit;

namespace LibreLancer.Tests;

// The values 3 to 8 of Act_SendComm (OL-0091): delay, voice, name text, head, body and accessories. Retail uses the
// voice value only when the head value resolves to a head of the body parts. Else the line plays with the voice of
// its sender. A mod thus gives the player new lines with a head and a voice of the mod.
[Collection(nameof(LogCapture))]
public class SendCommVoiceTests
{
    private const string Three = "Player, sample_ship, sample_line";
    private const string Four = "Player, sample_ship, sample_line, 5";
    private const string Five = "Player, sample_ship, sample_line, -1, sample_voice";
    private const string Six = "Player, sample_ship, sample_line, -1, sample_voice, 12345";
    private const string Seven = "Player, sample_ship, sample_line, -1, sample_voice, 0, NO_HEAD";
    private const string Eight = "Player, sample_ship, sample_line, -1, sample_voice, 12345, sample_head, sample_body";
    private const string Nine =
        "Player, sample_ship, sample_line, -1, sample_voice, 12345, sample_head, sample_body, sample_accessory";

    private static MissionScript Script(params string[] lines) => MissionDialogTests.Build($"""
        [Trigger]
        nickname = sample_start
        InitState = ACTIVE
        Cnd_True = no_params
        {string.Join("\n", lines.Select(l => "Act_SendComm = " + l))}
        """);

    private static Act_SendComm Parse(string values) =>
        Assert.IsType<Act_SendComm>(Assert.Single(Script(values).AvailableTriggers["sample_start"].Actions));

    private static Bodypart Part(string nickname, bool head) =>
        new() { Nickname = nickname, CRC = FLHash.CreateID(nickname), IsHead = head };

    private static GameItemCollection<Bodypart> Parts()
    {
        var parts = new GameItemCollection<Bodypart>();
        parts.Add(Part("sample_head", true));
        parts.Add(Part("sample_body", false));
        return parts;
    }

    private static string Written(Act_SendComm action)
    {
        var builder = new IniBuilder();
        action.Write(builder.Section("Trigger"));
        var entry = Assert.Single(Assert.Single(builder.Sections));
        Assert.Equal("Act_SendComm", entry.Name);
        return string.Join(", ", entry.Select(v => v.ToString()));
    }

    [Fact]
    public void TheLineReadsEachFormOfItsValues()
    {
        var three = Parse(Three);
        Assert.Null(three.Delay);
        Assert.Null(three.Voice);
        Assert.Null(three.IdsName);
        Assert.Null(three.Head);
        Assert.Null(three.Body);
        Assert.Empty(three.Accessories);

        var four = Parse(Four);
        Assert.Equal(5, four.Delay);
        Assert.Null(four.Voice);

        var seven = Parse(Seven);
        Assert.Equal((-1, "sample_voice", 0, "NO_HEAD"), (seven.Delay, seven.Voice, seven.IdsName, seven.Head));
        Assert.Null(seven.Body);
        Assert.Empty(seven.Accessories);

        var nine = Parse(Nine);
        Assert.Equal(("sample_line", -1, "sample_voice", 12345, "sample_head", "sample_body"),
            (nine.Line, nine.Delay, nine.Voice, nine.IdsName, nine.Head, nine.Body));
        Assert.Equal(new[] { "sample_accessory" }, nine.Accessories);
    }

    [Fact]
    public void TheLineUsesItsVoiceOnlyWithAHeadOfTheBodyParts()
    {
        var parts = Parts();

        Assert.Equal("sample_voice", Parse(Nine).OwnVoice(parts.Get));
        // NO_HEAD, a line without a head, a body in the head value and an unknown head keep the voice of the sender.
        Assert.Null(Parse(Seven).OwnVoice(parts.Get));
        Assert.Null(Parse("Player, sample_ship, sample_line, -1, sample_voice, 0, no_head, sample_body").OwnVoice(parts.Get));
        Assert.Null(Parse("Player, sample_ship, sample_line, -1, sample_voice").OwnVoice(parts.Get));
        Assert.Null(Parse("Player, sample_ship, sample_line, -1, sample_voice, 0, sample_body").OwnVoice(parts.Get));
        Assert.Null(Parse("Player, sample_ship, sample_line, -1, sample_voice, 0, other_head").OwnVoice(parts.Get));
        Assert.Null(Parse(Three).OwnVoice(parts.Get));
    }

    [Fact]
    public void ALineWithAHeadOfASenderWithoutAVoiceTakesNoFallback()
    {
        using var log = new LogCapture();
        var parts = Parts();
        var script = Script();

        var voice = Parse("sample_ship, Player, sample_line, -1, sample_voice, 0, sample_head, sample_body")
            .VoiceOf(script, parts.Get, out var fallback);

        Assert.Equal(("sample_voice", false), (voice, fallback));
        Assert.Empty(log.Lines("Could not find comm voice"));
    }

    [Fact]
    public void InvokeSendsTheVoiceOfTheLineForAPlayerLineWithAHead()
    {
        using var log = new LogCapture();
        var data = new MockData();
        data.GameData.Items.Bodyparts.Add(Part("sample_head", true));
        data.GameData.Items.Bodyparts.Add(Part("sample_body", false));
        var client = new MissionDialogTests.Client();
        var player = new Player(client, new GameServer(data.GameData, null!), Guid.Empty, default);

        _ = new MissionRuntime(Script(
            "Player, sample_ship, sample_line_1, -1, sample_voice, 0, sample_head, sample_body",
            "Player, sample_ship, sample_line_2, -1, sample_voice, 0, NO_HEAD",
            "Player, sample_ship, sample_line_3, -1, sample_voice, 0, sample_body, sample_body"), player, []);

        var lines = client.Sent.OfType<IClientPlayer_RunMissionDialogPacket>().SelectMany(p => p.lines)
            .ToDictionary(l => l.Hash);
        Assert.Equal(3, lines.Count);
        Assert.Equal("sample_voice", lines[FLHash.CreateID("sample_line_1")].Voice);
        Assert.Equal("trent_voice", lines[FLHash.CreateID("sample_line_2")].Voice);
        Assert.Equal("trent_voice", lines[FLHash.CreateID("sample_line_3")].Voice);
        Assert.All(lines.Values, l => Assert.False(l.VoiceIsFallback));
        Assert.Empty(log.Lines("Could not find comm voice"));
    }

    [Theory]
    [InlineData(Three)]
    [InlineData(Four)]
    [InlineData(Five)]
    [InlineData(Six)]
    [InlineData(Seven)]
    [InlineData(Eight)]
    [InlineData(Nine)]
    public void WriteKeepsTheFormOfTheLine(string values)
    {
        var written = Written(Parse(values));

        Assert.Equal(values, written);
        Assert.Equal(written, Written(Parse(written)));
    }

    [Fact]
    public void TheRetailDataMarksTheHeadsOfTheBodyParts()
    {
        var data = RetailData.Open();
        // The game data copies the kind of each body part from bodyparts.ini. Act_SendComm reads it there in F5.
        var db = new GameItemDb(data.VFS);
        db.LoadData();

        Assert.True(data.GameBodypart("pi_pirate5_head")!.IsHead);
        Assert.False(data.GameBodypart("pl_trent_body")!.IsHead);
        Assert.True(db.Bodyparts.Get("pi_pirate5_head")!.IsHead);
        Assert.False(db.Bodyparts.Get("pl_trent_body")!.IsHead);
    }
}
