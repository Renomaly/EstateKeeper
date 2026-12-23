using System.Globalization;
using System.Text.RegularExpressions;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Live;

/// <summary>
/// The Plots search box: "11" finds ward 11 or plot 11, "11 26" or "W11 P26" ward 11 plot 26, and district
/// names ("goblet 5", "lavender") narrow it further. Words it doesn't know match nothing, so a typo shows an empty
/// list instead of every plot.
/// </summary>
public sealed partial class PlotSearch
{
    private static readonly ResidentialDistrict[] AllDistricts = Enum.GetValues<ResidentialDistrict>();

    private readonly int? ward;
    private readonly int? plot;
    private readonly int? either;
    private readonly bool nothing;
    private readonly HashSet<ResidentialDistrict> districts = [];

    private PlotSearch(string text)
    {
        Text = text;
        var spaced = Boundary().Replace(text.ToLowerInvariant(), " ");
        var tokens = spaced.Split([' ', ',', '·', '/', ':', '#', '-', '.', '\t'], StringSplitOptions.RemoveEmptyEntries);
        string? pending = null;
        var bare = new List<int>();
        foreach (var token in tokens)
        {
            if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                switch (pending)
                {
                    case "ward": ward = number; break;
                    case "plot": plot = number; break;
                    default: bare.Add(number); break;
                }

                pending = null;
                continue;
            }

            pending = null;
            switch (token)
            {
                case "w" or "wd" or "ward":
                    pending = "ward";
                    continue;
                case "p" or "pl" or "plot":
                    pending = "plot";
                    continue;
                case "the" or "of":
                    continue;
            }

            var found = token.Length >= 3 ? AllDistricts.Where(d => Words(d).Any(w => w.StartsWith(token, StringComparison.Ordinal))).ToList() : [];
            if (found.Count == 0)
            {
                nothing = true;
                continue;
            }

            // "lavender beds" names one district twice: keep the districts every word agrees on.
            if (districts.Count == 0)
            {
                districts.UnionWith(found);
            }
            else if (districts.Overlaps(found))
            {
                districts.IntersectWith(found);
            }
            else
            {
                districts.UnionWith(found);
            }
        }

        // Bare numbers fill ward then plot. One bare number on its own could be either.
        foreach (var number in bare)
        {
            if (ward is null && plot is null && bare.Count == 1)
            {
                either = number;
            }
            else if (ward is null)
            {
                ward = number;
            }
            else if (plot is null)
            {
                plot = number;
            }
            else
            {
                nothing = true;
            }
        }
    }

    /// <summary>Gets the text the search came from.</summary>
    public string Text { get; }

    /// <summary>Gets a value indicating whether the search is empty and matches every plot.</summary>
    public bool IsEmpty => !nothing && ward is null && plot is null && either is null && districts.Count == 0;

    /// <summary>Reads the search box.</summary>
    public static PlotSearch Parse(string? text) => new((text ?? string.Empty).Trim());

    /// <summary>Says whether a plot matches.</summary>
    public bool Matches(LivePlot live)
    {
        ArgumentNullException.ThrowIfNull(live);
        return Matches(live.District, live.Ward, live.Plot);
    }

    /// <summary>Says whether an address matches, for a watched plot that isn't for sale.</summary>
    public bool Matches(ResidentialDistrict inDistrict, int inWard, int number) =>
        !nothing
        && (ward is not { } w || inWard == w)
        && (plot is not { } p || number == p)
        && (either is not { } e || inWard == e || number == e)
        && (districts.Count == 0 || districts.Contains(inDistrict));

    private static IEnumerable<string> Words(ResidentialDistrict district) =>
        HousingInfo.Name(district).ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w != "the");

    // "w11p26" -> "w 11 p 26": split where letters meet digits.
    [GeneratedRegex(@"(?<=[a-z])(?=\d)|(?<=\d)(?=[a-z])")]
    private static partial Regex Boundary();
}
