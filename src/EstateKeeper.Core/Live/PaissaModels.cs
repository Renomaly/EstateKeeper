using System.Text.Json;
using System.Text.Json.Serialization;

namespace EstateKeeper.Core.Live;

/// <summary>PaissaDB's <c>WorldDetail</c>: one world's districts and open plots.</summary>
public sealed class PaissaWorld
{
    /// <summary>Gets or sets the world id.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the world name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the districts.</summary>
    public List<PaissaDistrict> Districts { get; set; } = [];
}

/// <summary>PaissaDB's <c>DistrictDetail</c>.</summary>
public sealed class PaissaDistrict
{
    /// <summary>Gets or sets the district id.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the district name, such as "The Lavender Beds".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the open plots.</summary>
    public List<PaissaPlot> OpenPlots { get; set; } = [];
}

/// <summary>PaissaDB's <c>OpenPlotDetail</c>. Ward and plot numbers are 0-indexed.</summary>
public sealed class PaissaPlot
{
    /// <summary>Gets or sets the 0-indexed ward.</summary>
    /// <summary>Gets or sets the world id (websocket events only; world responses give it once for all plots).</summary>
    public int WorldId { get; set; }

    /// <summary>Gets or sets the district id (websocket events only).</summary>
    public int DistrictId { get; set; }

    public int WardNumber { get; set; }

    /// <summary>Gets or sets the 0-indexed plot.</summary>
    public int PlotNumber { get; set; }

    /// <summary>Gets or sets the size: 0 small, 1 medium, 2 large.</summary>
    public int Size { get; set; }

    /// <summary>Gets or sets the price in gil.</summary>
    public long Price { get; set; }

    /// <summary>Gets or sets when PaissaDB last saw the plot (UNIX seconds).</summary>
    public double LastUpdatedTime { get; set; }

    /// <summary>Gets or sets when PaissaDB first saw the plot open (UNIX seconds).</summary>
    public double FirstSeenTime { get; set; }

    /// <summary>Gets or sets the purchase system bit flags: 1 lottery, 2 free company, 4 individual.</summary>
    public int PurchaseSystem { get; set; }

    /// <summary>Gets or sets the lottery entry count, or null if unknown or first come, first served.</summary>
    public int? LottoEntries { get; set; }

    /// <summary>Gets or sets the lottery phase: 1 entry, 2 results, 3 unavailable until next entry phase.</summary>
    public int? LottoPhase { get; set; }

    /// <summary>Gets or sets when the lottery phase ends (UNIX seconds).</summary>
    public long? LottoPhaseUntil { get; set; }
}

/// <summary>Reads PaissaDB's snake_case JSON.</summary>
public static class PaissaJson
{
    /// <summary>Gets the serializer options for PaissaDB responses.</summary>
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    /// <summary>Parses a websocket message: its type ("plot_open", "plot_update", "plot_sold", "ping") and plot, if any.</summary>
    public static (string Type, PaissaPlot? Plot) ParseMessage(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            // Valid JSON that isn't a message ("[]", "42", "null"): nothing to read, and no exception for the caller.
            return (string.Empty, null);
        }

        var type = root.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? string.Empty : string.Empty;
        var plot = root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object ? data.Deserialize<PaissaPlot>(Options) : null;
        return (type, plot);
    }

    /// <summary>Parses a <c>GET /worlds/{id}</c> response.</summary>
    public static PaissaWorld ParseWorld(string json) =>
        JsonSerializer.Deserialize<PaissaWorld>(json, Options) ?? throw new JsonException("Empty world response.");
}
