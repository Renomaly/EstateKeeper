using EstateKeeper.Core.Decorating;

namespace EstateKeeper;

/// <summary>The trips that cost a teleport fee. Every one the run takes starts here.</summary>
internal sealed partial class ShoppingRun
{
    private readonly FeeWatch fees = new();

    // Counts the fee of the trip under way as soon as it's paid, and saves it: an interrupted run's report has it too.
    private void CountFee()
    {
        if (ledger is null || !game.PlayerLoaded || fees.Look(game.Gil) is not (> 0 and var fee))
        {
            return;
        }

        var late = ledger.AddFee(fee);
        if (late)
        {
            fees.Leave(game.Gil);
        }

        Plugin.Log.Information($"{Tag} teleport fee{(late ? ", or a late purchase" : string.Empty)}: {fee:N0} gil, {ledger.TeleportFees:N0} so far");
        SaveLedger();
    }

#if DEV_BUILD
    /// <summary>Gets or sets the limits on runs DalamudQA starts in the Dev build.</summary>
    internal Dev.RealRunLimit? TestLimit { get; set; }

    /// <summary>Gets the character's gil, so a test can say what a run cost.</summary>
    internal uint TestGil => game.Gil;

    private bool TripRefused(int fee)
    {
        if (TestLimit?.Travel(fee, game.Gil) is not { } refused)
        {
            return false;
        }

        Plugin.Log.Information($"{Tag} trip not started: {refused}");
        game.PrintError($"Trip not started: {refused}.", "EstateKeeper");
        return true;
    }

#endif
    private bool StartTeleport(uint aetheryte)
    {
        if (Refused(AutomatedAction.Travel))
        {
            return false;
        }

        fees.Leave(game.Gil);
#if DEV_BUILD
        if (TripRefused(TeleportFee(0, aetheryte)))
        {
            return false;
        }

#endif
        return game.Teleport(aetheryte);
    }

    /// <summary>Lifestream teleports to the city beside the district first.</summary>
    private bool StartWardTrip(string world, Core.Housing.ResidentialDistrict district, uint territory)
    {
        if (Refused(AutomatedAction.Travel))
        {
            return false;
        }

        fees.Leave(game.Gil);
#if DEV_BUILD
        if (TripRefused(TeleportFee(DistrictCity.GetValueOrDefault(territory))))
        {
            return false;
        }

#endif
        return game.GoToWard(world, district, 1);
    }

    /// <summary>Lifestream teleports to Limsa Lominsa first; changing world itself is free.</summary>
    private bool StartWorldChange(string world)
    {
        if (Refused(AutomatedAction.Travel))
        {
            return false;
        }

        fees.Leave(game.Gil);
#if DEV_BUILD
        if (TripRefused(TeleportFee(LimsaLowerDecks)))
        {
            return false;
        }

#endif
        return game.ChangeWorldViaLimsa(world);
    }
}
