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
/// Where the merchants stand that only the map files place, kept in a small file until the game is updated. Reading the map
/// files made .NET clean its memory up seven times, and the game stood still for about 2.5 seconds at every load (DalamudQA on
/// PR 131). EstateKeeper comes with such a file for the game's version it was released for, so a new install doesn't read them
/// either (DalamudQA on PR 205: 4.5 seconds).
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

    /// <summary>Gets or sets the versions of the game's files they were read from.</summary>
    public string Game { get; set; } = string.Empty;

    /// <summary>Gets or sets the merchants that were looked for, whether they were found or not.</summary>
    public List<uint> LookedFor { get; set; } = [];

    /// <summary>Gets or sets the places, in the order they were found: the first one of a merchant is the one that's shown.</summary>
    public List<MerchantSpot> Spots { get; set; } = [];

    /// <summary>
    /// Reads the file EstateKeeper comes with: a copy of the one a test build wrote. After an update of the game, replace it
    /// with a new one.
    /// </summary>
    /// <param name="game">The versions of the game's files now.</param>
    /// <param name="wanted">The merchants to place.</param>
    /// <returns>Their places, or null when it's for another version of the game.</returns>
    public static IReadOnlyList<MerchantSpot>? Shipped(string game, IReadOnlySet<uint> wanted)
    {
        using var file = typeof(MerchantPlaces).Assembly.GetManifestResourceStream(FileName);
        using var text = file is null ? null : new StreamReader(file);
        return text is null ? null : From(text.ReadToEnd(), game, wanted);
    }

    /// <summary>Reads the file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="game">The versions of the game's files now.</param>
    /// <param name="wanted">The merchants to place.</param>
    /// <returns>Their places, or null when the map files have to be read (no file, a damaged one, or one for something else).</returns>
    public static IReadOnlyList<MerchantSpot>? Load(string path, string game, IReadOnlySet<uint> wanted)
    {
        try
        {
            return File.Exists(path) ? From(File.ReadAllText(path), game, wanted) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static List<MerchantSpot>? From(string text, string game, IReadOnlySet<uint> wanted)
    {
        try
        {
            if (game.Length == 0 || JsonSerializer.Deserialize<MerchantPlaces>(text, Options) is not { } saved
                || saved.Reading != CurrentReading || saved.Game != game || saved.LookedFor is null || saved.Spots is not { Count: > 0 }
                || !wanted.IsSubsetOf(saved.LookedFor) || saved.Spots.Exists(s => s is null || s.Territory == 0 || !float.IsFinite(s.X + s.Y + s.Z)))
            {
                return null;
            }

            return [.. saved.Spots.Where(s => wanted.Contains(s.Npc))];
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
