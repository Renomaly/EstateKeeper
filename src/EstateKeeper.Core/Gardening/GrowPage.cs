using System.Globalization;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Gardening;

/// <summary>A figure of a plan, with what it is.</summary>
/// <param name="Label">What it is.</param>
/// <param name="Words">The figure.</param>
/// <param name="Tone">What it means.</param>
/// <param name="Gil">Whether it's gil.</param>
public sealed record GrowFigure(string Label, string Words, Tone Tone = Tone.Plain, bool Gil = false);

/// <summary>One of the things a player needs before their first plan can begin.</summary>
/// <param name="Title">What it is.</param>
/// <param name="About">How to come by it, or which one they have.</param>
/// <param name="Done">Whether they have it.</param>
public sealed record GardenStep(string Title, string About, bool Done);

/// <summary>
/// What Create growing plan says about one plan (Renomaly approved the mock-ups, 2026-12-26): when it's done, what it costs
/// and saves, what the player has to do and why it's recommended. No seed or soil is named here.
/// </summary>
public static class GrowPage
{
    /// <summary>The item a garden patch is put up from, by the kind of patch.</summary>
    public const uint RoundPatch = 7128, OblongPatch = 7129, DeluxePatch = 7130;

    // Days that make no difference to anyone.
    private const double Same = 1.5;

    /// <summary>Gets what a way is, such as "Recommended", and what it's best at.</summary>
    /// <param name="choice">All of them.</param>
    /// <param name="way">The way.</param>
    public static (string Title, string About) Stands(CrossChoice choice, CrossWay way)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(way);
        if (choice.Best is null)
        {
            return ("None recommended", $"Shown: {(CrossChoice.Same(way, choice.All.Where(w => w.Works).MinBy(w => w.Spend)) ? "the least it takes" : Lower(CrossPage.NameOf(way.Kind)))}");
        }

        if (!CrossChoice.Same(way, choice.Best))
        {
            return (CrossPage.NameOf(way.Kind), way.Kind switch
            {
                CrossWayKind.Cheapest => "Costs the least, however long it takes",
                CrossWayKind.Fastest => "Grows them the soonest, whatever it costs",
                CrossWayKind.Buy => "On the market board today",
                _ => "Balances cost, time and visits",
            });
        }

        return ("Recommended", way.Kind != CrossWayKind.Buy ? "Balances cost, time and visits"
            : choice.All.Count == 1 ? "The only way right now"
            : way.Spend <= choice[CrossWayKind.Balanced].Spend ? "Costs less than growing them" : "Costs hardly more than growing them");
    }

    /// <summary>Gets what a way is called when the same one is best at more than one thing, such as "Balanced and cheapest".</summary>
    /// <param name="way">The way.</param>
    /// <param name="also">What else it is.</param>
    public static string NameOf(CrossWay way, IReadOnlyList<CrossWayKind> also)
    {
        ArgumentNullException.ThrowIfNull(way);
        ArgumentNullException.ThrowIfNull(also);
        return GoalWords.Listed([CrossPage.NameOf(way.Kind), .. also.Select(k => Lower(CrossPage.NameOf(k)))]);
    }

    /// <summary>Gets a plan's figures: when it's done, what it costs, and what that saves.</summary>
    /// <param name="choice">All ways.</param>
    /// <param name="way">The way.</param>
    /// <param name="aim">What the player wants.</param>
    /// <param name="clock">The time now.</param>
    public static IReadOnlyList<GrowFigure> Figures(CrossChoice choice, CrossWay way, CrossAim aim, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(way);
        ArgumentNullException.ThrowIfNull(aim);
        var them = HeaderWords.Spelled(aim.Wanted);
        List<GrowFigure> figures =
        [
            way.Dates is { } dates ? new("Estimated completion", CrossPage.Range(dates, clock), Tone.Estimate) : new("Ready", "Today"),
            way.Spend == 0 && way.Needs.Any(n => n.ToGet > 0 && !n.Offer.ByHand && n.Offer.Price is null) ? new("Estimated cost", "No price known") : new("Estimated cost", CrossPage.Near(way.Spend), Gil: true),
        ];
        if (way.Kind != CrossWayKind.Buy)
        {
            var buy = choice[CrossWayKind.Buy];
            figures.Add(!buy.Works ? new("On the market board", "None")
                : buy.Spend >= way.Spend ? new($"Saved against buying {them}", CrossPage.Nearly(buy.Spend - way.Spend), Tone.Good, Gil: true)
                : new($"More than buying {them}", CrossPage.Nearly(way.Spend - buy.Spend), Gil: true));
        }

        return figures;
    }

    /// <summary>Gets what a plan is like from day to day.</summary>
    /// <param name="way">The way.</param>
    /// <param name="automatic">Whether automatic gardening is on.</param>
    public static string EachDay(CrossWay way, bool automatic)
    {
        ArgumentNullException.ThrowIfNull(way);
        return way.Kind == CrossWayKind.Buy ? "They go on a shopping list of their own. Nothing has to be planted."
            : automatic ? $"{Often(way)} you start a round, and EstateKeeper waters, {(way.Meals > 0 ? "fertilises, " : string.Empty)}harvests and plants. It adjusts the plan after every harvest."
            : $"{Often(way)} EstateKeeper shows you what to water, {(way.Meals > 0 ? "fertilise, " : string.Empty)}harvest and plant, and where. It adjusts the plan after every harvest.";
    }

    private static string Often(CrossWay way) => Visits(way) switch
    {
        < 2 => "Each day",
        2 => "Twice a day",
        (int)CrossFeeding.Hourly => "Each hour",
        var times => $"{HeaderWords.Capital(HeaderWords.Spelled(times))} times a day",
    };

    /// <summary>Gets how much better a way is with its Fish Meal: how many days sooner it's done, or how many more a month it gives when it keeps growing.</summary>
    /// <param name="way">The way.</param>
    /// <param name="none">The same way without any.</param>
    public static double Gain(CrossWay way, CrossWay none)
    {
        ArgumentNullException.ThrowIfNull(way);
        ArgumentNullException.ThrowIfNull(none);
        return way.Dates?.Flow is { } flow ? (flow.Weekly - none.Dates!.Flow!.Weekly) * CrossFlow.Month : none.Dates!.Days - way.Dates!.Days;
    }

    // What a gain that nobody would notice is called.
    private const string NotSooner = "Not sooner", AsMany = "About as many";

    /// <summary>Says a gain, such as "2.7 days sooner", "14 hours sooner" or "0.7 more a month".</summary>
    /// <param name="gain">The gain.</param>
    /// <param name="keeps">Whether the plan keeps growing.</param>
    public static string Gains(double gain, bool keeps) =>
        keeps ? gain < 0.05 ? AsMany : $"{Tenths(gain)} more a month"
        : gain * 24 < 0.5 ? NotSooner
        : Math.Round(gain, 1) < 1 ? $"{HeaderWords.Counted((int)Math.Round(gain * 24), "hour")} sooner"
        : $"{Tenths(gain)} days sooner";

    /// <summary>Says what another choice changes about a plan that's under way, such as "2.4 days sooner" or "9 hours later".</summary>
    /// <param name="then">How it goes on with the other choice.</param>
    /// <param name="goes">How it goes on as it is.</param>
    public static (string Words, bool Better) Changes(CrossPlanned then, CrossPlanned goes)
    {
        ArgumentNullException.ThrowIfNull(then);
        ArgumentNullException.ThrowIfNull(goes);
        var keeps = then.Use.Keeps;
        var gain = keeps ? (then.Weekly - goes.Weekly) * CrossFlow.Month : (((goes.Early - then.Early) + (goes.Late - then.Late)) / 2)?.TotalDays ?? 0;
        var words = Gains(Math.Abs(gain), keeps);
        return words == NotSooner ? ("About as long", false)
            : gain >= 0 ? (words, words != AsMany) : (words.Replace(" sooner", " later", StringComparison.Ordinal).Replace(" more ", " fewer ", StringComparison.Ordinal), false);
    }

    /// <summary>Says a number with one digit after the point.</summary>
    /// <param name="number">The number.</param>
    public static string Tenths(double number) => Math.Max(0, number).ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>
    /// Gets what Fish Meal has to do with the first two figures of a plan, the longest way to say it in front: how much sooner it's done,
    /// or how many more it gives, and how much of the cost it is.
    /// </summary>
    /// <param name="way">The way.</param>
    /// <param name="none">The same way without any.</param>
    /// <param name="meal">What the game calls Fish Meal.</param>
    public static (IReadOnlyList<string> Gain, IReadOnlyList<string> Costs) Fertilised(CrossWay way, CrossWay none, string meal)
    {
        ArgumentNullException.ThrowIfNull(way);
        ArgumentNullException.ThrowIfNull(none);
        if (way.Meals == 0)
        {
            return (["Without fertiliser"], [string.Empty]);
        }

        var flow = way.Dates?.Flow;
        var gains = Gains(Gain(way, none), flow is not null);
        string[] sooner = [$"{gains} with fertiliser", gains];
        if (flow is not null)
        {
            return (sooner, (long)Math.Round(flow.Each - none.Dates!.Flow!.Each) is > 0 and var each ? [$"{CrossPage.Nearly(each)} of it for fertiliser", $"{CrossPage.Nearly(each)} for fertiliser"] : [string.Empty]);
        }

        // What the player has already costs them nothing.
        var gil = way.Needs.Where(n => n.Item == TendPlan.Fertilizer).Sum(n => n.ToGet * (n.Offer.Costs ?? 0));
        var meals = $"{CrossPage.Nearly(way.Meals)} {meal}";
        return (sooner, gil > 0 ? [$"{CrossPage.Nearly(gil)} of it for {meals}", $"{CrossPage.Nearly(gil)} for {meals}"] : [$"With {meals}", meals]);
    }

    /// <summary>Says how a plan fertilises, such as "Twice a day".</summary>
    /// <param name="feeds">The choice.</param>
    public static string FedWords(CrossFeeding feeds) => feeds switch
    {
        CrossFeeding.None => "None",
        CrossFeeding.Daily => "Once a day",
        (CrossFeeding)2 => "Twice a day",
        CrossFeeding.Hourly => "Every hour",
        CrossFeeding.Start => "First 10 hours",
        _ => $"{(int)feeds} times a day",
    };

    /// <summary>Gets how much Fish Meal a plan takes and for how many crops: without their number so much of it is hard to believe.</summary>
    /// <param name="way">The way.</param>
    /// <param name="meal">What the game calls Fish Meal.</param>
    public static string MealsOf(CrossWay way, string meal)
    {
        ArgumentNullException.ThrowIfNull(way);
        var crops = (way.Dates?.Growths ?? []).Where(g => g.Meals > 0).Sum(g => g.Beds.Count);
        return way.Meals == 0 ? $"This plan uses no {meal}."
            : way.Dates?.Flow is not null ? $"This plan uses about {CrossPage.Nearly((long)Math.Ceiling(way.Meals / 52.0))} {meal} a week."
            : $"This plan uses about {CrossPage.Nearly(way.Meals)} {meal} for {HeaderWords.Counted(crops, "crop")}, because all the crops it crosses get some too.";
    }

    /// <summary>Gets what goes behind the number in "Fertilise each crop 2 times a day".</summary>
    /// <param name="feeds">The choice.</param>
    public static string TimesADay(CrossFeeding feeds) => feeds switch
    {
        CrossFeeding.Start => "every hour for its first 10 hours",
        CrossFeeding.Daily => "time a day",
        _ => "times a day",
    };

    /// <summary>Gets what's under a choice's bar, the longest way to say it in front.</summary>
    /// <param name="feeds">The choice.</param>
    public static IReadOnlyList<string> ShortOf(CrossFeeding feeds) => feeds switch
    {
        CrossFeeding.None => ["None", "0"],
        CrossFeeding.Start => ["First 10 h", "10 h"],
        _ => [$"{(int)feeds}"],
    };

    // How many visits a day the Fish Meal takes, or 0 when the plants say how often.
    private static int Visits(CrossWay way) => way.Meals > 0 ? FishMeal.TimesOf(way.Strategy.Feeds) ?? 0 : 0;

    /// <summary>Gets how often someone has to be at a garden when that's more than once a day, such as "two visits a day", or null.</summary>
    /// <param name="way">The way.</param>
    internal static string? VisitsADay(CrossWay way) => Visits(way) is > 1 and var times ? times == (int)CrossFeeding.Hourly ? "a visit an hour" : $"{HeaderWords.Spelled(times)} visits a day" : null;

    /// <summary>Gets the gardens a plan uses, in the order it starts in them.</summary>
    /// <param name="way">The way.</param>
    public static string GardensOf(CrossWay way)
    {
        ArgumentNullException.ThrowIfNull(way);
        var homes = (way.Dates?.Growths ?? []).Select(g => g.Patch.Home).Distinct().ToList();
        return homes.Contains(null) ? "A garden patch you still have to place" : GoalWords.Listed([.. homes.Select(h => HomeText.Name(h!))]);
    }

    /// <summary>Gets a plan's stages, such as "Six, then the Thavnairian Onions grow for ten days".</summary>
    /// <param name="way">The way.</param>
    /// <param name="aim">What the player wants.</param>
    /// <param name="names">What the game calls its crops.</param>
    public static string StagesOf(CrossWay way, CrossAim aim, CropNames names)
    {
        ArgumentNullException.ThrowIfNull(way);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(names);
        if (!aim.Crops || Crops.Find(aim.Target) is not { } crop)
        {
            return HeaderWords.Capital(HeaderWords.Spelled(way.Steps));
        }

        var buys = way.Strategy.BuysLast;
        var grows = aim with { Wanted = aim.Wanted - buys };
        var grow = $"the {CrossPage.Thing(grows, names)} {(grows.Wanted == 1 ? "grows" : "grow")} for {CrossPage.Days(TimeSpan.FromDays(Math.Ceiling(crop.Grows.TotalDays)))}";
        return $"{(way.Strategy.Crosses.Count == 0 ? $"One: {grow}" : $"{HeaderWords.Capital(HeaderWords.Spelled(way.Steps))}, then {grow}")}{(buys == 0 ? string.Empty : $", and you buy {HeaderWords.Spelled(buys)}")}";
    }

    /// <summary>Gets what the player has to do for a plan: how often they come by, and what happens when they don't.</summary>
    /// <param name="way">The way.</param>
    /// <param name="aim">What the player wants.</param>
    /// <param name="names">What the game calls its crops.</param>
    public static string PartOf(CrossWay way, CrossAim aim, CropNames names)
    {
        ArgumentNullException.ThrowIfNull(way);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(names);
        if (way.Dates is not { } dates)
        {
            return string.Empty;
        }

        var homes = Math.Max(1, dates.Growths.Select(g => g.Patch.Home?.Id).Distinct().Count());
        var often = (dates.Flow is { } flow ? flow.Visits / 7 / homes : dates.Visits / homes / Math.Max(1, dates.Days)) switch
        {
            >= 0.75 => "about once a day",
            >= 0.4 => "about every other day",
            var part => $"about every {HeaderWords.Spelled((int)Math.Round(1 / Math.Max(part, 0.01)))} days",
        };

        // What wilts first says how long a visit can wait.
        var grown = way.Strategy.Crosses.Values.SelectMany(r => new[] { r.One, r.Other }).Append(aim.Crops ? aim.Target : 0).Distinct().Select(Crops.Find).OfType<Crop>().Where(c => c.WiltHours is not null).ToList();
        var wilts = string.Empty;
        if (grown.Count > 0)
        {
            var hours = grown.Min(c => c.WiltHours!.Value);
            var who = aim.Crops && Crops.Find(aim.Target) is { } crop && crop.WiltHours == hours ? $"The {CrossPage.Thing(aim, names)} {(aim.Wanted == 1 ? "wilts" : "wilt")}" : "Some of its crops wilt";
            wilts = $" {who} after {hours} hours without water.";
        }

        var each = homes > 1 ? " to each garden" : string.Empty;
        return way.Meals > 0 && way.Strategy.Feeds == CrossFeeding.Start ? $"{HeaderWords.Capital(HeaderWords.Spelled(FishMeal.AtStart))} visits{each} whenever something is planted, one an hour, and otherwise {often}.{wilts}" : Visits(way) switch
        {
            0 => $"A visit{each} {often}.{wilts}",
            1 => $"A visit{each} every day.{wilts}",
            (int)CrossFeeding.Hourly => $"A visit{each} every hour, day and night.",
            var times => $"{HeaderWords.Capital(HeaderWords.Spelled(times))} visits a day{each}, about {HeaderWords.Spelled(24 / times)} hours apart.{wilts}",
        };
    }

    /// <summary>Gets why a way is recommended, how another one compares with it, or why none is and what would help.</summary>
    /// <param name="choice">The ways.</param>
    /// <param name="way">The way.</param>
    /// <param name="aim">What the player wants.</param>
    public static string Why(CrossChoice choice, CrossWay way, CrossAim aim)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(way);
        ArgumentNullException.ThrowIfNull(aim);
        if (choice.Best is not { } best)
        {
            return Missing(choice, aim);
        }

        var them = aim.Wanted == 1 ? "it" : "them";
        if (choice.All.Count == 1)
        {
            return $"{(aim.Wanted == 1 ? "It" : "They")} can't be grown from seeds you can get.";
        }

        var (buy, cheapest, grown) = (choice[CrossWayKind.Buy], choice[CrossWayKind.Cheapest], choice[CrossWayKind.Balanced]);
        if (way.Kind == CrossWayKind.Buy)
        {
            return best.Kind != CrossWayKind.Buy ? $"Ready at once, for about {CrossPage.Nearly(way.Spend - best.Spend)} gil more than the recommended plan."
                : $"Growing {them} yourself {(way.Spend > grown.Spend ? $"saves only about {CrossPage.Nearly(way.Spend - grown.Spend)} gil" : $"costs about {CrossPage.Nearly(grown.Spend - way.Spend)} gil more")} and takes {Takes(grown)}.";
        }

        if (!CrossChoice.Same(way, best))
        {
            return best.Kind != CrossWayKind.Buy ? HeaderWords.Capital($"{Compared(way, best, "the recommended plan")}.")
                : $"About {CrossPage.Nearly(Math.Abs(way.Spend - buy.Spend))} gil {(way.Spend < buy.Spend ? "less" : "more")} than buying {them}, and it takes {Takes(way)}.";
        }

        return (cheapest.Dates!.Middle - best.Dates!.Middle).TotalDays >= Same ? HeaderWords.Capital($"{Compared(best, cheapest, "the cheapest way")}.")
            : !buy.Works ? "It costs the least, and there are none on the market board."
            : buy.Spend >= best.Spend * 2 ? $"Growing costs far less than buying {them}."
            : $"About {CrossPage.Nearly(buy.Spend - best.Spend)} gil less than buying {them}.";
    }

    /// <summary>Gets what's to be compared with the plan that's shown, such as "Cheapest, fastest and buying", with what about them in front.</summary>
    /// <param name="choice">The ways.</param>
    /// <param name="way">The one that's shown.</param>
    public static IReadOnlyList<string> Others(CrossChoice choice, CrossWay way)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(way);
        var grows = choice.Shown.Count(s => s.Way.Kind != CrossWayKind.Buy);
        List<string> others = [.. choice.Shown.Where(s => !CrossChoice.Same(s.Way, way)).Select(s => CrossChoice.Same(s.Way, choice.Best) ? "recommended" : s.Way.Kind switch
        {
            CrossWayKind.Cheapest => "cheapest",
            CrossWayKind.Fastest => "fastest",
            CrossWayKind.Buy => "buying",
            _ => grows == 1 ? "growing" : "balanced",
        })];
        if (others.Count == 0)
        {
            return [];
        }

        var listed = HeaderWords.Capital(GoalWords.Listed(others));
        return [$"{listed}, with {(others.Count == 1 ? "its" : "their")} dates and costs", listed, "Dates and costs"];
    }

    /// <summary>Gets what the first stage takes, once that's known: "The first is 21 pieces for about 25,000 gil."</summary>
    /// <param name="stage">The first stage, or null while it isn't known.</param>
    /// <param name="offers">What everything costs for the plan.</param>
    public static string Supplies(PlanStage? stage, Func<uint, SeedOffer> offers)
    {
        const string List = "Each stage has its own shopping list, with places and prices.";
        var first = FirstTrip(stage, offers);
        return first.Length == 0 ? List : $"{List} {first}";
    }

    /// <summary>Gets what a plan's first shopping list is, or nothing while that isn't known.</summary>
    /// <param name="stage">The first stage, or null while it isn't known.</param>
    /// <param name="offers">What everything costs for the plan.</param>
    internal static string FirstTrip(PlanStage? stage, Func<uint, SeedOffer> offers)
    {
        ArgumentNullException.ThrowIfNull(offers);
        if (stage is null)
        {
            return string.Empty;
        }

        var gets = stage.Items.Where(i => i.Gets > 0).Select(i => (Count: i.Gets, Offer: offers(i.Item))).ToList();
        var buys = gets.Where(g => !g.Offer.ByHand).ToList();
        var pieces = buys.Sum(b => b.Count);
        return gets.Count == 0 ? "You have everything for the first."
            : pieces == 0 ? "Nothing has to be bought for the first."
            : buys.Exists(b => b.Offer.Price is null) ? $"The first is {HeaderWords.Counted(pieces, "piece")}."
            : $"The first is {HeaderWords.Counted(pieces, "piece")} for about {CrossPage.Nearly(buys.Sum(b => b.Count * b.Offer.Price!.Value))} gil.";
    }

    /// <summary>Gets how much of a plan can be gathered and what that's worth, or nothing when no way needs anything that can be.</summary>
    /// <param name="choice">All ways.</param>
    /// <param name="way">The way.</param>
    /// <param name="gathers">Whether it's gathered, and not bought.</param>
    /// <param name="forMe">What another plugin gathers for the player, with its names and when its spots are there. Null while the player gathers.</param>
    public static (string Title, string About) Gathering(CrossChoice choice, CrossWay way, bool gathers, IReadOnlyList<(uint Item, string Name, IReadOnlyList<GatherTime> Times)>? forMe = null)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(way);
        var kinds = way.CanGather;
        var keeps = way.Dates?.Flow is not null;

        // What a plan that keeps growing takes is counted for a year.
        var saves = kinds.Sum(n => n.ToGet * (n.Offer.Price ?? 0)) / (keeps ? 12 : 1);
        var month = keeps ? " a month" : string.Empty;

        // This way does without them, but others may be better than it once they're gathered.
        // Where the player has all of those already, the choice still stands: it holds for their next plan too.
        var has = way.Needs.Any(n => n.Offer.CanGather && n.ToGet == 0);
        return kinds.Count == 0 && !gathers && !choice.All.Any(w => w.Needs.Any(n => n.Offer.CanGather)) ? (string.Empty, string.Empty)
            : kinds.Count == 0 && has ? ("Some supplies can be gathered", $"You have all that this plan needs of them.{(gathers ? string.Empty : " Gathering may make another plan better.")}")
            : kinds.Count == 0 ? ("Some supplies can be gathered", gathers ? "This plan needs none of them." : "This plan needs none of them. Gathering may make another plan better.")
            : ($"{HeaderWords.Capital(HeaderWords.Spelled(kinds.Count))} {(kinds.Count == 1 ? "kind" : "kinds")} can be gathered",
                gathers && forMe is not null ? string.Join(" ", new[] { saves > 0 ? $"Saves about {CrossPage.Nearly(saves)} gil{month}." : string.Empty, $"{GatherPage.Name} gathers for one {(keeps ? "week" : "stage")} at a time.", GatherTime.Say(forMe) }.Where(s => s.Length > 0))
                : gathers ? $"{(saves > 0 ? $"{(kinds.Count == 1 ? "It's" : "They're")} worth about {CrossPage.Nearly(saves)} gil{month}. " : string.Empty)}The plan says what, where and how many."
                : saves > 0 ? $"{(kinds.Count == 1 ? "It counts" : "They count")} at the price to buy {(kinds.Count == 1 ? "it" : "them")}. Gathering {(kinds.Count == 1 ? "it" : "them")} saves about {CrossPage.Nearly(saves)} gil{month}, and may change what the plan crosses." : "Not on the market board right now.");
    }

    /// <summary>
    /// Gets what a player needs before their first plan can begin, or nothing when they have a patch: a house with a yard,
    /// the patch, and putting it up.
    /// </summary>
    /// <param name="homes">Their homes, and those shared with them.</param>
    /// <param name="sizeOf">Gets the size of a home's plot, or null when it isn't known.</param>
    /// <param name="merchant">What a merchant takes for a deluxe patch, or null when none sells it.</param>
    /// <param name="board">What a deluxe patch costs on the market board, or null.</param>
    /// <param name="owned">How many patches they have in their bags or stored.</param>
    public static IReadOnlyList<GardenStep> First(IEnumerable<Estate> homes, Func<Estate, PlotSize?> sizeOf, long? merchant, long? board, int owned)
    {
        ArgumentNullException.ThrowIfNull(homes);
        ArgumentNullException.ThrowIfNull(sizeOf);

        // The one with room for the most, and the player's own before a shared one.
        var yard = homes.Where(h => h.Kind is EstateKind.PersonalHouse or EstateKind.FreeCompanyHouse).OrderByDescending(sizeOf).ThenBy(h => h.Shared).ThenBy(h => h.Kind).FirstOrDefault();
        var room = yard is null ? null : sizeOf(yard);
        return
        [
            new("A house with a yard", yard is null ? "A small house has room for one patch, a medium one for two and a large one for three."
                : room is { } size ? $"{HomeText.Name(yard)}, a {Lower(size.ToString())} house. It has room for {size switch { PlotSize.Small => "one patch", PlotSize.Medium => "two patches", _ => "three patches" }}."
                : $"{HomeText.Name(yard)}.", yard is not null),
            new("A deluxe garden patch", owned > 0 ? "You have one."
                : merchant is { } gil && !(board < gil) ? string.Create(CultureInfo.InvariantCulture, $"Eight beds, {gil:N0} gil at the Housing Merchant in any residential district.")
                : board is { } price ? $"Eight beds, about {CrossPage.Near(price)} gil on the market board."
                : "Eight beds. None on the market board right now.", owned > 0),
            new("Place it in the yard", "In the game's housing menu. EstateKeeper sees it the next time you stand there.", false),
        ];
    }

    // Why no way is recommended, and what would help.
    private static string Missing(CrossChoice choice, CrossAim aim)
    {
        if (choice.All.Where(w => w.Works).MinBy(w => w.Spend) is not { } least)
        {
            return string.Empty;
        }

        var limited = choice.Limit is { } limit && limit < choice.Purse;
        List<string> helps = [];
        helps.AddRange(limited ? ["raise the limit"] : []);
        helps.AddRange(least.CanGather.Any(n => n.Offer.Costs > 0) ? ["gather supplies yourself"] : []);
        helps.AddRange(aim.Wanted > 1 ? ["ask for fewer"] : []);
        helps.AddRange(aim.Crops ? ["ask only for the seeds"] : []);
        var help = helps.Count == 0 ? string.Empty : $" It helps to {(helps.Count == 1 ? helps[0] : $"{string.Join(", ", helps.SkipLast(1))} or {helps[^1]}")}.";
        return $"The least it takes is about {CrossPage.Near(least.Spend, up: true)} gil, and {(limited ? "your limit is" : "you have")} {CrossPage.Near(limited ? choice.Limit!.Value : choice.Purse)}.{help}";
    }

    private static string Takes(CrossWay way) => CrossPage.Weeks(way.Dates!.Middle - way.From);

    // How much later and dearer one way is than another.
    private static string Compared(CrossWay way, CrossWay other, string name)
    {
        var (days, gil) = (way.Dates!.Middle - other.Dates!.Middle, way.Spend - other.Spend);
        var than = Math.Abs(days.TotalDays) >= Same ? $"{CrossPage.Weeks(days.Duration())} {(days > TimeSpan.Zero ? "later" : "sooner")} than {name}" : $"ready at about the same time as {name}";
        return gil == 0 ? than : $"{than}, for about {CrossPage.Nearly(Math.Abs(gil))} gil {(gil < 0 ? "less" : "more")}";
    }

    private static string Lower(string words) => words.Length == 0 ? words : $"{char.ToLowerInvariant(words[0])}{words[1..]}";
}
