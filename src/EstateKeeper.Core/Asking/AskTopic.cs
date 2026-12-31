namespace EstateKeeper.Core.Asking;

/// <summary>What a question to Caretaker is about.</summary>
public enum AskTopic
{
    /// <summary>Something of EstateKeeper's or the game's housing, but Caretaker doesn't know what to say about it.</summary>
    Unknown,

    /// <summary>Nothing EstateKeeper is about: the weather, a dungeon, dinner.</summary>
    Foreign,

    /// <summary>"Hello!"</summary>
    Hello,

    /// <summary>"Thank you", and other kind words.</summary>
    Thanks,

    /// <summary>"Goodbye."</summary>
    Goodbye,

    /// <summary>"Who are you?"</summary>
    WhoAreYou,

    /// <summary>"What can you do?"</summary>
    WhatCanYouDo,

    /// <summary>"How are you?", "Tell me a joke": other small talk (<see cref="Chatter"/>).</summary>
    Chat,

    /// <summary>"Show me around."</summary>
    Tour,

    /// <summary>"I found a bug."</summary>
    Bug,

    /// <summary>"What should I do now?", across everything.</summary>
    WhatNow,

    /// <summary>"What changed while I was away?"</summary>
    Away,

    /// <summary>"Why?", about what was just said or something it names.</summary>
    Why,

    /// <summary>"What if I fertilise twice a day?": what would change (<see cref="Supposed"/>).</summary>
    WhatIf,

    /// <summary>What's ready to harvest, or when a crop is.</summary>
    Ready,

    /// <summary>What needs water, and when.</summary>
    Water,

    /// <summary>What grows, and where.</summary>
    Growing,

    /// <summary>Which beds are free.</summary>
    FreeBeds,

    /// <summary>What was harvested.</summary>
    Harvested,

    /// <summary>How the growing plans are doing.</summary>
    Plans,

    /// <summary>What the plans still need: seeds, soil, Fish Meal.</summary>
    Supplies,

    /// <summary>What a crop can be crossed with.</summary>
    CrossWith,

    /// <summary>How to get a crop or its seeds.</summary>
    HowToGet,

    /// <summary>How long a crop takes, how often it needs water, what it sells for.</summary>
    AboutCrop,

    /// <summary>Which crops are worth growing.</summary>
    WorthGrowing,

    /// <summary>How something about gardening works: one of the Guide's topics.</summary>
    GardenHow,

    /// <summary>"I want 10 Thavnairian Onions."</summary>
    Grow,

    /// <summary>Which plots are for sale, or how many.</summary>
    Plots,

    /// <summary>One plot.</summary>
    Plot,

    /// <summary>When entries open and close, and when the results come.</summary>
    LotteryDates,

    /// <summary>What the player's characters entered, and what came of it.</summary>
    Entries,

    /// <summary>How likely a win is.</summary>
    Chances,

    /// <summary>What's on the watchlist.</summary>
    Watched,

    /// <summary>How the lottery works.</summary>
    LotteryHow,

    /// <summary>The player's homes, or one of them.</summary>
    Homes,

    /// <summary>When a home needs a visit.</summary>
    Visits,

    /// <summary>How far the furnishing of a home is.</summary>
    Projects,

    /// <summary>What's left to buy.</summary>
    ToBuy,

    /// <summary>What an item costs.</summary>
    Price,

    /// <summary>Whether the player has an item.</summary>
    Owned,

    /// <summary>How far the player is from what they save for.</summary>
    Goal,

    /// <summary>Where a setting is.</summary>
    Setting,

    /// <summary>"Open the Plots page."</summary>
    Open,

    /// <summary>"Take me to Frostlantern."</summary>
    Travel,

    /// <summary>"Remind me when my onions are ready."</summary>
    Remind,

    /// <summary>"What are my reminders?": those the player asked for, with what they're about in <see cref="Asked.Rest"/> if it was one.</summary>
    Reminders,

    /// <summary>"Cancel my reminder about the raid."</summary>
    ForgetReminder,

    /// <summary>"Watch this plot."</summary>
    Watch,

    /// <summary>"Put 10 Grade 3 Thanalan Topsoil on my list."</summary>
    AddToList,

    /// <summary>Caretaker is to be larger or smaller.</summary>
    Resize,

    /// <summary>The player wants to play another job: "smn", or "switch to White Mage".</summary>
    SwitchJob,

    /// <summary>How much gil lies in the lottery.</summary>
    GilInLottery,

    /// <summary>What it costs to move to another plot.</summary>
    MovingCost,

    /// <summary>What grows from the seeds the player has.</summary>
    SeedsHeld,

    /// <summary>Whether a crop grows without a house.</summary>
    InApartment,

    /// <summary>How to come by a crop for the least gil.</summary>
    CheapestGrow,

    /// <summary>Which retainer keeps the player's furnishings, or one of them.</summary>
    WithRetainers,

    /// <summary>Whether shopping on other data centres pays.</summary>
    DataCentres,

    /// <summary>Whether a merchant sells something.</summary>
    FromMerchant,

    /// <summary>How the last shopping run went.</summary>
    LastRun,

    /// <summary>Which chores are still to do.</summary>
    ChoresLeft,

    /// <summary>Which chores tick themselves.</summary>
    ChoresTracked,

    /// <summary>What a colour means, on a plot or anywhere.</summary>
    Colours,

    /// <summary>What a symbol means.</summary>
    Symbols,

    /// <summary>How to change what Caretaker looks like.</summary>
    Appearance,

    /// <summary>How something is done in EstateKeeper, step by step. <see cref="Asked.Guide"/> says what.</summary>
    HowTo,
}

/// <summary>Which part of how the lottery works.</summary>
public enum LotteryPart
{
    /// <summary>All of it, briefly.</summary>
    All,

    /// <summary>How to enter.</summary>
    Entering,

    /// <summary>How often somebody can enter.</summary>
    HowOften,

    /// <summary>What it costs, and what comes back.</summary>
    Refunds,

    /// <summary>What to do after a win, and by when.</summary>
    Claiming,

    /// <summary>What it takes to enter: a level, a rank, no other house.</summary>
    Needs,

    /// <summary>What a plot for a Free Company needs.</summary>
    Companies,
}
