using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Look.Caretaker;

namespace EstateKeeper.Windows;

/// <summary>A button in Caretaker's bubble.</summary>
/// <param name="Words">What it says.</param>
/// <param name="Icon">Its icon.</param>
/// <param name="Run">What it does.</param>
/// <param name="Id">What DalamudQA calls it, or null for one that opens something outside the game.</param>
internal sealed record CaretakerButton(string Words, FontAwesomeIcon Icon, Action Run, string? Id = null)
{
    /// <summary>Gets a value indicating whether Caretaker goes back to its question after it, because there's nothing more to say.</summary>
    public bool Ends { get; init; }
}

/// <summary>A line in Caretaker's bubble: a question to choose, or a part of the answer.</summary>
/// <param name="Title">What it's about.</param>
/// <param name="Icon">Its icon.</param>
internal sealed record CaretakerRow(string Title, FontAwesomeIcon Icon)
{
    /// <summary>Gets the game's picture of the thing, in place of the icon.</summary>
    public uint? Picture { get; init; }

    /// <summary>Gets the small line under the title, or null.</summary>
    public string? Note { get; init; }

    /// <summary>Gets a value indicating whether the small line takes as many lines as it needs, because all of it has to be read.</summary>
    public bool Whole { get; init; }

    /// <summary>Gets what stands at its end, such as a time, or null.</summary>
    public string? Value { get; init; }

    /// <summary>Gets what the value's colour says.</summary>
    public Tone Tone { get; init; }

    /// <summary>Gets what the icon's colour says, or null for a quiet one.</summary>
    public Tone? Ink { get; init; }

    /// <summary>Gets what a click does, or null for a line that's only read.</summary>
    public Action? Run { get; init; }

    /// <summary>Gets what shines more than the rest on the page while the pointer is on it, or nothing.</summary>
    public IReadOnlyList<string> Keys { get; init; } = [];
}

/// <summary>What Caretaker answers.</summary>
/// <param name="Says">Its words.</param>
internal sealed record CaretakerReply(Speech Says)
{
    /// <summary>Initializes a new instance of the <see cref="CaretakerReply"/> class from a text with its names between stars.</summary>
    /// <param name="marked">The text.</param>
    public CaretakerReply(string marked)
        : this(Speech.Of(marked))
    {
    }

    /// <summary>Gets what it says in place of this once that's known, such as a price that has to be looked up. It keeps looking until this gives an answer, for some seconds at most.</summary>
    public Func<CaretakerReply?>? Once { get; init; }

    /// <summary>Gets how many seconds it keeps looking for that before it says this after all.</summary>
    public float Patience { get; init; } = 6;

    /// <summary>Gets what opens on the page while Caretaker looks it up, or null.</summary>
    public Action? Opens { get; init; }

    /// <summary>Gets the lines under the words.</summary>
    public IReadOnlyList<CaretakerRow> Rows { get; init; } = [];

    /// <summary>Gets the one main button, or null.</summary>
    public CaretakerButton? Main { get; init; }

    /// <summary>Gets a second, quiet button, or null.</summary>
    public CaretakerButton? Other { get; init; }

    /// <summary>Gets the choices that take the answer further, such as "Under 4 million".</summary>
    public IReadOnlyList<CaretakerButton> Chips { get; init; } = [];

    /// <summary>Gets what it does with the next words the player writes, when it asked them something. With null for an answer, they're a question like any other.</summary>
    public Func<string, CaretakerReply?>? Hears { get; init; }

    /// <summary>Gets the crop it recommends, or null. "Can I grow this in an apartment?" after it means that one.</summary>
    public int? Crop { get; init; }

    /// <summary>Gets what stands in the empty field, or null for the usual words.</summary>
    public string? Hint { get; init; }

    /// <summary>Gets a quiet line at the end, or null.</summary>
    public string? Note { get; init; }

    /// <summary>Gets a value indicating whether it doesn't know, and shrugs.</summary>
    public bool Unsure { get; init; }

    /// <summary>Gets a value indicating whether it's glad about the answer, with a twirl.</summary>
    public bool Glad { get; init; }

    /// <summary>Gets how it says it when something has happened to the player: with a dance, a kind word or a tip of its roof. Null for as always.</summary>
    public CaretakerAct? Mood { get; init; }

    /// <summary>Gets a value indicating whether it's an answer. A greeting or a step of the tour isn't, so nothing is looked up.</summary>
    public bool Looks { get; init; } = true;
}
