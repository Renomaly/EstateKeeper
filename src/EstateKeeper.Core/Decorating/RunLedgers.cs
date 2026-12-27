using EstateKeeper.Core.Storage;

namespace EstateKeeper.Core.Decorating;

/// <summary>
/// Whose shopping run is whose. <see cref="EstateData.ActiveRun"/> is the run of the character that is logged in.
/// Runs of other characters that were cut off, or still have a purchase in doubt, wait in
/// <see cref="EstateData.OtherRuns"/> until that character is back.
/// </summary>
public static class RunLedgers
{
    /// <summary>Makes <see cref="EstateData.ActiveRun"/> this character's run, and sets another character's aside.</summary>
    /// <param name="data">The saved data.</param>
    /// <param name="contentId">The character that is logged in.</param>
    /// <returns>Whether anything changed and needs saving.</returns>
    public static bool SwitchTo(EstateData data, ulong contentId)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (contentId == 0 || (data.ActiveRun is null && data.OtherRuns is null) || data.ActiveRun?.ContentId == contentId)
        {
            return false;
        }

        var others = data.OtherRuns ?? [];
        var mine = others.Find(r => r.ContentId == contentId);
        if (mine is null && data.ActiveRun is null)
        {
            return false;
        }

        others.RemoveAll(r => r.ContentId == contentId || r.ContentId == data.ActiveRun?.ContentId);
        if (data.ActiveRun is { } theirs && theirs.ContentId != 0 && IsOpen(theirs))
        {
            others.Add(theirs);
        }

        data.ActiveRun = mine;
        data.OtherRuns = others.Count > 0 ? others : null;
        return true;
    }

    /// <summary>Gets every run kept, the logged-in character's first.</summary>
    /// <param name="data">The saved data.</param>
    /// <returns>The runs.</returns>
    public static IEnumerable<RunLedger> All(EstateData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data.ActiveRun is { } mine ? [mine, .. data.OtherRuns ?? []] : data.OtherRuns ?? [];
    }

    /// <summary>Gets how many pieces of an item any character's run may have bought for a list, still to be answered.</summary>
    /// <param name="data">The saved data.</param>
    /// <param name="list">The list; null for the unsorted wishlist.</param>
    /// <param name="itemId">The item.</param>
    /// <returns>The pieces only the player can tell about.</returns>
    public static int InDoubt(EstateData data, Guid? list, uint itemId) => All(data).Sum(r => r.InDoubt(list, itemId));

    /// <summary>Gets whether a run can be continued: nothing in doubt for the character logged in, nor for the one whose run it was.</summary>
    /// <param name="data">The saved data.</param>
    /// <param name="record">The run.</param>
    /// <returns>Whether no question stands in the way.</returns>
    public static bool NothingInDoubt(EstateData data, ShoppingRunRecord record)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(record);
        return data.ActiveRun is not { Blocked: true } && data.OtherRuns?.Exists(r => r.ContentId == record.ContentId && r.Blocked) != true;
    }

    /// <summary>Lets go of other characters' runs that nothing is left to do for.</summary>
    /// <param name="data">The saved data.</param>
    public static void DropSettled(EstateData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        data.OtherRuns?.RemoveAll(r => !IsOpen(r));
        if (data.OtherRuns is { Count: 0 })
        {
            data.OtherRuns = null;
        }
    }

    // A run that ended with everything known is in the history, so its ledger isn't needed.
    private static bool IsOpen(RunLedger run) => !run.Closed || run.Blocked;
}
