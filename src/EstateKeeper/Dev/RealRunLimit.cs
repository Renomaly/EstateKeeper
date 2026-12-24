// Compiled only into Dev builds (Configuration=Dev). See EstateKeeper.csproj.
#if DEV_BUILD
using System.Text.Json;

namespace EstateKeeper.Dev;

/// <summary>
/// The limits on real shopping runs that DalamudQA starts by command (Renomaly, 2026-12-23): one named test character
/// only, and at most <see cref="MostGil"/> gil a run, teleports included. The Dev build really buys, so this holds the
/// limit itself rather than trusting the tool that sends the commands. Runs the player starts by hand aren't touched.
/// </summary>
/// <param name="character">Reads the logged-in character's name and home world, or null when nobody is logged in.</param>
internal sealed class RealRunLimit(Func<RealRunLimit.Character?> character)
{
    /// <summary>The most gil one commanded run may spend, teleports included. A settings file can only lower it.</summary>
    public const long MostGil = 3_000;

    /// <summary>The settings file, in the Dev build's own config folder. Without it no command is accepted.</summary>
    public const string FileName = "real-runs.json";

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private Settings? settings;
    private long gilAtStart;
    private long before;
    private long sent;

    /// <summary>A character.</summary>
    /// <param name="Name">Full name.</param>
    /// <param name="HomeWorld">Home world.</param>
    internal sealed record Character(string Name, string HomeWorld);

    /// <summary>What <see cref="FileName"/> holds.</summary>
    /// <param name="CharacterName">The only character that may be used.</param>
    /// <param name="HomeWorld">That character's home world.</param>
    /// <param name="MaxGil">A lower limit than <see cref="MostGil"/>, if wanted.</param>
    internal sealed record Settings(string? CharacterName, string? HomeWorld, long? MaxGil);

    /// <summary>Gets a value indicating whether commands are on, so a run started now is a commanded one.</summary>
    public bool On { get; private set; }

    /// <summary>Gets a value indicating whether the run under way was started while commands were on.</summary>
    public bool RunLimited { get; private set; }

    /// <summary>Gets the most gil a commanded run may spend.</summary>
    public long Limit => settings is null ? 0 : Math.Clamp(settings.MaxGil ?? MostGil, 0, MostGil);

    /// <summary>Gets what the last commanded run counted against its limit.</summary>
    public long Counted { get; private set; }

    /// <summary>Reads the settings file. Returns null when there is none, or it can't be read.</summary>
    public static Settings? Load(string folder)
    {
        try
        {
            return JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path.Combine(folder, FileName)), Json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Turns commands on. Returns why not, or null.</summary>
    /// <param name="loaded">The settings file's content.</param>
    /// <param name="running">Whether a shopping run is under way.</param>
    public string? TurnOn(Settings? loaded, bool running)
    {
        if (On)
        {
            return WrongCharacter();
        }

        if (running)
        {
            return "a shopping run is under way";
        }

        if (string.IsNullOrWhiteSpace(loaded?.CharacterName) || string.IsNullOrWhiteSpace(loaded.HomeWorld))
        {
            return $"{FileName} doesn't name the test character";
        }

        settings = loaded;
        if (WrongCharacter() is { } wrong)
        {
            settings = null;
            return wrong;
        }

        On = true;
        return null;
    }

    /// <summary>Turns commands off. A run that was started with them keeps its limit until it ends.</summary>
    public void TurnOff() => On = false;

    /// <summary>Why the logged-in character may not be used, or null.</summary>
    public string? WrongCharacter() =>
        settings is { } s && character() is { } now
        && string.Equals(now.Name, s.CharacterName, StringComparison.Ordinal)
        && string.Equals(now.HomeWorld, s.HomeWorld, StringComparison.OrdinalIgnoreCase)
            ? null
            : "the test character isn't the one logged in";

    /// <summary>A run is starting. Returns why it may not, or null.</summary>
    /// <param name="planned">What its plan costs with tax.</param>
    /// <param name="spentBefore">What an interrupted run it continues had spent.</param>
    /// <param name="gil">The character's gil.</param>
    public string? Begin(long planned, long spentBefore, long gil)
    {
        RunLimited = On;
        if (!On)
        {
            return null;
        }

        gilAtStart = gil;
        before = Math.Max(0, spentBefore);
        sent = 0;
        Counted = before;
        var refused = Refuse(planned, gil);
        RunLimited = refused is null;
        return refused;
    }

    /// <summary>The run ended.</summary>
    public void End() => RunLimited = false;

    /// <summary>Lowers a run's own spending limit to what this one leaves.</summary>
    public long Lower(long spendLimit) => RunLimited ? Math.Min(spendLimit, Limit - before) : spendLimit;

    /// <summary>Asks to buy something. Returns why not, or null, and then counts it.</summary>
    /// <param name="price">What it costs with tax.</param>
    /// <param name="currency">0 for gil, otherwise the currency's item.</param>
    /// <param name="gil">The character's gil.</param>
    public string? Buy(long price, uint currency, long gil) =>
        !RunLimited ? null
        : currency != 0 ? "a test run only spends gil"
        : Spend(price, gil);

    /// <summary>Asks to start a trip. Returns why not, or null, and then counts its fee.</summary>
    /// <param name="fee">The teleport fee, or more when it isn't known.</param>
    /// <param name="gil">The character's gil.</param>
    public string? Travel(long fee, long gil) => RunLimited ? Spend(fee, gil) : null;

    private string? Spend(long cost, long gil)
    {
        if (Refuse(cost, gil) is { } refused)
        {
            return refused;
        }

        sent += Math.Max(0, cost);
        Counted = Spent(gil);
        return null;
    }

    private string? Refuse(long cost, long gil)
    {
        if (WrongCharacter() is { } wrong)
        {
            return wrong;
        }

        var spent = Spent(gil);
        return cost < 0 || spent + cost > Limit ? $"it would take the test run over its limit of {Limit:N0} gil, teleports included ({spent:N0} counted so far, {cost:N0} more)" : null;
    }

    // Everything asked for counts, even when the game then didn't do it, and so does gil that left some other way.
    private long Spent(long gil) => before + Math.Max(sent, gilAtStart - gil);
}
#endif
