using System.Globalization;
using System.Text.RegularExpressions;

namespace EstateKeeper.Core.Asking;

/// <summary>What a question wants to know. The first rule that fits decides, so the plainest signs come first.</summary>
public sealed partial class QuestionReader
{
    private AskTopic TopicOf(AskWords w, ref Asked q)
    {
        var asks = w.Says(@"^(and |so |ok |okay |hey |hi |please |caretaker |can you tell me |could you tell me |do you know |tell me )*(what|when|where|which|why|who|how|is|are|am|do|does|did|will|can|could|should|has|have|would)\b") && !w.Says(@"^(please )?(can|could|would|will) you (please )?(?!tell|explain|say|know)");
        var crop = q.Crops.Count > 0;
        var home = q.Homes.Count > 0;

        if (Job(w, ref q))
        {
            return AskTopic.SwitchJob;
        }

        if (Talk(w, q) is { } talk)
        {
            return talk;
        }

        // A reminder for a time can be about anything, a raid or dinner too.
        if (Timed(w, asks, ref q))
        {
            return AskTopic.Remind;
        }

        if (Kept(w, ref q) is { } kept)
        {
            return kept;
        }

        if (Help(w, ref q) is { } help)
        {
            return help;
        }

        if (!crop && !home && Strange(w))
        {
            return AskTopic.Foreign;
        }

        // What it should do.
        if (w.Says(@"\btour\b|\bnew here\b|\b(where|how) (do|should|can) i (start|begin)\b(?!.*\b(garden|gardening|grow|lottery|plot)\b)|\bhow (do i|to|does) (use )?(estatekeeper|this plugin)( work)?\b|\bgetting started\b|\bfirst time\b"))
        {
            return AskTopic.Tour;
        }

        if (Reminder(w, ref q) is { } reminder)
        {
            return reminder;
        }

        if (Settings(w, asks))
        {
            q = q with { Rest = Left(w, SettingNoise) };
            return AskTopic.Setting;
        }

        if (Listing(w, asks, ref q))
        {
            return AskTopic.AddToList;
        }

        if (w.Has("watch") && !w.Has("watchlist") && !w.Says(@"\b(am i|i am|do i|i) watch|\bwatched\b") && (!asks || w.Says(@"^(can|could) you")))
        {
            return AskTopic.Watch;
        }

        if ((w.Has("watchlist") && w.Has("add") && !asks) || w.Says(@"\bkeep (an |your )eyes? on\b"))
        {
            return AskTopic.Watch;
        }

        if (w.Has("watchlist") || (w.Has("watch") && w.Says(@"\bwatch(ing|ed)\b")))
        {
            return AskTopic.Watched;
        }

        if (!asks && w.Says(@"\b(travel|teleport|tp|take me|bring me|port me|go) ?(me )?(to|home|there|back)\b|^(travel|teleport|tp)\b") && Page(w) is null)
        {
            return AskTopic.Travel;
        }

        if (!asks && w.Says(@"\b(open|go to|bring up|switch to|take me to|show me|show)\b") && !crop && Page(w) is { } page)
        {
            q = q with { Rest = page };
            return AskTopic.Open;
        }

        if (w.Says(@"^where (is|are|can i find|do i find) (the |my )?") && !crop && !home && Page(w) is { } place && !w.Has("setting", "change"))
        {
            q = q with { Rest = place };
            return AskTopic.Open;
        }

        if (WhatIf(w, ref q))
        {
            return AskTopic.WhatIf;
        }

        if (Why(w, ref q))
        {
            return AskTopic.Why;
        }

        if (Bug(w))
        {
            return AskTopic.Bug;
        }

        if (Away(w))
        {
            return AskTopic.Away;
        }

        if (WhatNow(w, q))
        {
            q = q with { About = w.Has("garden", "plant", "patch") ? AskTopic.Growing : w.Has("lottery", "plot", "entry") ? AskTopic.Entries : AskTopic.Unknown };
            return AskTopic.WhatNow;
        }

        if (crop && !asks && w.Says(@"\b(i|we) (want|wanna|need|would like|wish)\b|^(please |can you |could you |let us |lets |let )*(grow|plant|make|get|give|farm|produce|plan|start|keep|create|set up)\b|\bplan (for|to)\b|^(ten|\d+) ") && !w.Has("soil") && !w.Says(@"\b(to )?(cross|know|sell|harvest|water)\b"))
        {
            return AskTopic.Grow;
        }

        if (!crop && w.Says(@"\bwhat (is |are )?(sells?|selling) (the )?(best|most|well)\b"))
        {
            return AskTopic.WorthGrowing;
        }

        return Garden(w, q, asks, crop, home) is { } garden and not AskTopic.Unknown ? Fill(garden, w, ref q)
            : !w.Says(@"\bhow much more\b") && Costs(w, ref q) ? AskTopic.Price
            : w.Says(@"\bafford\b|\bhow much more\b") ? AskTopic.Goal
            : Hunt(w, ref q, asks, home) is { } hunt and not AskTopic.Unknown ? hunt
            : Homes(w, q, home) is { } mine and not AskTopic.Unknown ? mine
            : Shopping(w, ref q, asks) is { } shopping and not AskTopic.Unknown ? shopping
            : crop ? AskTopic.AboutCrop
            : home ? AskTopic.Homes
            : w.All.Any(settingWords.Contains) ? AskTopic.Setting
            : OurWords.In(w) && !Strange(w) ? AskTopic.Unknown
            : AskTopic.Foreign;
    }

    private static AskTopic Fill(AskTopic topic, AskWords w, ref Asked q)
    {
        if (topic == AskTopic.GardenHow)
        {
            q = q with { Guide = GuideOf(w) };
        }

        return topic;
    }

    private static AskTopic? Talk(AskWords w, Asked q)
    {
        if (q.Projects.Count == 0 && Chatter.Of(w) is { } chat)
        {
            return chat.Kind switch
            {
                ChatKind.Hello => AskTopic.Hello,
                ChatKind.Goodbye => AskTopic.Goodbye,
                ChatKind.WhoAreYou => AskTopic.WhoAreYou,
                _ => AskTopic.Chat,
            };
        }

        var few = w.All.Count <= 6;
        if (w.Says(@"\bwho (are|is) (you|caretaker)\b|\bwhat are you\b|\bwhat is your name\b|\bare you (real|a bot|an ai|human|a robot|alive|chatgpt)\b|\btell me about (yourself|you)\b|\bwho made you\b"))
        {
            return AskTopic.WhoAreYou;
        }

        if (w.Says(@"\bwhat (can|do|could) (you|i ask|caretaker)( do| know| ask| help| answer)*( you)?( about| with| me)*\b(?!.*\b(garden|plot|onion|seed|recommend|suggest|think)\b)|^help( me)?$|\bhow (can|do) you help\b|\bwhat (questions|else) can\b"))
        {
            return AskTopic.WhatCanYouDo;
        }

        // Not the Morning Glories.
        if (w.Says(@"^(a )?(very )?(good )?(morning|evening|afternoon|day)( to you)?( caretaker| there| friend)?$"))
        {
            return AskTopic.Hello;
        }

        if (few && !OurWords.In(w) && q.Crops.Count == 0 && q.Homes.Count == 0)
        {
            if ((w.Has("thanks") && !w.Says(@"\b(not|no|what|which|who|where|how|why|when)\b")) || w.Says(@"^(very )?(good|well) (job|done|work|answer|bot|one)\b"))
            {
                return AskTopic.Thanks;
            }

            if (w.Has("bye") && w.All.Count <= 3)
            {
                return AskTopic.Goodbye;
            }

            if (w.Has("hello") || w.Says(@"^good (morning|evening|afternoon|day)\b|^how are you\b|\bhow is it going\b"))
            {
                return AskTopic.Hello;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether it asks to be reminded at a time: "remind me in 2 hours", "set a reminder for 9pm". A time alone does too, "every
    /// day at 9am", and so does one with something to do: "at 9pm check the placard".
    /// </summary>
    private static bool Timed(AskWords w, bool asks, ref Asked q)
    {
        if (AskedTime.Find(w.Text) is not { Time: { } time, Words: var words })
        {
            return false;
        }

        // What's left without the time is what it's about, as the player wrote it.
        var left = RemindNoise().Replace(w.Without(q.Text, words), " ").Trim();
        if (!(Reminds().IsMatch(w.Text) || (time.In is not null && Timer().IsMatch(w.Text)))
            && !(!left.Any(char.IsLetterOrDigit) && (time.Clock is not null || time.In is not null || time.Again))
            && !(!asks && time.Clock is not null && (time.Again || words[0].From == 0)))
        {
            return false;
        }

        q = q with { About = AskTopic.Unknown, When = time, Rest = left };
        return true;
    }

    // What was asked for before: "what are my reminders", "cancel the one about the raid". Turning the usual ones off is a setting.
    private static AskTopic? Kept(AskWords w, ref Asked q)
    {
        if (ListsReminders().IsMatch(w.Text))
        {
            return AskTopic.Reminders;
        }

        if (ForgetsReminder().Match(w.Text) is { Success: true } forget)
        {
            q = q with { Rest = Original(q.Text, forget.Groups["about"].Value.Trim()) };
            return AskTopic.ForgetReminder;
        }

        return null;
    }

    private AskTopic? Reminder(AskWords w, ref Asked q)
    {
        // "Tell me when the onions are ready" wants a reminder. "Can you tell me when the lottery ends?" wants to know it.
        var tells = w.Says(@"^(please |caretaker )*(tell me|let me know|warn me|ping me|notify me|alert me|give me a (shout|nudge)|wake me)( up)? (when|if|once|before|as soon as)\b");
        var reminds = w.Says(@"\b(remind|notify|alert|warn) me\b|\b(set|add|create|make) (a |an |me a )?(remind|alert|notification)|\breminder (for|when|to)\b");
        if (!tells && !reminds)
        {
            return null;
        }

        if (w.Says(@"\b(why|do not|not|stop|never|off|disable|no longer|does it|how do)\b"))
        {
            return null;
        }

        // What it would be as a question: "remind me when my onions are ready" is about when they are.
        var about = QuestionAfterRemind().Match(w.Text) is { Success: true } rest ? "when " + rest.Groups["about"].Value : string.Empty;
        var inner = AskWords.Of(about, nameWords);
        var asked = q;
        var topic = inner.Has("water") ? AskTopic.Water
            : inner.Has("ready", "harvest") && !inner.Has("result", "plot", "lottery") ? AskTopic.Ready
            : inner.Has("empty") && inner.Has("patch", "pot", "garden") ? AskTopic.FreeBeds
            : inner.Has("visit") ? AskTopic.Visits
            : q.Sizes.Count > 0 || q.Districts.Count > 0 || q.FewerThan is not null || q.MaxPrice is not null ? AskTopic.Plots
            : inner.Has("remind", "tell") ? AskTopic.Unknown
            : TopicOf(inner, ref asked);
        q = q with { About = topic };
        return AskTopic.Remind;
    }

    private static readonly string[] SettingNoise = ["setting", "how", "what", "where", "can", "my", "you", "show", "want", "need", "when", "why", "this"];

    private static bool Settings(AskWords w, bool asks) =>
        (w.Has("setting") && !w.Says(@"^(please )?(open|show|go to)( me)?( the| my)? (settings?|options|config|preferences)( page| window)?$"))
        || w.Says(@"\b(turn|switch) (it |that |them |this |the |my |\w+ ){0,5}(off|on)\b|\b(turn|switch) (off|on)\b|\b(disable|enable|mute|unmute|hide|customi[sz]e)\b|\bstop (the |these |those |sending |showing |playing |making |giving |reminding |asking |my )")
        || (w.Has("change") && !w.Says(@"\b(moved?|changed) (house|home|plot)|\brelocat|\bresult|\bchange (my )?(bid|entry)\b|\bon$") && w.Has("estatekeeper", "remind", "price", "shop", "lottery", "goal") && w.Says(@"\b(change|adjust|move|resize|toggle)\b"))
        || (w.Says(@"\b(can|could|is it possible|is there a way)\b.*\b(be|look|have) (\w+ )?(green|red|blue|bigger|smaller|darker|lighter|transparent|moved|hidden|louder|quieter|black|pink|purple|yellow|larger)\b") && w.Has("estatekeeper", "remind"))
        || (w.Says(@"\b(do not|no longer|never|not) (want|need|like|show|play|send|see)\b") && w.Has("remind", "estatekeeper"))
        || w.Says(@"\bquiet hours\b|\b(make|get|have)\b.*\b(window|button|miniwindow|text|font|letters|icons?|popup)\b.*\b(bigger|smaller|larger|darker|lighter|transparent|wider|green|red|blue|louder)\b")
        || (w.Says(@"\btoo (big|small|large|loud|quiet|bright|dark|wide|tall)\b") && w.Has("estatekeeper", "remind"))
        || (asks && w.Says(@"\b(too loud|too quiet|too small|too big|where (are|is) (the )?(remind|notification|sound|quiet hours))"));

    /// <summary>"Put 10 Grade 3 Thanalan Topsoil on my list" and "buy 5 oak tables": what goes on the list, and how many.</summary>
    private bool Listing(AskWords w, bool asks, ref Asked q)
    {
        if (w.Has("watchlist") || (asks && !w.Says(@"^(can|could|would|will) you\b")))
        {
            return false;
        }

        var puts = w.Has("add") && !w.Has("plot", "watch") && (w.Has("list") || w.All.Count >= 3);
        if (w.Says(@"\b(buy|order|purchase|add|put) (things?|stuff|items?|something|anything|everything|it|them|furniture)( for me)?( please)?$"))
        {
            return false;
        }

        var buys = w.Says(@"^(please |can you |could you |i want to |i need to |i would like to |i want |i need )*(buy|order|purchase|shop for)\b");
        var needs = q.Crops.Count == 0 && w.Says(@"^(please )?(i|we) (want|need|would like) (\d+|a|an|some|more) (?!(small|medium|large|plot|house|home|mansion|cottage|garden|new house|bigger|remind|break|drink)\b)") && !w.Has("plot", "house", "home", "sale", "goal", "travel");
        if (!puts && !buys && !needs)
        {
            return false;
        }

        // "Buy a small plot" is about plots, and "buy ten onions" is still about buying them.
        if (w.Has("plot", "sale") || (w.Has("house") && !w.Has("list")))
        {
            return false;
        }

        var item = ListNoise().Replace($" {w.Typed} ", " ").Trim();
        item = ListEnd().Replace(ListStart().Replace(item, string.Empty), string.Empty).Trim();
        var count = LeadingNumber().Match(item);
        if (count.Success)
        {
            item = item[count.Length..].Trim();
        }

        if (item.Length < 3)
        {
            return false;
        }

        q = q with { Rest = Original(q.Text, item), Count = count.Success ? int.Parse(count.Groups[1].Value, CultureInfo.InvariantCulture) : null };
        return true;
    }

    private static bool Bug(AskWords w) =>
        w.Says(@"\b(bug|glitch|bugged|buggy|glitchy)\b|\breport (a |an |the |this |some )?(problem|issue|error|crash|mistake)\b|\b(something|estatekeeper|plugin|it|this|that|window|button|page) (is |has |just |keeps? )*(broken|broke|crashed|crashing|crash|froze|frozen|not working|gone wrong|went wrong)\b|\b(is|are) (broken|not working)\b|\b(there is|i (got|have|found|see|get)) an? (error|crash|problem|issue)\b")
        || (w.Says(@"\b(does|do|did) not work\b") && !w.Says(@"\b(why|how|what|when|if)\b"));

    private static bool Away(AskWords w) =>
        w.Says(@"\bwhile i (was|were) (away|gone|offline|out|off|asleep|sleeping|afk|at work|not here|on holiday|on vacation|logged out)\b|\bsince (i (left|last|was last|logged)|my last (visit|login)|last time|yesterday)\b|\bwhat (has |have )?(changed|happened)( recently| lately| here| today)?$|\bwhat did i miss\b|\bwhat have i missed\b|\bdid i miss (something|anything)\b|\banything new\b|\bcatch me up\b|\bbring me up to (date|speed)\b|^(is there |are there )?(any|the|some) news?$|^what is (the )?news?( today| here| now)?$")
        && !w.Says(@"\b(harvest|harvested|water|watered)\b");

    private static bool WhatNow(AskWords w, Asked q) =>
        q.Crops.Count == 0 && (
            w.Says(@"\bwhat (should|do|can|must|shall|could) i( need to| have to| still need to| got to| still have to)? (do|be doing|work on|focus on)\b(?!.*\b(if|when|with|about)\b)|\bwhat (is )?(there |left )*to do\b|\bwhat now\b|\bwhat is next\b|\banything (i should|i need to|to|i have to|i can|that needs?|urgent|important|due|else to)\b(?! (buy|harvest|water|know|plant|place|sell))|\bwhat needs (doing|to be done|my attention|attention)\b|\btodo\b|\banything (important|urgent)\b|\bwhat is (due|urgent|important|up)\b|\bmy tasks\b|\btasks (for )?(now|today)\b|\bam i forgetting\b|\bam i missing anything\b|\b(something|anything) (else )?to do\b|\bwhat is (on|happening|going on|planned) ?(for )?(now|today|tonight|tomorrow|this week)?$"));

    private static AskTopic Garden(AskWords w, Asked q, bool asks, bool crop, bool home)
    {
        var mine = w.Says(@"\b(my|mine|our|i|we)\b") || home;
        var gardening = w.Has("garden", "patch", "pot", "plant", "grow", "seed", "soil", "fertiliser", "water", "harvest", "cross", "growplan", "flower") || crop;
        if (gardening && !crop && !home && ToSleepIn(w))
        {
            gardening = false;
        }

        if (!gardening || w.Has("lottery", "sale") || q.Districts.Count > 0 || (w.Has("plot") && !w.Has("water", "harvest", "growing")))
        {
            // "What's ready?" says nothing about gardens, but nothing else gets ready.
            return w.Says(@"^(so |and )*(what|which( ones?)?|anything|is anything|is something|are any|are they|is it) (is |are |will be |gets )?(all )?(ready|ripe|done)( now| yet| today| tomorrow| next| soon| this week)?$|\bwhen (is|are|will) (it|they|everything)( all)? (be )?(ready|ripe)\b") ? AskTopic.Ready : AskTopic.Unknown;
        }

        if (crop && w.Says(@"\b(cross|breed|crossbreed|combine|plant|mix) (\w+ ){0,3}(to get|to make|for|to obtain|to grow)\b"))
        {
            return AskTopic.HowToGet;
        }

        if (crop && !w.Has("cross") && w.Says(@"\bshould i (grow|plant)\b|\b(worth|good) (growing|planting|to grow|to plant)\b"))
        {
            return AskTopic.AboutCrop;
        }

        if (w.Has("patch", "pot", "garden") && w.Has("empty", "free") || w.Says(@"\bwhere can i (plant|grow|put)\b|\b(room|space) (for|to|in)\b|\bnothing (growing|planted)\b"))
        {
            return AskTopic.FreeBeds;
        }

        if (w.Has("last") && w.Has("harvest") || w.Says(@"\b(did|have) i (already |ever )?(harvest|harvested|get|got|gotten|grown|collected?)\b|\bharvest(s|ed)? (so far|history|log|this week|lately|recently)\b|\bi harvested\b|\bmy (last |recent )?harvests\b"))
        {
            return AskTopic.Harvested;
        }

        // What it stands for, before what's going on.
        if (w.Says(@"\b(am i|are we|i am|running|run|almost) (\w+ )?(out|low|short) (of|on)\b") || (w.Says(@"\bbuy\b") && w.Has("garden", "growplan") && !w.Has("patch", "pot") && !crop && mine))
        {
            return AskTopic.Supplies;
        }

        if (w.Has("fertiliser") && !w.Says(@"\b(which|what) (crops?|plants?|beds?) (need|want)|\b(do i have|have i got) (enough|any)\b"))
        {
            return AskTopic.GardenHow;
        }

        if (w.Has("cross") || w.Says(@"\bplant(ed)? (with|together|beside)\b|\bgoes? (well )?with\b"))
        {
            if (!crop)
            {
                return AskTopic.GardenHow;
            }

            return w.Says(@"\b(to get|to make|for|gives?|makes?|creates?|produces?|results? in|get|into)\b (me )?(a |an |some |the |more )?(\w+ ){0,2}\w*$") && !w.Says(@"\b(with|do|does|will) (my |the |a )?(\w+ ){0,3}(cross|give|make)|\b(cross|crossed|pair|combine|beside|breed|crossbreed|plant) (\w+ )?(with |and )?(my |the |a |an )?(\w+ ){0,2}(with|to get what|for what)\b|\bwhat (do|does|can|will) (my |a |the )?(\w+ ){1,3}(give|make|cross)") ? AskTopic.HowToGet : AskTopic.CrossWith;
        }

        if (crop && w.Says(@"\b(how|where|what|best way)\b.*\b(get|obtain|find|buy|gather|unlock|make|acquire|farm)\b|\bwhere (do|does|can|are|to)\b.*\b(from|seeds?|come)\b|\bwhat (gives|makes)\b|\bhow to (get|grow|make|obtain|farm)\b") && !w.Says(@"\bwhere (are|is) (my|the|our)\b"))
        {
            return AskTopic.HowToGet;
        }

        if (w.Says(@"\b(supplies|short of|run(ning)? out of|enough (seeds?|soil|topsoil))\b") || (w.Has("need", "enough", "buy") && w.Has("seed", "soil", "growplan") && !crop && mine && !w.Has("water") && w.Says(@"\b(what|which|how many|how much|do i|have i|enough|any)\b") && !w.Says(@"\bhow (do|does|to)\b")))
        {
            return AskTopic.Supplies;
        }

        if (w.Has("soil"))
        {
            return AskTopic.GardenHow;
        }

        if (crop && w.Says(@"\b(my|the|have|get|need|more|other|left|all) (last |remaining |other )?\d+\b|\bhow many (\w+ ){1,3}(do|are|is) (i |left |still |to )*(need|left|missing|to go|go)\b"))
        {
            return AskTopic.Plans;
        }

        // How long a kind of crop takes, not when one's own is ready.
        if (crop && w.Says(@"\bhow (long|many (days|hours)) (do|does|will|would|is|are|it)\b.*\b(take|grow|to grow|need)|\bgrow(ing|th)? time\b|\bhow (fast|quick(ly)?|slow(ly)?) (do|does)\b") && !w.Says(@"\b(left|until|till|my|ready)\b"))
        {
            return AskTopic.AboutCrop;
        }

        if (w.Says(@"\bhow often\b|\bhow (long|many (days|hours)) (can|do|does|will|would)\b.*\b(water|without|last|wait|survive|live)\b|\bevery (day|how many)\b|\bneed(s)? watering every\b"))
        {
            return crop ? AskTopic.AboutCrop : AskTopic.GardenHow;
        }

        if (crop && (w.Has("sell") || w.Says(@"\bworth\b|\bhow much (is|are|do|does)\b|\bprices?\b|\bcosts?\b")))
        {
            return AskTopic.AboutCrop;
        }

        if (!crop && w.Has("pot") && w.Says(@"\bwhat (can|should|could)\b"))
        {
            return AskTopic.GardenHow;
        }

        if (!crop && w.Says(@"\b(best|most|good|better|profitable|worth|valuable|make (money|gil)|money|gil|recommend|suggest)\b") && w.Says(@"\b(grow|growing|plant|crops?|seeds?|farm|sell)\b") && !w.Says(@"\bmost (seeds|crops) (per|from)\b|\bbest (soil|patch|way to water|time to)\b") && !w.Has("patch"))
        {
            return AskTopic.WorthGrowing;
        }

        if (w.Says(@"\bwhat (should|can|could|shall) i (grow|plant|put)\b|\bwhich (crops?|seeds?) (should|can|to)\b|\bwhat to (grow|plant)\b"))
        {
            return crop ? AskTopic.AboutCrop : AskTopic.WorthGrowing;
        }

        // Who may water whose garden: "Can strangers water my plants?" doesn't ask what needs water.
        if (!crop && !w.Has("need") && w.Says(@"\b(can|could|may|will|do|does|is|are)\b.*\b(friends?|strangers?|others?|other people|people|players?|visitors?|neighbou?rs?|someone|somebody|anyone|anybody|everyone|fc|members?|tenants?)\b.*\bwater\b|\b(can|could|may) (i|we) water\b.*\b(friends?|strangers?|others?|someone|somebody|anyone|people|neighbou?rs?|fc)\b"))
        {
            return AskTopic.GardenHow;
        }

        // How gardening works.
        if (w.Says(@"\bhow (do|does|can|should|would) (i|you|we|one|gardening|a|the|it|crops?|plants?|patches|flower ?pots?)\b(?!.*\b(my \w+ (doing|ready|go(ing)?))\b)|\bhow to\b|\bhow (is|are) gardening\b|\bwhat (is|are) (a |an |the )?(patch|bed|garden patch|deluxe|gardening|wilting|difference)\b|\bhow many (\w+ )?(patches|beds|flowerpots?|pots?) (can|fit|does|do|are allowed|will)\b|\bhow (much|expensive) (is|are|does) (a |an |the )?(\w+ )?(\w+ )?(patch|patches|flowerpot)|\bwhere (do|can|to) (i )?(buy|get|find)\b|\bwhat (happens|does it mean|do i need to)\b|\b(can|do|does|will|is|are) (a |an |the |my |i )?(\w+ )?(crops?|plants?|patch|garden|flowerpots?|seeds?|friends?|others?|someone|people|anyone|water|overwater|wilted|harvest|steal|plant|move|put)\b.*\b(die|grow|steal|stolen|water|harvest|too much|overwater|rain|indoors|outside|inside|move|moved|store|storeroom|apartment|saved|garden)\b|\bwhy (did|do|does|is|are|was|were|has|have)\b|\bexplain\b|\bhow gardening\b") && !(mine && w.Says(@"\bmy (garden|plants?|crops?|patch(es)?|beds?|\w+) (doing|need|ready)|\bdo(es)? (my|any|i|the)\b.*\bneed(s)? (to )?(be )?water")))
        {
            return !crop || w.Says(@"^(why|what happens)") ? AskTopic.GardenHow : w.Has("water") ? AskTopic.AboutCrop : AskTopic.HowToGet;
        }

        if (w.Has("water") && !w.Has("harvest"))
        {
            return AskTopic.Water;
        }

        if (w.Has("growplan") || w.Says(@"\bplan\b") && !w.Says(@"\b(lottery|entries)\b"))
        {
            return AskTopic.Plans;
        }

        if (w.Has("ready", "harvest", "until") || (w.Has("when") && crop) || w.Says(@"\bhow (long|much longer|soon|much time)\b"))
        {
            return AskTopic.Ready;
        }

        if (w.Has("grow", "plant") || w.Says(@"\bhow far\b|\bwhere (are|is)\b|\b(do|have) i (have|got|any)\b|\bhow (is|are) (my|the)\b|\bmy (garden|gardens|crops|plants|beds|patches)\b|\bin my garden\b") || (home && w.Has("garden")))
        {
            return AskTopic.Growing;
        }

        return crop ? AskTopic.AboutCrop : asks || w.All.Count > 2 ? AskTopic.GardenHow : AskTopic.Growing;
    }

    /// <summary>Which of the Guide's topics answers it.</summary>
    private static string GuideOf(AskWords w) =>
        w.Has("fertiliser") ? "fertiliser"
        : w.Has("cross") ? "crossbreeding"
        : w.Has("soil") ? "soils"
        : w.Has("pot", "flower", "apartment") ? "flowerpots"
        : w.Has("water") || w.Says(@"\b(die|died|dead|dying|purple|alive|overwater|rain|steal|stolen|friends?|others)\b") ? "watering"
        : w.Has("patch") || w.Says(@"\b(deluxe|oblong|round|storeroom|small|medium|large|fit|yard)\b") ? "patches"
        : w.Has("keep") || w.Says(@"\b(sell|money|gil|onions?|profit)\b") ? "growing"
        : "first";

    private static AskTopic Hunt(AskWords w, ref Asked q, bool asks, bool home)
    {
        var sized = q.Sizes.Count > 0 || q.Districts.Count > 0 || q.FewerThan is not null || q.Company is not null;
        var lottery = w.Has("lottery", "entry", "enter", "result", "won", "lost", "refund", "claim", "chance");
        var plots = w.Has("plot", "sale") || (w.Has("house") && !w.Says(@"\b(my|our) (\w+ )?(house|home)|\b(do|have) i (own|have|got|already)\b")) || (sized && !home);
        if ((!lottery && !plots) || (w.Has("visit") && !w.Has("plot", "sale")))
        {
            return AskTopic.Unknown;
        }

        if (w.Says(@"\bnobody (has |have )?(\w+ )?(enter|entered|bid|wants?)\b|\bno ?one (has )?(\w+ )?(entered|enter|bid)\b") && plots)
        {
            q = q with { FewerThan = 1 };
            return AskTopic.Plots;
        }

        // One's own entries.
        if (w.Says(@"\b(did|have|has) (i|we|my \w+|anyone|any of my \w+) (won|win|lost|lose|got|get)\b|\bi (won|win|lost)\b.*\?*$") && !w.Says(@"\b(if|when|after|once) i\b|\bwhat (do|happens)\b"))
        {
            return AskTopic.Entries;
        }

        if (w.Has("chance") || w.Says(@"\bhow likely\b|\bwill i win\b"))
        {
            return w.Says(@"\b(best|better|highest|good|which|improve|increase|raise)\b") && (plots || w.Says(@"\b(which|where|best|better)\b")) && q.PlotNumber is null ? Best(ref q) : AskTopic.Chances;
        }

        if (!w.Says(@"^(so |and )?when\b(?!.*\b(claim|refund)\b)") && LotteryPartOf(w) is { } part)
        {
            q = q with { Lottery = part };
            return AskTopic.LotteryHow;
        }

        if (w.Says(@"\b(what time|has|have|is|are|did)\b.*\b(lottery|entries|results?)\b.*\b(finish|over|close|closed|end|ended|start|started|open|out|yet|up)\b") || w.Has("when", "until") && w.Has("lottery", "entry", "enter", "result", "open", "close", "won", "plot", "sale") || w.Says(@"\b(lottery|entr(y|ies)|results?) (dates?|schedule|times?|calendar|deadline)\b|\bis the lottery (open|closed|over|on)\b|\bhow long (is|do i|until|till|left)\b|\bcan i (enter|bid) (now|today|yet)\b|\bcan i still (enter|bid)\b|\bwhen can i\b|\bnext lottery\b|\bcurrent lottery\b"))
        {
            return AskTopic.LotteryDates;
        }

        if (w.Says(@"\b(cancel|withdraw|take back|undo|change) (my |the |an? )?(bid|entry)\b"))
        {
            return AskTopic.LotteryHow;
        }

        if (w.Says(@"\bwho won\b|\b(did|have|has|am|are) (i|we|my \w+)\b.*\b(enter|entered|bid|entries|bids|in)\b|\bmy (current )?(entry|entries|bids?|lottery|lotteries|results?)\b|\bwhat (did|have) i (enter|bid)|\bwhich (plots?|ones?) (did|have) i\b|\bcharacters? (has|have|can)( still)?( not)? enter"))
        {
            return AskTopic.Entries;
        }

        if (q.PlotNumber is not null && q.Ward is not null)
        {
            return AskTopic.Plot;
        }

        if (q.This && w.Has("plot") && !sized && (asks || w.Says(@"\babout\b")))
        {
            return AskTopic.Plot;
        }

        return plots || q.Ward is not null ? AskTopic.Plots : AskTopic.LotteryHow;

        static AskTopic Best(ref Asked asked)
        {
            asked = asked with { Best = true };
            return AskTopic.Plots;
        }
    }

    private static LotteryPart? LotteryPartOf(AskWords w)
    {
        if (w.Says(@"\b(refund(ed)?|refunds|(get|give|gives|got) (my |the |back )?(\w+ )?(gil|money|deposit)? ?back|lose (my )?(gil|money|deposit)|deposit)\b") && !w.Says(@"\b(which|where are) my\b"))
        {
            return LotteryPart.Refunds;
        }

        if (w.Says(@"\b(if|when|after|once) i win\b|\bhow (long|many days) do i have to (claim|pay|buy)\b|\bclaim(ing)?\b|\bwon.*(now|what|next|do)\b|\bi won\b.*\b(do|next|now)\b"))
        {
            return LotteryPart.Claiming;
        }

        if (w.Says(@"\b(how (many|often)|twice|more than once|several|multiple|more than one|both|two|2|every)\b.*\b(enter|entries|entry|bids?|plots?|times|characters?|alts?|lotter(y|ies))\b|\b(enter|bid)\b.*\b(twice|again|more than once|multiple|several|two|2|every)\b") && w.Says(@"\b(can|could|may|allowed|am i|do i|possible)\b") && !w.Says(@"\b(entries|bids) (does|do|has|have|are)\b"))
        {
            return LotteryPart.HowOften;
        }

        if (w.Says(@"\b(requirements?|need to (enter|buy|own|be)|what level|which level|eligible|allowed to (enter|buy)|can i (enter|buy|bid|own|have)( \w+)* (if|with|while|when|already|two|2|a second|another)|what (do|does) (i|it) (need|take)|who can (enter|buy|bid)|able to enter)\b"))
        {
            return w.Has("company") ? LotteryPart.Companies : LotteryPart.Needs;
        }

        if (w.Has("company") && w.Says(@"\b(how|can|who|need|rank|enter)\b") && w.Has("enter", "buy", "lottery", "need"))
        {
            return LotteryPart.Companies;
        }

        if (w.Says(@"\bhow (do|does|can|to|is|are|would|should)( i| you| we| one| the| a| an| housing)*( \w+)? ?(enter|bid|buy|purchase|get|win|apply|own|take part|lottery|lotteries)\b"))
        {
            return w.Says(@"\blotter(y|ies) (work|go|function)") ? LotteryPart.All : LotteryPart.Entering;
        }

        return w.Says(@"\b(explain|what is|what are|how does|how do|rules)\b.*\b(lottery|lotteries|housing)\b|\blottery (rules|work|works|explained)\b|\bwhat happens (if|when)\b") ? LotteryPart.All : null;
    }

    private static AskTopic Homes(AskWords w, Asked q, bool home)
    {
        if (w.Has("visit") || w.Says(@"\b(expires?|expired|gone|lose|taken away|disappear)\b"))
        {
            return AskTopic.Visits;
        }

        if (w.Has("furnish") || w.Says(@"\b(left|still|need|remaining|to) (to )?(place|furnish|decorate)\b|\bhow far (is|are|am|along)\b(?!.*\b(goal|saving|from|gil)\b)"))
        {
            return w.Has("price", "buy") && !home ? AskTopic.ToBuy : AskTopic.Projects;
        }

        return w.Says(@"\b(my|our) (\w+ )?(home|homes|house|houses|estate|estates|apartment|apartments)\b|\b(how many|what|which) (homes|houses|estates|apartments|home|house) (do|have) i\b|\bwhere (do i|is my) (live|home)\b") || (home && !w.Has("price")) ? AskTopic.Homes : AskTopic.Unknown;
    }

    private static AskTopic Shopping(AskWords w, ref Asked q, bool asks)
    {
        if (w.Has("goal", "enough") && !w.Has("list") || w.Says(@"\bhow much (gil|money) (do|have|did) i\b|\bmy (gil|money|savings|goals?)\b|\bcan i afford\b|\b(more|much) (gil|money) (do i )?need\b|\bhow (much|long) (more )?(do i (need|have) )?to save\b"))
        {
            return AskTopic.Goal;
        }

        if (w.Says(@"\b(shoppinglist|list|shopping)\b") || w.Says(@"\bwhat (else )?(do|should|must|is) (i |left )?(still )?(need |left |have )?to (buy|get)\b|\bwhat (is |do i )?(still )?(left|need|missing)( to buy)?$|\banything (left )?to buy\b"))
        {
            return AskTopic.ToBuy;
        }

        if (Costs(w, ref q))
        {
            return AskTopic.Price;
        }

        var rest = ItemIn(w);
        if (w.Says(@"\b(do|have|did) (i|we) (still )?(have|own|got|any)\b|\bhow many \w+( \w+)* (do|have) i\b|\bwhere (is|are) (my|the)\b") && asks && rest.Length > 2)
        {
            q = q with { Rest = Original(q.Text, rest) };
            return AskTopic.Owned;
        }

        return AskTopic.Unknown;
    }

    /// <summary>What's left of a question about an item: its name.</summary>
    private static string ItemIn(AskWords w) =>
        ListEnd().Replace(ListStart().Replace(PriceNoise().Replace($" {w.Typed} ", " ").Trim(), string.Empty), string.Empty).Trim();

    /// <summary>Whether its bed is a furnishing, such as a Riviera Bed, and not one in a garden (DalamudQA, 2026-12-31).</summary>
    private static bool ToSleepIn(AskWords w) =>
        !w.Has("garden", "pot", "plant", "grow", "seed", "soil", "fertiliser", "water", "harvest", "cross", "growplan", "flower", "empty", "free")
        && (NamedBed().IsMatch(w.Typed) || (w.Says(@"\b(how much|prices?|costs?|cheapest|worth|sells?|sold|going for|buy)\b") && PricedBed().IsMatch(ItemIn(w))));

    /// <summary>"How much is a Glade Mansion Wall?" is about an item, and "How much is a small plot?" isn't.</summary>
    private static bool Costs(AskWords w, ref Asked q)
    {
        if (!w.Says(@"\b(how much|price|prices|cost|costs|cheapest|worth|where (can|do) (i|you) (buy|get|find)|how (do|can) (i|you) get|where to (buy|get|find)|sold|sells?|going for)\b"))
        {
            return false;
        }

        var item = ItemIn(w);
        if (item.Length < 3 || item.Split(' ').All(word => word.Length < 3 || AskWords.Means(word, "plot", "house", "home", "small", "medium", "large", "district", "company", "personal", "sale", "lottery", "entry", "enter", "list", "shop", "goal", "gil", "now", "until", "refund", "need", "estatekeeper") || word is "more" or "will" or "my" or "the" or "save"))
        {
            return false;
        }

        q = q with { Rest = Original(q.Text, item) };
        return true;
    }

    /// <summary>Whether it names a page of EstateKeeper's.</summary>
    private static string? Page(AskWords w) =>
        w.Says(@"\b(settings?|options|config|preferences)\b") ? "settings"
        : w.Says(@"\bresearch\b") ? "research"
        : w.Says(@"\b(guide|tutorial)\b") ? "guide"
        : w.Has("growplan") && !w.Says(@"\bmy plan\b") ? "plans"
        : w.Says(@"\b(garden|gardens|gardening)( page| tab)?$") && !w.Has("my") ? "gardens"
        : w.Says(@"\baddressbook\b|\bfriends'? (houses|homes)\b") ? "address book"
        : w.Says(@"\b(past|old|earlier|previous) (lotteries|entries|lottery)\b|\blottery history\b") ? "past lotteries"
        : w.Says(@"\b(all|lottery) dates\b|\bcalendar\b|\bschedule\b") ? "all dates"
        : w.Says(@"\b(saving|savings|goals?)( page| tab| plan)?$") ? "plan"
        : w.Says(@"\b(all|every|browse) (furnishings?|furniture)\b") ? "browse"
        : w.Says(@"\b(everything i own|what i own|owned)\b") ? "owned"
        : w.Says(@"\b(past|earlier|previous|old) (trips?|runs?)\b") ? "past trips"
        : w.Says(@"\b(shopping|shoppinglist)( page| tab| list)?$") ? "shopping"
        : w.Says(@"\b(plots|house hunt|hunt)( page| tab)$") ? "plots"
        : w.Says(@"\bhouse hunt\b") ? "house hunt"
        : w.Says(@"^(please )?(open|go to|show|show me|take me to|bring up|switch to) (the |my )?(homes|houses)( page| tab)?$") && !w.Has("my") ? "homes"
        : null;

    /// <summary>Whether it's about the rest of the game or the world, although a word of it could be ours.</summary>
    private static bool Strange(AskWords w) =>
        w.Says(@"\b(weather|dungeon|raid|boss|class|job|glamour|mount|minion|quest|recipe|movie|music|song|politics|football|joke|poem|story|savage|ultimate|trial|gearset|gear|bis|materia|crafting rotation|fishing|treasure map|chocobo|triple triad|map|tank|healer|dps|scion|eorzea|relic|deep dungeon|retainer venture|mahjong|gold saucer|patch notes|maintenance|server status|dinner|lunch|food|sleep)\b") && !w.Has("plot", "home", "garden", "lottery", "furnish") && !w.Says(@"\b(estatekeeper|plugin)\b");

    // The words of a question that aren't what it's about.
    private static string Left(AskWords w, string[] noise) =>
        string.Join(' ', w.All.Where(word => !AskWords.Means(word, noise) && word is not ("the" or "a" or "an" or "to" or "do" or "does" or "is" or "are" or "be" or "in" or "of" or "for" or "i" or "me" or "it" or "on" or "off" or "please" or "there" or "way" or "possible" or "stop" or "not" or "with" or "and" or "so" or "get" or "by" or "that")));

    /// <summary>The same words as the player wrote them, for a name that's shown again.</summary>
    private static string Original(string text, string words)
    {
        var at = text.IndexOf(words, StringComparison.OrdinalIgnoreCase);
        return at >= 0 ? text.Substring(at, words.Length) : words;
    }

    // "A riviera bed", but not "a deluxe bed" or "a bed".
    [GeneratedRegex(@"\ban? (?:(?!(?:garden|patch|patches|deluxe|oblong|round|raised|vegetable|crop|small|medium|large|big|bigger|new|single|whole|full|spare|open|unused|ready|dry|wilting|dead|dying|next|last|first|second|third|other|another|different|extra|more|each|every|one|of|in|for|to|per|my|the|and|or|with|is|are|do|does|\d+ beds?)\b)[a-z0-9'-]+ ){1,3}beds?\b", RegexOptions.CultureInvariant)]
    private static partial Regex NamedBed();

    [GeneratedRegex(@"^(?:(?!(?:garden|patch|patches|deluxe|oblong|round|raised|vegetable|crop|small|medium|large|big|bigger|new|single|whole|full|spare|open|unused|ready|dry|wilting|dead|dying|next|last|first|second|third|other|another|different|extra|more|each|every|one|of|in|for|to|per|my|the|and|or|with|is|are|do|does|\d+ beds?)\b)[a-z0-9'-]+ ){1,3}beds?$", RegexOptions.CultureInvariant)]
    private static partial Regex PricedBed();

    // "Tell me tomorrow what my onions cost" is a question, and "don't remind me" none at all.
    [GeneratedRegex(@"^(?:(?:hey|hi|hello|ok|okay|please|caretaker|can you|could you|would you|will you|i want you to|i would like you to) )*(?:(?:remind|notify|alert|warn|ping|nudge|wake) (?:me|us)\b(?! (?:when|once|if|as soon as) (?!(?:it is|its|it s) ))|(?:set|add|create|make|start|give me|i want|i need|i would like) (?:up )?(?:an? |me an? |another )?(?:remind|reminder|alert|notification|alarm|timer|nudge|shout)\b|(?:tell me|let me know) (?:when|once) (?:it is|its|it s) )")]
    private static partial Regex Reminds();

    [GeneratedRegex(@"^\s*(?:hey|hi|hello|ok|okay|please|caretaker|can you|could you|would you|will you|i want you to|i would like you to|i'd like you to|(?:remind|notify|alert|warn|ping|nudge|wake|tell) (?:me|us)|up|let me know|(?:set|add|create|make|start|give me|i want|i need|i would like|i'd like)(?: up)?\s+(?:an? |me an? |another )?\s*(?:reminder|alert|notification|alarm|timer|nudge|shout)|(?:an? )?timer\b|(?:when|once) it(?:'s| is)|[\s,.:;!-])*(?:for\s+(?=(?:to|about|for)\b))?(?:(?:to|about|of|for|that|when)\b)?[\s,:]*|\s*\bplease\b[\s.!]*$|\s{2,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RemindNoise();

    // "Set a 20 minute timer", "20 minute timer for the pasta", "timer 20 minutes".
    [GeneratedRegex(@"^(?:(?:please|caretaker|can you|could you|set|start|make|give me|i want|i need|i would like|an?|me) )*(?:[\w.]+ (?:and a half )?(?:minutes?|mins?|m|hours?|hrs?|h) )?(?:timer|alarm|reminder)\b")]
    private static partial Regex Timer();

    [GeneratedRegex(@"^(?:(?:please|caretaker|can you|could you) )*(?:(?:(?:what|which) (?:are|is) |show (?:me )?|list |see |view |check |read (?:me )?|tell me )?(?:all )?(?:of )?my (?:next |other )?(?:reminders?|timers?)|(?:what|which|how many|any) (?:reminders?|timers?)(?: (?:do i have|have i|are (?:there|set|on|running|left)|did i|have you)\b.*)?|(?:do i have|have i got|have i set|are there|is there) (?:any |an? )?(?:reminders?|timers?)\b.*|what (?:did i (?:ask|tell) you|have i (?:asked|told) you|are you|have you got|do you have) .*\bremind\b.*|(?:when is|when are|how long (?:is left |left |have i got |do i have )?(?:until|till|on|for)|how much longer (?:until|till|on|for)|how much time (?:is )?(?:left )?on) (?:my|the) (?:next )?(?:reminders?|timers?))$")]
    private static partial Regex ListsReminders();

    [GeneratedRegex(@"^(?:(?:please|caretaker|can you|could you|i want to|can i|how do i|ok|okay) )*(?:(?:cancel|forget|delete|remove|clear|scrap|drop|never ?mind)(?: about)? (?:all |both )?(?:of )?(?:(?:my|the|that|this|those|these|every|all) )*(?:next |last |other )?(?:reminders?|timers?|alarms?)\b(?: (?:about|to|for|that|of))?(?<about>.*)|(?:cancel|forget|delete|scrap)(?: about)? (?:my |the |that )(?<about>.+) (?:reminders?|timers?|alarms?)|stop (?:my |the |that )?(?:timers?|alarms?)|(?:cancel|forget|delete|scrap) (?:the |that )?one (?:about|to|for) (?<about>.+))$")]
    private static partial Regex ForgetsReminder();

    [GeneratedRegex(@"\b(?:when|once|if|before|as soon as|to|about|for|at)\b\s*(?<about>.+)$")]
    private static partial Regex QuestionAfterRemind();

    [GeneratedRegex(@"\b(?:please|can you|could you|would you|will you|i want to|i need to|i would like to|i want|i need|i would like|we need|we want|add|put|buy|order|purchase|shop for|on (?:to )?(?:my |the )?(?:shoppinglist|shopping list|list|wishlist)|onto (?:my |the )?(?:shoppinglist|shopping list|list|wishlist)|to (?:my |the )?(?:shoppinglist|shopping list|list|wishlist)|in (?:my |the )?(?:shoppinglist|list)|for me)\b")]
    private static partial Regex ListNoise();

    [GeneratedRegex(@"\b(?:how much|how many|does|do|did|is|are|the price of|price of|prices? for|price|cost of|cost|costs|cheapest|what is|what|where|can|i|you|we|buy|get|find|to|sold|sells? for|selling for|sells?|worth|going for|for sale|currently|right now|now|still|have|own|got|any|my|tell me|how|on the marketboard|marketboard|at the moment)\b")]
    private static partial Regex PriceNoise();

    [GeneratedRegex(@"^(?:(?:a|an|the|some|more|another|me|for|of|to)\s+)+")]
    private static partial Regex ListStart();

    [GeneratedRegex(@"(?:\s+(?:please|to|on|for|now|too|at|in|of|again|thanks))+$")]
    private static partial Regex ListEnd();

    [GeneratedRegex(@"^(\d{1,4})\s*x?\s+")]
    private static partial Regex LeadingNumber();
}
