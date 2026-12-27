using EstateKeeper.Core.Gardening;

namespace EstateKeeper;

/// <summary>
/// Gathering through the Gather &amp; Chill plugin (names and signatures checked against its GatherChillProvider.cs, version 7,
/// 2026-12-26). It only walks with vnavmesh, which it looks for by name.
/// </summary>
internal sealed class GatherChillLink : IGardenGatherer
{
    // The first version that takes a list from another plugin and says how that stands.
    private const int Version = 7;

    // Its jobs know who gave them. Nobody else's can be stopped with this.
    private const string Owner = "EstateKeeper";

    // Pages ask in every frame.
    private const int AgainMs = 1_000;

    private (long At, string? Missing) known = (long.MinValue / 2, null);

    /// <inheritdoc/>
    public string? Missing
    {
        get
        {
            var ticks = Environment.TickCount64;
            if (ticks - known.At >= AgainMs)
            {
                known = (ticks, Look());
            }

            return known.Missing;
        }
    }

    private static string? Look() => (Integrations.IsLoaded(Integrations.GatherChill), Integrations.IsLoaded(Integrations.Vnavmesh)) switch
    {
        (false, false) => $"{GatherPage.Name} and vnavmesh",
        (false, true) => GatherPage.Name,
        (true, false) => "vnavmesh",
        _ => Call(() => Plugin.PluginInterface.GetIpcSubscriber<int>("GatherChill.ApiVersion").InvokeFunc(), 0) >= Version ? null : $"a newer version of {GatherPage.Name}",
    };

    /// <inheritdoc/>
    public bool Can(uint item) => Call(() => Plugin.PluginInterface.GetIpcSubscriber<uint, bool>("GatherChill.CanGather").InvokeFunc(item), false);

    /// <inheritdoc/>
    public (Guid? Job, string Says) Start(IReadOnlyList<GatherLine> lines) => Call<(Guid?, string)>(
        () =>
        {
            var (result, job, says) = Plugin.PluginInterface.GetIpcSubscriber<string, (uint ItemId, int Amount)[], (int Result, Guid JobId, string Message)>("GatherChill.StartListJob")
                .InvokeFunc(Owner, [.. lines.Select(l => (l.Item, l.Count))]);
            return (result == 0 ? job : null, says);
        },
        (null, "No answer"));

    /// <inheritdoc/>
    public (GathererState State, string Says)? Look(Guid job) => Call<(GathererState, string)?>(
        () =>
        {
            var (state, _, _, says) = Plugin.PluginInterface.GetIpcSubscriber<Guid, (int State, int Gathered, int Wanted, string Message)>("GatherChill.GetJob").InvokeFunc(job);
            return ((GathererState)state, says);
        },
        null);

    /// <inheritdoc/>
    public void Stop(Guid job) => Call(() => Plugin.PluginInterface.GetIpcSubscriber<string, Guid, bool>("GatherChill.CancelJob").InvokeFunc(Owner, job), false);

    private static T Call<T>(Func<T> call, T otherwise)
    {
        if (!Integrations.IsLoaded(Integrations.GatherChill))
        {
            return otherwise;
        }

        try
        {
            return call();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "[garden] Gather & Chill didn't answer");
            return otherwise;
        }
    }
}
