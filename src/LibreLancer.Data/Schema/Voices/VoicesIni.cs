// MIT License - Copyright (c) Callum McGing
// This file is subject to the terms and conditions defined in
// LICENSE, which is part of this source code package

using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.Ini;
using LibreLancer.Data.IO;

namespace LibreLancer.Data.Schema.Voices;

[ParsedSection]
internal partial class VoiceSection
{
    [Entry("nickname")] public string? Nickname;
    [Entry("extend")] public string? Extend;
    [Entry("script", Multiline = true)] public List<string> Scripts = [];
}

public class VoicesIni
{
    public Dictionary<string, Voice> Voices = new(StringComparer.OrdinalIgnoreCase);
    public List<VoiceProp> VoiceProps = new();

    // The hashes of the lines of each voice, so that a repeated line keeps the first one (OL-0093).
    private readonly Dictionary<Voice, HashSet<uint>> lineIds = new();

    // Follows the retail rules for repeated data (OL-0093). A [Voice] with a nickname that an earlier [Voice] has
    // keeps the first voice. The game drops the scripts and the [Sound] sections of the second one. An extend of a
    // voice that no earlier [Voice] has drops its [Sound] sections too. A [Sound] with the msg of an earlier line of
    // the voice keeps the earlier line.
    public void AddVoicesIni(string path, FileSystem vfs, IniStringPool? stringPool = null)
    {
        // The voice that gets the [Sound] sections that follow. It is null before the first [Voice] of the file and
        // after a [Voice] whose lines the game drops. Such a [Voice] logs the reason, so its [Sound] sections log
        // nothing.
        Voice? currentVoice = null;
        var sawVoice = false;
        foreach (var section in IniFile.ParseFile(path, vfs, false, stringPool))
        {
            switch (section.Name.ToLowerInvariant())
            {
                case "voice":
                    currentVoice = null;
                    sawVoice = true;
                    if (!VoiceSection.TryParse(section, out var s))
                    {
                        break;
                    }

                    if (s.Extend != null)
                    {
                        if (Voices.TryGetValue(s.Extend, out currentVoice))
                        {
                            currentVoice.Scripts.AddRange(s.Scripts);
                        }
                        else
                        {
                            FLLog.Warning("Ini", $"{section.File}:{section.Line} [Voice] extends {s.Extend}, " +
                                                 "which no earlier [Voice] has. The game drops its [Sound] sections.");
                        }
                    }
                    else if (s.Nickname == null)
                    {
                        FLLog.Error("Ini", $"{section.File}:{section.Line} [Voice] missing nickname or extend.");
                    }
                    else if (Voices.ContainsKey(s.Nickname))
                    {
                        FLLog.Warning("Ini", $"{section.File}:{section.Line} [Voice] {s.Nickname} repeats a voice. " +
                                             "The game keeps the first voice and drops the scripts and the [Sound] " +
                                             "sections of this one.");
                    }
                    else
                    {
                        currentVoice = new Voice() { Nickname = s.Nickname };
                        Voices.Add(s.Nickname, currentVoice);
                        currentVoice.Scripts.AddRange(s.Scripts);
                    }

                    break;
                case "sound":
                    if (currentVoice == null)
                    {
                        if (!sawVoice)
                        {
                            FLLog.Error("Ini", $"{section.File}:{section.Line} [Sound] section without matching [Voice]");
                        }
                    }
                    else if (VoiceMessage.TryParse(section, out var msg))
                    {
                        if (LineIds(currentVoice).Add(FLHash.CreateID(msg.Message)))
                        {
                            currentVoice.Messages.Add(msg);
                        }
                        else
                        {
                            FLLog.Warning("Ini", $"{section.File}:{section.Line} [Sound] {msg.Message} repeats a " +
                                                 $"line of the voice {currentVoice.Nickname}. The game keeps the " +
                                                 "first one.");
                        }
                    }
                    break;
                case "mvoiceprop":
                    if (VoiceProp.TryParse(section, out var prop))
                    {
                        VoiceProps.Add(prop);
                    }
                    break;
            }
        }
    }

    private HashSet<uint> LineIds(Voice voice)
    {
        if (!lineIds.TryGetValue(voice, out var ids))
        {
            ids = voice.Messages.Select(x => FLHash.CreateID(x.Message)).ToHashSet();
            lineIds.Add(voice, ids);
        }

        return ids;
    }
}

public class Voice
{
    public required string Nickname;
    public List<string> Scripts = [];
    public List<VoiceMessage> Messages = [];
}

[ParsedSection]
public partial class VoiceMessage
{
    [Entry("msg", Required = true)] public string Message = null!;
    [Entry("attenuation")] public float Attenuation;
    [Entry("duration")] public float Duration;
    [Entry("priority")] public string? Priority;
}

[ParsedSection]
public partial class VoiceProp
{
    [Entry("Voice", Required = true)]
    public string Voice = "";
    [Entry("supports_roles")]
    public string[] SupportsRoles = [];
    [Entry("gender")]
    public FLGender Gender;
}
