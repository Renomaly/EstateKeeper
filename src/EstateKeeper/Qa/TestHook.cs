namespace EstateKeeper.Qa;

/// <summary>
/// Names a control for DalamudQA's tests, right after it is drawn, so a test can find it and use it without the mouse.
/// Every call sits in <c>#if QA_BUILD</c> and this folder is compiled only into the QA build, which is never published,
/// so no other build holds the calls or the names.
/// </summary>
internal static class TestHook
{
    /// <summary>A control that is clicked.</summary>
    /// <param name="id">Its stable name, such as "run.stop".</param>
    /// <param name="clicked">Set to true when a test presses it.</param>
    public static void Press(string id, ref bool clicked)
    {
        clicked |= QaProbe.Pressed(id);
    }

    /// <summary>A control that is clicked, one of several.</summary>
    /// <param name="id">Its stable name.</param>
    /// <param name="clicked">Set to true when a test presses it.</param>
    /// <param name="selected">Whether it is the chosen one now.</param>
    public static void Press(string id, ref bool clicked, bool selected)
    {
        clicked |= QaProbe.Pressed(id, selected ? "selected" : null);
    }

    /// <summary>A control that is clicked, and says more than whether it is chosen, such as "open" or "ticked".</summary>
    /// <param name="id">Its stable name.</param>
    /// <param name="clicked">Set to true when a test presses it.</param>
    /// <param name="value">What it says now, or null.</param>
    public static void Press(string id, ref bool clicked, string? value)
    {
        clicked |= QaProbe.Pressed(id, value);
    }

    /// <summary>A line in a menu, which closes the menu like a click on it does.</summary>
    /// <param name="id">Its stable name.</param>
    /// <param name="clicked">Set to true when a test presses it.</param>
    public static void MenuLine(string id, ref bool clicked)
    {
        if (QaProbe.Pressed(id))
        {
            clicked = true;
            Dalamud.Bindings.ImGui.ImGui.CloseCurrentPopup();
        }
    }

    /// <summary>A tick box.</summary>
    /// <param name="id">Its stable name.</param>
    /// <param name="ticked">Flipped when a test presses it.</param>
    /// <param name="changed">Set to true when a test presses it.</param>
    public static void Tick(string id, ref bool ticked, ref bool changed)
    {
        if (QaProbe.Pressed(id, ticked ? "ticked" : "unticked"))
        {
            ticked = !ticked;
            changed = true;
        }
    }

    /// <summary>A text field.</summary>
    /// <param name="id">Its stable name.</param>
    /// <param name="text">Replaced when a test types in it.</param>
    /// <param name="entered">Set to true when the test also presses Enter.</param>
    /// <param name="maxLength">The field's own limit; longer text is cut like the field cuts it.</param>
    public static void Text(string id, ref string text, ref bool entered, int maxLength)
    {
        if (QaProbe.Typed(id, text, out var submit) is { } typed)
        {
            text = typed.Length > maxLength ? typed[..maxLength] : typed;
            entered |= submit;
        }
    }

    /// <summary>A text field that also does something while the player is in it, such as opening suggestions.</summary>
    /// <param name="id">Its stable name.</param>
    /// <param name="text">Replaced when a test types in it.</param>
    /// <param name="entered">Set to true when the test also presses Enter.</param>
    /// <param name="maxLength">The field's own limit.</param>
    /// <param name="active">Set to true for the frame a test types.</param>
    public static void Text(string id, ref string text, ref bool entered, int maxLength, ref bool active)
    {
        var before = QaProbe.TypedCount;
        Text(id, ref text, ref entered, maxLength);
        active |= QaProbe.TypedCount != before;
    }

    /// <summary>A whole number field.</summary>
    /// <param name="id">Its stable name.</param>
    /// <param name="number">Replaced when a test types in it.</param>
    public static void Number(string id, ref int number)
    {
        number = QaProbe.TypedNumber(id, number);
    }
}
