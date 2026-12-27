using System.Globalization;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Decorating;

/// <summary>
/// The five steps in words (approved with the Homes mock-ups, 2026-12-23). A step without pieces isn't shown, and "Placed"
/// only for a project that has a home.
/// </summary>
public static class ProjectSteps
{
    /// <summary>The steps in the order they're shown.</summary>
    public static readonly IReadOnlyList<ProjectStep> All = [ProjectStep.Review, ProjectStep.Acquire, ProjectStep.Retrieve, ProjectStep.Ready, ProjectStep.Placed];

    // The order in which a project's steps are offered when it's opened: what there is to get comes first.
    private static readonly ProjectStep[] OpenFirst = [ProjectStep.Acquire, ProjectStep.Review, ProjectStep.Retrieve, ProjectStep.Ready, ProjectStep.Placed];

    /// <summary>
    /// Gets a step's colour, in the bar and over its rows. It's what the step means for the player, and the blue of where they
    /// are for what they can place right away.
    /// </summary>
    /// <param name="step">The step.</param>
    public static Rgb Colour(ProjectStep step) => step switch
    {
        ProjectStep.Review => Meanings.Of(Tone.Attention),
        ProjectStep.Acquire => Meanings.Of(Tone.Plain),
        ProjectStep.Retrieve => Meanings.Of(Tone.Pending),
        ProjectStep.Ready => Meanings.Here,
        _ => Meanings.Of(Tone.Good),
    };

    /// <summary>Gets a step's name.</summary>
    /// <param name="step">The step.</param>
    /// <param name="brief">Whether to shorten the two long ones, for a small window.</param>
    /// <returns>The name.</returns>
    public static string Name(ProjectStep step, bool brief = false) => step switch
    {
        ProjectStep.Review => brief ? "Review" : "Needs review",
        ProjectStep.Acquire => "To acquire",
        ProjectStep.Retrieve => "To retrieve",
        ProjectStep.Ready => brief ? "Ready" : "Ready to place",
        _ => "Placed",
    };

    /// <summary>Gets the steps a project shows: those with pieces, and "Placed" whenever it has a home.</summary>
    /// <param name="project">The project's pieces.</param>
    /// <param name="home">Whether it has a home.</param>
    /// <param name="held">A step that stays without pieces, because the player is changing its last one.</param>
    /// <returns>The steps, in order.</returns>
    public static IReadOnlyList<ProjectStep> Shown(ProjectBreakdown project, bool home, ProjectStep? held = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        return [.. All.Where(s => project.At(s) > 0 || s == held || (s == ProjectStep.Placed && home))];
    }

    /// <summary>
    /// Gets the step a project opens on: the one that was open, while it still has pieces, or the first with something to do.
    /// A project with nothing in it opens where furnishings are added.
    /// </summary>
    /// <param name="project">The project's pieces.</param>
    /// <param name="home">Whether it has a home.</param>
    /// <param name="last">The step that was open, or null.</param>
    /// <param name="held">A step that stays without pieces, because the player is changing its last one.</param>
    /// <returns>The step.</returns>
    public static ProjectStep Open(ProjectBreakdown project, bool home, ProjectStep? last, ProjectStep? held = null)
    {
        if (project is { Required: 0 })
        {
            return ProjectStep.Acquire;
        }

        var shown = Shown(project, home, held);
        return last is { } open && shown.Contains(open) ? open : OpenFirst.Where(shown.Contains).DefaultIfEmpty(ProjectStep.Acquire).First();
    }

    /// <summary>Says a few words about a step's pieces, for under its number.</summary>
    /// <param name="step">The step.</param>
    /// <param name="project">The project's pieces.</param>
    /// <param name="holders">Who or what holds the pieces to retrieve, the most first.</param>
    /// <param name="home">Whether the project has a home.</param>
    /// <returns>The words.</returns>
    public static string Note(ProjectStep step, ProjectBreakdown project, IReadOnlyList<string> holders, bool home)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(holders);
        return step switch
        {
            ProjectStep.Review => Parts((project.Reserved, "reserved"), (project.Unsure, "unsure")),
            ProjectStep.Acquire => Parts((project.ToBuy, "to buy"), (project.ToCraft, "to craft"), (project.At(step) - project.ToBuy - project.ToCraft, "other")),
            ProjectStep.Retrieve => Holders(holders),
            ProjectStep.Ready => !home ? "waiting for a home" : project.ReadySeen ? "in your bags" : "you have them",
            _ => $"of {project.Required.ToString("N0", CultureInfo.InvariantCulture)}",
        };
    }

    /// <summary>
    /// Says a step's name and words on their own, for pointing at it where there's no room for the words. "of 1,268" stands
    /// under a number on the page, so here the number comes with it (DalamudQA on PR 137: "Placed: of 4").
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="project">The project's pieces.</param>
    /// <param name="note">Its words, from <see cref="Note"/>.</param>
    /// <returns>The words, such as "Placed: 1,144 of 1,268".</returns>
    public static string Hint(ProjectStep step, ProjectBreakdown project, string note)
    {
        ArgumentNullException.ThrowIfNull(project);
        var number = step == ProjectStep.Placed ? project.At(step).ToString("N0", CultureInfo.InvariantCulture) + " " : string.Empty;
        return $"{Name(step)}: {number}{note}";
    }

    /// <summary>Names who holds something, up to three: "Mira, Tobin, storeroom" or "Mira, Tobin and 3 more".</summary>
    /// <param name="holders">The names.</param>
    /// <returns>The words.</returns>
    public static string Holders(IReadOnlyList<string> holders)
    {
        ArgumentNullException.ThrowIfNull(holders);
        return holders.Count <= 3 ? string.Join(", ", holders) : $"{holders[0]}, {holders[1]} and {holders.Count - 2} more";
    }

    private static string Parts(params (int Pieces, string Words)[] parts) =>
        string.Join(", ", parts.Where(p => p.Pieces > 0).Select(p => $"{p.Pieces.ToString("N0", CultureInfo.InvariantCulture)} {p.Words}"));
}
