#if QA_BUILD
using System.Numerics;
using EstateKeeper.Qa;
using EstateKeeper.Reading;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace EstateKeeper.Run.Tests;

/// <summary>The pretend home: the game answers until it stands and after it's gone, and never in between.</summary>
public sealed class QaHomeTests
{
    private readonly TheGame game = new();
    private readonly QaHome home;
    private readonly List<string> heard = [];

    public QaHomeTests()
    {
        home = new(game, game, game, game);
        ((IDayGame)home).Said += id => heard.Add($"day {id}");
        ((IGardenGame)home).Said += id => heard.Add($"garden {id}");
        home.Opened += window => heard.Add($"opened {window}");
        home.Speaks += read => heard.Add($"speaks {string.Join('/', read() ?? [])}");
    }

    [Fact]
    public void The_game_answers_before_and_after_and_never_meanwhile()
    {
        Assert.Equal(TheGame.Facts, Facts());
        Assert.Null(home.Do("start", null));
        Assert.True(home.Pretends);
        Assert.Equal((false, false, ulong.MaxValue, -1, -1, 0u, null, 0L, 0, false, false, 0ul), Facts());
        Assert.Null(home.Here);
        Assert.Null(home.Rooms);
        Assert.Null(home.Yards);
        Assert.Null(home.ExteriorParts);
        Assert.Null(home.Retainer);
        Assert.Null(home.Target);
        Assert.Null(home.Picks);
        Assert.Null(home.Notices);
        Assert.True(home.Loaded(InventoryType.Inventory1));
        Assert.False(home.Loaded(InventoryType.RetainerPage1));
        Assert.False(home.RouletteDone(1));

        Assert.Null(home.Do("end", null));
        Assert.False(home.Pretends);
        Assert.Equal(TheGame.Facts, Facts());
    }

    [Fact]
    public void Nothing_the_game_says_meanwhile_is_heard()
    {
        game.Tell();
        Assert.Equal(["day 4474", "opened Mail", "garden 4015", "speaks the game"], heard);
        heard.Clear();

        home.Do("start", null);
        game.Tell();
        Assert.Empty(heard);
        Assert.Null(home.Do("said", "4016"));
        Assert.Null(home.Do("opens", "Retainers"));
        Assert.Null(home.Do("words", "one\ntwo"));
        Assert.Equal(["day 4016", "garden 4016", "opened Retainers", "speaks one/two"], heard);
        heard.Clear();

        home.Do("end", null);
        game.Tell();
        Assert.Equal(4, heard.Count);
    }

    [Fact]
    public void What_is_put_down_is_read_back_in_the_games_own_numbers()
    {
        home.Do("start", null);
        Assert.Null(home.Do("stand", "ward LavenderBeds 8 15 at 1.5 -2"));
        Assert.Equal((true, 340u, 7, 14, (Vector3?)new Vector3(1.5f, 0, -2)), (home.Outside, home.Territory, home.Ward, home.Plot, home.Standing));
        Assert.Null(home.Do("stand", "ward Mist 3"));
        Assert.Equal((2, -1), (home.Ward, home.Plot));

        Assert.Null(home.Do("row", "yards 145 54 at 3 4.5 stain 2"));
        Assert.Null(home.Do("drawn", "yards 145 54 at 3 4.5"));
        Assert.Null(home.Do("bed", "145 8 21 1 0 0 3"));
        Assert.Equal(new PlacedRow(54, 2, new(3, 0, 4.5f)), home.Yards!.Row(145));
        Assert.Equal(1, home.Yards.Drawn);
        Assert.Equal(new DrawnPiece(0x20036, 54, DrawnKind.Yard, 145, new(3, 0, 4.5f)), home.Yards.Piece(0));
        Assert.Equal(new(21, 1, 0, 0, 3), home.Yards.BedsOf(145)![7]);
        Assert.Null(home.Yards.BedsOf(146));
        Assert.Null(home.Do("drawn", "yards 145 none"));
        Assert.Equal(0, home.Yards.Drawn);

        Assert.Null(home.Do("put", "Inventory1 7735 4 hq stain 3"));
        List<HeldPiece> held = [];
        Assert.True(home.Read(InventoryType.Inventory1, held));
        Assert.Equal([new HeldPiece(7735, 4, 3, true)], held);
        Assert.Null(home.Do("unload", "Inventory1"));
        Assert.False(home.Read(InventoryType.Inventory1, held));

        Assert.Null(home.Do("target", "bed 01000E05"));
        Assert.Equal(new GardenThing(ThingKind.Bed, 0x01000E05, 0), home.Target);
        Assert.Null(home.Do("target", "pot 12"));
        Assert.Equal(new GardenThing(ThingKind.Piece, 0, 12), home.Target);
        Assert.Null(home.Do("notice", "2 4 1767300000"));
        Assert.Equal((4, 1767300000ul), (home.Notices!.Value.Statuses[2], home.Notices.Value.Deadlines[2]));
    }

    [Theory]
    [InlineData("row", "rooms 733 1")]
    [InlineData("row", "garden 1 1")]
    [InlineData("row", "rooms 1 -4")]
    [InlineData("bed", "1 9 1 1 1 1 1")]
    [InlineData("bed", "1 1 1 1 1")]
    [InlineData("put", "RetainerPage1 7735 1")]
    [InlineData("put", "Inventory1 7735")]
    [InlineData("put", "Inventory1 7735 0")]
    [InlineData("put", "Inventory1 7735 1 blue")]
    [InlineData("load", "Pockets")]
    [InlineData("stand", "ward Mist 31")]
    [InlineData("stand", "ward Ishgard 1")]
    [InlineData("stand", "in personal")]
    [InlineData("target", "bed here")]
    [InlineData("notice", "9 4 1")]
    [InlineData("timers", "maybe")]
    [InlineData("opens", "Market")]
    [InlineData("gil", "-1")]
    [InlineData("dance", null)]
    [InlineData(null, null)]
    public void What_makes_no_sense_is_refused(string? what, string? words)
    {
        home.Do("start", null);
        Assert.NotNull(home.Do(what, words));
    }

    [Fact]
    public void Without_a_pretend_home_nothing_can_be_put_anywhere()
    {
        Assert.NotNull(home.Do("gil", "5"));
        Assert.NotNull(home.Do("said", "4016"));
        Assert.Empty(heard);
        home.Do("start", null);
        home.Dispose();
        home.Dispose();
        Assert.False(home.Pretends);
        Assert.Equal(2, game.Disposed); // Once as the garden's reader and once as the day's.
    }

    private (bool, bool, ulong, int, int, uint, Vector3?, long, int, bool, bool, ulong) Facts() =>
        (home.Inside, home.Outside, home.IndoorHouse, home.Ward, home.Plot, home.Territory, home.Standing, home.Gil, home.SocietyQuests, home.TimersOpen, home.InRooms, home.Owned(OwnedHome.Company));

    // A game with an answer to everything.
    private sealed class TheGame : IPlaceGame, IBelongingsGame, IGardenGame, IDayGame
    {
        public static readonly (bool, bool, ulong, int, int, uint, Vector3?, long, int, bool, bool, ulong) Facts = (true, true, 5, 6, 7, 8, Vector3.One, 9, 10, true, true, 11);

        private Action<uint>? day;
        private Action<uint>? garden;

        public event Action<DayWindow>? Opened;

        public event Action<Func<IReadOnlyList<string>?>>? Speaks;

        event Action<uint>? IDayGame.Said
        {
            add => day += value;
            remove => day -= value;
        }

        event Action<uint>? IGardenGame.Said
        {
            add => garden += value;
            remove => garden -= value;
        }

        public int Disposed { get; private set; }

        public bool Inside => true;

        public bool Outside => true;

        public ulong IndoorHouse => 5;

        public int Ward => 6;

        public int Plot => 7;

        public uint Territory => 8;

        public (uint Id, string Name)? World => (1, "Somewhere");

        public Vector3? Standing => Vector3.One;

        public bool InRooms => true;

        public IPieceTable? Here => null;

        public IPieceTable? Rooms => null;

        public IPieceTable? Yards => null;

        public IReadOnlyList<int>? ExteriorParts => [1];

        public bool Ready => true;

        public long Gil => 9;

        public IReadOnlyList<long>? RetainersGil => [1];

        public (ulong Id, string Name)? Retainer => (1, "Somebody");

        public GardenThing? Target => new(ThingKind.Bed, 1, 0);

        public IReadOnlyList<uint>? Picks => [1];

        public bool Counts => true;

        public int SocietyQuests => 10;

        public bool TimersOpen => true;

        public (int[] Statuses, ulong[] Deadlines)? Notices => ([1], [1]);

        public ulong Owned(OwnedHome kind, int slot = 0) => 11;

        public bool Loaded(InventoryType container) => true;

        public bool Read(InventoryType container, List<HeldPiece> into) => true;

        public bool RouletteDone(byte id) => true;

        public string DescribeNotices() => "the game's";

        public void Tell()
        {
            day?.Invoke(4474);
            Opened?.Invoke(DayWindow.Mail);
            garden?.Invoke(4015);
            Speaks?.Invoke(() => ["the game"]);
        }

        public void Dispose() => Disposed++;
    }
}
#endif
