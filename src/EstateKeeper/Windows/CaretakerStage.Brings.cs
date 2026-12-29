using System.Numerics;
using Dalamud.Bindings.ImGui;
using EstateKeeper.Core.Look.Caretaker;

namespace EstateKeeper.Windows;

/// <summary>
/// Caretaker with a reminder: when the player has switched that on, it comes out by itself, says what's due in place of the
/// pop-up, and goes back once that's said (Renomaly, 2026-12-27: "I love those ideas. Do all of them.").
/// </summary>
internal sealed partial class CaretakerStage
{
    // What it came to say, until the player asks something else.
    private CaretakerReply? errand;

    // It came by itself, so there's no field for questions until it's clicked.
    private bool visiting;

    // It came out while the window was closed, so it stands in the screen's corner and stays there when that opens.
    private bool alone;

    /// <summary>Gets a value indicating whether it can come with a reminder: not while it's out already, in a duty or in a fight.</summary>
    internal bool MayCome => phase == Phase.Home && plugin.Configuration is { Caretaker: true, CaretakerBrings: true } && !MainWindow.InDutyOrCombat();

    /// <summary>Gets a value indicating whether what it came to say is still what it says.</summary>
    internal bool Brings => errand is not null && phase is Phase.Out or Phase.Here && (phase == Phase.Out || ReferenceEquals(reply, errand));

    /// <summary>Gets a value indicating whether it has said all of it, and the player doesn't point at it: then its time runs.</summary>
    internal bool Heard => phase == Phase.Here && Said && !attended && !carried;

    /// <summary>Gets what it covers of the screen, or null while it's away. The other pop-ups stay clear of that.</summary>
    internal (Vector2 From, Vector2 To)? Covers
    {
        get
        {
            if (!Brings && !(meets && phase == Phase.Here))
            {
                return null;
            }

            var (from, to) = place.Body(Scale);
            if (bubbleTall > 0)
            {
                var (corner, side) = place.Bubble(Scale);
                var size = new Vector2(CaretakerPlace.BubbleWide * Scale, bubbleTall);
                (from, to) = (Vector2.Min(from, corner - (size * side)), Vector2.Max(to, corner + (size * (Vector2.One - side))));
            }

            return (from, to);
        }
    }

    /// <summary>Comes out to say something, or says it after what it came with.</summary>
    /// <param name="says">What it says.</param>
    /// <param name="about">What it's about, in small words over it.</param>
    internal void Bring(CaretakerReply says, string about)
    {
        var came = !IsOut;
        if (came)
        {
            Come();
            (visiting, focusField, alone) = (true, false, plugin.MainWindowPlace is null);
        }

        errand = says;
        errandAbout = about;
        if (phase == Phase.Here)
        {
            Deliver();
        }
    }

    /// <summary>Has the reminder read how things are by now, without saying it all again.</summary>
    /// <param name="says">What it says now.</param>
    internal void Reword(CaretakerReply says)
    {
        if (phase == Phase.Here && Brings)
        {
            reply = says;
        }

        errand = says;
    }

    /// <summary>The reminder is over. It goes back, unless the player has asked it something.</summary>
    internal void BroughtIt()
    {
        var said = Brings;
        errand = null;
        if (visiting && said)
        {
            Leave();
        }
        else if (said)
        {
            Say(plugin.Answers.Greeting());
        }
    }

    private string errandAbout = string.Empty;
    private bool attended;

    private void Deliver()
    {
        light.Clear();
        asked = errandAbout;
        Say(errand!);
    }

    // Whether the pointer is on it or on its bubble.
    private void Attend()
    {
        var mouse = ImGui.GetMousePos();
        attended = Covers is var (from, to) && mouse.X >= from.X && mouse.Y >= from.Y && mouse.X <= to.X && mouse.Y <= to.Y;
    }
}
