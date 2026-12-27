using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Core.Gardening;

/// <summary>What the player's own records are called on a bed's page, and what the questions about them say.</summary>
/// <param name="names">What the crops are called.</param>
/// <param name="soil">What a soil item is called.</param>
/// <param name="clock">The time now.</param>
public sealed class OwnRecordText(CropNames names, Func<uint, string> soil, GardenClock clock)
{
    /// <summary>Says what a record set right, such as "Soil changed to Potting Soil" or "Harvest: 11 Mimett Gourds, 1 seed".</summary>
    /// <param name="record">The record.</param>
    public string Title(OwnRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var beds = record.Beds.Where(b => !b.Follows).ToList();
        return record.Kind switch
        {
            OwnRecordKind.Watered => beds.Count == 1 ? "Marked as watered" : $"{HeaderWords.Counted(beds.Count, "bed")} marked as watered",
            OwnRecordKind.Emptied => "Marked as empty",
            OwnRecordKind.Planted => $"{HeaderWords.Counted(beds.Count, "bed")} marked as planted",
            OwnRecordKind.Harvested when record.Harvest is { } harvest => $"Harvest: {Gave(harvest.Crop, harvest.Crops, harvest.Seed)}",
            OwnRecordKind.Received when record.Harvest is { } harvest => $"Harvest corrected: {Gave(harvest.Crop, harvest.Crops, harvest.Seed)}",
            _ => beds.Count == 1 ? Changed(beds[0].Was, beds[0].Is, beds[0].Rested) : $"Planting date of {HeaderWords.Counted(beds.Count, "bed")} changed",
        };
    }

    /// <summary>Says when that was: the day of a harvest, and otherwise when the player said so.</summary>
    /// <param name="record">The record.</param>
    public string When(OwnRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return HeaderWords.Capital(clock.Past(record.Harvest?.At ?? record.At));
    }

    /// <summary>Says what a bed gave, such as "11 Mimett Gourds, 1 seed".</summary>
    /// <param name="crop">The crop that grew there.</param>
    /// <param name="crops">How many crops.</param>
    /// <param name="seed">The crop whose seed came out, or 0 for none.</param>
    public string Gave(int crop, int crops, int seed)
    {
        var grew = Crops.Find(crop);
        return $"{crops} {(grew is null ? "crops" : crops == 1 ? names.One(grew) : names.Many(grew))}{(seed == 0 ? string.Empty : ", 1 seed")}";
    }

    /// <summary>Says what saving a harvest changes besides the bed.</summary>
    /// <param name="plan">The plan's name, or null when none has the bed.</param>
    public static string Counts(string? plan) =>
        plan is null ? "Counts towards your own results." : $"Counts towards {plan} and your own results. The plan is recalculated within its limits.";

    private string Changed(Bed was, Bed made, TimeSpan rested)
    {
        if (was.Crop != made.Crop && Crops.Find(made.Crop) is { } crop)
        {
            return $"Crop changed to {names.One(crop)}";
        }

        var day = was.PlantedAt != made.PlantedAt;
        return was.Soil == made.Soil ? made.PlantedAt is { } planted ? $"Planting date changed to {clock.Date(planted - rested)}" : "Planting date removed"
            : day ? "Soil and planting date changed"
            : made.Soil == 0 ? "Soil removed" : $"Soil changed to {soil(made.Soil)}";
    }
}
