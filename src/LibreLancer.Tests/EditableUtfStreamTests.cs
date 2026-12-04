using System;
using System.Buffers.Binary;
using System.IO;
using LibreLancer.ContentEdit;
using Xunit;

namespace LibreLancer.Tests;

// EditableUtf.Save(Stream) writes the same bytes as Save(string).
// The stream stays open, and a save that fails a check writes nothing.
public class EditableUtfStreamTests
{
    static EditableUtf TwoLeaves()
    {
        var utf = new EditableUtf();
        utf.Root.Children!.Add(new LUtfNode { Name = "0x0A1B2C3D", Parent = utf.Root, Data = [1, 2, 3, 4, 5] });
        utf.Root.Children.Add(new LUtfNode { Name = "plain_name", Parent = utf.Root, Data = [9, 8, 7] });
        return utf;
    }

    static string TempFile() => Path.Combine(Path.GetTempPath(), $"utfstream-{Guid.NewGuid():N}.utf");

    [Fact]
    public void StreamBytesEqualFileBytes()
    {
        var path = TempFile();
        try
        {
            Assert.True(TwoLeaves().Save(path).IsSuccess);
            using var mem = new MemoryStream();
            var result = TwoLeaves().Save(mem);
            Assert.True(result.IsSuccess, result.AllMessages());
            Assert.Equal(File.ReadAllBytes(path), mem.ToArray());
            Assert.Equal(3, result.Data.NodeCount);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void HeaderHasTheRetailLayout()
    {
        using var mem = new MemoryStream();
        Assert.True(TwoLeaves().Save(mem).IsSuccess);
        var bytes = mem.ToArray();
        Assert.Equal("UTF "u8.ToArray(), bytes[..4]);
        Assert.Equal(0x101, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)));
        Assert.Equal(0x38, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8)));
        Assert.Equal(0x2C, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(20)));
        // The node block holds the root and two leaves, each of 0x2C bytes.
        Assert.Equal(3 * 0x2C, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12)));
    }

    [Fact]
    public void EmptyLeafWritesNothing()
    {
        var utf = TwoLeaves();
        utf.Root.Children!.Add(new LUtfNode { Name = "empty", Parent = utf.Root });
        using var mem = new MemoryStream();
        var result = utf.Save(mem);
        Assert.True(result.IsError);
        Assert.Contains("empty", result.AllMessages());
        Assert.Equal(0, mem.Length);

        var path = TempFile();
        Assert.True(utf.Save(path).IsError);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void StreamStaysOpen()
    {
        using var mem = new MemoryStream();
        Assert.True(TwoLeaves().Save(mem).IsSuccess);
        Assert.True(mem.CanRead);
        Assert.True(mem.CanWrite);
        mem.Position = 0;
        Span<byte> signature = stackalloc byte[4];
        mem.ReadExactly(signature);
        Assert.True(signature.SequenceEqual("UTF "u8));
    }
}
