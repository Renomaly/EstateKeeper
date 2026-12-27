using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Tests;

public class BedWordsTests
{
    private const string Key = "TEXT_CMNDEFHOUSINGGARDENINGPLANT_00151_";

    // The game's own words, which begin on the line below the crop's name.
    private static readonly BedWords Words = new(
        [
            ("There is nothing in this bed.", BedLook.Empty),
            ("\nThis crop is doing well.", BedLook.Well),
            ("\nThis crop has seen better days...", BedLook.Wilting),
            ("\nThis crop is ready to be harvested.", BedLook.Ready),
            ("\nThis crop is beyond hope.", BedLook.Dead),
        ],
        c => c == Onion ? ["Thavnairian Onion", "Thavnairian onions"] : c == Paprika ? ["Paprika", "paprikas"] : c == Prince ? ["Onion Prince"] : []);

    private static Crop Paprika => Crops.Find(1)!;

    private static Crop Onion => Crops.Find(50)!;

    private static Crop Prince => Crops.Find(70)!;

    [Theory]
    [InlineData("TALK_NONE", BedLook.Empty)]
    [InlineData("TALK_VIGOROUS", BedLook.Well)]
    [InlineData("TALK_FLOWER_DEPRESSED", BedLook.Wilting)]
    [InlineData("TALK_RIPE", BedLook.Ready)]
    [InlineData("TALK_DEAD", BedLook.Dead)]
    [InlineData("FLOWERED", BedLook.Ready)]
    public void The_games_texts_are_known_by_their_keys(string key, BedLook look) => Assert.Equal(look, BedWords.LookOf(Key + key));

    [Theory]
    [InlineData("CARE")]
    [InlineData("ASK_DISPOSE")]
    [InlineData("FLOWER_PREDICT")]
    [InlineData("END_EVENT")]
    public void The_menus_other_texts_say_nothing_about_the_crop(string key) => Assert.Null(BedWords.LookOf(Key + key));

    [Fact]
    public void A_bed_names_its_crop_and_how_it_does()
    {
        Assert.Equal((BedLook.Well, Paprika), Words.Read("Paprika\nThis crop is doing well."));
        Assert.Equal((BedLook.Wilting, Onion), Words.Read("Thavnairian Onions\r\nThis crop has seen better days..."));
        Assert.Equal((BedLook.Ready, Prince), Words.Read("onion prince This crop is ready\nto be harvested. Harvest Crop Quit"));
    }

    [Fact]
    public void A_crop_without_a_known_name_still_says_how_it_does() => Assert.Equal((BedLook.Dead, null), Words.Read("Something\nThis crop is beyond hope."));

    [Fact]
    public void An_empty_bed_has_no_crop() => Assert.Equal((BedLook.Empty, null), Words.Read("There is nothing in this bed.\nPlant Seeds\nPaprika"));

    [Fact]
    public void Anything_else_is_not_about_a_bed()
    {
        Assert.Null(Words.Read("Paprika? Certainly, that will be 3 gil."));
        Assert.Null(Words.Read(string.Empty));
    }
}
