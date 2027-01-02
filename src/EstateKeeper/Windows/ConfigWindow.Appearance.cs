using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Windows;

/// <summary>
/// Settings › Appearance: how much picture there is, by which light, and how the windows behave (Renomaly approved the
/// Daylight mock-ups, 2026-12-23).
/// </summary>
internal sealed partial class ConfigWindow
{
    private void DrawAppearance()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = false;
        var flash = FlashBegin("Display options");
        var width = ImGui.GetContentRegionAvail().X / scale;
        var wide = room == Room.Wide;
        var gap = wide ? 18 : 12;
        var card = new Vector2(MathF.Floor(Math.Min(220, (width - (2 * gap)) / 3)), wide ? 104 : 74);
        if (LookOptions.Displays(Config.Display, card, gap, about: wide) is { } display)
        {
            Config.Display = display;
            changed = true;
        }

        FlashEnd(flash);

        changed |= PickRow(
            "Picture",
            "What stands on top of a home's page and on its card: its district's landscape, or a screenshot of your own.\n\nYou choose the screenshot on the home's own page, with the picture button at the top right. Homes without one keep their landscape.",
            ["District landscape", "My own, where I've chosen one"],
            Config.HomeOwnPictures ? 1 : 0,
            v => Config.HomeOwnPictures = v == 1);
        changed |= PickRow(
            "Light",
            "The light on the landscapes of your homes, and on the market, the terrace and the storeroom. With Eorzea time it gets dark there when it does in the game.",
            LookOptions.Lights,
            LookOptions.IndexOf(Config.HomeLight),
            v => Config.HomeLight = LookOptions.LightAt(v));
        changed |= DrawPictureWords();
        changed |= SwitchRow(
            "Colours follow the home",
            "A home's pages and its project take the colours of its district: terracotta for the Goblet, green for the Lavender Beds and so on. Off, every page is the blue of the open sea.",
            Config.ColoursFollowHome,
            v => Config.ColoursFollowHome = v,
            note: "or one blue everywhere");
        changed |= SwitchRow(
            "Moving sky, clouds and fireworks",
            "Clouds drift, day turns into night a little at a time, and a win gets fireworks. Off, every picture stands still.",
            Config.MovingPictures,
            v => Config.MovingPictures = v,
            note: "off keeps every picture still");
        changed |= PickRow(
            "Opens at",
            "What you see when you open EstateKeeper. Where I left off is the page you had open last; the others always start on that place's first page.\n\nAlerts and buttons that open EstateKeeper for something still go straight to it.",
            [.. Plugin.Openings.Select(o => o.Name)],
            Math.Max(0, Plugin.Openings.FindIndex(o => o.At == Config.OpensAt)),
            v => Config.OpensAt = Plugin.Openings[v].At,
            note: "when you open EstateKeeper");
        changed |= SwitchRow(
            "Lock position and size",
            "EstateKeeper's window and the shopping run's stay where they are and can't be moved or resized by accident.",
            Config.WindowsLocked,
            v => Config.WindowsLocked = v,
            note: "can't be moved by accident");
        changed |= SwitchRow(
            "Click through",
            "Clicks pass through EstateKeeper's window and the shopping run's to the game. Turn it off here when you want to use them again.\n\nSettings itself always takes clicks. Open it any time with /estate config.",
            Config.WindowsClickThrough,
            v => Config.WindowsClickThrough = v,
            note: Config.WindowsClickThrough ? "on, /estate config opens Settings" : "clicks reach the game");
        changed |= SolidRow("Background", "How solid EstateKeeper's window and the shopping run's are. Lower it to see the game through them.", Config.WindowOpacity, v => Config.WindowOpacity = v);
        changed |= DrawCaretaker();
        changed |= DrawMiniWindow();

        if (changed)
        {
            plugin.SaveConfiguration();
        }
    }

    /// <summary>Caretaker: whether it's there, and what it does by itself. Returns true when the player changes something.</summary>
    private bool DrawCaretaker()
    {
        Section("Caretaker");
        var changed = SwitchRow(
            "Caretaker",
            $"Caretaker comes out of the window when you click its picture, and answers your questions about EstateKeeper, your homes{(Features.Gardening ? ", your gardens" : string.Empty)} and the lottery. The answers come from your own records, and nothing you ask leaves your computer.\n\nOff, there's a question mark in the header instead, and the answers come without Caretaker.",
            Config.Caretaker,
            v =>
            {
                plugin.Caretaker.Leave();
                Config.Caretaker = v;
            },
            note: Config.Caretaker ? "answers your questions" : "a question mark instead");
        if (!Config.Caretaker)
        {
            return changed;
        }

        changed |= SwitchRow(
            "Question field",
            "The field in Caretaker's bubble where you write your question. Off, Caretaker only stands there. A click on Caretaker does the same.",
            !Config.CaretakerQuiet,
            v => Config.CaretakerQuiet = !v,
            note: "or click Caretaker");
        changed |= PercentRow("Size", "How large Caretaker and the bubble are. The mouse wheel over Caretaker does the same, and so does asking for \"bigger\" or \"smaller\".", Config.CaretakerSize, CaretakerPlace.Smallest, CaretakerPlace.Largest, v => Config.CaretakerSize = v);
        DrawCaretakerColour();
        changed |= SwitchRow(
            "Bring reminders in person",
            $"When something is due, Caretaker comes out and tells you, in place of the pop-up. It goes back by itself.\n\nIt also comes when you win a plot{(Features.Gardening ? ", when you don't, and at your first harvest" : " and when you don't")}.\n\nQuiet hours count as always. In a duty or a fight you get the pop-up.",
            Config.CaretakerBrings,
            v => Config.CaretakerBrings = v,
            note: Config.AlertsAsToast ? "in place of pop-ups" : "needs Pop-up in Notifications");
        changed |= SwitchRow(
            "Seasonal outfits",
            "Caretaker dresses up while one of the game's yearly events runs: Heavensturn, Valentione's Day, Little Ladies' Day, Hatching-tide, the Moonfire Faire, The Rising, All Saints' Wake and the Starlight Celebration.\n\nOff, it keeps its green scarf all year.",
            Config.CaretakerOutfits,
            v =>
            {
                Config.CaretakerOutfits = v;
                plugin.Caretaker.Dress();
            },
            note: "for the game's yearly events");
        return changed;
    }

    /// <summary>The colour of Caretaker's bubble, which counts in every plugin that has it.</summary>
    private void DrawCaretakerColour()
    {
        BeginRow("Bubble colour", "The colour of Caretaker's bubble, in every Renomaly plugin that has Caretaker.", Config.CaretakerColour.ToString(), CaretakerSwatches.Size);
        if (CaretakerSwatches.Draw(Config.CaretakerColour) is { } colour)
        {
            plugin.Caretaker.Paint(colour);
        }

        EndRow();
    }

    /// <summary>The mini window: when it comes back, and how it behaves beside the game. Returns true when the player changes something.</summary>
    private bool DrawMiniWindow()
    {
        Section("Mini window");
        var changed = SwitchRow(
            "Show mini window when closing",
            "The mini window has what's next in each place, beside the game. The button beside Minimise opens it, and so does /estate mini.\n\nWith this on, closing EstateKeeper's window brings the mini window back if it was open before. Off, closing that window closes EstateKeeper.",
            Config.MiniComesBack,
            v => Config.MiniComesBack = v,
            note: "if it was open before");
        changed |= SwitchRow(
            "Show it in duties",
            "It's hidden in duties and comes back when you leave them. On, it stays there too.",
            Config.MiniInDuties,
            v => Config.MiniInDuties = v,
            note: "hidden there otherwise");
        changed |= SwitchRow(
            "Lock its place",
            "The mini window stays where it is and can't be moved by accident.",
            Config.MiniLocked,
            v => Config.MiniLocked = v,
            note: "can't be moved by accident");
        changed |= SwitchRow(
            "Let clicks through it",
            "Clicks pass through the mini window to the game. It's only there to read then: its own buttons don't work.",
            Config.MiniClickThrough,
            v => Config.MiniClickThrough = v,
            note: "its own buttons don't work then");
        return changed | SolidRow("Its background", "How solid the mini window is. Lower it to see the game through it.", Config.MiniOpacity, v => Config.MiniOpacity = v);
    }

    /// <summary>How solid a window is, from 20% on. Returns true when the player changes it.</summary>
    private bool SolidRow(string name, string help, float value, Action<float> set) =>
        PercentRow(name, help, (int)Math.Round(Math.Clamp(value, 0.2f, 1f) * 100), 20, 100, v => set(v / 100f));

    /// <summary>A share that's pulled along a slider. Returns true when the player changes it.</summary>
    private bool PercentRow(string name, string help, int percent, int least, int most, Action<int> set)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var slider = (room == Room.Wide ? 170 : 150) * scale;
        var room100 = ImGui.CalcTextSize("100%").X;
        BeginRow(name, help, null, new Vector2(slider + (12 * scale) + room100, ImGui.GetFrameHeight()));
        ImGui.SetNextItemWidth(slider);
        var changed = Widgets.Slider($"##{name}", ref percent, least, most);
        if (changed)
        {
            set(percent);
        }

        var amount = $"{percent}%";
        NextInRow(12, ImGui.GetFrameHeight(), ImGui.GetTextLineHeight());
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + room100 - ImGui.CalcTextSize(amount).X);
        ImGui.TextColored(Theme.Text, amount);
        EndRow();
        return changed;
    }

    /// <summary>Which words stand on a home's picture, as two ticks at the row's end. Returns true when the player changes one.</summary>
    private bool DrawPictureWords()
    {
        const string Name = "Estate name";
        const string Address = "Address";
        const float Gap = 18;
        var scale = ImGuiHelpers.GlobalScale;
        var line = 22 * scale;
        BeginRow("On the picture", "The words on a home's picture. Without its name the address stands there large, and without both only what kind of home it is.", null, new Vector2(Widgets.CheckboxWidth(Name) + (Gap * scale) + Widgets.CheckboxWidth(Address), line));
        using var tick = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(0, (line - ImGui.GetTextLineHeight()) / 2));
        var name = Config.HomeShowsName;
        var changed = Widgets.Checkbox(Name, ref name);
        Config.HomeShowsName = name;
        NextInRow(Gap, line, line);
        var address = Config.HomeShowsAddress;
        changed |= Widgets.Checkbox(Address, ref address);
        Config.HomeShowsAddress = address;
        EndRow();
        return changed;
    }
}
