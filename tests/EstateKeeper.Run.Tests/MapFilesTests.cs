using System.IO.Compression;
using System.Numerics;
using System.Text;
using EstateKeeper.Core.Shopping;
using Lumina.Data;
using Lumina.Data.Files;
using Lumina.Data.Parsing.Layer;
using Lumina.Data.Structs;

namespace EstateKeeper.Run.Tests;

/// <summary>Reads made-up files of the game's kind, and finds in them what Lumina finds.</summary>
public sealed class MapFilesTests : IDisposable
{
    private readonly string path = Path.GetTempFileName();

    public void Dispose() => File.Delete(path);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ItReadsAFileAsLuminaDoes(bool packed)
    {
        var (small, large) = (Layout(3, 4), Layout(40, 60));
        using (var dat = File.Create(path))
        {
            Pack(dat, 128, large, packed);
            Pack(dat, 1 << 20, small, packed);
        }

        using var files = new MapFiles(null!);
        using var ours = new MapFiles.Dat(new FileInfo(path), PlatformId.Win32);
        using var lumina = new SqPackStream(new FileInfo(path));
        foreach (var (at, whole) in new[] { (128, large), (1 << 20, small), (128, large) })
        {
            Assert.True(files.Read(ours, at).SequenceEqual(whole));
            Assert.Equal(whole, lumina.ReadFile<LgbFile>(at).Data);
        }
    }

    [Fact]
    public void ItFindsTheMerchantsThatLuminaFinds()
    {
        using (var dat = File.Create(path))
        {
            Pack(dat, 128, Layout(12, 30), packed: true);
        }

        using var stream = new SqPackStream(new FileInfo(path));
        var file = stream.ReadFile<LgbFile>(128);
        HashSet<uint> wanted = [.. Enumerable.Range(1_000_000, 400).Where(n => n % 2 == 0).Select(n => (uint)n)];
        List<(uint, Vector3)> expected = [];
        foreach (var layer in file.Layers.Where(l => l.FestivalID == 0))
        {
            foreach (var one in layer.InstanceObjects)
            {
                if (one.AssetType == LayerEntryType.EventNPC && one.Object is LayerCommon.ENPCInstanceObject npc && wanted.Contains(npc.ParentData.ParentData.BaseId))
                {
                    expected.Add((npc.ParentData.ParentData.BaseId, new Vector3(one.Transform.Translation.X, one.Transform.Translation.Y, one.Transform.Translation.Z)));
                }
            }
        }

        List<(uint, Vector3)> found = [];
        MapLayout.Find(file.Data, wanted, (npc, at) => found.Add((npc, at)));

        Assert.True(expected.Count > 20);
        Assert.Equal(expected, found);
    }

    [Fact]
    public void SomethingElseOrHalfAFileIsRefused()
    {
        var whole = Layout(2, 5);
        HashSet<uint> wanted = [1_000_000];
        Assert.Throws<InvalidDataException>(() => MapLayout.Find(new byte[200], wanted, (_, _) => { }));
        Assert.Throws<InvalidDataException>(() => MapLayout.Find([], wanted, (_, _) => { }));
        Assert.Throws<InvalidDataException>(() => MapLayout.Find(whole.AsSpan(0, whole.Length / 2), wanted, (_, _) => { }));
    }

    // Every third thing is an event NPC, and every fourth layer belongs to a festival. The rest is what Lumina leaves alone.
    private static byte[] Layout(int layers, int things)
    {
        const int Thing = 128, Head = 64;
        var layerSize = Head + (4 * things) + (Thing * things);
        var file = new byte[36 + (4 * layers) + (layerSize * layers) + 64];
        void Put(int at, int value) => BitConverter.TryWriteBytes(file.AsSpan(at), value);
        void PutLength(int at, float value) => BitConverter.TryWriteBytes(file.AsSpan(at), value);
        Encoding.ASCII.GetBytes("LGB1").CopyTo(file, 0);
        Put(4, file.Length);
        Put(8, 1);
        Encoding.ASCII.GetBytes("LGP1").CopyTo(file, 12);
        Put(16, file.Length - 12);
        Put(24, 16);
        Put(28, 16);
        Put(32, layers);
        var id = 1_000_000;
        for (var i = 0; i < layers; i++)
        {
            var layer = 36 + (4 * layers) + (layerSize * i);
            Put(36 + (4 * i), layer - 36);
            Put(layer + 4, 56);
            Put(layer + 8, Head);
            Put(layer + 12, things);
            Put(layer + 20, 52);
            Put(layer + 24, i % 4 == 3 ? 7 : 0);
            for (var j = 0; j < things; j++)
            {
                var thing = layer + Head + (4 * things) + (Thing * j);
                Put(layer + Head + (4 * j), thing - layer - Head);
                Put(thing, j % 3 == 0 ? (int)LayerEntryType.EventNPC : (int)LayerEntryType.RoutePath);
                Put(thing + 4, (i * 1000) + j);
                Put(thing + 8, 120);
                PutLength(thing + 12, i + 0.5f);
                PutLength(thing + 16, -j);
                PutLength(thing + 20, i * j);
                Put(thing + 48, id++);
            }
        }

        return file;
    }

    // As the game keeps a file: its size and blocks, then each block of up to 16,000 bytes, deflated or as it is.
    private static void Pack(Stream dat, int offset, byte[] whole, bool packed)
    {
        var parts = whole.Chunk(16_000).ToList();
        var head = (24 + (8 * parts.Count) + 127) / 128 * 128;
        List<byte[]> blocks = [];
        foreach (var part in parts)
        {
            using var into = new MemoryStream();
            using (var deflate = new DeflateStream(into, CompressionLevel.Fastest, leaveOpen: true))
            {
                deflate.Write(part);
            }

            var content = packed ? into.ToArray() : part;
            byte[] block = [.. BitConverter.GetBytes(16), .. new byte[4], .. BitConverter.GetBytes(packed ? content.Length : 32_000), .. BitConverter.GetBytes(part.Length), .. content];
            blocks.Add([.. block, .. new byte[(128 - (block.Length % 128)) % 128]]);
        }

        using var writer = new BinaryWriter(dat, Encoding.ASCII, leaveOpen: true);
        dat.Position = offset;
        writer.Write(head);
        writer.Write(2);
        writer.Write(whole.Length);
        writer.Write(new byte[8]);
        writer.Write(blocks.Count);
        var at = 0;
        for (var i = 0; i < blocks.Count; i++)
        {
            writer.Write(at);
            writer.Write((ushort)blocks[i].Length);
            writer.Write((ushort)parts[i].Length);
            at += blocks[i].Length;
        }

        dat.Position = offset + head;
        foreach (var block in blocks)
        {
            writer.Write(block);
        }
    }
}
