namespace EstateKeeper.Core.Housing;

/// <summary>The five residential districts.</summary>
public enum ResidentialDistrict
{
    /// <summary>Mist, Limsa Lominsa.</summary>
    Mist,

    /// <summary>The Lavender Beds, Gridania.</summary>
    LavenderBeds,

    /// <summary>The Goblet, Ul'dah.</summary>
    Goblet,

    /// <summary>Shirogane, Kugane.</summary>
    Shirogane,

    /// <summary>Empyreum, Ishgard.</summary>
    Empyreum,
}

/// <summary>Plot sizes.</summary>
public enum PlotSize
{
    /// <summary>Small (cottage).</summary>
    Small,

    /// <summary>Medium (house).</summary>
    Medium,

    /// <summary>Large (mansion).</summary>
    Large,
}

/// <summary>Who a plot is bought for.</summary>
public enum BuyerType
{
    /// <summary>A personal house.</summary>
    Personal,

    /// <summary>A Free Company house.</summary>
    FreeCompany,
}

/// <summary>Display names and limits for housing values.</summary>
public static class HousingInfo
{
    /// <summary>Wards per district.</summary>
    public const int Wards = 30;

    /// <summary>Plots per ward, including the subdivision.</summary>
    public const int PlotsPerWard = 60;

    /// <summary>Gets the district's display name.</summary>
    public static string Name(ResidentialDistrict district) => district switch
    {
        ResidentialDistrict.Mist => "Mist",
        ResidentialDistrict.LavenderBeds => "The Lavender Beds",
        ResidentialDistrict.Goblet => "The Goblet",
        ResidentialDistrict.Shirogane => "Shirogane",
        ResidentialDistrict.Empyreum => "Empyreum",
        _ => district.ToString(),
    };

    /// <summary>Gets the district's name without a leading "The", for lists: "Goblet".</summary>
    public static string ShortName(ResidentialDistrict district) => Name(district).Replace("The ", string.Empty, StringComparison.Ordinal);

    /// <summary>Gets a plot's address, the same on every page: "Goblet, Ward 9, Plot 12".</summary>
    public static string Address(ResidentialDistrict district, int ward, int plot) => $"{ShortName(district)}, Ward {ward}, Plot {plot}";

    /// <summary>Gets a plot's address where there's little room: "Goblet, W9 P12".</summary>
    public static string ShortAddress(ResidentialDistrict district, int ward, int plot) => $"{ShortName(district)}, W{ward} P{plot}";

    /// <summary>Gets a plot's address for the smallest rows, with "Lavender" for the longest name: "Lavender, W9 P16".</summary>
    public static string BriefAddress(ResidentialDistrict district, int ward, int plot) =>
        ShortAddress(district, ward, plot).Replace(" Beds", string.Empty, StringComparison.Ordinal);

    /// <summary>Gets a short address without a comma, for the middle of a sentence, such as "Goblet W9 P12".</summary>
    public static string PlainAddress(ResidentialDistrict district, int ward, int plot) => $"{ShortName(district)} W{ward} P{plot}";

    /// <summary>Gets the buyer type's display name.</summary>
    public static string Name(BuyerType buyer) => buyer == BuyerType.FreeCompany ? "Free Company" : "Personal";

    /// <summary>Gets the lowest listed price for a plot size, used to prefill a deposit.</summary>
    public static long TypicalPrice(PlotSize size) => size switch
    {
        PlotSize.Small => 3_000_000,
        PlotSize.Medium => 16_000_000,
        PlotSize.Large => 40_000_000,
        _ => 0,
    };
}
