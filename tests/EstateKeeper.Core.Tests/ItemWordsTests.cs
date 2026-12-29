using EstateKeeper.Core.Asking;

namespace EstateKeeper.Core.Tests;

public class ItemWordsTests
{
    [Theory]
    [InlineData(1, "Manor Fireplace", "one Manor Fireplace")]
    [InlineData(2, "Manor Fireplace", "two Manor Fireplaces")]
    [InlineData(3, "Oak Bench", "three Oak Benches")]
    [InlineData(2, "Glade Bookshelf", "two Glade Bookshelves")]
    [InlineData(2, "Vase of Red Roses", "two Vases of Red Roses")]
    [InlineData(4, "Potted Lily", "four Potted Lilies")]
    [InlineData(2, "Stuffed Donkey", "two Stuffed Donkeys")]
    [InlineData(2, "Garden Steps", "two Garden Steps")]
    [InlineData(2, "Table (Round)", "two Table (Round)")]
    public void ItSaysANumberOfAnItem(int count, string name, string words) => Assert.Equal(words, ItemWords.Some(count, name));

    [Theory]
    [InlineData(5, "Maple Lumber", "lengths of maple lumber", "five lengths of Maple Lumber")]
    [InlineData(1, "Maple Lumber", "length of maple lumber", "one length of Maple Lumber")]
    [InlineData(1, "Manor Fireplace", "manor fireplace", "one Manor Fireplace")]
    [InlineData(2, "Manor Fireplace", "manor fireplaces", "two Manor Fireplaces")]
    [InlineData(2, "Glade Bookshelf", "glade bookshelves", "two Glade Bookshelves")]
    [InlineData(2, "Vase of Red Roses", "vases of red roses", "two Vases of Red Roses")]
    [InlineData(2, "Manor Fireplace", "", "two Manor Fireplaces")]
    public void TheGameKnowsWhatCantBeCountedByItself(int count, string name, string said, string words) => Assert.Equal(words, ItemWords.Some(count, name, said));

    [Fact]
    public void ALargeNumberIsWrittenInFigures() => Assert.Equal("1,200 lengths of Maple Lumber", ItemWords.Some(1200, "Maple Lumber", "lengths of maple lumber", "1,200"));
}
