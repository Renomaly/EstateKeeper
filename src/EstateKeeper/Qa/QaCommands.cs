// Compiled only into QA and Dev builds, which are never published. See EstateKeeper.csproj.
#if TEST_COMMANDS
using System.Globalization;
using System.Text.Json;

namespace EstateKeeper.Qa;

/// <summary>What the widget a command names looked like when it was drawn.</summary>
/// <param name="Disabled">Greyed out, so a player couldn't use it.</param>
/// <param name="Visible">At least partly inside its window's visible area.</param>
/// <param name="Covered">A popup is open in front of it, so a player's click would close the popup instead.</param>
internal readonly record struct WidgetSeen(bool Disabled, bool Visible, bool Covered);

/// <summary>What a widget should do about the waiting command.</summary>
internal enum CommandAnswer
{
    /// <summary>Nothing: the command is for another widget, or was refused.</summary>
    None,

    /// <summary>Act as if the player had used the widget.</summary>
    Act,

    /// <summary>Scroll the widget into view.</summary>
    Show,
}

/// <summary>One accepted command.</summary>
/// <param name="Seq">Its number, for telling its outcome from an earlier one's.</param>
/// <param name="Op">"press", "text" or "show", or for the test pointer "click", "rightclick", "hover", "drag", "scroll" or "leave".</param>
/// <param name="Id">The widget's stable ID.</param>
/// <param name="Text">The text to put in a field, or the words the pointer goes to.</param>
/// <param name="Submit">Whether Enter follows the text.</param>
/// <param name="QueuedAt">When it was accepted (milliseconds).</param>
internal sealed record QaCommand(long Seq, string Op, string Id, string? Text, bool Submit, long QueuedAt)
{
    /// <summary>Gets the window a pointer command means: part of its ImGui ID.</summary>
    public string? Window { get; init; }

    /// <summary>Gets which one, counted from 1, when several places show the same words.</summary>
    public int? Nth { get; init; }

    /// <summary>Gets a place in the window, from its left edge, or from the right edge when below zero.</summary>
    public float? X { get; init; }

    /// <summary>Gets a place in the window, from its top edge, or from the bottom edge when below zero.</summary>
    public float? Y { get; init; }

    /// <summary>Gets how far to drag sideways.</summary>
    public float? Dx { get; init; }

    /// <summary>Gets how far to drag or scroll down.</summary>
    public float? Dy { get; init; }
}

/// <summary>
/// DalamudQA's commands to the QA build's own controls, so a test can press a button, type in a field or scroll without
/// the mouse, the keyboard or the game being in front. One command waits at a time; the widget it names acts on it the
/// next time it is drawn, through the same code a click runs. A command is refused when a player couldn't use the
/// widget either: greyed out, scrolled out of view, or behind a popup. It is dropped if the widget isn't drawn soon, so
/// nothing is pressed late. This type only holds the bookkeeping; <see cref="QaProbe"/> reads the widgets.
/// </summary>
internal sealed class QaCommands(Func<long> clock)
{
    /// <summary>Whole frames a command waits for its widget before it is dropped.</summary>
    public const int MaxFrames = 30;

    /// <summary>Milliseconds a command may wait, however few frames were drawn (the game hides plugin windows at times).</summary>
    public const long MaxAgeMs = 3_000;

    private readonly object gate = new();
    private static readonly string[] PointerOps = ["click", "rightclick", "hover", "drag", "scroll", "leave"];
    private QaCommand? waiting;
    private QaCommand? pointing;
    private int frames;
    private long lastSeq;
    private object outcome = new { seq = 0L, op = (string?)null, id = (string?)null, status = "none", reason = (string?)null };

    /// <summary>Gets a value indicating whether the QA windows are held inside the game's own window. Commands need it.</summary>
    public bool Background { get; private set; }

    /// <summary>Gets the last command's outcome for the snapshot: waiting, done, refused or dropped.</summary>
    public object Outcome
    {
        get
        {
            lock (gate)
            {
                return outcome;
            }
        }
    }

    /// <summary>Turns background mode on or off. Turning it off drops a waiting command.</summary>
    public void SetBackground(bool on)
    {
        lock (gate)
        {
            Background = on;
            if (!on)
            {
                Finish("dropped", "background mode was turned off");
                if (pointing is { } stopped)
                {
                    pointing = null;
                    Record(stopped, "dropped", "background mode was turned off");
                }
            }
        }
    }

    /// <summary>Accepts a command for a widget, or says why not.</summary>
    /// <returns>The command's number, or 0 and the reason.</returns>
    public (long Seq, string? Refused) Queue(string op, string id, string? text = null, bool submit = false)
    {
        lock (gate)
        {
            if (!Background)
            {
                return (0, "background mode is off");
            }

            if (op is not ("press" or "text" or "show"))
            {
                return (0, $"unknown command \"{op}\"");
            }

            if (string.IsNullOrEmpty(id))
            {
                return (0, "no widget named");
            }

            if ((op == "text") != (text is not null))
            {
                return (0, op == "text" ? "no text given" : $"{op} takes no text");
            }

            return Wait(new QaCommand(0, op, id, text, submit, clock()));
        }
    }

    /// <summary>Gets the waiting command for the test pointer, or null.</summary>
    public QaCommand? Pointing
    {
        get
        {
            lock (gate)
            {
                Expire();
                return waiting is { } next && PointerOps.Contains(next.Op) ? next : null;
            }
        }
    }

    /// <summary>Gets a value indicating whether the waiting command names words on the page, so the page has to be read.</summary>
    public bool WantsText => Pointing is { Text: not null };

    /// <summary>Accepts a command for the test pointer, or says why not.</summary>
    /// <param name="command">What to do; its number and time are filled in here.</param>
    /// <returns>The command's number, or 0 and the reason.</returns>
    public (long Seq, string? Refused) QueuePointer(QaCommand command)
    {
        lock (gate)
        {
            if (!Background)
            {
                return (0, "background mode is off");
            }

            if (!PointerOps.Contains(command.Op))
            {
                return (0, $"unknown command \"{command.Op}\"");
            }

            var ways = (command.Text is null ? 0 : 1) + (command.Id.Length == 0 ? 0 : 1) + (command.X is null && command.Y is null ? 0 : 1);
            if (command.Op == "leave" ? ways != 0 : ways != 1)
            {
                return (0, command.Op == "leave" ? "leave takes nothing else" : "say where: the words, a marker, or a place in a window");
            }

            if (command.X is not null != command.Y is not null || (command.X is not null && command.Window is null))
            {
                return (0, "a place needs x, y and the window");
            }

            if (command.Text is { Length: 0 } || command.Nth < 1)
            {
                return (0, "say the words, and count from 1");
            }

            if ((command.Op == "drag" && command.Dx is null && command.Dy is null) || (command.Op == "scroll" && command.Dy is null))
            {
                return (0, "say how far");
            }

            return Wait(command);
        }
    }

    /// <summary>Called when the pointer starts on a command, which then can't be dropped any more.</summary>
    public void TakePointer(QaCommand command)
    {
        lock (gate)
        {
            if (waiting?.Seq == command.Seq)
            {
                waiting = null;
                pointing = command;
            }
        }
    }

    /// <summary>Called when the pointer is done with the command it took.</summary>
    public void FinishPointer(QaCommand command, string status, string? reason)
    {
        lock (gate)
        {
            if (pointing?.Seq == command.Seq)
            {
                pointing = null;
                Record(command, status, reason);
            }
        }
    }

    private (long Seq, string? Refused) Wait(QaCommand command)
    {
        Expire();
        if (waiting is not null || pointing is not null)
        {
            return (0, "another command is waiting");
        }

        waiting = command with { Seq = ++lastSeq, QueuedAt = clock() };
        frames = 0;
        Record(waiting, "waiting", null);
        return (waiting.Seq, null);
    }

    /// <summary>Called at the start of each frame. Drops a command whose widget hasn't been drawn.</summary>
    public void BeginFrame()
    {
        lock (gate)
        {
            if (waiting is null)
            {
                return;
            }

            if (++frames > MaxFrames)
            {
                Finish("dropped", "the widget isn't on screen");
                return;
            }

            Expire();
        }
    }

    /// <summary>
    /// Asks whether the widget just drawn should act on the waiting command. A matching command is used up by the
    /// answer, so it acts once at most.
    /// </summary>
    /// <param name="id">The widget's stable ID, as in the snapshot.</param>
    /// <param name="field">Whether the widget is a field that takes text, rather than one that is pressed.</param>
    /// <param name="seen">Reads how it was drawn. Only called for the widget the command names.</param>
    /// <param name="command">The command, when the answer is not None.</param>
    public CommandAnswer Offer(string id, bool field, Func<WidgetSeen> seen, out QaCommand? command)
    {
        lock (gate)
        {
            command = null;
            Expire();
            if (waiting is not { } next || !string.Equals(next.Id, id, StringComparison.Ordinal))
            {
                return CommandAnswer.None;
            }

            if (next.Op == "show")
            {
                command = next;
                Finish("done", null);
                return CommandAnswer.Show;
            }

            if (field != (next.Op == "text"))
            {
                Finish("refused", field ? "it's a field; send it text" : "it doesn't take text");
                return CommandAnswer.None;
            }

            var widget = seen();
            var refused = widget.Covered ? "a popup is open in front of it"
                : widget.Disabled ? "it's greyed out"
                : !widget.Visible ? "it's scrolled out of view"
                : null;
            if (refused is not null)
            {
                Finish("refused", refused);
                return CommandAnswer.None;
            }

            command = next;
            Finish("done", null);
            return CommandAnswer.Act;
        }
    }

    /// <summary>Says the command just used up couldn't be carried out after all, such as letters for a number.</summary>
    public void Reject(QaCommand command, string reason)
    {
        lock (gate)
        {
            if (command.Seq == lastSeq)
            {
                Record(command, "refused", reason);
            }
        }
    }

    /// <summary>Reads a whole number a player could type into a number field.</summary>
    public static bool TryNumber(string? text, out int number) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number);

    private void Expire()
    {
        if (waiting is { } old && clock() - old.QueuedAt > MaxAgeMs)
        {
            Finish("dropped", "the widget wasn't drawn in time");
        }
    }

    private void Finish(string status, string? reason)
    {
        if (waiting is { } done)
        {
            waiting = null;
            Record(done, status, reason);
        }
    }

    private void Record(QaCommand command, string status, string? reason) =>
        outcome = new { seq = command.Seq, op = (string?)command.Op, id = (string?)command.Id, status, reason };
}

/// <summary>A command as DalamudQA sends it over IPC.</summary>
internal sealed record QaCommandRequest(string? Op, string? Id, string? Text, bool Submit, bool? On, bool? Open, int? Width, int? Height,
    string? Window = null, string? Page = null, float? Scale = null, int? Nth = null, float? X = null, float? Y = null, float? Dx = null, float? Dy = null)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Reads a request. Throws <see cref="JsonException"/> when it isn't one.</summary>
    public static QaCommandRequest Parse(string json) =>
        JsonSerializer.Deserialize<QaCommandRequest>(json, Json) ?? throw new JsonException("empty command");
}
#endif
