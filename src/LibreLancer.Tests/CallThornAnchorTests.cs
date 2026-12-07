using System.Linq;
using LibreLancer.Missions.Actions;
using LibreLancer.Net.Protocol.RpcPackets;
using LibreLancer.World;
using Xunit;

namespace LibreLancer.Tests;

// The anchor of Act_CallThorn. Retail plays no cutscene when the anchor does not resolve, and it then does not protect the
// player. A line with no anchor, with Player or with a position plays the script on the player. Before the change, a line
// with a named anchor that is not in the world played the script on the player.
[Collection(nameof(LogCapture))]
public class CallThornAnchorTests
{
    private const string Thorn = @"missions\sample\sample.thn";

    // The Act_CallThorn action of a trigger line with these values.
    private static Act_CallThorn Line(string values) =>
        (Act_CallThorn)MissionDialogTests.Build($"""
            [Trigger]
            nickname = sample_trigger
            Act_CallThorn = {values}
            """).AvailableTriggers["sample_trigger"].Actions[0];

    // The cutscene calls that the server sent to the client.
    private static IClientPlayer_CallThornPacket[] Calls(CutscenePlayerProtectionTests.Space space) =>
        space.Client.Sent.OfType<IClientPlayer_CallThornPacket>().ToArray();

    [Fact]
    public void AMissingNamedAnchorPlaysNothing()
    {
        using var log = new LogCapture();
        using var space = new CutscenePlayerProtectionTests.Space();

        space.Run(Line($"{Thorn}, sample_missing"));

        Assert.Empty(Calls(space));
        Assert.False(space.Health.CutsceneInvincible);
        Assert.Single(log.Lines("'sample_missing'"));
    }

    [Theory]
    [InlineData(Thorn)]
    [InlineData(Thorn + ", Player")]
    [InlineData(Thorn + ", 100, 200, 300")]
    public void ALineOnThePlayerPlays(string values)
    {
        using var log = new LogCapture();
        using var space = new CutscenePlayerProtectionTests.Space();

        space.Run(Line(values));

        Assert.Equal(Thorn, Assert.Single(Calls(space)).script);
        Assert.True(space.Health.CutsceneInvincible);
    }

    [Fact]
    public void ANamedAnchorInTheWorldPlaysOnThatAnchor()
    {
        using var log = new LogCapture();
        using var space = new CutscenePlayerProtectionTests.Space();
        space.Add(new GameObject { Nickname = "sample_anchor", NetID = 7 });

        space.Run(Line($"{Thorn}, sample_anchor"));

        var call = Assert.Single(Calls(space));
        Assert.Equal(Thorn, call.script);
        Assert.Equal(7, call.mainObject.Value);
        Assert.True(space.Health.CutsceneInvincible);
    }
}
