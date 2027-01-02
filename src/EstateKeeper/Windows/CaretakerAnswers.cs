using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Windows;

/// <summary>Understands what the player asks Caretaker and finds the answer, from what EstateKeeper knows on this computer. Nothing is sent anywhere.</summary>
internal sealed class CaretakerAnswers(Plugin plugin, MainWindow main)
{
    // The reader knows the names it was made with, so it's made anew when a home or a plan comes or goes.
    private (string For, QuestionReader Reader)? reader;

    // What was asked last, for "and at Amberdome?".
    private Asked? before;

    // The small talk since then, for "Why?" about that. It doesn't change what's spoken of either.
    private Asked? chat;

    // Which of his little acts he has done since he came out.
    private readonly HashSet<CaretakerAct> acted = [];

    /// <summary>Gets what it says when it's called.</summary>
    public CaretakerReply Greeting()
    {
        try
        {
            return main.Greeting();
        }
        catch (Exception ex)
        {
            return Failed(ex);
        }
    }

    /// <summary>Gets what it says to something that has just happened to the player, and what's over it in small words.</summary>
    /// <param name="moments">What has happened.</param>
    public (CaretakerReply Says, string About) Share(IReadOnlyList<Moment> moments)
    {
        try
        {
            main.Talk.Leaves();
            return main.Share(moments);
        }
        catch (Exception ex)
        {
            return (Failed(ex), string.Empty);
        }
    }

    /// <summary>Answers a question.</summary>
    /// <param name="words">The question, as the player wrote it.</param>
    public CaretakerReply To(string words)
    {
        try
        {
            return Answer(words);
        }
        catch (Exception ex)
        {
            return Failed(ex);
        }
    }

    /// <summary>Says whether a question is one for EstateKeeper, when another plugin with Caretaker runs too. It changes nothing.</summary>
    /// <param name="words">The question, as the player wrote it.</param>
    public CaretakerClaim Claim(string words)
    {
        if ((main.Talk.GoesOn(words) ?? main.Talk.Tells(words)) is not null)
        {
            return CaretakerClaim.Follows;
        }

        var asked = Reader().Read(words, before);
        if (asked.Topic is AskTopic.Unknown or AskTopic.Foreign && main.Talk.Hears(words) is not null)
        {
            return CaretakerClaim.Follows;
        }

        return !Features.Gardening && GardenAsk.Is(asked, plugin.Crops.Names) ? CaretakerClaim.Maybe : AskClaim.Of(asked);
    }

    /// <summary>Gets what it says when something went wrong while it looked something up or did what it was asked.</summary>
    /// <param name="error">What went wrong.</param>
    public CaretakerReply Failed(Exception error)
    {
        Troubles.Note(error);

        // No message: it can hold the player's name in a path.
        Plugin.Log.Error($"Caretaker couldn't answer: {Troubles.Describe(error)}");
        return main.WentWrong();
    }

    private CaretakerReply Answer(string words)
    {
#if DEV_BUILD || QA_BUILD
        // Dev and QA builds only: which part of a slow answer took the time.
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
#endif

        // "Yes" and "Why not?" right after small talk belong to it, and so does what the player tells when he asked how they are.
        if ((main.Talk.GoesOn(words) ?? main.Talk.Tells(words)) is { } next)
        {
            return main.Chat(next);
        }

#if DEV_BUILD || QA_BUILD
        var knows = Reader();
        var knew = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var asked = knows.Read(words, before);
        var read = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
#else
        var asked = Reader().Read(words, before);
#endif
        if (chat is not null && asked is { Topic: AskTopic.Why, GoesOn: true })
        {
            asked = Reader().Read(words, chat);
        }

        // The same for a remark that isn't about anything he knows.
        if (asked.Topic is AskTopic.Unknown or AskTopic.Foreign && main.Talk.Hears(words) is { } heard)
        {
            return main.Chat(heard);
        }

        // Small talk sets this anew when it's said.
        main.Talk.Leaves();
        if (asked.Topic is not AskTopic.Why)
        {
            chat = asked.Topic is AskTopic.Chat or AskTopic.WhoAreYou ? asked : null;
        }

        // "Why?" doesn't change what's spoken of, so "And the figs?" after it goes on from the question before.
        if (asked.Topic is not (AskTopic.Unknown or AskTopic.Foreign or AskTopic.Hello or AskTopic.Thanks or AskTopic.Goodbye or AskTopic.Chat or AskTopic.WhoAreYou) && asked is not { Topic: AskTopic.Why, GoesOn: true } and not { Topic: AskTopic.Why, About: AskTopic.Unknown })
        {
            before = asked;
        }

        var answer = main.AnswerTo(asked) ?? main.NoAnswer(asked);
#if DEV_BUILD || QA_BUILD
        var answered = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (answered >= 20)
        {
            Plugin.Log.Information($"[perf] Caretaker's answer took {answered:F0} ms: names {knew:F0}, question {read - knew:F0}, answer {answered - read:F0}");
        }

#endif
        if (answer.Crop is { } crop && ReferenceEquals(before, asked))
        {
            before = asked with { Meant = [crop] };
        }

        return Acted(asked.Topic, answer);
    }

    // He waters a plant with the first answer about a garden, and holds up a "SOLD" sign with the first one about plots. Once
    // each until he goes back, or it would get old.
    private CaretakerReply Acted(AskTopic topic, CaretakerReply answer)
    {
        CaretakerAct? act = topic switch
        {
            AskTopic.Ready or AskTopic.Water or AskTopic.Growing or AskTopic.FreeBeds => CaretakerAct.Water,
            AskTopic.Plots or AskTopic.Plot => CaretakerAct.Sold,
            _ => null,
        };
        return act is { } does && answer is { Mood: null, Unsure: false, Once: null } && acted.Add(does) ? answer with { Mood = does } : answer;
    }

    /// <summary>The player spoke with Caretaker about itself or themselves, so "yes" and "why?" no longer go on from the small talk before.</summary>
    public void Interrupt()
    {
        chat = null;
        main.Talk.Leaves();
    }

    /// <summary>Finds a crop for the player's favourite one, as a question about it would.</summary>
    /// <param name="name">What the player wrote.</param>
    /// <returns>Its name in the plural, or null when there's no such crop.</returns>
    public string? CropCalled(string name) => Reader().Read(name, null).Crop is { } id && Crops.Find(id) is { } crop ? plugin.Crops.Names.Many(crop) : null;

    /// <summary>Forgets what was asked, once Caretaker has gone back.</summary>
    public void Forget()
    {
        before = null;
        chat = null;
        acted.Clear();
        main.Talk.Forget();
        main.ForgetTrip();
    }

    private QuestionReader Reader()
    {
        var estates = plugin.Store.Estates;
        List<Estate> homes = [.. estates.All, .. estates.Shared];
        var grows = homes.SelectMany(h => h.Garden?.Planters.SelectMany(p => p.Beds) ?? []).Select(b => b.Crop).Concat(plugin.CrossPlans.All.Select(u => u.Target)).Where(c => c > 0).ToHashSet();
        var names = homes.Select(h => new AskHome(h.Id, [.. new[] { h.Nickname, h.PlacardName, HomeText.Name(h), h.Label }.OfType<string>().Where(n => n.Length > 0).Distinct()])).ToList();
        var projects = plugin.Store.Data.DecorProjects.Where(p => p.Name.Length > 0).Select(p => new AskProject(p.Id, p.Name)).ToList();
        var key = string.Join('\n', names.SelectMany(n => n.Names).Concat(projects.Select(p => $"{p.Id:N}{p.Name}"))) + string.Join(',', grows.Order());
        if (reader is not { } known || known.For != key)
        {
            reader = known = (key, new QuestionReader(new AskNames([.. Crops.All.Select(c => new AskCrop(c.Id, plugin.Crops.Name(c), grows.Contains(c.Id)))], names) { Projects = projects, Jobs = Plugin.GearSets.Jobs, IsItem = n => plugin.CatalogsReady && plugin.Market.FindByName(n) is not null }));
        }

        return known.Reader;
    }
}
