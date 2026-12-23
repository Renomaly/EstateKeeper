using System.Diagnostics;

namespace EstateKeeper.Windows;

/// <summary>
/// Names a control for DalamudQA's tests, right after it is drawn, so a test can find it and use it without the mouse.
/// Every method is <c>[Conditional("QA_BUILD")]</c>: the compiler leaves the calls and the names out of every build but
/// the QA one, which is never published, and there the methods do nothing.
/// </summary>
internal static class TestHook
{
    /// <summary>A control that is clicked.</summary>
    /// <param name="id">Its stable name, such as "run.stop".</param>
    /// <param name="clicked">Set to true when a test presses it.</param>
    [Conditional("QA_BUILD")]
    public static void Press(string id, ref bool clicked)
    {
#if QA_BUILD
        clicked |= Qa.QaProbe.Pressed(id);
#endif
    }

    /// <summary>A control that is clicked, one of several.</summary>
    /// <param name="id">Its stable name.</param>
    /// <param name="clicked">Set to true when a test presses it.</param>
    /// <param name="selected">Whether it is the chosen one now.</param>
    [Conditional("QA_BUILD")]
    public static void Press(string id, ref bool clicked, bool selected)
    {
#if QA_BUILD
        clicked |= Qa.QaProbe.Pressed(id, selected ? "selected" : null);
#endif
    }

    /// <summary>A line in a menu, which closes the menu like a click on it does.</summary>
    /// <param name="id">Its stable name.</param>
    /// <param name="clicked">Set to true when a test presses it.</param>
    [Conditional("QA_BUILD")]
    public static void MenuLine(string id, ref bool clicked)
    {
#if QA_BUILD
        if (Qa.QaProbe.Pressed(id))
        {
            clicked = true;
            Dalamud.Bindings.ImGui.ImGui.CloseCurrentPopup();
        }
#endif
    }

    /// <summary>A tick box.</summary>
    /// <param name="id">Its stable name.</param>
    /// <param name="ticked">Flipped when a test presses it.</param>
    /// <param name="changed">Set to true when a test presses it.</param>
    [Conditional("QA_BUILD")]
    public static void Tick(string id, ref bool ticked, ref bool changed)
    {
#if QA_BUILD
        if (Qa.QaProbe.Pressed(id, ticked ? "ticked" : "unticked"))
        {
            ticked = !ticked;
            changed = true;
        }
#endif
    }

    /// <summary>A text field.</summary>
    /// <param name="id">Its stable name.</param>
    /// <param name="text">Replaced when a test types in it.</param>
    /// <param name="entered">Set to true when the test also presses Enter.</param>
    /// <param name="maxLength">The field's own limit; longer text is cut like the field cuts it.</param>
    [Conditional("QA_BUILD")]
    public static void Text(string id, ref string text, ref bool entered, int maxLength)
    {
#if QA_BUILD
        if (Qa.QaProbe.Typed(id, text, out var submit) is { } typed)
        {
            text = typed.Length > maxLength ? typed[..maxLength] : typed;
            entered |= submit;
        }
#endif
    }

    /// <summary>A text field that also does something while the player is in it, such as opening suggestions.</summary>
    /// <param name="id">Its stable name.</param>
    /// <param name="text">Replaced when a test types in it.</param>
    /// <param name="entered">Set to true when the test also presses Enter.</param>
    /// <param name="maxLength">The field's own limit.</param>
    /// <param name="active">Set to true for the frame a test types.</param>
    [Conditional("QA_BUILD")]
    public static void Text(string id, ref string text, ref bool entered, int maxLength, ref bool active)
    {
#if QA_BUILD
        var before = Qa.QaProbe.TypedCount;
        Text(id, ref text, ref entered, maxLength);
        active |= Qa.QaProbe.TypedCount != before;
#endif
    }

    /// <summary>A whole number field.</summary>
    /// <param name="id">Its stable name.</param>
    /// <param name="number">Replaced when a test types in it.</param>
    [Conditional("QA_BUILD")]
    public static void Number(string id, ref int number)
    {
#if QA_BUILD
        number = Qa.QaProbe.TypedNumber(id, number);
#endif
    }
}
