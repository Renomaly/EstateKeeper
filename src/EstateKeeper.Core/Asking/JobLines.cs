namespace EstateKeeper.Core.Asking;

/// <summary>What Caretaker says once it has changed the player's job, one line for each of them (Renomaly, 2026-12-30).</summary>
public static class JobLines
{
    /// <summary>What it says for a class, and for a job that's newer than this list.</summary>
    public const string AnyOther = "Changed and ready. Very smart.";

    // By the game's number for the job.
    private static readonly Dictionary<int, string> Lines = new()
    {
        // Tanks
        [19] = "Shield up, shoes off at the door, please.",
        [21] = "Do mind the doorframe with that axe.",
        [32] = "Brooding, are we? I'll leave the lamp low.",
        [37] = "A sword that's also a gun. Not indoors, thank you.",

        // Healers
        [24] = "Lovely. The plants always perk up when you're a White Mage.",
        [28] = "Do ask the fairy not to rearrange the shelves.",
        [33] = "The cards say you'll need more storage. They always do.",
        [40] = "Four floating gadgets. I'll dust around them.",

        // Melee
        [20] = "Fists only on the training dummy, please.",
        [22] = "Mind the ceiling. I mean it.",
        [30] = "The front door does work, you know.",
        [34] = "Very elegant. Kindly don't slice the curtains.",
        [39] = "Your tall friend may wait in the hall.",
        [41] = "Two swords, then one, then two. Do make up your mind.",
        [43] = "House rule: paws wiped, and nobody on the sofa.",

        // Ranged
        [23] = "A little music! The neighbours will adore it. Probably.",
        [31] = "If it ticks, it stays in the garden.",
        [38] = "Splendid! I'll roll up the rug.",

        // Casters
        [25] = "I've moved the curtains. And the rug. And myself.",
        [27] = "No Bahamut in the sitting room.",
        [35] = "Very dashing. Wipe that rapier first.",
        [42] = "The walls are finished, thank you. Canvas only.",
        [36] = "Whatever you learned out there, don't do it in here.",

        // Crafters
        [8] = "At last, a professional.",
        [9] = "The hinges have been asking after you.",
        [10] = "Hammer quietly. The neighbours have opinions.",
        [11] = "Something small and sparkly for the mantel, perhaps?",
        [12] = "That armchair could use you.",
        [13] = "Careful with the scarf. Admire, don't alter.",
        [14] = "Windows open, please.",
        [15] = "Oh, good. I'll set the table.",

        // Gatherers
        [16] = "Boots on the mat. All of that is coming off on the carpet.",
        [17] = "The garden will be so pleased.",
        [18] = "Good luck! The fish stays outside.",
    };

    /// <summary>Gets the jobs that have a line of their own, by the game's numbers.</summary>
    public static IReadOnlyCollection<int> Known => Lines.Keys;

    /// <summary>Gets what it says once the player is that.</summary>
    /// <param name="job">The game's number for the job.</param>
    public static string For(int job) => Lines.GetValueOrDefault(job, AnyOther);
}
