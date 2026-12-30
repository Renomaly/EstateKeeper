namespace EstateKeeper.Core.Asking;

/// <summary>What Caretaker says once it has changed the player's job. Each of them has lines of its own (Renomaly, 2026-12-30).</summary>
public static class JobLines
{
    // By the game's number for the job.
    private static readonly Dictionary<int, string[]> Lines = new()
    {
        // Tanks
        [19] =
        [
            "Shield up, shoes off at the door, please.",
            "Clemency won't fix the plumbing. I checked.",
            "Hallowed Ground? It's a rather nice lawn, yes.",
        ],
        [21] =
        [
            "Do mind the doorframe with that axe.",
            "Fell Cleave the firewood, not the furniture.",
            "Inner Release is for outdoors.",
        ],
        [32] =
        [
            "Brooding, are we? I'll leave the lamp low.",
            "Living Dead? Not before breakfast.",
            "Do try not to monologue at the wallpaper.",
        ],
        [37] =
        [
            "A sword that's also a gun. Not indoors, thank you.",
            "If anyone says 'whatever', I'm hiding the gunblade.",
            "Continuation, continuation... are you quite finished?",
        ],

        // Healers
        [24] =
        [
            "Lovely. The plants always perk up when you're a White Mage.",
            "Glare, Glare, Glare. And they call you a healer.",
            "Holy! The windows, mind the windows.",
        ],
        [28] =
        [
            "Do ask the fairy not to rearrange the shelves.",
            "The fairy does the work and you take the credit. I understand her.",
            "Energy Drain? I feel that way about paperwork.",
        ],
        [33] =
        [
            "The cards say you'll need more storage. They always do.",
            "New cards again? They do keep redecorating you.",
            "I drew a card too. It says 'dust the shelves'.",
        ],
        [40] =
        [
            "Four floating gadgets. I'll dust around them.",
            "Pew pew, says the doctor.",
            "Kardia on me, please. I bruise easily.",
        ],

        // Melee
        [20] =
        [
            "Fists only on the training dummy, please.",
            "Rear, flank, rear. You'll make the neighbours dizzy.",
            "Punching is not a renovation technique.",
        ],
        [22] =
        [
            "Mind the ceiling. I mean it.",
            "The floor is lovely. Do try not to lie on it.",
            "Jump if you must. The chandelier was expensive.",
        ],
        [30] =
        [
            "The front door does work, you know.",
            "Is that a rabbit on your head? Wrong mudra, then.",
            "I saw you. I'm being polite about it.",
        ],
        [34] =
        [
            "Very elegant. Kindly don't slice the curtains.",
            "One very large number, coming up.",
            "You can't raise anyone, but you do look marvellous.",
        ],
        [39] =
        [
            "Your tall friend may wait in the hall.",
            "Finally, someone to do the hedges.",
            "Reap what you sow. Quite literally, with this garden.",
        ],
        [41] =
        [
            "Two swords, then one, then two. Do make up your mind.",
            "Fangs for coming home.",
            "Hiss all you like. The rent's still due.",
        ],
        [43] =
        [
            "House rule: paws wiped, and nobody on the sofa.",
            "I counted the pets twice. There are more now.",
            "Who's a good beast? Not that one. It ate a slipper.",
        ],

        // Ranged
        [23] =
        [
            "A little music! The neighbours will adore it. Probably.",
            "You spoony bard! Sorry, I've always wanted to say that.",
            "Requests? Anything but the one the whole city plays.",
        ],
        [31] =
        [
            "If it ticks, it stays in the garden.",
            "Is the Automaton Queen staying for tea?",
            "A drill, at last. I have shelves.",
        ],
        [38] =
        [
            "Splendid! I'll roll up the rug.",
            "Pick a partner. I'm flattered, but I've two left feet.",
            "Step, step, finish. Mind the vase.",
        ],

        // Casters
        [25] =
        [
            "I've moved the curtains. And the rug. And myself.",
            "Ley Lines down? Then you live there now.",
            "Fire, then ice. My lantern can't keep up.",
        ],
        [27] =
        [
            "No Bahamut in the sitting room.",
            "Carbuncle may stay. Ifrit may not.",
            "I summoned a plumber once. Took weeks.",
        ],
        [35] =
        [
            "Very dashing. Wipe that rapier first.",
            "Do pick everyone up off the floor, would you?",
            "Black, white, and red all over. Classic.",
        ],
        [42] =
        [
            "The walls are finished, thank you. Canvas only.",
            "I do hope that hammer is only painted.",
            "Smudge? Not on my skirting boards.",
        ],
        [36] =
        [
            "Whatever you learned out there, don't do it in here.",
            "Please don't use Bad Breath indoors.",
            "A thousand needles? In my cushions?",
        ],

        // Crafters
        [8] =
        [
            "At last, a professional.",
            "I wood never complain about you.",
            "Another chocobo-shaped chair? If you must.",
        ],
        [9] =
        [
            "The hinges have been asking after you.",
            "Strike while the iron's hot. I'll fetch water.",
            "You've really nailed it.",
        ],
        [10] =
        [
            "Hammer quietly. The neighbours have opinions.",
            "One hundred per cent quality, or we don't discuss it.",
            "Plate armour, dinner plates. Close enough?",
        ],
        [11] =
        [
            "Something small and sparkly for the mantel, perhaps?",
            "You do have a certain ring to you.",
            "Ninety-nine per cent chance, and it still failed? My condolences.",
        ],
        [12] =
        [
            "That armchair could use you.",
            "Hide the good cushions. Hide. You see?",
            "Tan it, don't ban it.",
        ],
        [13] =
        [
            "Careful with the scarf. Admire, don't alter.",
            "Sew far, sew good.",
            "Glamour is the true endgame. Carry on.",
        ],
        [14] =
        [
            "Windows open, please.",
            "If it's bubbling, is that good?",
            "I have a solution. Oh, so do you.",
        ],
        [15] =
        [
            "Oh, good. I'll set the table.",
            "Something with a party bonus, please.",
            "Those low-polygon grapes had better not be for me.",
        ],

        // Gatherers
        [16] =
        [
            "Boots on the mat. All of that is coming off on the carpet.",
            "You rock.",
            "The good ore only shows up when you're away. Always.",
        ],
        [17] =
        [
            "The garden will be so pleased.",
            "Leaf it to you.",
            "Hugging trees again? With a hatchet?",
        ],
        [18] =
        [
            "Good luck! The fish stays outside.",
            "Patience. It's a virtue, and also a button.",
            "Off to the boat? Do come back this time.",
        ],
    };

    // For a class, and for a job that's newer than this list.
    private static readonly string[] AnyOther = ["Changed and ready. Very smart.", "New outfit, same excellent taste.", "Ah, a change of career. Very sensible."];

    /// <summary>Gets the jobs that have lines of their own, by the game's numbers.</summary>
    public static IReadOnlyCollection<int> Known => Lines.Keys;

    /// <summary>Gets everything it may say once the player is that.</summary>
    /// <param name="job">The game's number for the job.</param>
    public static IReadOnlyList<string> For(int job) => Lines.GetValueOrDefault(job, AnyOther);

    /// <summary>Picks one of them, and never the one it said for that job the last time, unless there's no other.</summary>
    /// <param name="job">The game's number for the job.</param>
    /// <param name="last">What it said for that job the last time, or null.</param>
    /// <param name="random">What picks.</param>
    public static string Pick(int job, string? last, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var all = For(job);
        var fresh = all.Where(l => l != last).ToList();
        return fresh.Count == 0 ? all[0] : fresh[random.Next(fresh.Count)];
    }
}
