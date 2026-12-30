using System.Text.RegularExpressions;

namespace EstateKeeper.Core.Asking;

/// <summary>Understands "Why?", and "How do you know?" (Renomaly, 2026-12-27: "All of them!").</summary>
public sealed partial class QuestionReader
{
    /// <summary>Whether it asks for a reason, and of what: the topic it would be as a question. What it doesn't know a reason for stays the question it was.</summary>
    private bool Why(AskWords w, ref Asked q)
    {
        if (BareWhy().IsMatch(w.Text))
        {
            q = q with { About = AskTopic.Unknown };
            return true;
        }

        // "How do you know when my onions are ready?" is about when they are.
        if (Doubt().Match(w.Text) is { Success: true } doubt)
        {
            var inner = q;
            var topic = TopicOf(AskWords.Of(doubt.Groups["about"].Value, nameWords), ref inner);
            q = inner with { About = topic };
            return topic is not (AskTopic.Unknown or AskTopic.Foreign or AskTopic.Hello or AskTopic.WhoAreYou or AskTopic.WhatCanYouDo or AskTopic.Chat or AskTopic.Setting or AskTopic.Why);
        }

        if (!w.Says(@"^(\w+ ){0,4}(why|how come)\b") || Reason(w, q) is not { } about)
        {
            return false;
        }

        if (about == AskTopic.Price)
        {
            // "Why is a Glade Mansion Wall so expensive?" names the item, like "how much is" does.
            var item = Regex.Replace(ItemIn(w), @"\b(why|how come|so|that|too|very|expensive|costly|dear|cheap|much|now|suddenly|this)\b", " ").Trim();
            q = q with { Rest = Original(q.Text, Regex.Replace(ListStart().Replace(Regex.Replace(item, @"\s+", " "), string.Empty), @"^(is|are|do|does) ", string.Empty).Trim()) };
        }

        q = q with { About = about };
        return true;
    }

    private static AskTopic? Reason(AskWords w, Asked q)
    {
        var plot = w.Has("plot") || q.PlotNumber is not null;
        var crop = q.Crops.Count > 0;
        if (w.Says(@"\b(not|never|no) (\w+ ){0,3}(tell|told|remind|reminded|warn|warned|notify|notified|notifications?|reminders?|alerts?|alerted|hear|sound)\b"))
        {
            return AskTopic.Remind;
        }

        if (w.Says(@"\b(not|not able to|unable to) (\w+ )?(travel|teleport|tp|take me|bring me|go there|go home)\b|\btravel(ling)?( buttons?)? (is |are )?(not|blocked|off|grey|gr[ae]yed|disabled)\b"))
        {
            return AskTopic.Travel;
        }

        if (w.Says(@"\b(run|trip|shopping|shop|buy|buying|bought)\b") && w.Says(@"\b(stop|stopped|stopping|end|ended|interrupted|cancelled|canceled|abort(ed)?|fail(ed)?|cut|give up|gave up|quit|not (\w+ ){0,3}(buy|bought|get|got|finish|finished|everything|all))\b") && !crop)
        {
            return AskTopic.ToBuy;
        }

        if (w.Has("visit") || w.Says(@"\b(have to|must|need to) (go|visit)\b"))
        {
            return AskTopic.Visits;
        }

        if (w.Has("chance") || w.Says(@"\bhow likely\b"))
        {
            return AskTopic.Chances;
        }

        if ((w.Has("lost") || w.Says(@"\b(not|never) (\w+ )?(win|won)\b")) && !w.Has("house", "home", "crop", "plant"))
        {
            return AskTopic.Entries;
        }

        if (plot && w.Says(@"\b(recommend\w*|suggest\w*|best|better|pick\w*|choose|chose|first|top|good|expect\w*|estimate\w*)\b"))
        {
            return AskTopic.Plot;
        }

        if (w.Has("growplan") || (w.Says(@"\bplan\b") && !w.Has("lottery")))
        {
            return AskTopic.Plans;
        }

        // What's grown for a plan or in a bed. "Why isn't my crop growing?" is about how gardening works.
        var garden = crop || w.Has("garden", "patch", "pot");
        if (garden && w.Says(@"\bnot (\w+ ){0,3}(ready|ripe|done|finished)\b|\b(so|that|too|this) (long|slow|slowly|late)\b|\b(long|slow|late)$"))
        {
            return AskTopic.Ready;
        }

        if (garden && w.Says(@"\b(need|needs|want|wants) (\w+ ){0,3}water(ing|ed)?\b|\bwater (\w+ ){0,4}(again|already|so often|so soon|now)\b"))
        {
            return AskTopic.Water;
        }

        // A "Glade Mansion Wall" is something to buy, although a mansion is a house.
        return !plot && !w.Says(@"\b(house|home)\b") && w.Says(@"\b(expensive|costly|dear|cheap|cost so much|costs so much|cost that much|costs that much|priced?)\b") ? AskTopic.Price : null;
    }

    /// <summary>Whether it asks for the reason of what was just said: "Why?", or "Why is it so low?" with nothing in it that says what.</summary>
    private static bool Wonders(AskWords words, Asked question) =>
        question is { Topic: AskTopic.Why, About: AskTopic.Unknown }
        || (question.Topic is AskTopic.Unknown or AskTopic.Foreign && question is { Crops.Count: 0, Homes.Count: 0, PlotNumber: null, Districts.Count: 0 } && words.All.Count <= 9
            && words.Says(@"^(\w+ ){0,3}(why|how come)\b.*\b(it|that|this|they|them|those|these|so|there|then|first)\b"));

    /// <summary>Gets the question for the reason of what was answered before.</summary>
    private static Asked WhyOf(Asked question, Asked before) => before with
    {
        Text = question.Text,
        Topic = AskTopic.Why,
        About = before.Topic == AskTopic.Why ? before.About : before.Topic,
        GoesOn = true,
    };

    // Nothing but the wish for a reason.
    [GeneratedRegex(@"^(?:(?:and|but|so|ok|okay|hm+|wait|well|oh|huh|please|caretaker|tell me|explain) )*(?:why|how come|how so|why not|why (?:is|was|are|were|do|does|did) (?:that|this|it|so|they)(?: so| the case| like that)?|why (?:do|did|would) you (?:say|think|believe|know)(?: that| so| this)?|why (?:that|this|those|these)(?: one| ones| plot| crop| date| order| first| home| house)?|why (?:then|there|so|first|now|so (?:long|late|low|high|many|few|much|little|soon|early|slow|expensive|cheap))|why (?:does|do|is|are|will|would|did|has|should) (?:it|that|this|they|i|we) (?:\w+ ){0,3}(?:so |that |this |too )?(?:long|late|low|high|many|few|much|little|soon|early|slow|expensive|cheap|first|then|there)|how do you know(?: that| this| it| all that)?|how (?:did|do) you (?:get|work out|work|figure out|figure|come up with|calculate|estimate) (?:that|this|it)(?: out)?|how (?:is|was) (?:that|this|it) (?:calculated|worked out|estimated)|where (?:do|did) you (?:get|have|know) (?:that|this|it)(?: from)?|where (?:does|did) (?:that|this|it) come from|are you (?:really )?sure(?: about (?:that|this|it))?|how sure are you(?: about (?:that|this|it))?|really|says who|based on what|what is (?:that|this|it) based on|what makes you (?:say|think)(?: that| so| this)?|explain (?:that|this|it|why))$", RegexOptions.CultureInvariant)]
    private static partial Regex BareWhy();

    [GeneratedRegex(@"^(?:\w+ ){0,2}(?:how (?:do|can|could) you (?:know|tell|be sure)|how sure are you|are you sure|what makes you (?:think|say)|why do you (?:think|say|believe)) (?:that |about )?(?<about>\w+ .+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Doubt();
}
