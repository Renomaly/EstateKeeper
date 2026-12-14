using System.Buffers.Binary;
using System.Text;
using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class UniversalisFeedTests
{
    // A small BSON writer for test messages, independent of the code under test.
    private static byte[] Encode(IEnumerable<(string Name, object? Value)> fields)
    {
        var body = new List<byte>();
        foreach (var (name, value) in fields)
        {
            void Head(byte type)
            {
                body.Add(type);
                body.AddRange(Encoding.UTF8.GetBytes(name));
                body.Add(0);
            }

            switch (value)
            {
                case string s:
                    Head(0x02);
                    var bytes = Encoding.UTF8.GetBytes(s);
                    body.AddRange(BitConverter.GetBytes(bytes.Length + 1));
                    body.AddRange(bytes);
                    body.Add(0);
                    break;
                case int i:
                    Head(0x10);
                    body.AddRange(BitConverter.GetBytes(i));
                    break;
                case long l:
                    Head(0x12);
                    body.AddRange(BitConverter.GetBytes(l));
                    break;
                case bool b:
                    Head(0x08);
                    body.Add(b ? (byte)1 : (byte)0);
                    break;
                case null:
                    Head(0x0A);
                    break;
                case (string, object?)[] doc:
                    Head(0x03);
                    body.AddRange(Encode(doc));
                    break;
                case object?[] array:
                    Head(0x04);
                    body.AddRange(Encode(array.Select((v, n) => (n.ToString(System.Globalization.CultureInfo.InvariantCulture), v))));
                    break;
            }
        }

        body.Add(0);
        var result = new byte[body.Count + 4];
        BinaryPrimitives.WriteInt32LittleEndian(result, result.Length);
        body.CopyTo(result, 4);
        return result;
    }

    [Fact]
    public void SubscriptionIsAValidBsonDocument()
    {
        var doc = Bson.Read(UniversalisFeed.Subscription("listings/remove", 6542));
        Assert.Equal("subscribe", doc["event"]);
        Assert.Equal("listings/remove{item=6542}", doc["channel"]);
        Assert.Equal("unsubscribe", Bson.Read(UniversalisFeed.Subscription("listings/add", 1, subscribe: false))["event"]);
    }

    [Fact]
    public void ReadsAListingsMessageWithoutKeepingNames()
    {
        var data = Encode(
        [
            ("event", "listings/add"),
            ("item", 6542),
            ("world", 73),
            ("listings", new object?[]
            {
                new (string, object?)[]
                {
                    ("creatorID", null),
                    ("creatorName", string.Empty),
                    ("hq", false),
                    ("lastReviewTime", 1765670400L),
                    ("listingID", "b539"),
                    ("pricePerUnit", 20999),
                    ("quantity", 2),
                    ("retainerName", "xyzzy"),
                    ("tax", 2100),
                    ("total", 41998),
                },
            }),
        ]);

        var message = UniversalisFeed.Parse(data, id => id == 73 ? "Adamantoise" : null);
        Assert.NotNull(message);
        Assert.Equal("listings/add", message.Event);
        Assert.Equal(6542u, message.ItemId);
        var listing = Assert.Single(message.Listings);
        Assert.Equal("Adamantoise", listing.World);
        Assert.Equal(20999, listing.Unit);
        Assert.Equal(2, listing.Quantity);
        Assert.Equal(2100, listing.Tax);
        Assert.Equal("b539", listing.ListingId);
        Assert.DoesNotContain("xyzzy", listing.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void BrokenOrForeignMessagesAreIgnored()
    {
        Assert.Null(UniversalisFeed.Parse([1, 2, 3], _ => null));
        Assert.Null(UniversalisFeed.Parse(Encode([("event", "sales/add")]), _ => null));
    }
}
