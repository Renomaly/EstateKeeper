using EstateKeeper.Core.Decorating;

namespace EstateKeeper;

/// <summary>
/// Where the pieces of the projects that came from a layout go. A file is read in the background, once and again after it
/// has changed, so opening a project never waits for it.
/// </summary>
internal sealed class LayoutPlans(Plugin plugin)
{
    private const long LookAgainMs = 5_000;

    private readonly Dictionary<(string Path, LayoutSide Side), Known> files = [];
    private readonly HashSet<Guid> noted = [];

    /// <summary>What is known of a file's plan. Only one task at a time looks at the file.</summary>
    private sealed class Known
    {
        public Task Looking { get; set; } = Task.CompletedTask;

        public long LookedAt { get; set; } = -LookAgainMs;

        public DateTime Written { get; set; }

        public (LayoutPlan Plan, DateTime Written)? Read { get; set; }
    }

    /// <summary>Gets a project's plan and when its file was last changed. It's null while the file is read for the first time, and without a file that says where anything goes.</summary>
    /// <param name="project">The project.</param>
    public (LayoutPlan Plan, DateTime Written)? Of(DecorProject project)
    {
        if (project.FilePath is not { Length: > 0 } path)
        {
            return null;
        }

        var key = (path, project.Side);
        if (!files.TryGetValue(key, out var known))
        {
            files[key] = known = new Known();
        }

        if (!known.Looking.IsCompleted)
        {
            return known.Read;
        }

        var now = Environment.TickCount64;
        if (now - known.LookedAt >= LookAgainMs)
        {
            known.LookedAt = now;
            known.Looking = Task.Run(() => Look(known, path, project.Side));
        }

        if (known.Read is { } read && noted.Add(project.Id))
        {
            NoteOn(project, read.Plan);
        }

        return known.Read;
    }

    private static void Look(Known known, string path, LayoutSide side)
    {
        try
        {
            var written = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
            if (written == known.Written)
            {
                return;
            }

            known.Written = written;
            var plan = written == default ? null : ReMakePlaceLayout.Plan(File.ReadAllText(path), side);
            known.Read = plan is { Spots.Count: > 0 } ? (plan, written) : null;
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
        {
            known.Read = null;
        }
    }

    // A project from before EstateKeeper read where things go learns it here. Later ones learn it with their import.
    private void NoteOn(DecorProject project, LayoutPlan plan)
    {
        var wishlist = plugin.Store.Data.Wishlist;
        if (project.MadeFor is null && !wishlist.Exists(w => w.ProjectId == project.Id && w.Floors is { Count: > 0 }) && plan.NoteOn(project, wishlist))
        {
            plugin.Store.Save();
        }
    }
}
