// The QA build only ever gardens in pretend gardens (Qa/), so nothing in it clicks a bed of the game.
#if !QA_BUILD
using System.Diagnostics;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Travel;
using EstateKeeper.Shopping;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using Lumina.Excel;

namespace EstateKeeper;

/// <summary>
/// The game's own garden beds for automatic gardening: walks to them, clicks them and reads their menus. What to choose, and
/// whether to do anything at all, is decided in <see cref="BedHands"/>; what came of it is read by <see cref="GardenWatcher"/>.
/// </summary>
/// <param name="watcher">What reads the garden the player is at.</param>
/// <param name="game">What the game shows, and clicks on it.</param>
internal sealed unsafe class GameBeds(GardenWatcher watcher, GameShopping game) : IBedGame
{
    // How close to the middle of a patch its beds are clicked from. Two yalms worked when it was recorded. Where the character can't
    // get any closer, or can't be walked at all, anything that may be close enough is tried.
    private const float Reach = 2f;
    private const float ReachAtMost = 4.5f;

    // How long looking for a way may take in one frame.
    private const double LookMs = 3;

    // The left stick rests anywhere below this.
    private const int StickRests = 20;

    // The menu is an ordinary one, so anything else that asks or offers something could be open as well.
    private static readonly string[] Menus = ["SelectString", "SelectIconString"];

    private static readonly InputId[] Steps =
        [InputId.MOVE_FORE, InputId.MOVE_BACK, InputId.MOVE_LEFT, InputId.MOVE_RIGHT, InputId.MOVE_STRIFE_L, InputId.MOVE_STRIFE_R, InputId.MOVE_AND_STEER];

    private readonly PlantingHands window = new(new PlantingWindow(game), () => Environment.TickCount64);
    private readonly WalkWatch stuck = new();
    private Dictionary<string, BedLine>? lines;
    private string asks = string.Empty;
    private Planter? toward;
    private YardWalk? walk;
    private Planter? closest;
    private TendStep? at;

    /// <inheritdoc/>
    public TendEnd Hindered =>
        at is { } step && !watcher.Has(step.Planter) ? TendEnd.Left
        : game.InCombat ? TendEnd.Fight
        : Walks() ? TendEnd.Moved
        : TendEnd.None;

    /// <inheritdoc/>
    public bool Free => !LifestreamTravel.Occupied && !Plugin.Condition[ConditionFlag.Casting] && !game.Leaving && !game.Mounted && !Plugin.Condition[ConditionFlag.Jumping] && !NavmeshWalker.IsMoving;

    /// <inheritdoc/>
    public (DateTimeOffset At, bool ForToday)? Refusal => watcher.Refusal;

    /// <inheritdoc/>
    public bool HasRoom => game.FreeBagSlots >= 2;

    /// <inheritdoc/>
    public bool Talks => game.IsOpen("Talk");

    /// <inheritdoc/>
    public bool Asks => game.IsOpen("SelectYesno") && Lines.Count > 0 && game.TextValues("SelectYesno")?.Any(t => t is not null && t.Trim() == asks) == true;

    /// <inheritdoc/>
    public IReadOnlyList<BedLine?>? Menu
    {
        get
        {
            foreach (var menu in Menus)
            {
                if (game.MenuEntries(menu) is { } entries)
                {
                    List<BedLine?> known = [.. entries.Select(e => Lines.TryGetValue(e.Trim(), out var choice) ? choice : (BedLine?)null)];
                    return known.Count(k => k is not null) > 1 ? known : null;
                }
            }

            return null;
        }
    }

    // The menu's lines in the player's language.
    private Dictionary<string, BedLine> Lines
    {
        get
        {
            if (lines is null)
            {
                lines = [];
                foreach (var row in GardenWatcher.Texts.SelectMany(sheet => Plugin.DataManager.Excel.GetSheet<RawRow>(name: sheet)))
                {
                    var (key, text) = (row.ReadStringColumn(0).ExtractText(), row.ReadStringColumn(1).ExtractText().Trim());
                    if (BedWords.ChoiceOf(key) is { } choice)
                    {
                        lines[text] = choice;
                    }
                    else if (key.EndsWith("_ASK_DISPOSE", StringComparison.Ordinal))
                    {
                        asks = text;
                    }
                }
            }

            return lines;
        }
    }

    /// <inheritdoc/>
    public bool? Reaches(TendStep step)
    {
        at = step;
        return watcher.PlaceOf(step.Planter) is not { } place || Plugin.ObjectTable.LocalPlayer is not { } me ? null
            : Away(me.Position, place) <= (NavmeshWalker.IsAvailable && closest != step.Planter ? Reach : ReachAtMost) && watcher.ThingOf(step.Planter, step.Bed.Number) != null;
    }

    /// <inheritdoc/>
    public TendEnd Approach(TendStep step)
    {
        if (!NavmeshWalker.IsAvailable)
        {
            return TendEnd.CantWalk;
        }

        if (watcher.PlaceOf(step.Planter) is not { } place || Plugin.ObjectTable.LocalPlayer is not { } me)
        {
            return TendEnd.None;
        }

        if (game.Mounted)
        {
            game.Dismount();
            return TendEnd.None;
        }

        var now = Environment.TickCount64;
        if (toward != step.Planter || walk is null)
        {
            NavmeshWalker.Stop();
            (toward, walk, closest) = (step.Planter, new(place, ReachAtMost - 0.3f, [Reach - 0.4f, 3f]), null);
        }

        var stands = walk.Walking && (stuck.Stuck(me.Position, Away(me.Position, place), now, NavmeshWalker.IsSearching) || NavmeshWalker.IsHeld || !NavmeshWalker.IsMoving);
        var from = Stopwatch.GetTimestamp();
        switch (walk.Tick(me.Position, now, game.Solids, stands, () => Stopwatch.GetElapsedTime(from).TotalMilliseconds < LookMs))
        {
            case YardWalk.Do.SetOff:
                if (!NavmeshWalker.MoveAlong([.. walk.Way]))
                {
                    return NoWay("the walk was refused");
                }

                stuck.Begin(now);
                break;
            case YardWalk.Do.Stop:
                Plugin.Log.Information($"Gardening: {walk.Why}, {Away(me.Position, place):0.0} yalms from the patch: stops and looks for another way");
                NavmeshWalker.Stop();
                break;
            case YardWalk.Do.Arrived:
                NavmeshWalker.Stop();
                walk = null;

                // As close as anyone gets.
                if (Away(me.Position, place) > ReachAtMost)
                {
                    return NoWay("it's too far from where the way ends");
                }

                closest = step.Planter;
                break;
            case YardWalk.Do.GiveUp:
                // What stopped it may be right beside the patch.
                if (Away(me.Position, place) > ReachAtMost)
                {
                    return NoWay(walk.Why);
                }

                NavmeshWalker.Stop();
                (walk, closest) = (null, step.Planter);
                break;
        }

        return TendEnd.None;

        TendEnd NoWay(string why)
        {
            // Without the place: a log can end up anywhere.
            Plugin.Log.Information($"Gardening: stays {Away(me.Position, place):0.0} yalms from the patch: {why}");
            NavmeshWalker.Stop();
            (walk, toward) = (null, null);
            return TendEnd.TooFar;
        }
    }

    /// <inheritdoc/>
    public void Stay()
    {
        if (walk is not null)
        {
            NavmeshWalker.Stop();
        }

        (toward, walk) = (null, null);
    }

    /// <inheritdoc/>
    public void Click(TendStep step)
    {
        var thing = watcher.ThingOf(step.Planter, step.Bed.Number);
        if (thing != null)
        {
            game.Interact((nint)thing, checkLineOfSight: false, setTarget: true);
        }
    }

    /// <inheritdoc/>
    public void HearOn() => game.AdvanceTalk();

    /// <inheritdoc/>
    public void Choose(int line) => game.FireCallbackInt(Menus.First(game.IsOpen), line);

    /// <inheritdoc/>
    public void Answer(bool yes) => game.FireCallbackInt("SelectYesno", yes ? 0 : 1);

    /// <inheritdoc/>
    public bool Give(TendStep step) => window.Give(step);

    /// <inheritdoc/>
    public void TakeBack() => window.TakeBack();

    private static float Away(Vector3 me, Vector3 place) => Vector2.Distance(new(me.X, me.Z), new(place.X, place.Z));

    // Whether the player moves their character with the keys, the mouse or a gamepad. What they type into chat is no step.
    private static bool Walks()
    {
        var input = UIInputData.Instance();
        var module = RaptureAtkModule.Instance();
        if (input == null || (module != null && module->IsTextInputActive()))
        {
            return false;
        }

        foreach (var step in Steps)
        {
            if (input->IsInputIdDown(step))
            {
                return true;
            }
        }

        return Math.Abs(input->GamepadInputs.LeftStickX) > StickRests || Math.Abs(input->GamepadInputs.LeftStickY) > StickRests;
    }
}
#endif
