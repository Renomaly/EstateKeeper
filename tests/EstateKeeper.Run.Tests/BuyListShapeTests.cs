using EstateKeeper.Windows;
using Xunit;

namespace EstateKeeper.Run.Tests;

/// <summary>The columns of Shopping's list, when a total is named after a currency.</summary>
public class BuyListShapeTests
{
    public BuyListShapeTests() => Theme.Settings ??= new Configuration();

    [Theory]
    [InlineData(620f)]
    [InlineData(760f)]
    [InlineData(900f)]
    [InlineData(1200f)]
    public void A_wider_total_takes_its_room_from_the_other_columns(float width)
    {
        foreach (var total in new[] { MainWindow.BuyShape.UsualTotal, 125f, 172f })
        {
            var shape = MainWindow.BuyShape.For(width, false, 110, total, false);

            // The last thing before the total, whichever columns fit.
            var before = shape.AtHome ?? shape.Each ?? shape.PlaceEnd;
            Assert.Equal(total, shape.Total);
            Assert.True(before <= width - total - 12);
            Assert.True(shape.PlaceEnd <= (shape.Each ?? before));
            Assert.True(shape.Name < shape.NameEnd && shape.NameEnd < shape.Amount && shape.Amount < shape.Place);
        }
    }

    [Fact]
    public void A_small_window_ends_the_name_before_the_total() =>
        Assert.Equal(460f - 150, MainWindow.BuyShape.For(460, true, 0, 150, false).NameEnd);
}
