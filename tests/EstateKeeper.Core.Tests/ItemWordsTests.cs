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
}
