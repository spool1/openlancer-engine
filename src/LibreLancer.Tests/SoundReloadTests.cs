using System;
using System.Collections.Generic;
using System.IO;
using LibreLancer.ContentEdit;
using LibreLancer.Data;
using LibreLancer.Data.IO;
using LibreLancer.Sounds;
using Xunit;

namespace LibreLancer.Tests;

// A reload of the game data makes the sound manager forget its sounds and voice banks (OL-0092). Then a new or changed
// line plays its new audio. The manager needs an audio device, so these tests drive its two caches.
public class SoundReloadTests
{
    private const string Bank = "sample_voice.utf";
    private static readonly uint Line = FLHash.CreateID("sample_line");

    private static void WriteBank(string folder, byte[] audio)
    {
        var utf = new EditableUtf();
        utf.Root.Children!.Add(new LUtfNode { Name = "sample_line", Parent = utf.Root, Data = audio });
        Assert.True(utf.Save(Path.Combine(folder, Bank)).IsSuccess);
    }

    [Fact]
    public void AfterTheClearAChangedBankGivesTheNewLeaf()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"soundreload-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            WriteBank(folder, [1, 2, 3]);
            var vfs = FileSystem.FromPath(folder);
            var banks = new VoiceBanks();
            Assert.Equal([1, 2, 3], banks.Leaf(vfs, Bank, Line));

            WriteBank(folder, [4, 5, 6, 7]);
            // The manager reads each bank one time.
            Assert.Equal([1, 2, 3], banks.Leaf(vfs, Bank, Line));

            banks.Clear();
            Assert.Equal([4, 5, 6, 7], banks.Leaf(vfs, Bank, Line));
            Assert.Null(banks.Leaf(vfs, Bank, FLHash.CreateID("other_line")));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private sealed class Loaded(int version) : IDisposable
    {
        public readonly int Version = version;
        public bool Disposed;
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public void TheClearOfTheCacheDisposesEachValueAndTheNextGetLoadsAgain()
    {
        var version = 1;
        var cache = new LRUCache<string, Loaded>(4, _ => new Loaded(version));
        var first = cache.Get("a");
        var second = cache.Get("b");
        version = 2;
        Assert.Same(first, cache.Get("a"));

        cache.Clear();

        Assert.True(first.Disposed);
        Assert.True(second.Disposed);
        Assert.Empty(cache.AllValues);
        var again = cache.Get("a");
        Assert.Equal(2, again.Version);
        Assert.False(again.Disposed);
        // The order of use starts again too: four new values fit, and the fifth evicts the oldest one.
        var later = new List<Loaded> { again, cache.Get("b"), cache.Get("c"), cache.Get("d") };
        cache.Get("e");
        Assert.True(later[0].Disposed);
        Assert.All(later.GetRange(1, 3), x => Assert.False(x.Disposed));
    }
}
