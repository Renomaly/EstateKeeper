using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using EstateKeeper.Core.Look.Caretaker;

namespace EstateKeeper.Windows;

/// <summary>
/// Caretaker introduces itself: while EstateKeeper is set up it hops out of that window, says who it is and that it can be
/// carried around, and goes back (Renomaly, 2026-12-29: "he should hop out and introduce himself then go back"). Whoever has
/// set EstateKeeper up already hears it the first time they call it.
/// </summary>
internal sealed partial class CaretakerStage
{
    // How long it stays once it has said who it is, how long after its goodbye, and after a question, in seconds.
    private const float Stays = 9, StaysAfterGoodbye = 1.4f, StaysAfterMore = 20;

    // It's beside the set-up window, and where it came out of that, from the window's corner.
    private bool meets;
    private Vector2 cameFrom;

    // It was carried around while it introduced itself, so it stands where it was put down.
    private Vector2? shownTo;

    private float idles;
    private float staysFor;

    private CaretakerReply? stayedFor;
    private CaretakerReply? farewell;

    // The window it stands beside, and the screen around that.
    private (Vector2 At, Vector2 Size)? Beside => meets ? plugin.Setup.Place : plugin.MainWindowPlace;

    private (Vector2 At, Vector2 Size) Around => (meets ? plugin.Setup.Screen : window.OnScreen) ?? (Beside is null ? null : Outside(SideWindow)?.Screen) ?? (ImGui.GetMainViewport().WorkPos, ImGui.GetMainViewport().WorkSize);

    private string SideWindow => meets ? plugin.Setup.WindowName : window.WindowName;

    /// <summary>Comes out of the set-up window and says who it is.</summary>
    /// <param name="from">Where it comes out of the window, on the screen.</param>
    internal void Meet(Vector2 from)
    {
        if (Unseen || phase == Phase.Out || plugin.Setup.Place is not var (corner, _))
        {
            return;
        }

        if (phase == Phase.Here)
        {
            // It's out already, and stays where it is.
            Tell(Introduction());
            return;
        }

        phase = Phase.Home;
        Come();
        (meets, visiting, focusField, cameFrom, shownTo) = (true, true, false, from - corner, null);
        errand = Introduction();
        errandAbout = string.Empty;
    }

    private CaretakerReply Introduction() => new("Good day! I'm *Caretaker*. Drag me anywhere you like, or drop me onto something, and I'll explain it. Type three letters, such as *whm*, and I'll switch your job. When you need me, click my picture at the top of EstateKeeper.")
    {
        Looks = false,
        Chips = [new("Nice to meet you!", FontAwesomeIcon.Heart, () => Tell(farewell = new("The pleasure is all mine. I'll leave the light on for you.") { Looks = false }), "met")],
    };

    // Who it is has been said, and isn't said again when it's called.
    private void Met()
    {
        if (!plugin.Configuration.CaretakerMet)
        {
            plugin.Configuration.CaretakerMet = true;
            plugin.SaveConfiguration();
        }
    }

    // It was put down somewhere to try that.
    private void Settled(Vector2? at)
    {
        shownTo = at;
        if (at is not null)
        {
            Tell(new("A splendid spot! That's where I'll stand when you call me.") { Looks = false });
        }
    }

    // Goes back once that's said, unless the player points at it, carries it or has something to ask.
    private void Stay(float seconds)
    {
        if (!meets)
        {
            return;
        }

        if (plugin.Setup.Place is null)
        {
            // The set-up is over. With EstateKeeper open it goes there, into its picture.
            meets = false;
            if (!visiting)
            {
                return;
            }

            if (plugin.MainWindowPlace is null)
            {
                phase = Phase.Home;
            }
            else
            {
                Leave();
            }

            return;
        }

        if (phase != Phase.Here)
        {
            return;
        }

        if (!ReferenceEquals(stayedFor, reply))
        {
            (stayedFor, idles) = (reply, 0);
            staysFor = reply is null || ReferenceEquals(reply, errand) ? Stays : ReferenceEquals(reply, farewell) ? StaysAfterGoodbye : StaysAfterMore;
        }

        if (Said)
        {
            Met();
        }

        idles = !visiting || carried || flight is not null || attended ? 0 : Said ? idles + seconds : idles;
        if (idles >= staysFor)
        {
            Leave();
        }
    }
}
