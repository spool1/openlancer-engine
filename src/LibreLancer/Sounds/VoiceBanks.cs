// MIT License - Copyright (c) Callum McGing
// This file is subject to the terms and conditions defined in
// LICENSE, which is part of this source code package

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using LibreLancer.Data.IO;
using LibreLancer.Utf.Audio;

namespace LibreLancer.Sounds;

// The voice banks (DATA\AUDIO\<voice>.utf) that a sound manager read (OL-0092). It reads each bank one time and keeps
// it until Clear. So after a reload of the game data, Clear makes the next line read the changed bank.
internal sealed class VoiceBanks
{
    private readonly ConcurrentDictionary<string, Lazy<VoiceUtf>> banks = new();

    // The audio of the line in the bank at the path, or null when the bank has no leaf for the line.
    public byte[]? Leaf(FileSystem vfs, string path, uint line)
    {
        var bank = banks.GetOrAdd(path, p => new Lazy<VoiceUtf>(() => new VoiceUtf(p, vfs.Open(p)),
            LazyThreadSafetyMode.ExecutionAndPublication)).Value;
        return bank.AudioFiles.GetValueOrDefault(line);
    }

    public void Clear() => banks.Clear();
}
