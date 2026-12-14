using System.Buffers.Binary;
using System.Text;

namespace EstateKeeper.Core.Money;

/// <summary>
/// Just enough BSON for Universalis' WebSocket feed (bsonspec.org): documents, arrays, strings, 32/64-bit integers,
/// doubles, booleans, null, dates and binary. Written here so the plugin needs no extra library.
/// </summary>
public static class Bson
{
    /// <summary>Writes a document of string values, such as <c>{ event: "subscribe", channel: "listings/add" }</c>.</summary>
    /// <param name="fields">Names and string values, in order.</param>
    /// <returns>The BSON bytes.</returns>
    public static byte[] Write(params (string Name, string Value)[] fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        using var body = new MemoryStream();
        Span<byte> length = stackalloc byte[4];
        foreach (var (name, value) in fields)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            body.WriteByte(0x02);
            WriteCString(body, name);
            BinaryPrimitives.WriteInt32LittleEndian(length, bytes.Length + 1);
            body.Write(length);
            body.Write(bytes);
            body.WriteByte(0);
        }

        body.WriteByte(0);
        var result = new byte[body.Length + 4];
        BinaryPrimitives.WriteInt32LittleEndian(result, result.Length);
        body.ToArray().CopyTo(result, 4);
        return result;
    }

    /// <summary>Reads a document into a dictionary; nested documents become dictionaries, arrays become lists.</summary>
    /// <param name="data">The BSON bytes.</param>
    /// <returns>The values.</returns>
    /// <exception cref="FormatException">The bytes aren't a BSON document this reader understands.</exception>
    public static Dictionary<string, object?> Read(ReadOnlySpan<byte> data)
    {
        var position = 0;
        return ReadDocument(data, ref position);
    }

    private static void WriteCString(Stream stream, string text)
    {
        stream.Write(Encoding.UTF8.GetBytes(text));
        stream.WriteByte(0);
    }

    private static Dictionary<string, object?> ReadDocument(ReadOnlySpan<byte> data, ref int position)
    {
        var start = position;
        var length = Int32(data, ref position);
        if (length < 5 || start + length > data.Length)
        {
            throw new FormatException("BSON document length is out of range.");
        }

        var end = start + length - 1;
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        while (position < end)
        {
            var type = data[position++];
            var name = CString(data, ref position);
            result[name] = ReadValue(data, type, ref position);
        }

        if (data[position] != 0)
        {
            throw new FormatException("BSON document isn't terminated.");
        }

        position++;
        return result;
    }

    private static object? ReadValue(ReadOnlySpan<byte> data, byte type, ref int position)
    {
        switch (type)
        {
            case 0x01:
                var d = BinaryPrimitives.ReadDoubleLittleEndian(data.Slice(position, 8));
                position += 8;
                return d;
            case 0x02:
                var size = Int32(data, ref position);
                if (size < 1 || position + size > data.Length)
                {
                    throw new FormatException("BSON string length is out of range.");
                }

                var text = Encoding.UTF8.GetString(data.Slice(position, size - 1));
                position += size;
                return text;
            case 0x03:
                return ReadDocument(data, ref position);
            case 0x04:
                return ReadDocument(data, ref position).Values.ToList();
            case 0x05:
                var binary = Int32(data, ref position);
                position += 1 + binary;
                return null;
            case 0x07:
                position += 12;
                return null;
            case 0x08:
                return data[position++] != 0;
            case 0x09:
                var ms = BinaryPrimitives.ReadInt64LittleEndian(data.Slice(position, 8));
                position += 8;
                return DateTimeOffset.FromUnixTimeMilliseconds(ms);
            case 0x0A:
            case 0x06:
                return null;
            case 0x10:
                return Int32(data, ref position);
            case 0x11:
            case 0x12:
                var l = BinaryPrimitives.ReadInt64LittleEndian(data.Slice(position, 8));
                position += 8;
                return l;
            default:
                throw new FormatException($"BSON type 0x{type:X2} isn't supported.");
        }
    }

    private static int Int32(ReadOnlySpan<byte> data, ref int position)
    {
        var value = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(position, 4));
        position += 4;
        return value;
    }

    private static string CString(ReadOnlySpan<byte> data, ref int position)
    {
        var end = data[position..].IndexOf((byte)0);
        if (end < 0)
        {
            throw new FormatException("BSON name isn't terminated.");
        }

        var text = Encoding.UTF8.GetString(data.Slice(position, end));
        position += end + 1;
        return text;
    }
}

/// <summary>One change from Universalis' live feed, with names left out.</summary>
/// <param name="Event">The channel: listings/add, listings/remove, sales/add or sales/remove.</param>
/// <param name="ItemId">The item.</param>
/// <param name="WorldId">The world.</param>
/// <param name="Listings">The listings added or removed (empty for sales).</param>
public sealed record FeedMessage(string Event, uint ItemId, uint WorldId, IReadOnlyList<MarketListing> Listings);

/// <summary>Builds subscriptions for, and reads messages from, Universalis' WebSocket feed (wss://universalis.app/api/ws).</summary>
public static class UniversalisFeed
{
    /// <summary>The feed's address.</summary>
    public const string Address = "wss://universalis.app/api/ws";

    /// <summary>Builds a subscribe (or unsubscribe) message for one channel filtered to an item.</summary>
    /// <param name="channel">listings/add or listings/remove.</param>
    /// <param name="itemId">The item.</param>
    /// <param name="subscribe">False to unsubscribe.</param>
    /// <returns>The BSON message.</returns>
    public static byte[] Subscription(string channel, uint itemId, bool subscribe = true) =>
        Bson.Write(("event", subscribe ? "subscribe" : "unsubscribe"), ("channel", $"{channel}{{item={itemId}}}"));

    /// <summary>Reads a feed message. Seller, retainer and buyer names are dropped here and never kept.</summary>
    /// <param name="data">The BSON bytes.</param>
    /// <param name="worldName">Maps a world id to its name.</param>
    /// <returns>The message, or null when it isn't a listing message this reader understands.</returns>
    public static FeedMessage? Parse(ReadOnlySpan<byte> data, Func<uint, string?> worldName)
    {
        ArgumentNullException.ThrowIfNull(worldName);
        Dictionary<string, object?> doc;
        try
        {
            doc = Bson.Read(data);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            return null;
        }

        if (doc.GetValueOrDefault("event") is not string name || Whole(doc.GetValueOrDefault("item")) is not { } item || Whole(doc.GetValueOrDefault("world")) is not { } world)
        {
            return null;
        }

        var worldText = worldName((uint)world) ?? string.Empty;
        var listings = new List<MarketListing>();
        if (doc.GetValueOrDefault("listings") is List<object?> array)
        {
            foreach (var entry in array.OfType<Dictionary<string, object?>>())
            {
                if (Whole(entry.GetValueOrDefault("pricePerUnit")) is not { } unit || Whole(entry.GetValueOrDefault("quantity")) is not { } quantity || unit <= 0 || quantity <= 0)
                {
                    continue;
                }

                var reviewed = Whole(entry.GetValueOrDefault("lastReviewTime")) is { } seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : DateTimeOffset.MinValue;
                listings.Add(new MarketListing(
                    worldText,
                    (int)quantity,
                    unit,
                    entry.GetValueOrDefault("hq") is true,
                    Whole(entry.GetValueOrDefault("tax")) ?? 0,
                    reviewed,
                    entry.GetValueOrDefault("listingID") as string ?? string.Empty));
            }
        }

        return new FeedMessage(name, (uint)item, (uint)world, listings);
    }

    private static long? Whole(object? value) => value switch
    {
        int i => i,
        long l => l,
        double d when Math.Abs(d % 1) < 1e-9 => (long)d,
        _ => null,
    };
}
