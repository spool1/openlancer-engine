using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LibreLancer.Data.IO;
using LibreLancer.Data.Schema.Voices;
using Xunit;

namespace LibreLancer.Tests;

// The voices files follow the retail rules for repeated data (OL-0093). A second [Voice] with a known nickname keeps
// the first voice and drops its own lines. An extend of a voice that no earlier [Voice] has drops its lines. Two
// [Sound] sections with the same msg in one voice keep the first one.
[Collection(nameof(LogCapture))]
public class RepeatedVoiceTests
{
    private const string First = "[Voice]\nnickname = sample_voice\nscript = sample_script_a\n\n" +
                                 "[Sound]\nmsg = line_a\nattenuation = -1\n\n" +
                                 "[Sound]\nmsg = line_b\nattenuation = -2\n";

    private sealed class TextFiles : BaseFileSystemProvider
    {
        private readonly Dictionary<string, string> files;

        public TextFiles(Dictionary<string, string> files)
        {
            this.files = files;
            Refresh();
        }

        private sealed class TextFile(string text) : VfsFile
        {
            public override Stream OpenRead() => new MemoryStream(Encoding.UTF8.GetBytes(text));
        }

        public override void Refresh()
        {
            Root = new VfsDirectory();
            foreach (var (name, text) in files)
            {
                Root.Items[name] = new TextFile(text) { Name = name };
            }
        }
    }

    // Reads the files in the given order, as the engine reads the voices lines of freelancer.ini.
    private static VoicesIni Read(params string[] texts)
    {
        var files = new Dictionary<string, string>();
        for (var i = 0; i < texts.Length; i++)
        {
            files[$"voices_{i}.ini"] = texts[i];
        }

        var vfs = new FileSystem(new TextFiles(files));
        var voices = new VoicesIni();
        foreach (var name in files.Keys)
        {
            voices.AddVoicesIni(name, vfs);
        }

        return voices;
    }

    private static string[] Lines(Voice voice) => voice.Messages.Select(x => x.Message).ToArray();

    [Fact]
    public void ASecondVoiceWithAKnownNicknameKeepsTheFirstVoiceAndDropsItsLines()
    {
        using var log = new LogCapture();
        var voices = Read(First,
            "[Voice]\nnickname = SAMPLE_VOICE\nscript = sample_script_b\n\n[Sound]\nmsg = line_c\n\n[Sound]\nmsg = line_d\n");

        var voice = Assert.Single(voices.Voices.Values);
        Assert.Equal("sample_voice", voice.Nickname);
        Assert.Equal(["line_a", "line_b"], Lines(voice));
        Assert.Equal(["sample_script_a"], voice.Scripts);
        Assert.Single(log.Lines("voices_1.ini:1 [Voice] SAMPLE_VOICE repeats a voice"));
    }

    [Fact]
    public void AnExtendOfAnUnknownVoiceDropsItsLines()
    {
        using var log = new LogCapture();
        var voices = Read(First,
            "[Voice]\nextend = other_voice\n\n[Sound]\nmsg = line_c\n\n" +
            "[Voice]\nextend = sample_voice\n\n[Sound]\nmsg = line_d\n");

        var voice = Assert.Single(voices.Voices.Values);
        Assert.Equal(["line_a", "line_b", "line_d"], Lines(voice));
        Assert.Single(log.Lines("voices_1.ini:1 [Voice] extends other_voice"));
    }

    [Fact]
    public void TwoSoundsWithTheSameMsgInOneVoiceKeepTheFirstOne()
    {
        using var log = new LogCapture();
        var voices = Read(First + "\n[Sound]\nmsg = line_a\nattenuation = -9\n",
            "[Voice]\nextend = sample_voice\n\n[Sound]\nmsg = LINE_B\nattenuation = -8\n\n[Sound]\nmsg = line_c\n");

        var voice = Assert.Single(voices.Voices.Values);
        Assert.Equal(["line_a", "line_b", "line_c"], Lines(voice));
        Assert.Equal([-1f, -2f, 0f], voice.Messages.Select(x => x.Attenuation).ToArray());
        Assert.Single(log.Lines("voices_0.ini:13 [Sound] line_a repeats a line of the voice sample_voice"));
        Assert.Single(log.Lines("voices_1.ini:4 [Sound] LINE_B repeats a line of the voice sample_voice"));
    }

    [Fact]
    public void ASoundAfterAVoiceWithoutANicknameGoesToNoVoice()
    {
        var voices = Read(First + "\n[Voice]\nscript = sample_script_c\n\n[Sound]\nmsg = line_c\n");

        var voice = Assert.Single(voices.Voices.Values);
        Assert.Equal(["line_a", "line_b"], Lines(voice));
        Assert.Equal(["sample_script_a"], voice.Scripts);
    }
}
