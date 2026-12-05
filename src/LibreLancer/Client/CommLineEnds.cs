// MIT License - Copyright (c) Callum McGing
// This file is subject to the terms and conditions defined in
// LICENSE, which is part of this source code package

using System;
using System.Collections.Generic;
using LibreLancer.Data.GameData;

namespace LibreLancer.Client;

// The state of a mission comm line for the voice that plays it (OL-0090).
internal enum CommLineState
{
    // The voice does not have the line. Retail plays nothing.
    NotInVoice,
    // The voice has the line, but the line has no audio. Retail plays nothing and waits 3 s.
    NoAudio,
    // The voice has the line and its audio.
    Audio,
}

// The ends of the mission comm lines of the client (OL-0090). Retail ends a line with audio when its audio ends. It
// ends a line of the voice without audio after 3 s of game time. Retail ends a line that is not in its voice at once
// while another comm line plays, else never. The engine has no comm queue, so it ends such a line at once.
internal sealed class CommLineEnds
{
    public const double NoAudioSeconds = 3;

    // A sum of tick times can miss the wait time by a rounding error.
    private const double Tolerance = 1e-6;

    private readonly List<(double Left, Action End)> waits = [];

    // True when the voice has the line, or numbered variants of the line.
    public static bool HasLine(Voice? voice, uint line) =>
        voice != null && (voice.LinesByHash.ContainsKey(line) || voice.Permutations.ContainsKey(line));

    public static CommLineState StateOf(Voice? voice, uint line, bool hasAudio) =>
        !HasLine(voice, line) ? CommLineState.NotInVoice :
        hasAudio ? CommLineState.Audio : CommLineState.NoAudio;

    // Starts the end of a line in the state. The OnStop action of the sound instance ends a line with audio.
    // keepOldEnd is true for a line of the fallback voice. Such a line ends at once without audio, as before OL-0090,
    // because retail plays it with another voice.
    public void Start(CommLineState state, bool keepOldEnd, string voice, uint line, Action end)
    {
        switch (state)
        {
            case CommLineState.Audio:
                return;
            case CommLineState.NoAudio when !keepOldEnd:
                waits.Add((NoAudioSeconds, end));
                return;
            case CommLineState.NotInVoice:
                FLLog.Warning("Audio", $"Voice '{voice}' has no comm line 0x{line:X8}. The line plays nothing.");
                break;
        }

        end();
    }

    // Moves the waits on by the game time of one tick. An end action can start a new wait. The waits count game time,
    // so a paused tick does not move them.
    public void Update(double delta, bool paused)
    {
        if (paused)
            return;
        List<Action>? ended = null;
        for (var i = 0; i < waits.Count; i++)
        {
            var (left, end) = waits[i];
            left -= delta;
            if (left > Tolerance)
            {
                waits[i] = (left, end);
                continue;
            }

            (ended ??= []).Add(end);
            waits.RemoveAt(i--);
        }

        if (ended == null)
            return;
        foreach (var end in ended)
            end();
    }
}
