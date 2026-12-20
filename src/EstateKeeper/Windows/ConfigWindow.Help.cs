using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace EstateKeeper.Windows;

/// <summary>
/// Settings › Help &amp; About (settings-help-about-concept.png, 2026-12-16): about, getting started, how predictions
/// work, the changelog and where to get help. Prediction figures live in Data &amp; Privacy › Diagnostics.
/// </summary>
internal sealed partial class ConfigWindow
{
    private const string WebsiteUrl = "https://renomaly.github.io/EstateKeeper/";
    private const string GitHubUrl = "https://github.com/Renomaly/EstateKeeper";
    private const string DiscordUrl = "https://discord.gg/eW2m95krF";

    private void DrawHelp()
    {
        switch (Tab)
        {
            case 0: DrawAbout(); break;
            case 1: DrawGettingStarted(); break;
            case 2: DrawPredictions(); break;
            case 3: DrawChangelog(); break;
            default: DrawSupport(); break;
        }
    }

    private void DrawAbout()
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (Widgets.Logo() is { } logo)
        {
            ImGui.Image(logo.Handle, new Vector2(44, 44) * scale);
            ImGui.SameLine(0, 10 * scale);
        }

        ImGui.BeginGroup();
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, "EstateKeeper");
        }

        ImGui.TextColored(Theme.Faint, "Your FFXIV housing companion");
        ImGui.EndGroup();
        ImGuiHelpers.ScaledDummy(4f);

        var latest = Core.Updates.Changelog.Entries.First(e => e.Release == Core.Updates.Changelog.Latest);
        var flash = FlashBegin("Version");
        ValueRow("Version", Plugin.PluginInterface.Manifest.AssemblyVersion.ToString());
        FlashEnd(flash);
        var channelNote = Features.Channel switch
        {
            "Testing" => "Testing builds get changes first, before they go to everyone.",
            "Dev" => "Private developer build of main. Never published.",
            "QA" => "Test build for DalamudQA. Never published.",
            _ => null,
        };
        ValueRow("Channel", Features.Channel, channelNote, Features.Channel == "Stable" ? Theme.Entry : Theme.Results);
        ValueRow("Release notes in this build", $"Release {latest.Release} · {latest.Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}");
        ValueRow("Developer", "Renomaly");
        ValueRow("Licence", "AGPL-3.0");
        ImGuiHelpers.ScaledDummy(4f);
        LinkButton("Website", WebsiteUrl);
        ImGui.SameLine();
        LinkButton("GitHub", GitHubUrl);
        ImGui.SameLine();
        LinkButton("Discord", DiscordUrl);
    }

    private static void LinkButton(string label, string url)
    {
        if (ImGui.Button(label))
        {
            Dalamud.Utility.Util.OpenLink(url);
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(url);
        }
    }

    private void DrawGettingStarted()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var flash = FlashBegin("Run setup again");
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, "Setup wizard");
        const string run = "Run setup again";
        var width = ImGui.CalcTextSize(run).X + (ImGui.GetStyle().FramePadding.X * 2);
        const string note = "a few questions set up the Overview and alerts";
        if (ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize("Setup wizard").X - width - (40 * scale) >= ImGui.CalcTextSize(note).X)
        {
            ImGui.SameLine(0, 10 * scale);
            ImGui.TextColored(Theme.Faint, note);
        }

        Widgets.SameLineRight(width + (18 * scale));
        if (Widgets.PrimaryButton(run))
        {
            plugin.Setup.Open();
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Answer a few questions and EstateKeeper sets up the Overview and alerts to match.");
        }

        RowRule();
        FlashEnd(flash);

        Widgets.Eyebrow("The basics");
        Bullet("Log in with each of your characters once, so EstateKeeper knows them.");
        Bullet("Pick the worlds whose plots you want to follow in Housing › Worlds.");
        Bullet("Open For Sale placards in game to add a plot to your watchlist or record your entry in one click.");
        Bullet("Type /estate to open EstateKeeper, /estate config for these settings, and /estate backtest to check past projections.");
    }

    private void DrawPredictions()
    {
        Note("Projected entries and odds are EstateKeeper's best guess at how many people will have entered a plot's lottery when entries close. They are estimates, not guarantees.", Theme.Muted);
        ImGuiHelpers.ScaledDummy(2f);

        if (Fold("help-uses", "What it uses"))
        {
            Bullet("The current entry count for each plot, from PaissaDB's live data.");
            Bullet("How many entries plots ended with in past lotteries: this plot, the same plot in other wards, and plots like it (same size, same buyers, same area) across your data centre.");
            Bullet("How entries usually build up over the five days, including plots that tend to get a rush near the end.");
            EndFold();
        }

        if (Fold("help-early", "Early vs late in the lottery"))
        {
            Bullet("Early on, most people haven't entered yet, so the guess leans on how plots like this usually end up. A plot with only a few entries on day one can still be projected to get busy.");
            Bullet("As the close gets nearer, the current count matters more and more, until it is nearly the whole answer.");
            Bullet("If the latest count is a few hours old, EstateKeeper allows for entries that may have come in since.");
            EndFold();
        }

        if (Fold("help-reading", "Reading the numbers", "entries, chances, confidence"))
        {
            Bullet("Entries is the count PaissaDB last had, everyone's entries including any of yours it already counts, with when it was scanned. Older counts are marked as possibly out of date, because the real count only goes up.");
            Bullet("Expected competing entries, such as 30–45, is how many entries other players will probably have made when entries close. It never includes yours. About half of lotteries finish inside the range; it is wider when less is known.");
            Bullet("Chance if entries closed now is your chance if entries closed right now. Estimated winning chance is your chance at the real close, worked out over every likely final count. Neither is a guarantee. With no entries recorded, both assume you enter once; once you have entries (or plan more under Your entries) they use those instead, and the card says which.");
            Bullet("Prediction confidence (High, Moderate, Low or Insufficient data) says how far to trust the range. It looks at how much relevant history there is, how recent and consistent it is, how fresh the count is, the time left and, once there are enough finished lotteries, how close past projections were. High is only shown when that evidence is there.");
            Bullet("Historical popularity (High demand, Popular, Average, Quiet, Very quiet) compares the plot's past lotteries with similar plots. The bidding trend (Accelerating, Steady, Slower than expected, Late surge expected) is about this lottery only.");
            Bullet("Comparable plots open counts the other lottery plots on the world this period of the same size, open to the same buyers. When few are open, bidders tend to bunch up; when many are, they spread out. EstateKeeper only lets this change its projections once finished lotteries show it helps, and only from full world data.");
            Bullet("Click a plot's odds line to open its details in their own window: the key numbers and a plain-language insight, with tabs for your entries, why the plot suits you, bidding activity, reliability and the model's workings. Use Your entries to add your own entries: several characters or your Free Company on one plot, and whether the count already includes them.");
            EndFold();
        }

        if (Fold("help-opportunities", "Housing opportunities"))
        {
            Bullet("The Plots tab ranks open plots by your best projected odds at the close, not by the current entry count alone. Click the filter line to sort by other things: lowest projected or current competition, lowest historical demand, highest confidence, best odds within budget, competition compared with similar plots, or plots that could replace a house you own.");
            Bullet("Each plot shows one reason, such as \"Lower competition than comparable plots\" (green), \"Accelerating bidding activity\" (amber) or \"Historically sought-after location\" (grey). \"Favourable opportunity\" means good odds backed by a recent count and a moderate or high confidence prediction; \"Possible opportunity\" means it looks good but the evidence is thin. Uncertain predictions are ranked by their cautious end.");
            Bullet("EstateKeeper uses what you've already set up: your characters' home worlds and account labels, your houses, and your housing goals (size, buyers, districts, world, budget, and a house to replace). If an account already owns a private house on that world, a win moves that house (the game relocates it), so those plots are shown as relocations. When it can't tell (for example Free Company membership), it says eligibility is unknown rather than guessing.");
            Bullet("Watchlist alerts for opportunities are optional and off until you turn them on in Notifications › Lottery.");
            Bullet("Plot details also show how a plot's expected competition compares with similar open plots, similar plots with a better chance, a warning when a count is early and most entries usually come later, and an entry graph: this lottery's entries over the entry period, the expected range at the close and the plot's last few lotteries.");
            Bullet("Mark watched plots as Favourite, Would like or Backup. The entry planner weighs that against the chance: favourites count double, backups half.");
            Bullet("Planner › a house goal › Strategy is the lottery strategy planner: tick who's entering (for a Free Company, add the other members who'll enter), then compare all entries on one plot, one each spread out and the best mix. Each shows the chance to win, the chance everything loses, and the chance two entries win, which costs a 50% fee because only one win can be kept. Change any plot's number to try your own mix, and use the odds calculator below it, with a plot picker that fills in that plot's entries and price.");
            Bullet("The Entry simulator (Simulate entries on a plot's details) is a what-if calculator: change your entries, other players' entries and a late rush, and compare stacking your entries on one plot with spreading them.");
            EndFold();
        }

        if (Fold("help-better", "It gets better over time"))
        {
            Bullet("Every finished lottery EstateKeeper sees teaches it more about each plot, so new installs and rarely seen plots start with rougher guesses that sharpen over the following lotteries. EstateKeeper also checks its own past projections against finished lotteries and adjusts how wide its ranges are.");
            Bullet("Everything is worked out on your computer. Type /estate backtest to check past projections against how your finished lotteries really ended.");
            EndFold();
        }

        ImGuiHelpers.ScaledDummy(2f);
        ImGui.TextColored(Theme.Faint, "How accurate it has been:");
        ImGui.SameLine();
        if (LinkText("Data & Privacy › Diagnostics"))
        {
            Open(Page.DataPrivacy, 2, "Prediction diagnostics", "diag-predictions");
        }
    }

    private void DrawChangelog()
    {
        // The newest release starts open; older ones fold, each with its date (Renomaly, 2026-12-16).
        var newest = Core.Updates.Changelog.Latest;
        foreach (var update in Core.Updates.Changelog.Entries)
        {
            var id = $"release-{update.Release}";
            if (update.Release == newest && openedNewest != newest)
            {
                openFolds.Add(id);
                openedNewest = newest;
            }

            var newCount = update.Changes.Count(change => WhatsNewWindow.IsNew(Config, update, change));
            var summary = update.Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture) + (newCount > 0 ? $" · {newCount} unread" : string.Empty);
            if (Fold(id, $"Release {update.Release} · {update.Title}", summary))
            {
                WhatsNewWindow.DrawChanges(update, change => WhatsNewWindow.IsNew(Config, update, change));
                EndFold();
            }
        }
    }

    private int openedNewest = -1;

    private void DrawSupport()
    {
        var scale = ImGuiHelpers.GlobalScale;
        Note("Questions, bug reports and ideas go to the Renomaly Plugins Discord.", Theme.Muted);
        ImGuiHelpers.ScaledDummy(2f);

        void Line(string label, FontAwesomeIcon icon, string note, string button, Action click)
        {
            var flash = FlashBegin(label);
            using (Dalamud.Interface.Utility.Raii.ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Theme.Accent, icon.ToIconString());
            }

            ImGui.SameLine(0, 8 * scale);
            ImGui.TextColored(Theme.Text, label);
            var width = ImGui.CalcTextSize(button).X + (ImGui.GetStyle().FramePadding.X * 2);
            if (ImGui.GetContentRegionAvail().X - width - (40 * scale) >= ImGui.CalcTextSize(note).X)
            {
                ImGui.SameLine(0, 10 * scale);
                ImGui.TextColored(Theme.Faint, note);
            }

            Widgets.SameLineRight(width + (18 * scale));
            if (ImGui.Button($"{button}##support-{label}"))
            {
                click();
            }

            RowRule();
            FlashEnd(flash);
        }

        Line("Discord", FontAwesomeIcon.Comments, "#help · #bug-reports · #suggestions", "Open invite", () => Dalamud.Utility.Util.OpenLink(DiscordUrl));
        Line("Source code", FontAwesomeIcon.Code, "github.com/Renomaly/EstateKeeper", "Open", () => Dalamud.Utility.Util.OpenLink(GitHubUrl));
        Line("Website", FontAwesomeIcon.Globe, "features and FAQ", "Open", () => Dalamud.Utility.Util.OpenLink(WebsiteUrl));
        Line("Diagnostics", FontAwesomeIcon.Stethoscope, "export a report to attach to a bug report", "Go to Diagnostics", () => Open(Page.DataPrivacy, 2, "Troubleshooting and exports", "diag-tools"));
    }
}
