using System;
using System.Linq;
using LibreLancer.Client;
using LibreLancer.Data;
using LibreLancer.Data.GameData;
using LibreLancer.Missions;
using LibreLancer.Net.Protocol.RpcPackets;
using LibreLancer.Server;
using Xunit;

namespace LibreLancer.Tests;

// The end of a mission comm line (OL-0090). Retail ends a line with audio when its audio ends. It ends a line of the
// voice without audio after 3 s. A line that is not in its voice plays nothing. Retail ends such a line at once while
// another comm line plays, else never. The engine has no comm queue, so it ends such a line at once.
[Collection(nameof(LogCapture))]
public class CommCompletionTests
{
    private const double Tick = 1 / 60.0;
    private static readonly uint Line = FLHash.CreateID("sample_line");

    private static Voice VoiceWith(params string[] lines)
    {
        var voice = new Voice { Nickname = "sample_voice" };
        foreach (var line in lines)
        {
            voice.Lines[line] = new VoiceLineInfo(0);
            voice.LinesByHash[FLHash.CreateID(line)] = new VoiceLineInfo(0);
        }

        return voice;
    }

    [Fact]
    public void ALineThatIsNotInItsVoiceEndsAtOnceWithOneWarning()
    {
        using var log = new LogCapture();
        var ends = new CommLineEnds();
        var ended = 0;

        // A bank leaf of the line does not put the line in the voice.
        var state = CommLineEnds.StateOf(VoiceWith("other_line"), Line, hasAudio: true);
        ends.Start(state, keepOldEnd: false, "sample_voice", Line, () => ended++);

        Assert.Equal(CommLineState.NotInVoice, state);
        Assert.Equal(CommLineState.NotInVoice, CommLineEnds.StateOf(null, Line, hasAudio: false));
        Assert.Equal(1, ended);
        Assert.Single(log.Lines("sample_voice"));
        ends.Update(10, paused: false);
        Assert.Equal(1, ended);
    }

    [Fact]
    public void ALineWithoutAudioEndsAfterThreeSecondsOfTicks()
    {
        var ends = new CommLineEnds();
        var ended = 0;

        var state = CommLineEnds.StateOf(VoiceWith("sample_line"), Line, hasAudio: false);
        ends.Start(state, keepOldEnd: false, "sample_voice", Line, () => ended++);

        Assert.Equal(CommLineState.NoAudio, state);
        for (var i = 0; i < 179; i++)
            ends.Update(Tick, paused: false);
        Assert.Equal(0, ended);
        ends.Update(Tick, paused: false);
        Assert.Equal(1, ended);
        ends.Update(10, paused: false);
        Assert.Equal(1, ended);
    }

    [Fact]
    public void APausedTickDoesNotMoveTheWaitOfALineWithoutAudio()
    {
        var ends = new CommLineEnds();
        var ended = 0;

        ends.Start(CommLineState.NoAudio, false, "sample_voice", Line, () => ended++);
        ends.Update(CommLineEnds.NoAudioSeconds - 0.5, paused: false);
        ends.Update(10, paused: true);
        Assert.Equal(0, ended);
        ends.Update(0.5, paused: false);
        Assert.Equal(1, ended);
    }

    [Fact]
    public void TheEndOfALineWithoutAudioCanStartTheWaitOfTheNextLine()
    {
        var ends = new CommLineEnds();
        var ended = 0;

        // A dialog of two lines without audio, as RunDialog plays it: the end of a line starts the next line.
        ends.Start(CommLineState.NoAudio, false, "sample_voice", Line, () =>
        {
            ended++;
            ends.Start(CommLineState.NoAudio, false, "sample_voice", Line, () => ended++);
        });

        ends.Update(CommLineEnds.NoAudioSeconds, paused: false);
        Assert.Equal(1, ended);
        ends.Update(CommLineEnds.NoAudioSeconds - 0.5, paused: false);
        Assert.Equal(1, ended);
        ends.Update(0.5, paused: false);
        Assert.Equal(2, ended);
    }

    [Fact]
    public void ALineWithAudioWaitsForTheEndOfItsSound()
    {
        var ends = new CommLineEnds();
        var ended = 0;

        var state = CommLineEnds.StateOf(VoiceWith("sample_line"), Line, hasAudio: true);
        ends.Start(state, keepOldEnd: false, "sample_voice", Line, () => ended++);
        for (var i = 0; i < 600; i++)
            ends.Update(Tick, paused: false);

        // The OnStop action of the sound instance ends the line.
        Assert.Equal(CommLineState.Audio, state);
        Assert.Equal(0, ended);
    }

    [Fact]
    public void APermutedLineIsInItsVoice()
    {
        var voice = VoiceWith();
        voice.Permutations[Line] = [FLHash.CreateID("sample_line_01-"), FLHash.CreateID("sample_line_02-")];

        Assert.True(CommLineEnds.HasLine(voice, Line));
        Assert.Equal(CommLineState.NoAudio, CommLineEnds.StateOf(voice, Line, hasAudio: false));
    }

    [Fact]
    public void ALineOfTheFallbackVoiceKeepsTheOldEnd()
    {
        var ends = new CommLineEnds();
        var ended = 0;

        // The server did not find the voice of the speaker. The retail games play the line with another voice, so
        // the line ends at once without audio, as before OL-0090.
        ends.Start(CommLineState.NoAudio, keepOldEnd: true, "trent_voice", Line, () => ended++);

        Assert.Equal(1, ended);
    }

    [Fact]
    public void TheServerMarksTheFallbackVoiceAndGivesThePlayerThePlayerVoice()
    {
        using var log = new LogCapture();
        var client = new MissionDialogTests.Client();
        var player = new Player(client, null!, Guid.Empty, default);
        const string script = """
            [Dialog]
            nickname = sample_dialog
            system = sample_system
            line = Player, sample_ship, sample_line_1
            line = sample_ship, Player, sample_line_2

            [Trigger]
            nickname = sample_start
            InitState = ACTIVE
            Cnd_True = no_params
            Act_SendComm = Player, sample_ship, sample_line_3
            Act_SendComm = sample_ship, Player, sample_line_4
            Act_StartDialog = sample_dialog
            """;

        _ = new MissionRuntime(MissionDialogTests.Build(script), player, []);

        var lines = client.Sent.OfType<IClientPlayer_RunMissionDialogPacket>().SelectMany(p => p.lines).ToList();
        Assert.Equal(4, lines.Count);
        Assert.All(lines, l => Assert.Equal("trent_voice", l.Voice));
        var fallback = lines.ToDictionary(l => l.Hash, l => l.VoiceIsFallback);
        Assert.False(fallback[FLHash.CreateID("sample_line_1")]);
        Assert.True(fallback[FLHash.CreateID("sample_line_2")]);
        Assert.False(fallback[FLHash.CreateID("sample_line_3")]);
        Assert.True(fallback[FLHash.CreateID("sample_line_4")]);
        // Only the two lines of the ship without a voice take the fallback.
        Assert.Equal(2, log.Lines("Could not find comm voice").Count);
    }
}
