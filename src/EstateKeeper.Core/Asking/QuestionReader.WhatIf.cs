using System.Globalization;
using System.Text.RegularExpressions;

namespace EstateKeeper.Core.Asking;

/// <summary>Understands "What if?": what would change if something were otherwise (Renomaly, 2026-12-27: "All of them!").</summary>
public sealed partial class QuestionReader
{
    /// <summary>Whether it supposes something that Caretaker can work out. "What if I lose?" asks how something works, and stays that.</summary>
    private bool WhatIf(AskWords w, ref Asked q)
    {
        if (!Supposes().IsMatch(w.Text) || SupposedIn(w, q) is not { } supposed)
        {
            return false;
        }

        if (supposed is { Kind: SupposedKind.Craft, All: false })
        {
            var item = Regex.Replace($" {w.Typed} ", @"\b(what|if|happens|would|happen|suppose|say|it|be|is|craft|crafted|crafting|make|made|making|myself|self|instead|rather|than|or|buying|cheaper|better|better off|should|worth|of|and|from|the|this|that|them|materials|on|marketboard|have|someone|one)\b", " ");
            q = q with { Rest = Original(q.Text, Regex.Replace(ListStart().Replace(PriceNoise().Replace(item, " ").Trim(), string.Empty), @"\s+", " ").Trim()) };
        }

        q = q with { If = supposed };
        return true;
    }

    /// <summary>"What if I craft it myself?" is about what was asked before, and "And twice a day?" supposes the same with another number.</summary>
    private Asked? SupposesFrom(AskWords words, Asked question, Asked before)
    {
        if (question.If is { } supposed)
        {
            var plot = question.PlotNumber is null && !question.This && supposed.Kind is SupposedKind.MoreEntries or SupposedKind.EntriesInAll or SupposedKind.Characters;
            return question with
            {
                Rest = supposed is { Kind: SupposedKind.Craft, All: false } && question.Rest.Length == 0 ? before.Rest : question.Rest,
                Crops = supposed.Kind is SupposedKind.Fertilise or SupposedKind.BuyInstead && question.Crops.Count == 0 ? before.Crops : question.Crops,
                Homes = supposed.Kind is SupposedKind.Away or SupposedKind.NoWater && question.Homes.Count == 0 ? before.Homes : question.Homes,
                Districts = plot && question.Districts.Count == 0 ? before.Districts : question.Districts,
                Ward = plot ? question.Ward ?? before.Ward : question.Ward,
                PlotNumber = plot ? before.PlotNumber : question.PlotNumber,
                This = question.This || (plot && before.This),
            };
        }

        var asks = before.If?.Kind switch
        {
            SupposedKind.Fertilise => "what if i fertilise {0}",
            SupposedKind.Away => "what if i am away {0}",
            SupposedKind.MoreEntries => "what if {0} people enter",
            SupposedKind.Characters => "what if i enter with {0} characters",
            SupposedKind.Save => "what if i save {0}",
            _ => null,
        };
        if (asks is null || words.All.Count > 9)
        {
            return null;
        }

        var more = Regex.Replace(words.Text, @"^(and |or |but |what about |how about |what of |then |with |only )+", string.Empty);
        return Read(string.Format(CultureInfo.InvariantCulture, asks, more)) is { If: { } again } said && again.Kind == before.If!.Kind && (again.Number ?? (object?)again.Time ?? again.Until ?? (object?)again.UntilDate) is not null
            ? SupposesFrom(words, said, before)! with { Text = question.Text, GoesOn = true } : null;
    }

    private static Supposed? SupposedIn(AskWords w, Asked q)
    {
        if (w.Has("fertiliser"))
        {
            return new(SupposedKind.Fertilise) { Number = TimesADay(w) };
        }

        if (q.MaxPrice is not null && Every().Match(w.Text) is { Success: true } every && w.Says(@"\b(save|saving|put aside|put away|set aside|earn|make|get|farm)\b"))
        {
            return new(SupposedKind.Save) { Time = Length(1, every.Groups["unit"].Value) };
        }

        if (AwayFor(w) is { } away)
        {
            return away;
        }

        if (w.Says(@"\b(not|never|no longer|stop|forget to|forgot to) (\w+ )?water(ing|ed)?\b"))
        {
            return new(SupposedKind.NoWater);
        }

        if (w.Says(@"\b(craft|crafted|crafting)\b|\bmake (it|them|this|that|everything|all|one) (myself|instead)\b"))
        {
            return new(SupposedKind.Craft) { All = w.Says(@"\b(everything|all|as much as|the whole|the rest|my list|my shoppinglist)\b") };
        }

        if (w.Says(@"\b(buy|bought|buying)\b") && (q.Crops.Count > 0 || w.Has("growplan", "seed", "garden", "grow", "plant")) && w.Says(@"\b(instead|rather|cheaper|better)\b"))
        {
            return new(SupposedKind.BuyInstead);
        }

        // Before the people who enter, because "two more of my characters" are both.
        var mine = w.Says(@"\b(my|our|own|with) (\w+ ){0,4}(characters?|alts?)\b|\b(both|all|every|each|\d+) (of )?(my |our )?(\w+ )?(characters?|alts?)\b|\bi enter(ed)? (twice|\d+ times|with \d+|with (all|both|everyone|everybody|another|a second))\b|\b(we|both of us) (all |both )?(enter|entered|go for|try)\b|\bsame plot\b|\beach (enter|entered|go|went|take|try|tried)?\b.*\b(own|other|another|different)\b");
        if (mine && w.Says(@"\b(enter|entered|entering|go for|try|tried|bid|on|same|different|each|too|also|join)\b"))
        {
            return new(SupposedKind.Characters)
            {
                Number = w.Says(@"\b(both|twice|another|a second)\b") ? 2 : OwnNumber().Match(w.Text) is { Success: true } own ? int.Parse(own.Groups["n"].Value, CultureInfo.InvariantCulture) : null,
                All = w.Says(@"\b(all|every|everyone|everybody|each|we)\b"),
                Together = w.Says(@"\b(same|one|a single|this|that) (plot|house)\b|\btogether\b|\bboth (on|for) (it|this|that)\b") ? true : w.Says(@"\b(different|separate|other|another|several|own|2|3|4) (plots?|houses?)\b|\bspread\b|\bsplit\b|\bapart\b|\beach (\w+ )?(their|its|an) (own|other)\b") ? false : null,
            };
        }

        if (w.Says(@"\b(nobody|no one|noone) (else |other )?(\w+ )?(enter|enters|entered|bid|bids|joins?|comes?|wants?)\b|\bi am the only\b"))
        {
            return new(SupposedKind.MoreEntries) { Number = 0 };
        }

        if (MorePeople().Match(w.Text) is { Success: true } more)
        {
            return new(SupposedKind.MoreEntries) { Number = more.Groups["n"].Value is ['a' or 'o', ..] ? 1 : int.TryParse(more.Groups["n"].Value, CultureInfo.InvariantCulture, out var number) ? number : null };
        }

        if (InAll().Match(w.Text) is { Success: true } all)
        {
            return new(SupposedKind.EntriesInAll) { Number = int.Parse(all.Groups["n"].Value, CultureInfo.InvariantCulture) };
        }

        return (q.PlotNumber is not null || q.Sizes.Count > 0 || q.Districts.Count > 0 || w.Says(@"\b(this|that|another|a different) (one|plot)\b")) && w.Says(@"\b(enter|entered|go for|go to|bid|choose|pick|take|switch|try|went for|chose|change to|instead)\b") ? new(SupposedKind.OtherPlot) : null;
    }

    /// <summary>"4 times a day", "every six hours", "twice a day" or "not at all". Null for "more".</summary>
    private static int? TimesADay(AskWords w)
    {
        if (w.Says(@"\b(not|never|without|stop|no)\b"))
        {
            return 0;
        }

        if (DayTimes().Match(w.Text) is { Success: true } times)
        {
            return Math.Clamp(int.Parse(times.Groups["n"].Value, CultureInfo.InvariantCulture), 0, 24);
        }

        if (HoursApart().Match(w.Text) is { Success: true } hours)
        {
            return Math.Max(1, 24 / Math.Clamp(int.Parse(hours.Groups["n"].Value, CultureInfo.InvariantCulture), 1, 24));
        }

        return w.Says(@"\b(hourly|every hour|each hour|once an hour|an hour)\b|\ball the time\b|\bas (much|often) as (possible|i can)\b") ? 24
            : w.Says(@"\btwice\b") ? 2
            : w.Says(@"\b(once|daily|every day|each day|a day)\b") ? 1 : null;
    }

    private static Supposed? AwayFor(AskWords w)
    {
        // "What happens if I don't visit my house?" is about how demolition works, unless it says for how long.
        var length = ForLength().Match(w.Text);
        var (day, date) = (UntilDay().Match(w.Text), UntilDate().Match(w.Text));
        var says = length.Success || day.Success || date.Success || w.Says(@"\b(over|for) (the |a )?(long )?weekend\b");
        var gone = w.Says(@"\b(am|are|go|going|be|being|was) (\w+ )?(away|gone|offline|out|off|travelling|abroad)\b|\b(holiday|holidays|vacation)\b|\b(not|stop|stopped|quit) (be able to |\w+ )?(play|playing|login|log in|logging in|online)\b|\btake a break\b|\bno internet\b");
        if (!gone && !(says && w.Says(@"\b(not|never) (\w+ ){0,2}(water|harvest|visit|go|come|look|tend|be there|be here)\b")))
        {
            return null;
        }

        Supposed away = new(SupposedKind.Away);
        return length.Success ? away with { Time = Length(length.Groups["n"].Value switch { "a" or "an" or "one" or "the" or "" => 1, "few" => 3, "couple" => 2, var n => int.Parse(n, CultureInfo.InvariantCulture) }, length.Groups["unit"].Value) }
            : day.Success ? away with { Until = Enum.Parse<DayOfWeek>(day.Groups["day"].Value, ignoreCase: true) }
            : date.Success ? away with { UntilDate = DateOf(date) }
            : says ? away with { Time = TimeSpan.FromDays(3) }
            : w.Says(@"\btomorrow\b") ? away with { Time = TimeSpan.FromDays(2) } : away;
    }

    private static (int Day, int Month)? DateOf(Match date) =>
        int.Parse(date.Groups["d"].Value, CultureInfo.InvariantCulture) is >= 1 and <= 31 and var day && Array.FindIndex(Months, m => date.Groups["m"].Value.StartsWith(m, StringComparison.Ordinal)) is >= 0 and var month ? (day, month + 1) : null;

    private static readonly string[] Months = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    // Nobody plans further than a year ahead here.
    private static TimeSpan Length(int number, string unit) => TimeSpan.FromDays(Math.Min(366, number * (unit switch { "hour" => 1 / 24.0, "week" => 7, "month" => 30, "year" => 365, _ => 1.0 })));

    [GeneratedRegex(@"\bwhat (?:\w+ ){0,3}if\b|^(?:and |but |so |or )?if\b|\b(?:suppose|supposing|imagine|let us say)\b|\b(?:better|worse|cheaper|faster|sooner|quicker|worth it|worth|more likely|help|matter|difference) (?:off )?(?:if|to|when)\b|\bhow (?:much|many) (?:\w+ ){0,3}(?:sooner|faster|quicker|earlier|longer|later|better|worse|cheaper|difference)\b.*\b(?:if|with|when)\b|\bshould i (?:craft|make) .*\bor\b|\b(?:craft|crafting) .*\bor (?:to )?(?:buy|buying)\b|\b(?:buy|buying) .*\bor (?:to )?(?:craft|crafting|grow|growing)\b|\bwhat about if\b", RegexOptions.CultureInvariant)]
    private static partial Regex Supposes();

    [GeneratedRegex(@"\b(?:a|per|each|every) (?<unit>day|week|month)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Every();

    [GeneratedRegex(@"\b(?<n>\d+|another|an|a|one|some|many|lots of|few|even)? ?(?:more|other|extra|additional|new|another) (?:people|players?|entries|entry|persons?|bids?|bidders?|others|applicants?|enter|join|bid|come|competitors?)\b|\b(?<n>\d+) (?:people|players|others) (?:more |also |still )?(?:enter|join|bid|come)\b", RegexOptions.CultureInvariant)]
    private static partial Regex MorePeople();

    [GeneratedRegex(@"\b(?:it|this|that|plot|there) (?:\w+ ){0,3}(?:gets?|has|have|had|got|are|were|reaches|ends? (?:up )?(?:with|at)|closes (?:with|at)|goes (?:up )?to) (?<n>\d+)\b(?: (?:entries|entry|people|players|bids?))?", RegexOptions.CultureInvariant)]
    private static partial Regex InAll();

    [GeneratedRegex(@"\b(?<n>\d+) (?:of )?(?:my |our |more )?(?:\w+ )?(?:characters?|alts?)\b|\bwith (?<n>\d+)\b|\b(?<n>\d+) times\b", RegexOptions.CultureInvariant)]
    private static partial Regex OwnNumber();

    [GeneratedRegex(@"\b(?<n>\d+) ?(?:x|times) (?:a|per|each|every) day\b|\b(?<n>\d+) (?:fishmeals?|fertili[sz]ers?)? ?(?:a|per|each|every) day\b", RegexOptions.CultureInvariant)]
    private static partial Regex DayTimes();

    [GeneratedRegex(@"\bevery (?<n>\d+) hours?\b", RegexOptions.CultureInvariant)]
    private static partial Regex HoursApart();

    [GeneratedRegex(@"\b(?:for |in |after |the next |over )?(?:a |the |another |about |around |up to )*(?<n>\d+|an?|one|few|couple)?(?: of| more| whole| or so)? ?(?<unit>hour|day|week|month|year)s?\b(?<!\bevery \w+|\beach \w+|\bper \w+)", RegexOptions.CultureInvariant)]
    private static partial Regex ForLength();

    [GeneratedRegex(@"\b(?:until|till|til|before) (?:next |this )?(?<day>monday|tuesday|wednesday|thursday|friday|saturday|sunday)\b", RegexOptions.CultureInvariant)]
    private static partial Regex UntilDay();

    [GeneratedRegex(@"\b(?:until|till|til|before) (?:the )?(?:(?<d>\d{1,2})(?:st|nd|rd|th)? (?:of )?(?<m>jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)\w*|(?<m>jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)\w* (?:the )?(?<d>\d{1,2})(?:st|nd|rd|th)?)\b", RegexOptions.CultureInvariant)]
    private static partial Regex UntilDate();
}
