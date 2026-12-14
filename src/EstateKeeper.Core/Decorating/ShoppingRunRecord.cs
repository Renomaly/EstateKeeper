namespace EstateKeeper.Core.Decorating;

/// <summary>One line of a finished run: an item at one stop.</summary>
public sealed class RunRecordLine
{
    /// <summary>Gets or sets the item; 0 in records made before ids were kept.</summary>
    public uint ItemId { get; set; }

    /// <summary>Gets or sets the item's name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets how many the run wanted at this stop.</summary>
    public int Wanted { get; set; }

    /// <summary>Gets or sets how many it bought there.</summary>
    public int Bought { get; set; }

    /// <summary>Gets or sets the gil spent there.</summary>
    public long Spent { get; set; }

    /// <summary>Gets or sets the world or merchant.</summary>
    public string Where { get; set; } = string.Empty;

    /// <summary>Gets or sets why it wasn't fully bought; null when it was.</summary>
    public string? Reason { get; set; }
}

/// <summary>One list's part of a run that shopped for several (plan Phase 7).</summary>
public sealed class RunRecordProject
{
    /// <summary>Gets or sets the list; null for the unsorted wishlist.</summary>
    public Guid? ProjectId { get; set; }

    /// <summary>Gets or sets the list's name when the run started.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the pieces the run set out to buy for it.</summary>
    public int Wanted { get; set; }

    /// <summary>Gets or sets the pieces it got.</summary>
    public int Bought { get; set; }

    /// <summary>Gets or sets the pieces the list needs in all.</summary>
    public int Needed { get; set; }

    /// <summary>Gets or sets the pieces owned before the run.</summary>
    public int HaveBefore { get; set; }

    /// <summary>Gets or sets the pieces owned after it.</summary>
    public int HaveAfter { get; set; }
}

/// <summary>
/// What one shopping run did (plan Phase 6; Renomaly chose "Start Phase 6", 2026-12-14): kept after the run so the
/// report can be read again, a later run can retry what was missed, and a project shows its last runs.
/// </summary>
public sealed class ShoppingRunRecord
{
    /// <summary>Gets or sets the run's id (the ledger's).</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the project; null for the unsorted wishlist.</summary>
    public Guid? ProjectId { get; set; }

    /// <summary>Gets or sets the project's name when the run started.</summary>
    public string ProjectName { get; set; } = string.Empty;

    /// <summary>Gets or sets the character that ran it.</summary>
    public ulong ContentId { get; set; }

    /// <summary>Gets or sets the strategy's name.</summary>
    public string Strategy { get; set; } = string.Empty;

    /// <summary>Gets or sets where the run was allowed to shop.</summary>
    public string Scope { get; set; } = string.Empty;

    /// <summary>Gets or sets when it started.</summary>
    public DateTimeOffset Started { get; set; }

    /// <summary>Gets or sets when it ended.</summary>
    public DateTimeOffset Ended { get; set; }

    /// <summary>Gets or sets the estimate the player saw before starting.</summary>
    public long Estimate { get; set; }

    /// <summary>Gets or sets the most the run was allowed to spend.</summary>
    public long Limit { get; set; }

    /// <summary>Gets or sets the gil that reliably left, from the ledger.</summary>
    public long Spent { get; set; }

    /// <summary>
    /// Gets or sets the saving the plan expected against buying on the home world; null when the home world's data
    /// wasn't reliable enough to say.
    /// </summary>
    public long? PlannedSavings { get; set; }

    /// <summary>Gets or sets how many items that saving covers.</summary>
    public int SavingsItems { get; set; }

    /// <summary>Gets or sets a value indicating whether the run was cut off by a reload, crash or logout.</summary>
    public bool CutOff { get; set; }

    /// <summary>Gets or sets why the run stopped early; null when it ran to the end.</summary>
    public string? StoppedBecause { get; set; }

    /// <summary>Gets or sets the worlds the run bought or tried to buy on, in order.</summary>
    public List<string> Worlds { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the run ended with the trip home.</summary>
    public bool ReturnedHome { get; set; }

    /// <summary>Gets or sets the pieces handed to retainers.</summary>
    public int HandedToRetainers { get; set; }

    /// <summary>Gets or sets the pieces the project needed in all.</summary>
    public int Needed { get; set; }

    /// <summary>Gets or sets the pieces owned before the run.</summary>
    public int HaveBefore { get; set; }

    /// <summary>Gets or sets the pieces owned after it.</summary>
    public int HaveAfter { get; set; }

    /// <summary>
    /// Gets or sets the pieces the run set out to buy per item, keyed like <see cref="KeyOf"/>. The plan can split one
    /// item over several worlds, so the lines alone can't tell a planned split from a fallback world (Renomaly's
    /// report read "5 of 5" with a piece missed, 2026-12-15). Empty in records made before it was kept.
    /// </summary>
    public Dictionary<string, int> PlannedPieces { get; set; } = [];

    /// <summary>The key an item has in <see cref="PlannedPieces"/>: its id, or its name when the id isn't known.</summary>
    /// <param name="itemId">The item, or 0.</param>
    /// <param name="name">Its name.</param>
    /// <returns>The key.</returns>
    public static string KeyOf(uint itemId, string name) => itemId != 0 ? $"#{itemId}" : name;

    /// <summary>
    /// Gets or sets the lists a run shopped for when there was more than one (plan Phase 7; Renomaly approved
    /// estatekeeper/multi-project-concept.png, 2026-12-15), in the order they were picked. Empty for a run of one list.
    /// </summary>
    public List<RunRecordProject> Projects { get; set; } = [];

    /// <summary>
    /// Gets or sets what the run collected from retainers before buying (plan Phase 7): Bought is the pieces taken,
    /// Where the retainer's name. Not part of the pieces bought or the gil spent.
    /// </summary>
    public List<RunRecordLine> Collected { get; set; } = [];

    /// <summary>Gets or sets the lines, in the order the run worked through them.</summary>
    public List<RunRecordLine> Lines { get; set; } = [];

    /// <summary>Gets how many pieces the run bought.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Bought => Lines.Sum(l => l.Bought);

    /// <summary>Gets how many pieces the run set out to buy: each item's largest ask, since a fallback world repeats the item.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Wanted => Outstanding(includeBought: true).Sum(o => o.Quantity);

    /// <summary>Gets how long the run took.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public TimeSpan Elapsed => Ended > Started ? Ended - Started : TimeSpan.Zero;

    /// <summary>
    /// Gets the saving to show: the planned one, and only when the home data was reliable and the run bought
    /// everything it set out to, because a partial run isn't comparable with the plan.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long? Savings => PlannedSavings is { } saving && SavingsItems > 0 && !CutOff && Unresolved().Count == 0 ? saving : null;

    /// <summary>Gets what's still to buy, per item: what Retry remaining plans.</summary>
    /// <returns>Items with the pieces outstanding, in the run's order.</returns>
    public IReadOnlyList<(uint ItemId, string Name, int Quantity)> Unresolved() => Outstanding(includeBought: false);

    private List<(uint ItemId, string Name, int Quantity)> Outstanding(bool includeBought)
    {
        // The same item can appear at several stops when a fallback world was tried: what it wanted is the largest
        // ask, what it got is the sum.
        var list = new List<(uint, string, int)>();
        foreach (var group in Lines.GroupBy(l => KeyOf(l.ItemId, l.Name)))
        {
            var first = group.First();
            var wanted = PlannedPieces.TryGetValue(group.Key, out var planned) ? Math.Max(planned, group.Sum(l => l.Bought)) : group.Max(l => l.Wanted);
            var quantity = includeBought ? wanted : wanted - group.Sum(l => l.Bought);
            if (quantity > 0)
            {
                list.Add((first.ItemId, first.Name, quantity));
            }
        }

        return list;
    }
}

/// <summary>The saved runs (plan Phase 6): the last 20 per project, newest first.</summary>
public static class ShoppingHistory
{
    /// <summary>How many runs are kept per project.</summary>
    public const int PerProject = 20;

    /// <summary>Adds a run and drops the project's oldest beyond <see cref="PerProject"/>. A run already there is replaced.</summary>
    /// <param name="history">The saved runs.</param>
    /// <param name="record">The run.</param>
    public static void Add(List<ShoppingRunRecord> history, ShoppingRunRecord record)
    {
        history.RemoveAll(r => r.Id == record.Id);
        history.Insert(0, record);
        var kept = 0;
        history.RemoveAll(r => r.ProjectId == record.ProjectId && ++kept > PerProject);
    }

    /// <summary>Gets a project's runs, newest first.</summary>
    /// <param name="history">The saved runs.</param>
    /// <param name="projectId">The project; null for the unsorted wishlist.</param>
    /// <returns>The runs.</returns>
    public static IReadOnlyList<ShoppingRunRecord> For(IEnumerable<ShoppingRunRecord> history, Guid? projectId) =>
        [.. history.Where(r => r.ProjectId == projectId || r.Projects.Any(p => p.ProjectId == projectId)).OrderByDescending(r => r.Ended)];

    /// <summary>Drops the runs of projects that no longer exist.</summary>
    /// <param name="history">The saved runs.</param>
    /// <param name="projects">The ids of the projects that exist.</param>
    /// <returns>How many were dropped.</returns>
    public static int Prune(List<ShoppingRunRecord> history, IReadOnlyCollection<Guid> projects) =>
        history.RemoveAll(r => r.ProjectId is { } id && !projects.Contains(id));
}
