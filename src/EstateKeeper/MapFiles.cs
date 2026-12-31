using System.Runtime.InteropServices;
using Lumina;
using Lumina.Data;
using Lumina.Data.Structs;
using Lumina.Extensions;

namespace EstateKeeper;

/// <summary>
/// Reads many of the game's files one after the other into the same memory, outside of what .NET looks after. Read with Lumina,
/// each of them is a new large object, and for each few of those .NET stopped the whole game for a full clean-up: seven times,
/// 3.3 seconds in all, for the towns' and zones' layouts (DalamudQA on PR 205).
/// </summary>
internal sealed unsafe class MapFiles(GameData game) : IDisposable
{
    private readonly Dictionary<string, Dat> open = new(StringComparer.Ordinal);
    private byte* memory;
    private int room;

    /// <summary>Reads a file. What it gives is only good until the next one is read, or this is disposed.</summary>
    /// <param name="path">The file's path in the game.</param>
    /// <param name="file">What's in it.</param>
    /// <returns>Whether the game has it.</returns>
    public bool TryRead(string path, out ReadOnlySpan<byte> file)
    {
        file = default;
        if (GameData.ParseFilePath(path) is not { } parsed || !game.Repositories.TryGetValue(parsed.Repository, out var repository)
            || !Repository.CategoryNameToIdMap.TryGetValue(parsed.Category, out var id) || !repository.Categories.TryGetValue(id, out var categories))
        {
            return false;
        }

        foreach (var category in categories)
        {
            if (category.TryGetFileDatOffset(parsed, out var number, out var offset) && category.GetDat(number) is { } dat)
            {
                if (!open.TryGetValue(dat.FullName, out var stream))
                {
                    open[dat.FullName] = stream = new Dat(dat.File, category.Platform);
                }

                file = Read(stream, offset);
                return true;
            }
        }

        return false;
    }

    /// <summary>Reads the file at a place in one of the game's data files.</summary>
    internal ReadOnlySpan<byte> Read(Dat dat, long offset)
    {
        var size = dat.Begin(offset);
        if (size > room)
        {
            memory = (byte*)NativeMemory.Realloc(memory, (nuint)size);
            room = size;
        }

        var file = new Span<byte>(memory, size);
        dat.ReadInto(file);
        return file;
    }

    public void Dispose()
    {
        foreach (var dat in open.Values)
        {
            dat.Dispose();
        }

        open.Clear();
        NativeMemory.Free(memory);
        memory = null;
        room = 0;
    }

    /// <summary>One of the game's data files. A file in it is packed in blocks of 16 KB at most, which are unpacked one at a time.</summary>
    internal sealed class Dat(FileInfo file, PlatformId platform) : SqPackStream(file, platform)
    {
        // Small enough that .NET doesn't take it for a large object. A block's size is a 16 bit number, so it always fits.
        private readonly byte[] block = new byte[ushort.MaxValue + 1];
        private List<DatStdFileBlockInfos> blocks = [];
        private long data;

        /// <summary>Goes to a file and returns its size.</summary>
        public int Begin(long offset)
        {
            var info = GetFileMetadata(offset);
            if (info.Type != FileType.Standard)
            {
                throw new InvalidDataException($"The game's file is of kind {info.Type}.");
            }

            blocks = Reader.ReadStructures<DatStdFileBlockInfos>(checked((int)info.NumberOfBlocks));
            data = offset + info.Size;
            return checked((int)info.RawFileSize);
        }

        /// <summary>Unpacks that file.</summary>
        public void ReadInto(Span<byte> whole)
        {
            using var into = new MemoryStream(block);
            var at = 0;
            foreach (var one in blocks)
            {
                into.Position = 0;
                var size = (int)ReadFileBlock(data + one.Offset, into, block);
                block.AsSpan(0, size).CopyTo(whole[at..]);
                at += size;
            }

            if (at != whole.Length)
            {
                throw new InvalidDataException($"The game's file has {at} bytes instead of {whole.Length}.");
            }
        }
    }
}
