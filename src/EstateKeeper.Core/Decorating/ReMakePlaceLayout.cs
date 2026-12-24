using System.Text.Json;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Decorating;

/// <summary>The kinds of home a layout is made for.</summary>
public enum LayoutHome
{
    /// <summary>A small house.</summary>
    Small,

    /// <summary>A medium house.</summary>
    Medium,

    /// <summary>A large house.</summary>
    Large,

    /// <summary>An apartment or a private chamber.</summary>
    Apartment,
}

/// <summary>A floor of a house, from the bottom up.</summary>
public enum HouseFloor
{
    /// <summary>The basement.</summary>
    Basement,

    /// <summary>The ground floor, and the only one of an apartment.</summary>
    Ground,

    /// <summary>The upper floor of a medium or large house.</summary>
    Upper,
}

/// <summary>How many pieces of a furnishing a layout puts on one floor.</summary>
public sealed class FloorPieces
{
    /// <summary>Gets or sets the floor.</summary>
    public HouseFloor Floor { get; set; }

    /// <summary>Gets or sets how many pieces.</summary>
    public int Count { get; set; }
}

/// <summary>Where a layout puts one piece.</summary>
/// <param name="ItemId">The piece's item id, or 0 when the file only names it.</param>
/// <param name="Outdoor">Whether it goes in the yard.</param>
/// <param name="Floor">The floor it's on, or null in the yard.</param>
/// <param name="X">How far east it is from the middle, in yalms.</param>
/// <param name="Y">How far south it is from the middle, in yalms.</param>
public readonly record struct LayoutSpot(uint ItemId, bool Outdoor, HouseFloor? Floor, float X, float Y);

/// <summary>A layout as a plan of the home: what goes where.</summary>
/// <param name="Home">What kind of home it's for, or null when the file doesn't say.</param>
/// <param name="Spots">Where each piece goes. Pieces the file has no place for aren't among them.</param>
public sealed record LayoutPlan(LayoutHome? Home, IReadOnlyList<LayoutSpot> Spots)
{
    /// <summary>Gets the floor at a height inside, such as the one the player stands on.</summary>
    /// <param name="height">The height, in yalms.</param>
    /// <returns>The floor.</returns>
    public HouseFloor FloorAt(float height) => ReMakePlaceLayout.FloorOf(height, Home);

    /// <summary>Gets how many pieces of a furnishing go on each floor, from the top down, or null when the plan has none indoors.</summary>
    /// <param name="itemId">The furnishing's item id.</param>
    /// <returns>The floors that have some.</returns>
    public List<FloorPieces>? FloorsOf(uint itemId) =>
        Spots.Where(s => s.ItemId == itemId && s.Floor is not null)
            .GroupBy(s => s.Floor!.Value)
            .OrderByDescending(g => g.Key)
            .Select(g => new FloorPieces { Floor = g.Key, Count = g.Count() })
            .ToList() is { Count: > 0 } floors ? floors : null;

    /// <summary>Writes down on a project what the plan says about it: the kind of home it's for, and on which floors its furnishings go.</summary>
    /// <param name="project">The project.</param>
    /// <param name="wishlist">Every wishlist line; the project's are changed.</param>
    /// <returns>Whether anything was new.</returns>
    public bool NoteOn(DecorProject project, IEnumerable<WishlistItem> wishlist)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(wishlist);
        var isNew = project.MadeFor != Home;
        project.MadeFor = Home;
        foreach (var line in wishlist.Where(w => w.ProjectId == project.Id))
        {
            var floors = FloorsOf(line.ItemId);
            isNew |= !(line.Floors ?? []).Select(f => (f.Floor, f.Count)).SequenceEqual((floors ?? []).Select(f => (f.Floor, f.Count)));
            line.Floors = floors;
        }

        return isNew;
    }
}

/// <summary>One furnishing a layout uses, with how many.</summary>
/// <param name="ItemId">The game item id, or 0 when the file only names it.</param>
/// <param name="Name">The name in the file.</param>
/// <param name="Outdoor">Whether it goes in the yard.</param>
/// <param name="Count">How many the layout uses.</param>
/// <param name="Fixture">Whether it came from a fixture list (roof, walls, windows, doors…).</param>
public sealed record LayoutItem(uint ItemId, string Name, bool Outdoor, int Count, bool Fixture = false);

/// <summary>A dye colour a layout uses, with how many pieces are dyed it (one dye each).</summary>
/// <param name="Rgb">The colour as 0xRRGGBB, matching the game's Stain colour.</param>
/// <param name="Count">How many pieces use it.</param>
public sealed record LayoutDye(uint Rgb, int Count);

/// <summary>Pieces of one furnishing that a layout dyes one colour.</summary>
/// <param name="ItemId">The furnishing's item id.</param>
/// <param name="Rgb">The colour as 0xRRGGBB.</param>
/// <param name="Count">How many pieces of it use that colour.</param>
public sealed record LayoutDyedPiece(uint ItemId, uint Rgb, int Count);

/// <summary>
/// Reads a Re:MakePlace layout file (JSON) into a shopping list. Furniture lists (indoor and outdoor) and
/// items attached to other furniture are counted; exterior fixtures (roof, walls, windows…) only when asked.
/// Interior fixtures (room walls, floors, lights) are always left out: designs often list ones the layout doesn't need
/// (Renomaly, 2026-12-22). A wall on a partition is part of that partition, so it stays.
/// Unknown or missing fields are skipped rather than failing, since the format grows between versions.
/// </summary>
public static class ReMakePlaceLayout
{
    /// <summary>Parses a layout.</summary>
    /// <param name="json">The file's text.</param>
    /// <param name="includeFixtures">Whether to count the exterior's fixtures too.</param>
    /// <returns>Each furnishing once, with its count, most used first.</returns>
    /// <exception cref="FormatException">The text isn't a Re:MakePlace layout.</exception>
    public static IReadOnlyList<LayoutItem> Parse(string json, bool includeFixtures = false)
    {
        using (var doc = Open(json))
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("This file isn't a Re:MakePlace layout.");
            }

            var counts = new Dictionary<(uint Id, string Name, bool Outdoor), int>();
            var fixtures = new HashSet<(uint Id, string Name, bool Outdoor)>();
            var foundList = false;
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                var name = property.Name;
                var isFurniture = name.Contains("Furniture", StringComparison.OrdinalIgnoreCase);
                var isFixture = name.Contains("Fixture", StringComparison.OrdinalIgnoreCase);
                if (property.Value.ValueKind != JsonValueKind.Array || (!isFurniture && !(includeFixtures && isFixture && IsOutdoor(name))))
                {
                    continue;
                }

                foundList |= isFurniture;
                var outdoor = IsOutdoor(name);
                foreach (var entry in property.Value.EnumerateArray())
                {
                    if (isFixture && !isFurniture)
                    {
                        AddFixture(entry, outdoor, counts, fixtures);
                    }
                    else
                    {
                        Add(entry, outdoor, counts);
                    }
                }
            }

            if (!foundList)
            {
                throw new FormatException("This file has no furniture list, so it doesn't look like a Re:MakePlace layout.");
            }

            // Where the same name appears with and without an id, fold the nameless-id count into the id'd one.
            var merged = new Dictionary<(uint Id, string Name, bool Outdoor), int>();
            foreach (var ((id, itemName, outdoor), n) in counts)
            {
                var key = (id, itemName, outdoor);
                if (id == 0 && counts.Keys.FirstOrDefault(k => k.Id != 0 && k.Outdoor == outdoor && string.Equals(k.Name, itemName, StringComparison.OrdinalIgnoreCase)) is { Id: not 0 } withId)
                {
                    key = withId;
                }

                merged[key] = merged.GetValueOrDefault(key) + n;
            }

            return merged
                .Select(kv => new LayoutItem(kv.Key.Id, kv.Key.Name, kv.Key.Outdoor, kv.Value, fixtures.Contains(kv.Key)))
                .OrderByDescending(i => i.Count)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    /// <summary>
    /// Gets the fixtures a file has that <see cref="Parse"/> leaves out, so that a project from before they were left out can
    /// say why they go.
    /// </summary>
    /// <param name="json">The file's text.</param>
    /// <param name="includeFixtures">Whether the exterior's are counted.</param>
    /// <returns>Each fixture once.</returns>
    /// <exception cref="FormatException">The text isn't valid JSON.</exception>
    public static IReadOnlyList<LayoutItem> LeftFixtures(string json, bool includeFixtures = false)
    {
        using var doc = Open(json);
        var counts = new Dictionary<(uint Id, string Name, bool Outdoor), int>();
        foreach (var list in doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.EnumerateObject() : default)
        {
            var outdoor = IsOutdoor(list.Name);
            if (list.Value.ValueKind != JsonValueKind.Array || !list.Name.Contains("Fixture", StringComparison.OrdinalIgnoreCase)
                || list.Name.Contains("Furniture", StringComparison.OrdinalIgnoreCase) || (outdoor && includeFixtures))
            {
                continue;
            }

            foreach (var entry in list.Value.EnumerateArray())
            {
                AddFixture(entry, outdoor, counts, []);
            }
        }

        return [.. counts.Select(c => new LayoutItem(c.Key.Id, c.Key.Name, c.Key.Outdoor, c.Value, Fixture: true))];
    }

    /// <summary>
    /// Counts the dyes a layout uses. Each dyed piece has <c>"properties": { "color": "RRGGBBAA" }</c> (Re:MakePlace file
    /// from Renomaly, 2026-12-14) and takes one dye. Undyed pieces have no colour or an empty one.
    /// </summary>
    /// <param name="json">The file's text.</param>
    /// <param name="side">Which side's furniture to count.</param>
    /// <returns>Each colour once, with how many pieces use it, most used first.</returns>
    /// <exception cref="FormatException">The text isn't valid JSON.</exception>
    public static IReadOnlyList<LayoutDye> Dyes(string json, LayoutSide side = LayoutSide.Both) =>
        DyedPieces(json, side).GroupBy(p => p.Rgb).Select(g => new LayoutDye(g.Key, g.Sum(p => p.Count)))
            .OrderByDescending(d => d.Count).ThenBy(d => d.Rgb).ToList();

    /// <summary>
    /// Gets which furnishings a layout dyes and in which colour, so pieces the player owns already dyed that colour
    /// need no dye (Renomaly, 2026-12-21). Pieces without an item id count under item 0.
    /// </summary>
    /// <param name="json">The file's text.</param>
    /// <param name="side">Which side's furniture to count.</param>
    /// <returns>Each furnishing and colour once, with how many pieces use it.</returns>
    /// <exception cref="FormatException">The text isn't valid JSON.</exception>
    public static IReadOnlyList<LayoutDyedPiece> DyedPieces(string json, LayoutSide side = LayoutSide.Both)
    {
        using (var doc = Open(json))
        {
            var counts = new Dictionary<(uint ItemId, uint Rgb), int>();
            foreach (var (piece, _, _) in Furniture(doc.RootElement, side))
            {
                if (piece.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object
                    && properties.TryGetProperty("color", out var color) && color.ValueKind == JsonValueKind.String
                    && Colour(color.GetString()) is { } rgb)
                {
                    var key = (ItemIdOf(piece), rgb);
                    counts[key] = counts.GetValueOrDefault(key) + 1;
                }
            }

            return counts.Select(kv => new LayoutDyedPiece(kv.Key.ItemId, kv.Key.Rgb, kv.Value))
                .OrderBy(p => p.ItemId).ThenBy(p => p.Rgb).ToList();
        }
    }

    /// <summary>
    /// Reads where a layout puts its pieces. Each has <c>"transform": { "location": [ east, south, up ] }</c>, in yalms times the
    /// file's <c>interiorScale</c> or <c>exteriorScale</c>: Re:MakePlace writes 1, and MakePlace itself writes 100. The floors
    /// are seven yalms apart, and only medium and large houses have one above the ground floor.
    /// </summary>
    /// <param name="json">The file's text.</param>
    /// <param name="side">Which side's furniture to read.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="FormatException">The text isn't valid JSON.</exception>
    public static LayoutPlan Plan(string json, LayoutSide side = LayoutSide.Both)
    {
        using (var doc = Open(json))
        {
            var root = doc.RootElement;
            LayoutHome? home = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("houseSize", out var size) && size.ValueKind == JsonValueKind.String
                && Enum.TryParse<LayoutHome>(size.GetString(), true, out var known) && Enum.IsDefined(known) ? known : null;
            var spots = new List<LayoutSpot>();
            foreach (var (piece, outdoor, at) in Furniture(root, side))
            {
                if (at is { } place)
                {
                    var scale = ScaleOf(root, outdoor);
                    spots.Add(new LayoutSpot(ItemIdOf(piece), outdoor, outdoor ? null : FloorOf(place.Up / scale, home), place.East / scale, place.South / scale));
                }
            }

            return new LayoutPlan(home, spots);
        }
    }

    internal static HouseFloor FloorOf(float height, LayoutHome? home) =>
        home == LayoutHome.Apartment ? HouseFloor.Ground
        : height < -0.01f ? HouseFloor.Basement
        : height > 6.99f && home is LayoutHome.Medium or LayoutHome.Large ? HouseFloor.Upper
        : HouseFloor.Ground;

    private static float ScaleOf(JsonElement root, bool outdoor) =>
        root.TryGetProperty(outdoor ? "exteriorScale" : "interiorScale", out var scale) && scale.ValueKind == JsonValueKind.Number && scale.GetSingle() is > 0 and var by ? by : 1;

    private static JsonDocument Open(string json)
    {
        try
        {
            return JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException e)
        {
            throw new FormatException("This file isn't a Re:MakePlace layout (it isn't valid JSON).", e);
        }
    }

    // Every piece in a layout's furniture lists, with where it stands.
    private static IEnumerable<(JsonElement Piece, bool Outdoor, (float East, float South, float Up)? At)> Furniture(JsonElement root, LayoutSide side)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        foreach (var list in root.EnumerateObject())
        {
            var outdoor = IsOutdoor(list.Name);
            if (list.Value.ValueKind != JsonValueKind.Array || !list.Name.Contains("Furniture", StringComparison.OrdinalIgnoreCase) || !side.Includes(outdoor))
            {
                continue;
            }

            foreach (var (piece, at) in list.Value.EnumerateArray().SelectMany(e => PiecesOf(e, null, 0)))
            {
                yield return (piece, outdoor, at);
            }
        }
    }

    /// <summary>
    /// Gets a piece and everything it carries: a picture frame's painting, <c>"properties": { "material": { "name", "itemId" } }</c>
    /// (Re:MakePlace file from Renomaly, 2026-12-14), and what's set on top of it or hung from it. What has no place of its
    /// own is where the piece that carries it is.
    /// </summary>
    private static IEnumerable<(JsonElement Piece, (float East, float South, float Up)? At)> PiecesOf(JsonElement entry, (float East, float South, float Up)? holder, int depth)
    {
        if (entry.ValueKind != JsonValueKind.Object || depth > 8)
        {
            yield break;
        }

        var at = PlaceOf(entry) ?? holder;
        yield return (entry, at);
        if (entry.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object
            && properties.TryGetProperty("material", out var material) && material.ValueKind == JsonValueKind.Object)
        {
            foreach (var carried in PiecesOf(material, at, depth + 1))
            {
                yield return carried;
            }
        }

        foreach (var field in entry.EnumerateObject())
        {
            if (field.Value.ValueKind == JsonValueKind.Array && field.Name.Contains("attach", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var carried in field.Value.EnumerateArray().SelectMany(child => PiecesOf(child, at, depth + 1)))
                {
                    yield return carried;
                }
            }
        }
    }

    private static (float East, float South, float Up)? PlaceOf(JsonElement entry) =>
        entry.TryGetProperty("transform", out var transform) && transform.ValueKind == JsonValueKind.Object
        && transform.TryGetProperty("location", out var location) && location.ValueKind == JsonValueKind.Array && location.GetArrayLength() == 3
        && location.EnumerateArray().All(n => n.ValueKind == JsonValueKind.Number)
            ? (location[0].GetSingle(), location[1].GetSingle(), location[2].GetSingle())
            : null;

    /// <summary>Reads a Re:MakePlace colour such as "6A4B3700" (RGBA) as 0xRRGGBB.</summary>
    /// <param name="text">The colour.</param>
    /// <returns>The colour, or null when empty or not a colour.</returns>
    public static uint? Colour(string? text) =>
        text is { Length: >= 6 } && uint.TryParse(text.AsSpan(0, 6), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var rgb) ? rgb : null;

    private static bool IsOutdoor(string list) =>
        list.StartsWith("exterior", StringComparison.OrdinalIgnoreCase) || list.StartsWith("outdoor", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A fixture row: <c>{ "level": "Ground Floor", "type": "Light", "name": "Wisteria Ceiling Lamp", "itemId": … }</c>.
    /// The "District" row only names the district, so it's skipped (Renomaly's Re:MakePlace screenshot, 2026-12-21).
    /// </summary>
    private static void AddFixture(JsonElement entry, bool outdoor, Dictionary<(uint, string, bool), int> counts, HashSet<(uint, string, bool)> fixtures)
    {
        if (entry.ValueKind != JsonValueKind.Object
            || (entry.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
                && string.Equals(type.GetString(), "District", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var before = counts.Keys.ToHashSet();
        Add(entry, outdoor, counts);
        foreach (var key in counts.Keys.Where(k => !before.Contains(k)))
        {
            fixtures.Add(key);
        }
    }

    private static void Add(JsonElement entry, bool outdoor, Dictionary<(uint, string, bool), int> counts)
    {
        foreach (var (piece, _) in PiecesOf(entry, null, 0))
        {
            var id = ItemIdOf(piece);
            var name = string.Empty;
            foreach (var field in piece.EnumerateObject())
            {
                if ((field.NameEquals("name") || field.NameEquals("Name")) && field.Value.ValueKind == JsonValueKind.String)
                {
                    name = field.Value.GetString()?.Trim() ?? string.Empty;
                }
            }

            if (id != 0 || name.Length > 0)
            {
                var key = (id, name, outdoor);
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        }
    }

    private static uint ItemIdOf(JsonElement entry)
    {
        foreach (var field in entry.EnumerateObject())
        {
            if (field.NameEquals("itemId") || field.NameEquals("ItemId") || field.NameEquals("itemID"))
            {
                if (field.Value.ValueKind == JsonValueKind.Number && field.Value.TryGetUInt32(out var n))
                {
                    return n;
                }

                if (field.Value.ValueKind == JsonValueKind.String && uint.TryParse(field.Value.GetString(), out var s))
                {
                    return s;
                }
            }
        }

        return 0;
    }
}
