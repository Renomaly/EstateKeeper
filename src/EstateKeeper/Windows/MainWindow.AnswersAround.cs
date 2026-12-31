using System.Globalization;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Windows;

/// <summary>What Caretaker says about EstateKeeper itself: its pages and settings, a greeting, and what to do with a question it has no answer for.</summary>
internal sealed partial class MainWindow
{
    // The ones about gardens, for a build that has them.
    private static readonly string[] AboutGardens =
    [
        "What's ready to harvest?", "What needs water?", "What is growing in my gardens?", "Which beds are empty?", "What can I grow with the seeds I already have?", "Can I grow this in an apartment?", "What's the cheapest way to grow this?", "How do I start a growing plan?", "What have I harvested?", "How is my plan going?", "What do I still need for my plan?", "What should I grow?", "When do my crops wilt?", "Remind me to water my garden",
    ];

    // Questions it does have an answer for, to suggest one that's near.
    private static readonly string[] CanAsk =
    [
        .. Features.Gardening ? AboutGardens : [],
        "Which plot has the best odds?", "What's the cheapest plot?", "Show me plots with fewer than 3 entries", "When does the lottery end?", "Did I win?", "What are my chances?", "What am I watching?",
        "When will my house be demolished?", "What homes do I have?", "How are my projects going?", "What do I still need to buy?", "How much gil do I have?", "How close am I to my goal?",
        "What should I do now?", "What changed while I was away?", "Open the settings", "Remind me when entries close",
        "How much gil is tied up in the lottery?", "What would relocating cost me?", "Which retainer has my furniture?", "Is it worth changing data centres?", "What happened during my last shopping run?",
        "What chores do I have left?", "Which chores can you track automatically?", "What do the colours mean?", "What does this symbol mean?", "Which jobs can I switch to?", "How do I resize you?", "How do I change your appearance?",
        "How do I import a housing layout?", "How do I set up automatic shopping?", "How do I make a project?", "How do I make a shopping list?", "How do I add a friend's house?", "How do I set a goal?", "How do I watch a plot?", "How do I open the mini window?",
    ];

    private static readonly TimeSpan JustBack = TimeSpan.FromMinutes(20);

    /// <summary>Gets what Caretaker says when it's called, with questions that fit what the player has.</summary>
    internal CaretakerReply Greeting()
    {
        var gardens = GardensNow().Homes.Count > 0;
        var plots = PlotsWorld is not null;
        var back = plugin.Away is { } away && DateTimeOffset.UtcNow - away.To < JustBack ? away : null;
        List<string> all =
        [
            .. back is not null ? ["What changed while I was away?"] : Array.Empty<string>(),
            "What should I do now?",
            .. gardens ? ["What's ready to harvest?"] : Array.Empty<string>(),
            .. plots ? ["Which plot has the best odds?"] : Array.Empty<string>(),
            .. plugin.Store.Estates.All.Count > 0 ? ["When will my house be demolished?"] : Array.Empty<string>(),
            "When does the lottery end?",
            "Show me around",
        ];
        var hello = plugin.Configuration is { Caretaker: true, CaretakerMet: false } ? "Good day! I'm *Caretaker*. Drag me anywhere you like, or drop me onto something, and I'll explain it. Type three letters, such as *whm*, and I'll switch your job." : back is not null ? "Welcome back!" : "Hello!";
        return new($"{hello} What would you like to know?") { Looks = false, Rows = [.. all.Take(3).Select(Suggestion)] };
    }

    private CaretakerRow Suggestion(string question) => new(question, FontAwesomeIcon.Question) { Run = () => plugin.Caretaker.Ask(question) };

    private CaretakerReply? SmallTalk(Asked asked) => asked.Topic switch
    {
        AskTopic.Hello => Greeting() with { Glad = true },
        AskTopic.Thanks => new("You're welcome! Is there anything else?") { Looks = false, Glad = true, Chips = [Ask("What should I do now?")] },
        AskTopic.Goodbye => new($"Goodbye! Click {FaceWords} in the header when you need me. I'll keep the lantern lit.") { Looks = false, Main = CloseButton },
        AskTopic.WhatCanYouDo => new($"Ask me about your {(Features.Gardening ? "gardens, " : string.Empty)}plots, homes and shopping, or how something is done. I remind you, watch plots, write your lists and switch your job. Drop me on anything, and I'll explain it.")
        {
            Looks = false,
            Rows = [Suggestion("What should I do now?"), Suggestion("How do I import a layout?"), Suggestion("Which jobs can I switch to?")],
            Chips = [Ask("Show me around")],
            Note = "A click on me hides this bubble. The mouse wheel makes me larger or smaller.",
        },
        _ => null,
    };

    /// <summary>Gets the small talk so far.</summary>
    internal Conversation Talk { get; } = new();

    private CaretakerReply? Chat(Asked asked)
    {
        if (Chatter.Of(asked.Text) is not { } line || (line.Garden && !Features.Gardening))
        {
            return null;
        }

        return Chat(line);
    }

    /// <summary>Says a line of small talk.</summary>
    /// <param name="fits">The line that fits what the player wrote.</param>
    internal CaretakerReply Chat(ChatLine fits)
    {
        var now = DateTimeOffset.UtcNow;
        var (line, words) = Talk.Say(fits, plugin.Caretaker.Wears == CaretakerSeason.Starlight);
        var says = words.Replace(Chatter.Time, ClockNow(now).Time(now), StringComparison.Ordinal).Replace(Chatter.ServerTime, now.ToString("HH:mm", CultureInfo.InvariantCulture), StringComparison.Ordinal);
        return new(says)
        {
            Looks = false,
            Glad = line.Mood == ChatMood.Glad,
            Mood = line.Mood switch { ChatMood.Dance => CaretakerAct.Dance, ChatMood.Comfort => CaretakerAct.Comfort, _ => null },
            Rows = line.Kind == ChatKind.Hello ? Greeting().Rows : [],
            Main = line.Kind == ChatKind.Goodbye ? CloseButton : null,
            Chips = [.. line.Then.Select(t => t.Split('|') is [var chip, var question] ? Ask(chip, question) : Ask(t))],
        };
    }

    private CaretakerButton CloseButton => new("Close", FontAwesomeIcon.SignOutAlt, plugin.Caretaker.Leave, "bye");

    private CaretakerReply? OpenAnswer(Asked asked)
    {
        void Browse()
        {
            OpenBrowse(null);
            IsOpen = true;
        }

        void Trips()
        {
            ShowShoppingView(2);
            ShowPage(MainTab.Shopping);
        }

        (string Name, Action Open)? place = asked.Rest switch
        {
            "settings" => ("Here are your *settings*.", plugin.OpenSettings),
            "research" => ("Here's *Research*.", () => ShowPage(MainTab.Research)),
            "guide" => ("Here's my *Guide*.", () => ShowPage(MainTab.Guide)),
            "plans" => ("Here are your *growing plans*.", () => ShowPage(MainTab.GardenPlans)),
            "gardens" => ("Here are your *gardens*.", () => ShowPage(MainTab.Gardens)),
            "address book" => ("Here's your *Address Book*.", () => ShowPage(MainTab.AddressBook)),
            "past lotteries" => ("Here are your *past lotteries*.", () => ShowPage(MainTab.Lottery)),
            "all dates" => ("Here are all the *dates*.", () => ShowPage(MainTab.Schedule)),
            "plan" => ("Here's your *saving plan*.", () => ShowPage(MainTab.Planner)),
            "browse" => ("Here's everything you can *furnish* with.", Browse),
            "owned" => ("Here's everything you *own*.", () => ShowPage(MainTab.Owned)),
            "past trips" => ("Here are your *past trips*.", Trips),
            "shopping" => ("Here's *Shopping*.", () => ShowPage(MainTab.Shopping)),
            "plots" => ("Here are the *plots*.", () => ShowPage(MainTab.Plots)),
            "house hunt" => ("Here's *House Hunt*.", () => ShowPage(MainTab.Overview)),
            "homes" => ("Here are your *homes*.", () => ShowPage(MainTab.Estates)),
            _ => null,
        };
        return place is { } found ? new($"Of course. {found.Name}") { Opens = found.Open, Looks = false, Glad = true } : null;
    }

    private CaretakerReply? SettingAnswer(Asked asked)
    {
        if (plugin.FindSettings(asked.Text, 4) is not { Count: > 0 } found)
        {
            return null;
        }

        var first = found[0];
        var rows = found.Skip(1).Select(s => new CaretakerRow(s.Name.Length > 0 ? s.Name : s.Where, FontAwesomeIcon.Cog) { Note = s.Name.Length > 0 ? s.Where : null, Run = s.Open });
        return new(first.Name.Length > 0 ? $"That's in Settings, under {Speech.Name(first.Where)}: *{Speech.Plain(first.Name)}*." : $"That's in Settings, under {Speech.Name(first.Where)}.")
        {
            Main = new("Show me", FontAwesomeIcon.Cog, first.Open, "setting"),
            Rows = [.. rows],
        };
    }

    /// <summary>
    /// Says that it doesn't know. When the question is about EstateKeeper, it suggests some that are near, and the players on
    /// Discord: "One thing it can do when it doesnt know is point users to the discord if its estatekeeper related" (Renomaly,
    /// 2026-12-27).
    /// </summary>
    /// <param name="asked">The question.</param>
    internal CaretakerReply NoAnswer(Asked asked)
    {
        if (asked.Topic == AskTopic.Foreign)
        {
            return new($"That's beyond me, I'm afraid. I know about plots, homes{(Features.Gardening ? ", gardens" : string.Empty)} and shopping.")
            {
                Unsure = true,
                Rows = [Suggestion("What can you do?"), Suggestion("What should I do now?")],
            };
        }

        List<string> known = [.. CanAsk, .. Faq.EstateKeeper.Concat(GardeningFaq).Concat(Faq.Lottery).Select(l => l.Question)];
        var near = known.Select(q => (Question: q, Score: Nearest.Alike(asked.Text, q))).Where(q => q.Score >= 0.34).OrderByDescending(q => q.Score).Take(3).Select(q => q.Question).ToList();
        var question = asked.Text.Trim();
        return new($"Hmm, I don't know that one.{(near.Count > 0 ? " Did you mean one of these?" : string.Empty)} Somebody on our *Discord* may be able to help.")
        {
            Unsure = true,
            Rows = [.. near.Select(Suggestion)],
            Other = new("Ask on Discord", FontAwesomeIcon.Comments, () =>
            {
                ImGui.SetClipboardText(question);
                Dalamud.Utility.Util.OpenLink(ConfigWindow.DiscordUrl);
            }),
            Note = "Your question is copied, so you can paste it there.",
        };
    }
}
