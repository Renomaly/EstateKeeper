using EstateKeeper.Core.Characters;

namespace EstateKeeper.Core.Storage;

/// <summary>Everything EstateKeeper keeps about the player, saved as one JSON file on their computer.</summary>
public sealed class EstateData
{
    /// <summary>The schema version this build writes.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Gets or sets the schema version of the stored file.</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Gets or sets the known characters.</summary>
    public List<TrackedCharacter> Characters { get; set; } = [];

    /// <summary>Gets or sets the start of a known entry period, or null to use the built-in default.</summary>
    public DateTimeOffset? LotteryAnchor { get; set; }

    /// <summary>Gets or sets when deadline alerts were last checked.</summary>
    public DateTimeOffset? LastAlertCheck { get; set; }
}
