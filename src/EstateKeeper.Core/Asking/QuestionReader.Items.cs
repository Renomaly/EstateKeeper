using System.Globalization;
using System.Text.RegularExpressions;

namespace EstateKeeper.Core.Asking;

/// <content>
/// Questions that hold an item's whole name, as his own rows and buttons ask them. Many names have a word in them that means
/// something else: "Chocobo Mansion Walls" was taken for a question about the rest of the game (DalamudQA, 2027-01-02), and a
/// painting for a plant.
/// </content>
public sealed partial class QuestionReader
{
    private Asked? AboutItem(string text)
    {
        foreach (var (ask, topic) in ((Regex, AskTopic)[])[(ItemPrice(), AskTopic.Price), (ItemOwned(), AskTopic.Owned), (ItemSold(), AskTopic.FromMerchant), (ItemListed(), AskTopic.AddToList)])
        {
            if (ask.Match(text) is not { Success: true } match)
            {
                continue;
            }

            // With "a" in front of it that can be part of the name: "A Knight to Remember".
            var (name, whole) = (match.Groups["x"].Value, match.Groups["a"].Value + match.Groups["x"].Value);
            if ((names.IsItem(name) ? name : names.IsItem(whole) ? whole : null) is { } item && !OfGarden(item))
            {
                return new(topic, text.Trim())
                {
                    Rest = item,
                    Count = int.TryParse(match.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count : null,
                };
            }
        }

        return null;
    }

    // Crops, seeds and what a garden needs have answers of their own.
    private bool OfGarden(string item) => GardenThing().IsMatch(item) || names.Crops.Any(c => c.Name.Equals(item, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"\b(?:seeds?|\w*soil|garden patch|flowerpots?|fishmeal)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GardenThing();

    [GeneratedRegex(@"^\s*how much (?:is|are) (?<a>(?:an?|the) )?(?<x>\S.*?)[\s?]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ItemPrice();

    [GeneratedRegex(@"^\s*do i (?:have|own) (?<a>(?:an?|the|any) )?(?<x>\S.*?)[\s?]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ItemOwned();

    [GeneratedRegex(@"^\s*does (?:a|any) merchant sell (?<a>(?:an?|the) )?(?<x>\S.*?)[\s?]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ItemSold();

    [GeneratedRegex(@"^\s*add (?:(?<n>\d{1,6}) |(?<a>(?:an?|the) ))?(?<x>\S.*?) to my shopping list[\s.!]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ItemListed();
}
