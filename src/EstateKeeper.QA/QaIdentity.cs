namespace EstateKeeper.QA;

/// <summary>How the QA build identifies itself, so Dalamud keeps its settings and data apart from the real plugin.</summary>
public static class QaIdentity
{
    /// <summary>The QA build's internal name. Dalamud derives the settings file and data folder from it.</summary>
    public const string InternalName = "EstateKeeperQA";

    /// <summary>The real plugin's internal name. The QA build never runs beside it.</summary>
    public const string ProductionInternalName = "EstateKeeper";

    /// <summary>Shown on every QA window title and on the banner.</summary>
    public const string Banner = "QA MODE";

    /// <summary>Put in front of every window title.</summary>
    public const string TitlePrefix = "[QA MODE] ";

    /// <summary>The QA build's slash command, so it never collides with the real plugin's.</summary>
    public const string Command = "/estateqa";
}
