using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Live;

/// <summary>Which part of a <see cref="PlotFilter"/> (or the ward search) an active-filter chip stands for.</summary>
public enum FilterChipKind
{
    /// <summary>The ward or plot search text.</summary>
    Search,

    /// <summary>The ticked districts.</summary>
    Districts,

    /// <summary>The ticked sizes.</summary>
    Sizes,

    /// <summary>Personal or Free Company buyers.</summary>
    Buyer,

    /// <summary>The highest price.</summary>
    MaxPrice,

    /// <summary>How many entries a plot has to stay under.</summary>
    FewerThan,

    /// <summary>Plots awaiting confirmation are listed in This cycle and Next cycle too.</summary>
    Unconfirmed,
}

/// <summary>A removable chip on the Plots toolbar: an optional grey label, then the value.</summary>
/// <param name="Kind">What removing it clears.</param>
/// <param name="Label">The grey part before the value, or empty.</param>
/// <param name="Value">The value the player sees.</param>
public sealed record FilterChip(FilterChipKind Kind, string Label, string Value);

/// <summary>
/// The words the Plots toolbar shows for a filter (Renomaly's approved plots-toolbar-concept.png, 2026-12-17):
/// "All districts", "Mist &amp; Shirogane", "3 districts", "Any size", "Medium &amp; Large", "Any buyer", and the active-filter chips.
/// Ticking every option means the same as ticking none, so both read "All districts" or "Any size".
/// </summary>
public static class PlotFilterText
{
    private static readonly int DistrictCount = Enum.GetValues<ResidentialDistrict>().Length;
    private static readonly int SizeCount = Enum.GetValues<PlotSize>().Length;

    /// <summary>Gets a district's name without a leading "The".</summary>
    public static string ShortName(ResidentialDistrict district) =>
        HousingInfo.ShortName(district);

    /// <summary>Gets a value indicating whether the ticked districts actually narrow the list.</summary>
    public static bool NarrowsDistricts(PlotFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var count = filter.Districts.Distinct().Count();
        return count > 0 && count < DistrictCount;
    }

    /// <summary>Gets a value indicating whether the ticked sizes actually narrow the list.</summary>
    public static bool NarrowsSizes(PlotFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var count = filter.Sizes.Distinct().Count();
        return count > 0 && count < SizeCount;
    }

    /// <summary>
    /// Describes the ticked districts: "All districts", one name, two names joined by "&amp;", or "N districts".
    /// With <paramref name="names"/> false, two districts also read "2 districts" (for a narrow dropdown).
    /// </summary>
    public static string Districts(PlotFilter filter, bool names = true)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!NarrowsDistricts(filter))
        {
            return "All districts";
        }

        var chosen = Enum.GetValues<ResidentialDistrict>().Where(filter.Districts.Contains).ToList();
        return chosen.Count switch
        {
            1 => ShortName(chosen[0]),
            2 when names => $"{ShortName(chosen[0])} & {ShortName(chosen[1])}",
            _ => $"{chosen.Count} districts",
        };
    }

    /// <summary>Describes the ticked sizes: "Any size", "Small", "Medium &amp; Large".</summary>
    public static string Sizes(PlotFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!NarrowsSizes(filter))
        {
            return "Any size";
        }

        return string.Join(" & ", Enum.GetValues<PlotSize>().Where(filter.Sizes.Contains));
    }

    /// <summary>Gets the Buyer type dropdown's text for a choice.</summary>
    public static string Buyer(BuyerFilter buyer) => buyer switch
    {
        BuyerFilter.Personal => "Personal",
        BuyerFilter.FreeCompany => "Free Company",
        _ => "Any buyer",
    };

    /// <summary>Describes how many entries a plot has to stay under.</summary>
    public static string FewerThan(int entries) => entries == 1 ? "No entries" : $"Fewer than {entries} entries";

    /// <summary>Gets the chips for everything that narrows the list, in toolbar order. The cycle and sort aren't chips.</summary>
    public static IReadOnlyList<FilterChip> Chips(PlotFilter filter, string? searchText)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var chips = new List<FilterChip>();
        var search = (searchText ?? string.Empty).Trim();
        if (search.Length > 0)
        {
            chips.Add(new FilterChip(FilterChipKind.Search, "Search", search));
        }

        if (NarrowsDistricts(filter))
        {
            chips.Add(new FilterChip(FilterChipKind.Districts, string.Empty, Districts(filter)));
        }

        if (NarrowsSizes(filter))
        {
            chips.Add(new FilterChip(FilterChipKind.Sizes, string.Empty, Sizes(filter)));
        }

        if (filter.Buyer != BuyerFilter.Any)
        {
            chips.Add(new FilterChip(FilterChipKind.Buyer, string.Empty, Buyer(filter.Buyer)));
        }

        if (filter.MaxPrice > 0)
        {
            chips.Add(new FilterChip(FilterChipKind.MaxPrice, "Max price", Gil.Short(filter.MaxPrice)));
        }

        if (filter.FewerThan > 0)
        {
            chips.Add(new FilterChip(FilterChipKind.FewerThan, string.Empty, FewerThan(filter.FewerThan)));
        }

        if (filter.HideUnconfirmed)
        {
            chips.Add(new FilterChip(FilterChipKind.Unconfirmed, string.Empty, "No unconfirmed"));
        }

        return chips;
    }

    /// <summary>Clears what a chip stands for. The search chip is cleared by the caller, which owns the text.</summary>
    public static void Remove(PlotFilter filter, FilterChipKind kind)
    {
        ArgumentNullException.ThrowIfNull(filter);
        switch (kind)
        {
            case FilterChipKind.Districts:
                filter.Districts = [];
                break;
            case FilterChipKind.Sizes:
                filter.Sizes = [];
                break;
            case FilterChipKind.Buyer:
                filter.Buyer = BuyerFilter.Any;
                break;
            case FilterChipKind.MaxPrice:
                filter.MaxPrice = 0;
                break;
            case FilterChipKind.FewerThan:
                filter.FewerThan = 0;
                break;
            case FilterChipKind.Unconfirmed:
                filter.HideUnconfirmed = false;
                break;
        }
    }

    /// <summary>Clears every filter but keeps the lottery cycle and the sort (the toolbar's Clear all).</summary>
    public static void ClearAll(PlotFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var cycle = filter.Cycle;
        filter.Reset();
        filter.Cycle = cycle;
    }
}
