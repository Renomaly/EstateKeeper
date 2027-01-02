// Compiled only into Dev and QA builds (PARTNER_TRIPS). See EstateKeeper.csproj.
#if PARTNER_TRIPS
namespace EstateKeeper.Partners;

/// <summary>One thing to buy, as the other plugin asks for it.</summary>
/// <param name="Item">The item.</param>
/// <param name="Amount">How many to buy. Nothing already owned is taken off.</param>
/// <param name="Currency">The item it's paid with: 1 is gil, 28 Poetics.</param>
internal sealed record PartnerLine(uint Item, int Amount, uint Currency);

/// <summary>The most a trip may pay in one currency.</summary>
internal sealed record PartnerLimit(uint Currency, long Most);

/// <summary>The list a check is asked for.</summary>
internal sealed record PartnerList(IReadOnlyList<PartnerLine>? Lines, IReadOnlyList<PartnerLimit>? Limits);

/// <summary>The answer to Ready.</summary>
/// <param name="Api">The version of these calls. It goes up when a call changes in a way the other plugin must know of.</param>
/// <param name="Version">EstateKeeper's version.</param>
/// <param name="Ready">Whether a checked list could be started now.</param>
/// <param name="Reason">Why not.</param>
/// <param name="AutomaticShopping">Whether automatic shopping is on and its warning accepted.</param>
/// <param name="Allowed">Whether EstateKeeper's settings let the other plugin start trips.</param>
internal sealed record PartnerReady(int Api, string Version, bool Ready, string? Reason, bool AutomaticShopping, bool Allowed);

/// <summary>A line of a checked list: where it's bought and for how much, or why it isn't.</summary>
internal sealed record PartnerPrice(uint Item, string Name, int Amount, uint Currency, string? Seller, string? Place, long Each, long Total, string? Reason);

/// <summary>What a checked list pays in one currency.</summary>
internal sealed record PartnerTotal(uint Currency, string Name, long Total, long? Held, long? Most);

/// <summary>The answer to Check. Nothing has moved.</summary>
/// <param name="CheckId">What Start takes, or null when the list can't be started.</param>
/// <param name="CanStart">Whether it can be started as it is.</param>
/// <param name="Reason">Why not.</param>
/// <param name="ValidSeconds">How long the check can be started.</param>
/// <param name="Lines">The list, in the order it was sent.</param>
/// <param name="Totals">What it costs, per currency.</param>
/// <param name="Teleports">How many teleports the trip takes.</param>
/// <param name="TeleportFees">What they cost in gil, on top of the totals and the limits; null when it isn't known.</param>
/// <param name="BagSlotsNeeded">The free bag slots it needs.</param>
/// <param name="BagSlotsFree">How many are free; null when it isn't known.</param>
internal sealed record PartnerCheck(
    string? CheckId,
    bool CanStart,
    string? Reason,
    int ValidSeconds,
    IReadOnlyList<PartnerPrice> Lines,
    IReadOnlyList<PartnerTotal> Totals,
    int Teleports,
    long? TeleportFees,
    int BagSlotsNeeded,
    int? BagSlotsFree);

/// <summary>The answer to Start.</summary>
internal sealed record PartnerStart(string? RunId, bool Started, string? Reason);

/// <summary>A line of a trip so far.</summary>
internal sealed record PartnerBought(uint Item, string Name, int Wanted, int Bought, string? Reason);

/// <summary>What a trip has paid in one currency.</summary>
internal sealed record PartnerSpent(string Name, long Amount);

/// <summary>The answer to Progress.</summary>
/// <param name="RunId">The trip.</param>
/// <param name="State">running, paused, finished, stopped, interrupted or unknown.</param>
/// <param name="Doing">What it's doing now, in a few words, while it's under way.</param>
/// <param name="Reason">Why it's paused, stopped or unknown.</param>
/// <param name="InDoubt">Whether the player has to answer in EstateKeeper whether something was bought.</param>
/// <param name="Lines">What it set out to buy, and has.</param>
/// <param name="Spent">What it has paid, teleports left out.</param>
/// <param name="TeleportFees">What its teleports cost in gil; null when it isn't known.</param>
internal sealed record PartnerProgress(
    string? RunId,
    string State,
    string? Doing,
    string? Reason,
    bool InDoubt,
    IReadOnlyList<PartnerBought> Lines,
    IReadOnlyList<PartnerSpent> Spent,
    long? TeleportFees);

/// <summary>The answer to Stop.</summary>
internal sealed record PartnerStop(bool Stopped, string? Reason);
#endif
