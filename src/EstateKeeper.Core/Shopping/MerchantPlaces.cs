using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EstateKeeper.Core.Shopping;

/// <summary>One place in the game's map files where a merchant stands.</summary>
/// <param name="Npc">The merchant's row.</param>
/// <param name="Territory">The town or zone's row.</param>
/// <param name="X">Where, west to east.</param>
/// <param name="Y">Where, in height.</param>
/// <param name="Z">Where, north to south.</param>
public sealed record MerchantSpot(uint Npc, uint Territory, float X, float Y, float Z)
{
    /// <summary>Gets the place.</summary>
    [JsonIgnore]
    public Vector3 At => new(X, Y, Z);
}

/// <summary>
/// Where the merchants stand that only the map files place. EstateKeeper comes with a list of them, and keeps in a small file
/// whoever it had to look for itself. Merchants don't move (Renomaly, 2026-12-31), so an update of the game doesn't make the
/// list useless: only merchants that were never looked for are. Reading the map files at every load, and later once for each
/// version of the game, had the game stand still for 2.5 to 4.5 seconds (DalamudQA on PRs 131 and 205).
/// </summary>
public sealed class MerchantPlaces
{
    /// <summary>The file's name in EstateKeeper's folder.</summary>
    public const string FileName = "merchant-places.json";

    /// <summary>Which way of reading the map files this is. Raise it when other files are read, or other merchants kept.</summary>
    public const int CurrentReading = 1;

    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Gets or sets which way of reading found them.</summary>
    public int Reading { get; set; }

    /// <summary>Gets or sets the versions of the game's files they were read from, for whoever looks into the file.</summary>
    public string Game { get; set; } = string.Empty;

    /// <summary>Gets or sets the merchants that were looked for, whether they were found or not.</summary>
    public List<uint> LookedFor { get; set; } = [];

    /// <summary>Gets or sets the places, in the order they were found: the first one of a merchant is the one that's shown.</summary>
    public List<MerchantSpot> Spots { get; set; } = [];

    /// <summary>
    /// Reads the list EstateKeeper comes with: a copy of the file a test build wrote when it had read all of the map files
    /// (see the note about it in ItemSources).
    /// </summary>
    /// <returns>The list, or null when it can't be read.</returns>
    public static MerchantPlaces? Shipped()
    {
        using var file = typeof(MerchantPlaces).Assembly.GetManifestResourceStream(FileName);
        using var text = file is null ? null : new StreamReader(file);
        return text is null ? null : From(text.ReadToEnd());
    }

    /// <summary>Reads a file that <see cref="Save"/> wrote.</summary>
    /// <param name="path">The file.</param>
    /// <returns>What's in it, or null (no file, a damaged one, or one from another way of reading).</returns>
    public static MerchantPlaces? Load(string path)
    {
        try
        {
            return File.Exists(path) ? From(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Puts two lists together. A merchant whose place both of them have stands where the first one says.</summary>
    /// <param name="first">The one that counts, or null.</param>
    /// <param name="second">The one that adds to it, or null.</param>
    /// <returns>Both.</returns>
    public static MerchantPlaces Together(MerchantPlaces? first, MerchantPlaces? second)
    {
        var (one, two) = (first ?? new MerchantPlaces(), second ?? new MerchantPlaces());
        var placed = one.Spots.Select(s => s.Npc).ToHashSet();
        return new MerchantPlaces
        {
            Reading = CurrentReading,
            LookedFor = [.. one.LookedFor.Union(two.LookedFor)],
            Spots = [.. one.Spots, .. two.Spots.Where(s => !placed.Contains(s.Npc))],
        };
    }

    private static MerchantPlaces? From(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<MerchantPlaces>(text, Options) is { Reading: CurrentReading, LookedFor: not null, Spots.Count: > 0 } saved
                && !saved.Spots.Exists(s => s is null || s.Territory == 0 || !float.IsFinite(s.X + s.Y + s.Z)) ? saved : null;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Writes the file. Nothing is lost when that fails: the map files are read again next time.</summary>
    /// <param name="path">The file.</param>
    /// <param name="game">The versions of the game's files.</param>
    /// <param name="lookedFor">The merchants that were looked for.</param>
    /// <param name="spots">The places, in the order they were found.</param>
    /// <returns>Whether it was written.</returns>
    public static bool Save(string path, string game, IEnumerable<uint> lookedFor, IEnumerable<MerchantSpot> spots)
    {
        var part = path + ".new";
        try
        {
            var file = new MerchantPlaces { Reading = CurrentReading, Game = game, LookedFor = [.. lookedFor.Order()], Spots = [.. spots] };
            if (game.Length == 0 || file.Spots.Count == 0)
            {
                return false;
            }

            File.WriteAllText(part, JsonSerializer.Serialize(file, Options));
            File.Move(part, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
