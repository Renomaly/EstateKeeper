namespace EstateKeeper;

/// <summary>Everything that works in the gardens: what tends them, the rounds through several of them, and the growing plans.</summary>
internal sealed class GardenWork
{
    /// <summary>Initializes a new instance of the <see cref="GardenWork"/> class.</summary>
    /// <param name="host">The plugin's services for it.</param>
    public GardenWork(IGardenHost host)
    {
        Host = host;
        Plans = new CrossPlans(this);
        Gardener = new GardenTender(this);
        Rounds = new GardenRounds(this);
        Supplies = new GardenSupplies(this);
        Gathering = new GardenGathering(this);
        Adviser = new GardenAdviser(this);
        Gardener.Ended += Rounds.Ended;
    }

    /// <summary>Gets the plugin's services for it.</summary>
    public IGardenHost Host { get; }

    /// <summary>Gets what tends the garden for the player.</summary>
    public GardenTender Gardener { get; }

    /// <summary>Gets the rounds through several gardens.</summary>
    public GardenRounds Rounds { get; }

    /// <summary>Gets the player's crossbreeding plans.</summary>
    public CrossPlans Plans { get; }

    /// <summary>Gets the supplies of those plans, and their shopping lists.</summary>
    public GardenSupplies Supplies { get; }

    /// <summary>Gets what has another plugin gather some of them.</summary>
    public GardenGathering Gathering { get; }

    /// <summary>Gets what looks for things the player's gardens could do better.</summary>
    public GardenAdviser Adviser { get; }

    // The character who works in the gardens.
    private ulong character;

    /// <summary>Goes on with all of it. Called every frame.</summary>
    public void Tick()
    {
        var now = Host.Now;
        if (Host.Character != character)
        {
            // Whoever was there leaves their round where it is. It can go on once they're back.
            character = Host.Character;
            Rounds.LeaveOff();
            Gathering.LeaveOff();
            Gardener.LeaveOff();
        }

        if (Host.Homes.Count(h => h.Garden?.EndCheck() == true) > 0)
        {
            Host.Save();
        }

        Plans.Follow(now);
        Supplies.Follow(now);
        Gathering.Follow(now);
        if (Gardener.Possible)
        {
            Gardener.Tick(Host.Standing, now);
            Rounds.Tick(Host.Standing, now);
        }
    }
}
