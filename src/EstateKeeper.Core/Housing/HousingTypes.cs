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
