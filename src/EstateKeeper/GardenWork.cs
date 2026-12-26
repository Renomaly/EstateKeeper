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

    /// <summary>Goes on with all of it. Called every frame.</summary>
    public void Tick()
    {
        var now = Host.Now;
        Plans.Follow(now);
        Supplies.Follow(now);
        if (Gardener.Possible)
        {
            Gardener.Tick(Host.Standing, now);
            Rounds.Tick(Host.Standing, now);
        }
    }
}
