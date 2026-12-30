using System.Globalization;
using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>What Caretaker says about the player's homes: when they have to be visited, and how far their projects are.</summary>
internal sealed partial class MainWindow
{
    private const string NoHomeYet = "I haven't seen any of your homes yet. Go to one, and I'll remember it.";

    private string Home(Estate home) => Speech.Name(HomeText.Name(home), HomeKey(home.Id));

    private IReadOnlyList<Estate> HomesAsked(Asked asked) =>
        [.. asked.Homes.Select(id => plugin.Store.Estates.All.Concat(plugin.Store.Estates.Shared).FirstOrDefault(e => e.Id == id)).OfType<Estate>()];

    private CaretakerReply VisitsAnswer(Asked asked, DateTimeOffset now)
    {
        var estates = plugin.Store.Estates;
        var homes = HomesAsked(asked) is { Count: > 0 } named ? named : estates.All;
        if (homes.Count == 0)
        {
            return new(NoHomeYet) { Opens = () => ShowPage(MainTab.Estates) };
        }

        // The one to go to first is the one with the least time left.
        var all = homes.Select(h => estates.Status(h, now)).OrderBy(s => s.Rank).ThenBy(s => s.Remaining).ToList();
        var counted = all.Where(s => s.State is not DemolitionState.Exempt && !s.Estate.Shared).ToList();
        if (counted.Count == 0)
        {
            var one = homes[0];
            return new(one.Shared ? $"Only the owner's visits count for {Home(one)}, so I don't keep a timer for it."
                : homes.Count == 1 ? $"{Home(one)} is never demolished for staying away. {(one.Kind == EstateKind.PrivateChamber ? "Only the company's house has a limit." : "Only houses are.")}"
                : "None of your homes has to be visited. Only houses are demolished for staying away, not apartments or private chambers.") { Opens = () => ShowPage(MainTab.Estates), Chips = [Ask("How does demolition work?")] };
        }

        var clock = ClockNow(now);
        var first = counted[0];
        var home = first.Estate;
        var days = (int)first.Days;
        var plain = first is { Official: false, Confirmed: true, State: DemolitionState.Counting or DemolitionState.Warning or DemolitionState.Urgent };
        var words = plain switch
        {
            true when first.State == DemolitionState.Counting => $"{(counted.Count > 1 ? $"None of them has to hurry. {Home(home)} comes first, and needs a visit" : $"There's no hurry. {Home(home)} needs a visit")} by *{clock.Date(first.EarliestAt!.Value)}*. A house is demolished after 45 days without one.",
            true => $"{Home(home)} needs a visit by *{clock.Date(first.EarliestAt!.Value)}*. {(home.Kind == EstateKind.FreeCompanyHouse ? $"I haven't seen anyone there for {days} days" : $"{(NameOf(home.OwnerCharacterId) is { } owner ? owner.Split(' ')[0] : "Its owner")} hasn't been there for {days} days")}, and after 45 a house is demolished.",
            _ => $"{Home(home)}: {Sentence(HomeText.Visit(first, now, TimeZoneInfo.Local).Line)}",
        };
        var trip = Trip.For(first);
        var mine = trip?.Suits(LoggedInCharacter) ?? false;
        return new(words)
        {
            Glad = first.State == DemolitionState.Counting && plain,
            Opens = () => ShowPage(MainTab.Estates),
            Rows = counted.Count == 1 ? [] : [.. counted.Take(AnswerLines).Select(s => VisitRow(s, now))],
            Main = first.NeedsAttention && mine && trip is not null ? TravelTo(trip.Place, HomeText.Name(home)) : null,
            Note = trip is not null && !mine && first.NeedsAttention ? $"{HeaderWords.Capital(trip.Who(plugin.Store.Characters.All))} has to go inside. {trip.Why}" : null,
            Chips = [Ask("Remind me", $"remind me to visit {HomeText.Name(home)}", FontAwesomeIcon.Bell), Ask("Who can visit for me?", "who can reset the demolition timer"), Ask("Why?", $"why does {HomeText.Name(home)} need a visit")],
        };
    }

    // The words of a line as a sentence of their own.
    private static string Sentence(string words) => words.EndsWith('.') ? words : $"{words}.";

    private CaretakerRow VisitRow(DemolitionStatus status, DateTimeOffset now)
    {
        var visit = HomeText.Visit(status, now, TimeZoneInfo.Local);
        return new(HomeText.Name(status.Estate), FontAwesomeIcon.Home)
        {
            Note = status.Estate.Nickname is { Length: > 0 } ? HomeText.ShortAddress(status.Estate) : HeaderWords.Capital(HomeText.Brief(status.Estate, HouseSize(status.Estate))),
            Value = visit.Left.Length > 0 ? visit.Left : visit.Short,
            Tone = visit.Soon ? status.Tone : Tone.Plain,
            Keys = [HomeKey(status.Estate.Id)],
            Run = () => ShowUpkeep(status.Estate),
        };
    }

    private void ShowUpkeep(Estate home)
    {
        OpenHome(home.Id);
        homeView = HomeView.Upkeep;
        IsOpen = true;
    }

    private CaretakerReply HomesAnswer(Asked asked, DateTimeOffset now)
    {
        var estates = plugin.Store.Estates;
        if (HomesAsked(asked) is [{ } one, ..])
        {
            return HomeAnswer(one, now);
        }

        if (estates.All.Count + estates.Shared.Count == 0)
        {
            return new(NoHomeYet) { Opens = () => ShowPage(MainTab.Estates) };
        }

        var (own, shared) = (estates.All, estates.Shared);
        List<Estate> all = [.. own, .. shared];
        var with = shared.Count == 0 ? string.Empty : $"{(own.Count == 0 ? string.Empty : " And ")}{(own.Count == 0 ? HeaderWords.Capital(HeaderWords.Spelled(shared.Count)) : HeaderWords.Spelled(shared.Count))} {(shared.Count == 1 ? "home is" : "homes are")} shared with you{(shared.Count <= 2 ? $": {GoalWords.Listed([.. shared.Select(Home)])}" : string.Empty)}.";
        return new((own.Count switch
        {
            0 => string.Empty,
            1 => $"You have one home: {Home(own[0])}.",
            <= AnswerLines => $"You have {HeaderWords.Spelled(own.Count)} homes: {GoalWords.Listed([.. own.Select(Home)])}.",
            _ => $"You have {Speech.Name($"{HeaderWords.Spelled(own.Count)} homes", [.. own.Select(h => HomeKey(h.Id))])}.",
        }) + with)
        {
            Opens = () => ShowPage(MainTab.Estates),
            Rows = [.. all.Take(AnswerLines).Select(h => VisitRow(estates.Status(h, now), now) with { Note = HomeText.About(h, HouseSize(h), NameOf), Run = () => ShowHome(h) })],
            Chips = [Ask("Which has to be visited first?", "which house do i need to visit first"), Ask("How are my projects going?")],
        };
    }

    private void ShowHome(Estate home)
    {
        OpenHome(home.Id);
        homeView = HomeView.Decorate;
        IsOpen = true;
    }

    private CaretakerReply HomeAnswer(Estate home, DateTimeOffset now)
    {
        var status = plugin.Store.Estates.Status(home, now);
        var visit = HomeText.Visit(status, now, TimeZoneInfo.Local);
        var decor = DecorOf(home);
        var kind = home.Kind == EstateKind.FreeCompanyHouse ? "Free Company house" : HomeText.Brief(home, HouseSize(home));
        var about = home.Shared ? $"{Lowered(HomeText.About(home, HouseSize(home), NameOf))}," : home.Kind != EstateKind.FreeCompanyHouse && NameOf(home.OwnerCharacterId) is { Length: > 0 } owner ? $"{owner.Split(' ')[0]}'s {kind}" : kind;
        about = home.Shared ? $"a {about}" : about == kind ? $"your {kind}" : about;
        List<CaretakerRow> rows = [new("Visits", FontAwesomeIcon.DoorOpen) { Value = visit.Left.Length > 0 ? visit.Left : visit.Short, Tone = visit.Soon ? status.Tone : Tone.Plain, Run = () => ShowUpkeep(home) }];
        if (GardenOf(home, plugin.GardenTime.Now) is { } garden)
        {
            var (words, tone) = (garden.Line.Text.Brief, garden.Line.Text.Tone);
            rows.Add(new("Garden", FontAwesomeIcon.Seedling) { Value = words, Tone = tone, Run = () => OpenGarden(home) });
        }

        if (decor.Needed > 0)
        {
            rows.Add(new("Furnishing", FontAwesomeIcon.Couch) { Note = decor.Words, Value = $"{Whole(decor.Placed)} of {Whole(decor.Needed)} placed", Run = () => ShowHome(home) });
        }

        // Without a name of its own it's called what it is: "Kai's apartment".
        about = HomeText.Name(home).Equals(about, StringComparison.OrdinalIgnoreCase) ? string.Empty : $"{about} ";
        return new($"{Home(home)} is {about}at {Speech.Plain(HomeText.Address(home))}, on {home.World}. {Sentence(visit.Line)}")
        {
            Opens = () => ShowHome(home),
            Rows = rows,
            Main = TravelTo(home),
            Chips = decor.Needed > 0 ? [Ask("How far is its furnishing?", $"how far is the furnishing of {HomeText.Name(home)}")] : [],
        };
    }

    private static string Lowered(string words) => char.ToLowerInvariant(words[0]) + words[1..];

    private static string Article(string words) => "aeiou".Contains(char.ToLowerInvariant(words[0]), StringComparison.Ordinal) ? "an" : "a";

    private CaretakerReply ProjectsAnswer(Asked asked)
    {
        var homes = HomesAsked(asked);
        var projects = plugin.Store.Data.DecorProjects.Where(p => !p.IsShoppingList && (homes.Count == 0 || homes.Any(h => h.Id == p.EstateId))).ToList();
        var here = homes.Count == 1 ? $" for {Home(homes[0])}" : string.Empty;
        if (asked.Projects.Count > 0 && plugin.Store.Data.DecorProjects.Where(p => !p.IsShoppingList && asked.Projects.Contains(p.Id)).ToList() is { Count: > 0 } named)
        {
            // Projects that were called by their names, and no other (DalamudQA, 2026-12-29).
            (projects, homes) = (named, []);
        }

        if (projects.Count == 0)
        {
            return new($"You have no project{here} yet. A project holds the furnishings you'd like there, and I tell you which are still missing.") { Opens = homes.Count == 1 ? () => ShowHome(homes[0]) : () => ShowPage(MainTab.Estates), Chips = [Ask("How do projects work?", "how do decorating projects work")] };
        }

        var all = projects.Select(p => (Project: p, Progress: ProgressOf(p), Placed: PlacedIn(p)))
            .OrderByDescending(p => p.Project.EstateId is not null).ThenByDescending(p => homes.Count == 1 && p.Project.Id == openProject).ThenByDescending(p => p.Progress.Needed - p.Placed).ToList();
        if (all.Count == 1 || homes.Count == 1)
        {
            return ProjectAnswer(all[0].Project, all[0].Progress, all[0].Placed, all.Count > 1 ? [.. all.Skip(1).Select(p => p.Project)] : []);
        }

        var (needed, placed, gil) = (all.Sum(p => p.Progress.Needed), all.Sum(p => p.Placed), all.Sum(p => p.Progress.GilLeft));
        return new($"In {(asked.Projects.Count > 0 ? "those" : "your")} {HeaderWords.Spelled(all.Count)} projects, *{Whole(placed)} of {Whole(needed)}* pieces are placed.{(gil > 0 ? $" What's still missing costs {AboutMillions(gil)}." : string.Empty)}")
        {
            Opens = () => ShowPage(MainTab.Estates),
            Rows = [.. all.Take(AnswerLines).Select(p => new CaretakerRow(p.Project.Name, FontAwesomeIcon.Couch)
            {
                Note = p.Project.EstateId is { } id && plugin.Store.Estates.Find(id) is { } home ? HomeText.Name(home) : "Not for a home yet",
                Value = p.Progress.Needed > 0 ? GuideShare(p.Placed, p.Progress.Needed) : null,
                Keys = p.Project.EstateId is { } at ? [HomeKey(at)] : [],
                Run = () => ShowProject(p.Project),
            })],
            Chips = [Ask("What do I still need to buy?")],
        };
    }

    private void ShowProject(DecorProject project)
    {
        OpenProjectPage(project.Id);
        IsOpen = true;
    }

    // "28%", and never 100% before everything is there.
    private static string GuideShare(int part, int all) => Core.Gardening.GuidePage.Percent(all <= 0 ? 0 : part >= all ? 1 : (double)part / all);

    private static string AboutMillions(long gil) => gil >= Million ? $"about {(Math.Round((double)gil / Million, 1)).ToString("0.#", CultureInfo.InvariantCulture)} million gil" : AboutGil(gil);

    private CaretakerReply ProjectAnswer(DecorProject project, DecorProgress progress, int placed, IReadOnlyList<DecorProject> others)
    {
        var name = Speech.Name(project.Name);
        if (progress.Needed == 0)
        {
            return new($"{name} is still empty. Browse the furnishings and pick what you'd like.") { Opens = () => ShowProject(project), Main = new("Browse furnishings", FontAwesomeIcon.Search, () => { OpenBrowse(project); IsOpen = true; }, "browse") { Ends = true } };
        }

        var missing = MissingOf(project);
        var pieces = missing.Sum(m => m.Pieces);
        return new(placed >= progress.Needed ? $"All {Whole(progress.Needed)} pieces of {name} are placed. It's finished!"
            : $"*{Whole(placed)} of {Whole(progress.Needed)}* pieces of {name} are placed, that's {GuideShare(placed, progress.Needed)}. {(pieces == 0 ? "You have the rest already, and only have to place it." : $"{HeaderWords.Capital(SpelledCount(pieces, "piece"))} {(pieces == 1 ? "is" : "are")} still missing{(progress.GilLeft > 0 ? $", for {AboutMillions(progress.GilLeft)}" : string.Empty)}.")}")
        {
            Glad = placed >= progress.Needed,
            Opens = () => ShowProject(project),
            Rows = [.. missing.Take(3).Select(MissingRow), .. others.Take(1).Select(o => new CaretakerRow(o.Name, FontAwesomeIcon.Couch) { Note = "Another project here", Value = GuideShare(PlacedIn(o), ProgressOf(o).Needed), Run = () => ShowProject(o) })],
            Main = pieces > 0 ? new("Open in Shopping", FontAwesomeIcon.ShoppingCart, () => { OpenShoppingSource(ShoppingSource.Of(project), 0); IsOpen = true; }, "shopping") { Ends = true } : null,
        };
    }

    // What a list still needs, the most expensive first.
    private List<(WishlistItem Item, int Pieces, long Gil)> MissingOf(DecorProject? project) =>
    [
        .. DecorProjects.ItemsOf(plugin.Store.Data.Wishlist, project?.Id, plugin.Store.Data.DecorProjects)
            .Select(i => (Item: i, Line: plugin.Plans.LineAlone(i)))
            .Where(l => l.Line.Availability.Missing > 0)
            .Select(l => (l.Item, l.Line.Availability.Missing, l.Line.Cost + (l.Line.CraftCost ?? 0)))
            .OrderByDescending(l => l.Item3),
    ];

    private CaretakerRow MissingRow((WishlistItem Item, int Pieces, long Gil) line) => new(line.Item.Name, FontAwesomeIcon.ShoppingBasket)
    {
        Picture = plugin.Market.Find(line.Item.ItemId)?.Icon is { } icon and > 0 ? icon : null,
        Note = $"{HeaderWords.Counted(line.Pieces, "piece")} missing",
        Value = line.Gil > 0 ? InGil(line.Gil) : null,
    };
}
