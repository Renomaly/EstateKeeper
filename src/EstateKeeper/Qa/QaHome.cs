// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Globalization;
using System.Numerics;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Reading;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace EstateKeeper.Qa;

/// <summary>
/// A pretend home in the game's stead: whose homes there are, where the player stands, what's placed there, what they carry and
/// what the game counts and says. The watchers that read the real ones read it, and nothing about them is different.
/// Everything is given as the game keeps it, in its own numbers, so that no rule of EstateKeeper's is repeated here. Until one
/// is started, and after it ends, the game is asked as in every build.
/// </summary>
/// <param name="place">What reads the place from the game.</param>
/// <param name="belongings">What reads the belongings from it.</param>
/// <param name="garden">What reads the garden from it, or null in a build without Gardening.</param>
/// <param name="day">What reads the day from it.</param>
internal sealed class QaHome : IPlaceGame, IBelongingsGame, IGardenGame, IDayGame
{
    // As long as the game's own: one for the rooms, one for half a ward, and what can be drawn.
    private const int RoomRows = 733, YardRows = 2401;

    // The game's territories for the districts, and what its number for a home is made of.
    private static readonly Dictionary<ResidentialDistrict, uint> Territories = new()
    {
        [ResidentialDistrict.Mist] = 339, [ResidentialDistrict.LavenderBeds] = 340, [ResidentialDistrict.Goblet] = 341, [ResidentialDistrict.Shirogane] = 641, [ResidentialDistrict.Empyreum] = 979,
    };

    private static readonly InventoryType[] Carried =
    [
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4, InventoryType.Crystals,
    ];

    private readonly IPlaceGame place;
    private readonly IBelongingsGame belongings;
    private readonly IGardenGame? garden;
    private readonly IDayGame day;
    private Made? made;
    private bool over;

    public QaHome(IPlaceGame place, IBelongingsGame belongings, IGardenGame? garden, IDayGame day)
    {
        (this.place, this.belongings, this.garden, this.day) = (place, belongings, garden, day);

        // While there's a pretend home, the game's own voice isn't heard.
        day.Said += id => Hear(made is null, () => DaySaid?.Invoke(id));
        day.Opened += window => Hear(made is null, () => Opened?.Invoke(window));
        if (garden is not null)
        {
            garden.Said += id => Hear(made is null, () => GardenSaid?.Invoke(id));
            garden.Speaks += read => Hear(made is null, () => Speaks?.Invoke(read));
        }

        static void Hear(bool real, Action tell)
        {
            if (real)
            {
                tell();
            }
        }
    }

    private event Action<uint>? DaySaid;

    private event Action<uint>? GardenSaid;

    /// <inheritdoc/>
    public event Action<DayWindow>? Opened;

    /// <inheritdoc/>
    public event Action<Func<IReadOnlyList<string>?>>? Speaks;

    /// <inheritdoc/>
    event Action<uint>? IDayGame.Said
    {
        add => DaySaid += value;
        remove => DaySaid -= value;
    }

    /// <inheritdoc/>
    event Action<uint>? IGardenGame.Said
    {
        add => GardenSaid += value;
        remove => GardenSaid -= value;
    }

    /// <summary>Gets a value indicating whether there is a pretend home.</summary>
    public bool Pretends => made is not null;

    /// <inheritdoc/>
    public bool Inside => made is { } m ? m.Stands is Stand.Rooms : place.Inside;

    /// <inheritdoc/>
    public bool Outside => made is { } m ? m.Stands is Stand.Ward : place.Outside;

    /// <inheritdoc/>
    public ulong IndoorHouse => made is { } m ? m.Stands is Stand.Rooms ? m.House : ulong.MaxValue : place.IndoorHouse;

    /// <inheritdoc/>
    public int Ward => made is { } m ? m.Ward : place.Ward;

    /// <inheritdoc/>
    public int Plot => made is { } m ? m.Plot : place.Plot;

    /// <inheritdoc/>
    public uint Territory => made is { } m ? m.Territory : place.Territory;

    /// <inheritdoc/>
    public (uint Id, string Name)? World => made is null ? place.World : Home;

    /// <inheritdoc/>
    public Vector3? Standing => made is { } m ? m.Standing : place.Standing;

    /// <inheritdoc/>
    public bool InRooms => made is { } m ? m.Stands is Stand.Rooms : place.InRooms;

    /// <inheritdoc/>
    public IPieceTable? Here => made is { } m ? m.Stands switch { Stand.Rooms => m.Rooms, Stand.Ward => m.Yards, _ => null } : place.Here;

    /// <inheritdoc/>
    public IPieceTable? Rooms => made is { } m ? m.Stands is Stand.Rooms ? m.Rooms : null : place.Rooms;

    /// <inheritdoc/>
    public IPieceTable? Yards => made is { } m ? m.Stands is Stand.Ward ? m.Yards : null : place.Yards;

    /// <inheritdoc/>
    public IReadOnlyList<int>? ExteriorParts => made is { } m ? m.Exterior : place.ExteriorParts;

    /// <inheritdoc/>
    public bool Ready => made is not null || belongings.Ready;

    /// <inheritdoc/>
    public long Gil => made is { } m ? m.Gil : belongings.Gil;

    /// <inheritdoc/>
    public IReadOnlyList<long>? RetainersGil => made is { } m ? m.RetainersGil : belongings.RetainersGil;

    /// <inheritdoc/>
    public (ulong Id, string Name)? Retainer => made is { } m ? m.Retainer : belongings.Retainer;

    /// <inheritdoc/>
    public GardenThing? Target => made is { } m ? m.Target : garden?.Target;

    /// <inheritdoc/>
    public IReadOnlyList<uint>? Picks => made is { } m ? m.Picks : garden?.Picks;

    /// <inheritdoc/>
    public bool Counts => made is not null || day.Counts;

    /// <inheritdoc/>
    public int SocietyQuests => made is { } m ? m.Quests : day.SocietyQuests;

    /// <inheritdoc/>
    public bool TimersOpen => made is { } m ? m.TimersOpen : day.TimersOpen;

    /// <inheritdoc/>
    public (int[] Statuses, ulong[] Deadlines)? Notices => made is { } m ? m.Notices : day.Notices;

    // The pretend homes are on the character's own world.
    private static (uint Id, string Name)? Home => Plugin.PlayerState.HomeWorld.ValueNullable is { } world ? (world.RowId, world.Name.ToString()) : null;

    /// <inheritdoc/>
    public ulong Owned(OwnedHome kind, int slot = 0) => made is { } m ? m.Owned.GetValueOrDefault((kind, slot)) : place.Owned(kind, slot);

    /// <inheritdoc/>
    public bool Loaded(InventoryType container) => made is { } m ? m.Containers.ContainsKey(container) : belongings.Loaded(container);

    /// <inheritdoc/>
    public bool Read(InventoryType container, List<HeldPiece> into)
    {
        if (made is not { } m)
        {
            return belongings.Read(container, into);
        }

        if (!m.Containers.TryGetValue(container, out var has))
        {
            return false;
        }

        into.AddRange(has);
        return true;
    }

    /// <inheritdoc/>
    public bool RouletteDone(byte id) => made is { } m ? m.Roulettes.Contains(id) : day.RouletteDone(id);

    /// <inheritdoc/>
    public string DescribeNotices() => made is null ? day.DescribeNotices() : "These are a pretend home's.";

    /// <summary>The pretend home ends. Both readers of the game go with the watchers that listen to them.</summary>
    public void Dispose()
    {
        made = null;
        if (!over)
        {
            over = true;
            garden?.Dispose();
            day.Dispose();
        }
    }

    /// <summary>Does what DalamudQA asks for.</summary>
    /// <param name="what">
    /// "start": nobody has a home, the bags are there and empty, and the player stands nowhere in particular. "end": the game is asked again.
    /// "login": the game's list of their homes is read at the next look, as it is after a login, and not two minutes later (Plugin does this one).
    /// "own": "personal LavenderBeds 8 15", "company …", "shared …", "shared2 …", "apartment Mist 3 5", "chamber Mist 3 20 7" (ward, plot, room), or "personal none".
    /// "stand": "away", "in personal" or any other home of theirs, "in Mist 3 20" for someone else's, or "ward Mist 3", "ward Mist 3 20" for a plot in it, and then "at 1.5 -2" for where (x and z).
    /// "row" and "drawn": a piece in the game's table of the place, and as it's drawn: "rooms 12 443" is row 12 of the rooms and the piece's own number, "yards 1180 54 at 3 4.5 stain 2".
    /// "rooms 12 none" takes it away. Most pieces are in both. "design": "12 300", the key of the design on the drawn piece of that row.
    /// "bed": "1180 1 21 1 0 0 0": what the game keeps about the first bed of the patch in that row. "exterior": the parts outside of the house on the plot, or "none".
    /// "load": a container by the game's name for it, as empty as the game leaves it. "unload": it isn't there. "put": "Inventory1 7735 4 hq stain 3", or "Inventory1 none" to empty it.
    /// "gil": how much. "retainers": the gil of each. "call": "77 Somebody" is the retainer that's called, "none" sends them away.
    /// "notice": "0 4 1767300000" is the first of the game's slots for demolition notices, scheduled for that second, and "+20" is 20 days from now. "timers": "open" or "closed".
    /// "roulette": a number that was done today. "quests": how many society quests were.
    /// "target": "bed 01000E05" with the number the game marks a bed with (bed, plot and patch, all from 0), "pot 12" for a piece in the rooms by its row, or "none". "picks": what's in the planting window, or "closed".
    /// "words": what a bed says in a window, each on a line. "said": the number of a message from the game. "opens": "Mail" or "Retainers".
    /// </param>
    /// <param name="words">The words that belong to it.</param>
    /// <returns>Why not, or null.</returns>
    public string? Do(string? what, string? words)
    {
        if (what is "start" or "end")
        {
            made = what == "start" ? new Made() : null;
            return null;
        }

        if (made is not { } m)
        {
            return "no pretend home stands: start one";
        }

        var parts = (words ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        switch (what)
        {
            case "own" when parts is [var which, .. var where] && Kinds(which) is var (kind, slot) && (where is ["none"] || HouseId(kind, where) is not null):
                m.Owned[(kind, slot)] = where is ["none"] ? 0 : HouseId(kind, where)!.Value;
                return null;
            case "stand" when parts is ["away"]:
                (m.Stands, m.Standing, m.Ward, m.Plot, m.Territory) = (Stand.Away, null, -1, -1, 0);
                return null;
            case "stand" when parts is ["in", var which] && Kinds(which) is var (kind, slot) && m.Owned.GetValueOrDefault((kind, slot)) is var own and not 0:
                (m.Stands, m.House, m.Standing) = (Stand.Rooms, own, Vector3.Zero);
                return null;
            case "stand" when parts is ["in", .. { Length: 3 } where] && HouseId(OwnedHome.Personal, where) is { } other:
                (m.Stands, m.House, m.Standing) = (Stand.Rooms, other, Vector3.Zero);
                return null;
            case "stand" when parts is ["ward", var named, var ward, .. var rest] && Enum.TryParse<ResidentialDistrict>(named, out var district) && Number(ward) is >= 1 and <= 30 and var w
                && Spot(rest) is var (plot, at):
                (m.Stands, m.Territory, m.Ward, m.Plot, m.Standing) = (Stand.Ward, Territories[district], w - 1, plot - 1, at);
                return null;
            case "row" or "drawn" when parts is ["rooms" or "yards", var row, var piece, .. var rest] && (parts[0] == "rooms" ? m.Rooms : m.Yards) is var table && Number(row) is >= 0 and var r && r < table.Rows
                && (piece == "none" || Number(piece) > 0) && Looks(rest) is var (stands, stain):
                table.Put(r, Number(piece) is { } id ? (uint)id : 0, stain, stands, what == "drawn");
                return null;
            case "design" when parts is [var row, var key] && Number(row) is { } r && ushort.TryParse(key, CultureInfo.InvariantCulture, out var design):
                m.Rooms.Designs[r] = design;
                return null;
            case "bed" when parts is [var row, var bed, .. { Length: 5 } numbers] && Number(row) is { } r && Number(bed) is >= 1 and <= 8 and var b && numbers.All(n => Number(n) is not null):
                var of = m.Stands is Stand.Rooms ? m.Rooms : m.Yards;
                of.Beds.TryAdd(r, new BedNumbers[8]);
                of.Beds[r][b - 1] = new(Number(numbers[0])!.Value, Number(numbers[1])!.Value, Number(numbers[2])!.Value, Number(numbers[3])!.Value, Number(numbers[4])!.Value);
                return null;
            case "exterior" when parts.All(p => p == "none" || Number(p) is not null):
                m.Exterior = parts is ["none"] ? null : [.. parts.Select(p => Number(p)!.Value)];
                return null;
            case "load" or "unload" when parts.Length > 0 && parts.All(p => Enum.TryParse<InventoryType>(p, out _)):
                foreach (var type in parts.Select(Enum.Parse<InventoryType>))
                {
                    _ = what == "load" ? m.Containers.TryAdd(type, []) : m.Containers.Remove(type);
                }

                return null;
            case "put" when parts is [var type, .. var rest] && Enum.TryParse<InventoryType>(type, out var container) && m.Containers.TryGetValue(container, out var has):
                if (rest is ["none"])
                {
                    has.Clear();
                    return null;
                }

                if (rest is not [var item, var count, .. var more] || Number(item) is not (> 0 and var held) || Number(count) is not (> 0 and var many) || more is not ([] or ["hq"] or ["stain", _] or ["hq", "stain", _]))
                {
                    return "say a container, an item, how many, and maybe hq and a stain";
                }

                has.Add(new((uint)held, many, more is [.., "stain", var dye] && byte.TryParse(dye, CultureInfo.InvariantCulture, out var colour) ? colour : (byte)0, more.Contains("hq")));
                return null;
            case "gil" when parts is [var gil] && Number(gil) is >= 0 and var coins:
                m.Gil = coins;
                return null;
            case "retainers" when parts.All(p => p == "none" || Number(p) is >= 0):
                m.RetainersGil = parts is ["none"] ? null : [.. parts.Select(p => (long)Number(p)!.Value)];
                return null;
            case "call" when parts is ["none"]:
                m.Retainer = null;
                return null;
            case "call" when parts is [var whose, var name] && Number(whose) is > 0 and var called:
                m.Retainer = ((ulong)called, name);
                return null;
            case "notice" when parts is [var slot, var status, var until] && Number(slot) is >= 0 and < GameNoticeDecoder.Slots and var n && Number(status) is { } says && Until(until) is { } second:
                m.Notices ??= (new int[GameNoticeDecoder.Slots], new ulong[GameNoticeDecoder.Slots]);
                (m.Notices.Value.Statuses[n], m.Notices.Value.Deadlines[n]) = (says, second);
                return null;
            case "timers" when parts is ["open" or "closed"]:
                m.TimersOpen = parts[0] == "open";
                return null;
            case "roulette" when parts is [var which] && byte.TryParse(which, CultureInfo.InvariantCulture, out var roulette):
                m.Roulettes.Add(roulette);
                return null;
            case "quests" when parts is [var done] && Number(done) is >= 0 and var finished:
                m.Quests = finished;
                return null;
            case "target" when parts is ["none"]:
                m.Target = null;
                return null;
            case "target" when parts is ["pot", var row] && Number(row) is { } r:
                m.Target = new(ThingKind.Piece, 0, r);
                return null;
            case "target" when parts is ["bed", var mark] && uint.TryParse(mark, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var number):
                m.Target = new(ThingKind.Bed, number, 0);
                return null;
            case "picks" when parts.All(p => p == "closed" || Number(p) is >= 0):
                m.Picks = parts is ["closed"] ? null : [.. parts.Select(p => (uint)Number(p)!.Value)];
                return null;
            case "words" when words is { Length: > 0 }:
                Speaks?.Invoke(() => words.Split('\n'));
                return null;
            case "said" when parts is [var which] && uint.TryParse(which, CultureInfo.InvariantCulture, out var message):
                DaySaid?.Invoke(message);
                GardenSaid?.Invoke(message);
                return null;
            case "opens" when parts is [var window] && Enum.TryParse<DayWindow>(window, out var opened):
                Opened?.Invoke(opened);
                return null;
            default:
                return "say start, end, own, stand, row, drawn, design, bed, exterior, load, unload, put, gil, retainers, call, notice, timers, roulette, quests, target, picks, words, said or opens, and what they need";
        }
    }

    private static int? Number(string text) => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static ulong? Until(string text) =>
        text.StartsWith('+') ? Number(text) is { } days ? (ulong)DateTimeOffset.UtcNow.AddDays(days).ToUnixTimeSeconds() : null
        : ulong.TryParse(text, CultureInfo.InvariantCulture, out var second) ? second : null;

    private static (OwnedHome Kind, int Slot)? Kinds(string which) =>
        which == "shared2" ? (OwnedHome.Shared, 1) : Enum.TryParse<OwnedHome>(which, true, out var kind) ? (kind, 0) : null;

    // The game's number for a home: the plot or the apartment building, then ward and room, the territory, and the world.
    private static ulong? HouseId(OwnedHome kind, string[] where)
    {
        if (Home is not { } world || where is not [var named, .. var numbers] || !Enum.TryParse<ResidentialDistrict>(named, out var district) || numbers.Any(n => Number(n) is not > 0))
        {
            return null;
        }

        int[] at = [.. numbers.Select(n => Number(n)!.Value)];
        (int Ward, int Unit, int Room)? made = (kind, at) switch
        {
            (OwnedHome.Apartment, [var ward, var room]) => (ward, 0x80, room),
            (OwnedHome.Chamber, [var ward, var plot, var room]) => (ward, plot - 1, room),
            (OwnedHome.Personal or OwnedHome.Company or OwnedHome.Shared, [var ward, var plot]) => (ward, plot - 1, 0),
            _ => null,
        };
        return made is var (w, unit, r) ? (uint)unit | ((ulong)(uint)((r << 6) | (w - 1)) << 16) | ((ulong)Territories[district] << 32) | ((ulong)world.Id << 48) : null;
    }

    // The plot, 0 for the street, and where the player stands.
    private static (int Plot, Vector3 At)? Spot(string[] words)
    {
        var plot = words is [var number, ..] ? Number(number) : null;
        return (plot is null ? words : words[1..]) switch
        {
            [] => (plot ?? 0, Vector3.Zero),
            ["at", var x, var z] when Place(x, z) is { } at => (plot ?? 0, at),
            _ => null,
        };
    }

    private static (Vector3 At, byte Stain)? Looks(string[] words) => words switch
    {
        [] => (Vector3.Zero, 0),
        ["at", var x, var z, .. var rest] when Place(x, z) is { } at && Looks(rest) is var (_, stain) => (at, stain),
        ["stain", var dye] when byte.TryParse(dye, CultureInfo.InvariantCulture, out var stain) => (Vector3.Zero, stain),
        _ => null,
    };

    private static Vector3? Place(string x, string z) =>
        float.TryParse(x, CultureInfo.InvariantCulture, out var east) && float.TryParse(z, CultureInfo.InvariantCulture, out var south) ? new(east, 0, south) : null;

    private enum Stand
    {
        Away,
        Rooms,
        Ward,
    }

    // The home as the game would have it.
    private sealed class Made
    {
        public Dictionary<(OwnedHome Kind, int Slot), ulong> Owned { get; } = [];

        public Stand Stands { get; set; }

        public ulong House { get; set; }

        public uint Territory { get; set; }

        public int Ward { get; set; } = -1;

        public int Plot { get; set; } = -1;

        public Vector3? Standing { get; set; }

        public Table Rooms { get; } = new(RoomRows, DrawnKind.Room);

        public Table Yards { get; } = new(YardRows, DrawnKind.Yard);

        public IReadOnlyList<int>? Exterior { get; set; }

        public Dictionary<InventoryType, List<HeldPiece>> Containers { get; } = Carried.ToDictionary(t => t, _ => new List<HeldPiece>());

        public long Gil { get; set; }

        public IReadOnlyList<long>? RetainersGil { get; set; }

        public (ulong Id, string Name)? Retainer { get; set; }

        public (int[] Statuses, ulong[] Deadlines)? Notices { get; set; }

        public bool TimersOpen { get; set; }

        public HashSet<byte> Roulettes { get; } = [];

        public int Quests { get; set; }

        public GardenThing? Target { get; set; }

        public IReadOnlyList<uint>? Picks { get; set; }
    }

    private sealed class Table(int rows, DrawnKind kind) : IPieceTable
    {
        private readonly Dictionary<int, PlacedRow> placed = [];
        private readonly SortedList<int, DrawnPiece> drawn = [];

        public Dictionary<int, ushort> Designs { get; } = [];

        public Dictionary<int, BedNumbers[]> Beds { get; } = [];

        public int Rows => rows;

        public int Drawn => drawn.Count;

        public void Put(int row, uint piece, byte stain, Vector3 at, bool draw)
        {
            if (draw)
            {
                drawn.Remove(row);
                if (piece != 0)
                {
                    drawn[row] = new((kind == DrawnKind.Room ? 0x30000u : 0x20000u) | piece, piece, kind, row, at);
                }
            }
            else
            {
                placed[row] = new(piece, stain, at);
            }
        }

        public PlacedRow Row(int row) => placed.GetValueOrDefault(row);

        public DrawnPiece? Piece(int piece) => drawn.GetValueAtIndex(piece);

        public ushort? DesignOn(int piece) => Designs.TryGetValue(drawn.GetKeyAtIndex(piece), out var key) ? key : null;

        public IReadOnlyList<BedNumbers>? BedsOf(int row) => Beds.GetValueOrDefault(row);
    }
}
#endif
