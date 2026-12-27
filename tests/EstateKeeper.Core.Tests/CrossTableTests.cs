using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Which crops give which, and which patches are free for them.</summary>
public class CrossTableTests
{
    private const int Cabbage = 9, Apple = 17, Kukuru = 36, Mimett = 46, Krakka = 49, Onion = 50, Fig = 65;

    private static readonly DateTimeOffset Now = new(2026, 12, 28, 11, 0, 0, TimeSpan.FromHours(11));

    [Fact]
    public void ReadsATable()
    {
        var table = CrossTable.Read(new StringReader("# Made up\n46: 9+49 49+9\n\n36: 17+65 49+9\n"));
        Assert.Equal([Kukuru, Mimett], table.Crossed);
        var pair = Assert.Single(table.For(Mimett));
        Assert.Equal((Cabbage, Krakka), (pair.One, pair.Other));
        Assert.Equal([Kukuru, Mimett], pair.Gives);
        Assert.Empty(table.For(Onion));
        Assert.Throws<FormatException>(() => CrossTable.Read(new StringReader("46")));
        Assert.Throws<FormatException>(() => CrossTable.Read(new StringReader("46: 9")));
        Assert.Throws<FormatException>(() => CrossTable.Read(new StringReader("46: 9+999")));
    }

    [Fact]
    public void KnowsTheCrossesPlayersFoundOut()
    {
        var known = CrossTable.Known;
        Assert.Equal(49, known.Crossed.Count());
        Assert.Contains(known.For(Mimett), p => (p.One, p.Other) == (Cabbage, Krakka));
        Assert.Contains(known.For(Kukuru), p => (p.One, p.Other) == (Apple, Fig));
        Assert.Equal([37, Onion], known.For(Onion).Single(p => (p.One, p.Other) == (Kukuru, Mimett)).Gives);

        // Their own example: Broombush and Curiel Root give Shroud Tea or Thavnairian Onion. Curiel Root and Mimett Gourd,
        // which another list has as parents of the onion, give nothing they know of.
        Assert.Equal([39, Onion], known.For(Onion).Single(p => (p.One, p.Other) == (43, 44)).Gives);
        Assert.DoesNotContain(known.Crossed.SelectMany(known.For), p => (p.One, p.Other) == (44, Mimett));

        // Pots don't cross, and no pair gives more than two crops.
        Assert.All(known.Crossed.SelectMany(known.For), p =>
        {
            Assert.InRange(p.Gives.Count, 1, 2);
            Assert.All([p.One, p.Other, .. p.Gives], c => Assert.False(Crops.Find(c)!.PotOnly));
        });
    }

    /// <summary>Who found the crosses out has to go with them.</summary>
    [Fact]
    public void TheCrossesSayWhoTheyAreFrom()
    {
        using var text = new StreamReader(typeof(CrossTable).Assembly.GetManifestResourceStream("Crosses.txt")!);
        var above = string.Join('\n', text.ReadToEnd().Split('\n').TakeWhile(l => l.StartsWith('#')));
        Assert.Contains("https://www.ffxivgardening.com", above, StringComparison.Ordinal);
        Assert.Contains("used with their permission", above, StringComparison.Ordinal);
    }

    [Fact]
    public void KnowsWhenAPatchIsFree()
    {
        var home = new Estate { Nickname = "Amberdome" };
        Assert.Empty(CrossPatch.Of([home], Now));
        home.Garden = new Garden();
        var deluxe = home.Garden.Planter(PlanterKind.Deluxe, 1);
        home.Garden.Planter(PlanterKind.Flowerpot, 1).Beds[0].Plant(Crops.Find(79)!, 0, Now);
        deluxe.Beds[0].Plant(Crops.Find(Krakka)!, 0, Now.AddDays(-1));
        deluxe.Beds[1].Plant(Crops.Find(Cabbage)!, 0, Now.AddDays(-1));
        deluxe.Beds[2].Clear(Now);
        Assert.Equal([new CrossPatch(home, PlanterKind.Deluxe, 1, Now.AddDays(4))], CrossPatch.Of([home], Now));
        Assert.Equal([new CrossPatch(home, PlanterKind.Deluxe)], CrossPatch.Of([home], Now.AddDays(5)));
    }
}
