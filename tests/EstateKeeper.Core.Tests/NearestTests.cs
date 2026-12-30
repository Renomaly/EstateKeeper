using EstateKeeper.Core.Asking;

namespace EstateKeeper.Core.Tests;

/// <summary>What Caretaker finds when a question isn't in the words of a title.</summary>
public class NearestTests
{
    private static readonly (string Name, string About)[] Settings =
    [
        ("Play a sound", "Notifications Homes visitor arrives leaves doorbell"),
        ("Sound", "Notifications Delivery hear notification muted"),
        ("Quiet hours", "Notifications Delivery night sleep do not disturb mute silence"),
        ("Notifications", "What EstateKeeper tells you about, and how"),
        ("Garden button", "Gardening garden game screen disable always visible estate floating"),
        ("Background", "Appearance window transparency opacity alpha see through"),
        ("Pay up to", "Shopping Purchasing price tolerance cap over planned tax"),
    ];

    [Theory]
    [InlineData("the sounds", "Sound")]
    [InlineData("notifications", "Notifications")]
    [InlineData("the garden button", "Garden button")]
    [InlineData("quiet hours", "Quiet hours")]
    [InlineData("be quiet at night", "Quiet hours")]
    [InlineData("the window is see through", "Background")]
    [InlineData("the price tolerance", "Pay up to")]
    public void TheNearestTitleComesFirst(string question, string name) =>
        Assert.Equal(name, Nearest.Of(question, Settings, s => s.Name, s => s.About)[0].Item.Name);

    [Theory]
    [InlineData("")]
    [InlineData("the a of")]
    [InlineData("aquarium")]
    public void NothingInCommonFindsNothing(string question) => Assert.Empty(Nearest.Of(question, Settings, s => s.Name, s => s.About));

    [Theory]
    [InlineData("where can I buy fish meal", "where do i get fish meal", 0.6, 1)]
    [InlineData("how do I plant seeds", "how do i plant seeds", 1, 1)]
    [InlineData("how do I plant seeds", "when does the lottery end", 0, 0.2)]
    public void LikenessGoesFromNothingToTheSame(string one, string other, double least, double most) => Assert.InRange(Nearest.Alike(one, other), least, most);
}
