using Dalamud.Interface;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Notifications;
using EstateKeeper.Windows;

namespace EstateKeeper;

/// <summary>
/// Notification quiet hours (Renomaly approved estatekeeper/quiet-hours-concept.png, 2026-12-18). Background alerts ask
/// <see cref="Allows"/> before playing a sound or popping up; pop-ups held back are listed on one catch-up card when
/// quiet hours end. Alerts that answer something the player just did (opening a placard, a refund) don't ask.
/// </summary>
internal sealed class QuietGate(Plugin plugin)
{
    private readonly List<AlertToast> held = [];
    private bool wasQuiet;

    private Configuration Config => plugin.Configuration;

    /// <summary>When the current quiet hours end (local time), or null when it isn't quiet.</summary>
    public DateTime? QuietUntil(DateTimeOffset now) => QuietHours.QuietUntil(Config.QuietSchedule(), now, TimeZoneInfo.Local);

    /// <summary>Whether it's quiet now.</summary>
    public bool IsQuiet(DateTimeOffset now) => QuietUntil(now) is not null;

    /// <summary>Whether an alert of this kind may play a sound and pop up now.</summary>
    public bool Allows(QuietPass kind, DateTimeOffset now) => QuietHours.Allows(IsQuiet(now), Config.QuietLetThrough, kind);

    /// <summary>Keeps a pop-up held back by quiet hours for the catch-up card. One with the same key replaces the older one.</summary>
    public void Hold(AlertToast toast)
    {
        if (toast.Key is { } key)
        {
            held.RemoveAll(t => t.Key == key);
        }

        held.Add(toast);
    }

    /// <summary>"Not tonight": quiet hours stop until the current window would have ended.</summary>
    public void SkipTonight(DateTimeOffset now)
    {
        Config.QuietSkippedUntil = QuietHours.SkipUntil(Config.QuietSchedule() with { SkippedUntil = null }, now, TimeZoneInfo.Local);
        plugin.SaveConfiguration();
    }

    /// <summary>Undoes "Not tonight".</summary>
    public void Unskip()
    {
        Config.QuietSkippedUntil = null;
        plugin.SaveConfiguration();
    }

    /// <summary>Shows the catch-up card once quiet hours end (or are turned off or skipped).</summary>
    public void Tick(DateTimeOffset now)
    {
        var quiet = IsQuiet(now);
        if (wasQuiet && !quiet)
        {
            Release();
        }

        wasQuiet = quiet;
        if (Config.QuietSkippedUntil is { } skipped && now >= skipped)
        {
            Config.QuietSkippedUntil = null;
            plugin.SaveConfiguration();
        }
    }

    private void Release()
    {
        // What somebody did in the meantime is no news.
        for (var i = held.Count - 1; i >= 0; i--)
        {
            if (held[i].Again is not { } again)
            {
                continue;
            }

            if (again() is { } still)
            {
                held[i] = still;
            }
            else
            {
                held.RemoveAt(i);
            }
        }

        if (held.Count == 0)
        {
            return;
        }

        var cards = held.ToList();
        held.Clear();
        if (!Config.QuietCatchUp || !Config.AlertsAsToast)
        {
            return;
        }

        var (title, body) = QuietHours.CatchUp([.. cards.Select(t => (t.Kind, t.Title))]);
        var target = cards.Count == 1 ? cards[0].Target : NavTarget.Open(MainTab.Overview);
        if (Config.AlertsWithSound)
        {
            AlertSounds.Play(AlertSound.Other);
        }

        plugin.Toasts.Add(new AlertToast(AlertTone.Info, FontAwesomeIcon.Moon, "Quiet hours", title, body, target)
        {
            Buttons = [new AlertButton("Open EstateKeeper", () => plugin.OpenAt(target), Primary: true), new AlertButton("Not now", () => { })],
            Duration = null,
            Key = "quiet-catch-up",
            Prop = Core.Look.Props.AlertProp.Cat,
        });
    }
}
