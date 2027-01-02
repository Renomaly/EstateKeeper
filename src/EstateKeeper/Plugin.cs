using Dalamud.Game.Command;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using EstateKeeper.Reading;
using EstateKeeper.Windows;

namespace EstateKeeper;

/// <summary>Entry point loaded by Dalamud.</summary>
public sealed class Plugin : IDisposable
{
#if QA_BUILD
    private const string CommandName = QA.QaIdentity.Command;
#elif DEV_BUILD
    private const string CommandName = Dev.DevMode.Command;
#else
    private const string CommandName = "/estate";
#endif

    /// <summary>Gets what the player types to open EstateKeeper.</summary>
    internal static string Command => CommandName;

    private volatile bool backtestRunning;

    private readonly WindowSystem windowSystem = new("EstateKeeper");
    private readonly MainWindow mainWindow;
    private readonly MiniWindow miniWindow;
    private GardenWork gardens;
#if QA_BUILD
    private readonly Qa.QaIpc? qaIpc;
    private readonly Qa.QaLottery qaLottery;
    private readonly Qa.QaGarden qaGarden;
    private readonly Qa.QaHome qaHome;
    private readonly List<string> qaSeen = [];
    private readonly Qa.QaWorld qaWorld;
    private string qaShops = string.Empty;
    private long qaShopsAt;
#endif
#if DEV_BUILD
    private readonly Dev.DevIpc? devIpc;
    private readonly Dev.DevRecord? devRecord;
    private readonly Dev.RealRunLimit realRunLimit = new(() => PlayerState.IsLoaded
        ? new Dev.RealRunLimit.Character(PlayerState.CharacterName, PlayerState.HomeWorld.ValueNullable?.Name.ToString() ?? string.Empty)
        : null);
#endif
    private readonly ConfigWindow configWindow;
    private readonly WhatsNewWindow whatsNew;
    private readonly ShoppingWindow shoppingWindow;
    private readonly SetupWindow setup;
    private readonly ShoppingBetaWindow shoppingBeta;
    private bool setupOffered;
    private readonly PlacardPrompt placardPrompt;
    private readonly DeadlineNotifier notifier;
    private readonly AlertToasts toasts;
    private readonly Paintings paintings;
    private readonly HousingCapture capture = new();
#if DEV_BUILD
    private Dev.GardenRecording? garden;
    private Dev.WalkCheck? walkCheck;
    private Dev.WalkTrail? walkTrail;
#endif
    private readonly PlacardWatcher placards;
    private readonly HouseworkWatcher housework;
    private readonly ChoreKeeper chores;

    // Null in a build without Gardening: gardens aren't read there.
    private readonly GardenWatcher? gardenWatcher;
    private readonly CodeWarmup codeWarmup;
    private readonly LivePlotService live;
    private readonly EstateTracker estates;
    private readonly VisitorAlerts visitors;
    private readonly QuietGate quiet;
    private readonly PlotPhotos photos;
    private readonly HomePictures homePictures;
    private readonly GilWatcher gil;
    private readonly IBelongingsGame belongings;
    private readonly IDayGame day;
    private readonly FurnishingWatcher furnishings;
    private readonly PriceService prices;
    private readonly PriceDropWatcher priceDrops;
    private readonly FriendDirectory friends;
    private readonly Lazy<FurnitureCatalog> furniture = new(() => new FurnitureCatalog(), LazyThreadSafetyMode.PublicationOnly);
    private readonly Lazy<ItemSources> sources;
    private ShoppingRun? shopping;
    private ulong lastObservedContentId;
    private WorldDirectory? worlds;

#if DEV_BUILD || QA_BUILD
    private readonly LoadWatch loadWatch = new();

#endif
    /// <summary>Initializes a new instance of the <see cref="Plugin"/> class.</summary>
    public Plugin()
    {
        sources = new(() => new ItemSources(Furniture.AllIds()), LazyThreadSafetyMode.PublicationOnly);
        market = new(() => new MarketCatalog(Sources.CurrencyItemIds), LazyThreadSafetyMode.PublicationOnly);
#if QA_BUILD
        // Before anything is read: prove the data folders are the QA build's own, or don't load at all.
        try
        {
            Qa.QaMode.Start(PluginInterface);
        }
        catch
        {
            loadWatch.Dispose();
            throw;
        }
#endif
        var configFolder = PluginInterface.GetPluginConfigDirectory();
        var settingsFile = PluginInterface.ConfigFile.FullName;
        Configuration = LoadConfiguration(settingsFile, configFolder, out var settingsNotice, out var settingsRepaired);
        Features.Settings = Configuration;

        // The config loader adds saved worlds to the default list instead of replacing it, which could list a world twice.
        Configuration.WatchedWorlds = Configuration.WatchedWorlds
            .Where(w => !string.IsNullOrWhiteSpace(w))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (Configuration.WatchedWorlds.Count > 0)
        {
            Configuration.WorldsSeeded = true;
        }

        Store = new EstateStore(configFolder, PluginInterface.Manifest.AssemblyVersion.ToString(), settingsFile);
        Core.Planning.PlotSortDefault.Settle(Store.Data, Configuration.PlotsPresetName is not null);
        gardens = NewGardens(new PluginGardenHost(this));
        if (settingsNotice is not null)
        {
            Store.SaveHealth.Tell(settingsNotice);
        }

        if (settingsRepaired)
        {
            // Only after the version backup above has copied the settings file as it was.
            SaveConfiguration();
        }
        Store.DataCenterOf = world => Worlds.DataCenterOf(world) is { Length: > 0 } dc ? dc : null;
        if (PluginInterface.AssemblyLocation.Directory is { } folder)
        {
            Store.LoadBundle(Path.Combine(folder.FullName, "history", Core.History.HistoryBundle.FileName));
            Store.LoadCountBundle(Path.Combine(folder.FullName, "history", Core.Collector.CountBundle.FileName));
        }

        Store.StartPredictions();
        loadedAtTicks = Environment.TickCount64;
        codeWarmup = new CodeWarmup();
        ThemedWindow.Ready = codeWarmup.WindowsReady;
        FoldingWindow.Settings = (Configuration.BarPlaces, SaveConfiguration);

        // Both are made a few lines below; these run only later, once they are.
        notifier = new DeadlineNotifier(this, target => mainWindow!.Navigate(target), toast => toasts!.Add(toast with { InPerson = true }));
        Fonts = new Fonts();
        paintings = new Paintings();
        Theme.Settings = Configuration;
        Theme.Fonts = Fonts;
        Landscape.Paintings = paintings;
        toasts = new AlertToasts(this);
        placards = new PlacardWatcher(this);
#if QA_BUILD
        // Everything that reads the character's homes, gardens and belongings asks the pretend home first.
        qaHome = new Qa.QaHome(new PlaceReader(), new BelongingsReader(), Features.Gardening ? new GardenReader() : null, new DayReader());
        EstateTracker.Place = qaHome;
        (belongings, day) = (qaHome, qaHome);
        gardenWatcher = Features.Gardening ? new GardenWatcher(this, qaHome, belongings) { Off = () => qaWorld!.Stands || qaGarden!.Pretends } : null;
#else
        (belongings, day) = (new BelongingsReader(), new DayReader());
        gardenWatcher = Features.Gardening ? new GardenWatcher(this, new GardenReader(), belongings) : null;
#endif
        live = new LivePlotService(this);
        estates = new EstateTracker(this, day);
        LifestreamTravel.OwnHouse = estates.OwnHouseAt;
        LifestreamTravel.IsShared = estates.IsSharedAt;
        housework = new HouseworkWatcher(this, day);
#if QA_BUILD
        housework.Seen += seen => qaSeen.Add($"{seen.Work} {seen.Homes.Count}");
#endif
        chores = new ChoreKeeper(this, housework);
        visitors = new VisitorAlerts(this);
        quiet = new QuietGate(this);
        gil = new GilWatcher(this, belongings);
        furnishings = new FurnishingWatcher(this, belongings);
        prices = new PriceService(this);
        priceDrops = new PriceDropWatcher(this);
        friends = new FriendDirectory(this);
        photos = new PlotPhotos(this);
        homePictures = new HomePictures(this);

        mainWindow = new MainWindow(this);
#if QA_BUILD
        // Fixed test layout: the QA main window opens at the size DalamudQA's suites are calibrated on. Dalamud scales
        // Size by GlobalScale, so divide to land on exact pixels.
        var scale = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        mainWindow.Size = new System.Numerics.Vector2(QA.QaIdentity.MainWindowTestWidth / scale, QA.QaIdentity.MainWindowTestHeight / scale);
        mainWindow.SizeCondition = Dalamud.Bindings.ImGui.ImGuiCond.Appearing;
#endif
        GearSets = new GearSets(DataManager, PlayerState, Condition, () => LifestreamTravel.Occupied);
        Answers = new CaretakerAnswers(this, mainWindow);

        // Before Caretaker: without other plugins to ask, he looks at both of his windows as soon as he's made.
        setup = new SetupWindow(this);
#if QA_BUILD
        // The QA build talks to no other plugin, so it keeps Caretaker to itself.
        Caretaker = new CaretakerShare(new CaretakerHost(this, mainWindow), TextureProvider, Log, null);
#else
        Caretaker = new CaretakerShare(new CaretakerHost(this, mainWindow), TextureProvider, Log, new DalamudWire(PluginInterface, Framework));
#endif
        configWindow = new ConfigWindow(this);
        windowSystem.AddWindow(mainWindow);
        windowSystem.AddWindow(mainWindow.Details);
        miniWindow = new MiniWindow(this, mainWindow);
        windowSystem.AddWindow(miniWindow);
        windowSystem.AddWindow(mainWindow.Layout);
        windowSystem.AddWindow(configWindow);
        whatsNew = new WhatsNewWindow(this);
        windowSystem.AddWindow(whatsNew);
        shoppingWindow = new ShoppingWindow(this);
        windowSystem.AddWindow(shoppingWindow);
        windowSystem.AddWindow(setup);
        shoppingBeta = new ShoppingBetaWindow(this);
        windowSystem.AddWindow(shoppingBeta);
        if (Configuration.SeenRelease is null)
        {
            // Someone updating from before the changelog existed sees the latest update; a new install doesn't.
            var existingPlayer = Store.Data.Characters.Count > 0 || Store.Data.Entries.Count > 0;
            Configuration.SeenRelease = existingPlayer ? Core.Updates.Changelog.Latest - 1 : Core.Updates.Changelog.Latest;
            if (!existingPlayer)
            {
                Configuration.SeenChanges = [.. Core.Updates.Changelog.LatestKeys()];
                Configuration.KnowsWhatMoved = true;
            }

            SaveConfiguration();
        }
        placardPrompt = new PlacardPrompt(this);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open EstateKeeper. Use \"/estate mini\" for the mini window, \"/estate config\" for settings, \"/estate capture\" to log a placard visit for testing, \"/estate backtest\" to test predictions against your finished lotteries, \"/estate timers\" to check what EstateKeeper reads from the game's Timers window, \"/estate shop\" to show the shopping run window, \"/estate shopcheck\" to log what the shopping run reads from the game (testing), \"/estate pricecheck\" to count how fresh Universalis prices are (testing), \"/estate routecheck\" to compare shopping strategies for the open project (testing).",
        });

#if QA_BUILD
        PluginInterface.UiBuilder.Draw += DrawQaMode;
        Qa.QaStage.Fonts = QaFonts;
        qaLottery = new Qa.QaLottery(Store.Clock, Store.Data.Entries, Store.Data.PlotChoices!);
        qaGarden = new Qa.QaGarden(Store.Data, Store.Estates, () => GardenTime.Now);
        qaWorld = new Qa.QaWorld(Store.Data, () => [.. Store.Estates.All, .. Store.Estates.Shared], Configuration, GardenTime, c => Crops.Name(c), () => Store.Save(), new PluginGardenShops(this), NewGardens);
        Qa.ShoppingSimulation.Game.Bought += QaBought;
        qaIpc = new Qa.QaIpc(PluginInterface, QaState, SimulateShopping, QaWindow, mainWindow.QaOpenPage, QaPretend);
#endif
#if DEV_BUILD
        PluginInterface.UiBuilder.Draw += DrawDevMode;
        devIpc = new Dev.DevIpc(PluginInterface, realRunLimit, DevState, id => id switch { "main" => mainWindow, "mini" => miniWindow, "run" => shoppingWindow, _ => null }, () => shopping?.Running == true, why => shopping?.Stop(why));
#endif
        PluginInterface.UiBuilder.Draw += windowSystem.Draw;
        PluginInterface.UiBuilder.Draw += toasts.Draw;
        PluginInterface.UiBuilder.Draw += DrawFloatingButtons;
        PluginInterface.UiBuilder.Draw += mainWindow.DrawPhotoViewer;
        PluginInterface.UiBuilder.Draw += Caretaker.Draw;
        PluginInterface.UiBuilder.Draw += paintings.Tidy;
#if QA_BUILD
        PluginInterface.UiBuilder.Draw += EndQaDraw; // last, after every window
#endif
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
#if !QA_BUILD
        // Plot travel's ward hop inside a district (ferry skipper, shards); the QA build never travels.
        var travelGame = new Shopping.GameShopping();
        WardHop.Init(travelGame, territory => Sources.HousingShards(territory));
        TripStopper.Init(travelGame);
        LifestreamTravel.Bell = new BellTrip(travelGame);

        // Automatic gardening in the game; the QA build only ever gardens in pretend gardens.
        if (Features.AutomaticGardening && gardenWatcher is { } beds)
        {
            Gardener.Hands = new Core.Gardening.BedHands(new GameBeds(beds, travelGame), () => GardenTime.Now);
#if DEV_BUILD
            devRecord = new Dev.DevRecord(PluginInterface, new Dev.GardenTap(Gardener, () => new GameBeds(beds, travelGame), () => new PlantingWindow(travelGame), () => GardenTime.Now));
#endif
        }
        LifestreamTravel.SharedHouse = new SharedHouseTrip(travelGame, travelGame.TeleportToShared, () => travelGame.Leaving);
#endif
        everyFrame = EveryFrame();
        Framework.Update += OnFrameworkUpdate;
        ClientState.Logout += OnLogout;
#if DEV_BUILD
        Dev.DevMode.AnnounceBuild(PluginInterface);
#endif
        WarmCatalogs();
    }

    /// <summary>
    /// Reads the game-data catalogs the Shopping tab needs on a background thread, so its first open doesn't stall a
    /// frame building them (DalamudQA finding F4: 147 and 206 ms UiBuilder hitches on the first open). The tab still
    /// works if it opens first: it builds its own copy and the first one finished is kept. The lazies don't cache a
    /// failure, so a failed background build can't break the tab.
    /// </summary>
    private void WarmCatalogs()
    {
        _ = Task.Run(() =>
        {
            try
            {
                var started = Environment.TickCount64;
#if DEV_BUILD || QA_BUILD
                using (LoadWatch.Part("recipes and shops"))
                {
                    _ = Sources;
                }

                using (LoadWatch.Part("items to buy"))
                {
                    _ = Market;
                }

                using var merchants = LoadWatch.Part("merchants");
#endif
                _ = Market;
                Sources.EnsureVendors();
                Log.Information($"Shopping catalogs ready in {Environment.TickCount64 - started} ms (built in the background).");
            }
            catch (Exception ex)
            {
                // Not fatal: the tab builds them itself when it first needs them.
                Log.Warning($"Building the shopping catalogs in the background failed ({ex.GetType().Name}); the Shopping tab will build them when opened.");
            }
            finally
            {
                catalogsReady = true;
            }
        });
    }

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static INotificationManager NotificationManager { get; private set; } = null!;
    [PluginService] internal static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
    [PluginService] internal static IAddonEventManager AddonEventManager { get; private set; } = null!;
#if DEV_BUILD
    [PluginService] internal static IAgentLifecycle AgentLifecycle { get; private set; } = null!;
#endif
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static ITargetManager TargetManager { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static ITextureReadbackProvider TextureReadback { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static ISigScanner SigScanner { get; private set; } = null!;

    [PluginService] internal static IGameInteropProvider GameInterop { get; private set; } = null!;

    [PluginService] internal static IContextMenu ContextMenu { get; private set; } = null!;

    [PluginService] internal static IGameConfig GameConfig { get; private set; } = null!;

    [PluginService] internal static ICondition Condition { get; private set; } = null!;

    [PluginService] internal static IKeyState KeyState { get; private set; } = null!;

    [PluginService] internal static IUnlockState UnlockState { get; private set; } = null!;

    internal Configuration Configuration { get; }

    internal EstateStore Store { get; }

    internal Fonts Fonts { get; }

    /// <summary>Gets Caretaker, who answers questions beside the window.</summary>
    internal CaretakerShare Caretaker { get; }

    /// <summary>Gets what Caretaker knows.</summary>
    internal CaretakerAnswers Answers { get; }

    /// <summary>Gets the gear sets of the character being played.</summary>
    internal static GearSets GearSets { get; private set; } = null!;

    /// <summary>Gets EstateKeeper's own alert pop-ups.</summary>
    internal AlertToasts Toasts => toasts;

    /// <summary>Gets notification quiet hours: background alerts ask it before playing a sound or popping up.</summary>
    internal QuietGate Quiet => quiet;

    /// <summary>Opens Compare with this watched plot in it.</summary>
    internal void OpenCompare(Guid watchId) => mainWindow.OpenCompare(watchId);

    /// <summary>Opens Plots with a saved search picked, on the world and cycle of the new plots it found.</summary>
    internal void ShowSavedSearch(string name, IReadOnlyList<Core.Live.LivePlot> plots) => mainWindow.ShowSavedSearch(name, plots);

    /// <summary>Opens EstateKeeper on the Address Book.</summary>
    internal void OpenAddressBook() => mainWindow.OpenDirectory();

    /// <summary>EstateKeeper's own alert for a house just added to the Address Book (Renomaly, 2026-12-12).</summary>
    internal void AnnounceAddressBookAdd(Core.Estates.DirectoryHouse house) => toasts.Add(new AlertToast(
        AlertTone.Info,
        Dalamud.Interface.FontAwesomeIcon.AddressBook,
        "Address Book",
        $"Added {house.Name}",
        $"{Core.Housing.HousingInfo.Address(house.District, house.Ward, house.Plot)}. It's in your Address Book, ready to travel to.",
        Core.Dashboard.NavTarget.Open(Core.Dashboard.MainTab.AddressBook))
    {
        Buttons = [new AlertButton("Open Address Book", OpenAddressBook, Primary: true)],
        Duration = TimeSpan.FromSeconds(8),
        Key = $"address-book-{house.Id}",
        Prop = Core.Look.Props.AlertProp.PopUpBook,
        District = house.District,
    });

    /// <summary>Opens EstateKeeper at what an alert is about.</summary>
    internal void OpenAt(Core.Dashboard.NavTarget target) => mainWindow.Navigate(target);

    /// <summary>A plot was just bought: finds it among the character's homes as soon as the game lists it.</summary>
    internal void LookForHome(Core.Housing.ResidentialDistrict district, int ward, int plot, DateTimeOffset now) => estates.LookFor(district, ward, plot, now);

    internal PlacardWatcher Placards => placards;

    /// <summary>Gets the photos attached to watched plots.</summary>
    internal PlotPhotos Photos => photos;

    /// <summary>Gets the player's own pictures of their homes.</summary>
    internal HomePictures HomePictures => homePictures;

    internal LivePlotService Live => live;

    internal PriceService Prices => prices;

    /// <summary>Gets wishlist price drop alerts.</summary>
    internal PriceDropWatcher PriceDrops => priceDrops;

    /// <summary>Opens the item a price drop alert is about, in its project or shopping list, with its details open.</summary>
    internal void ShowWishItem(Guid lineId)
    {
        mainWindow.ShowWishItem(lineId);
        ShowMainWindow();
    }

    /// <summary>Opens the first of these items' list with only the items that are cheaper now ("Show them").</summary>
    internal void ShowPriceDrops(IReadOnlyList<Guid> lineIds)
    {
        mainWindow.ShowPriceDrops(lineIds);
        ShowMainWindow();
    }

    /// <summary>Gets each wishlist item's acquisition plan, which every decorating total reads.</summary>
    internal ProjectPlans Plans => plans ??= new ProjectPlans(this);

    /// <summary>Gets where the pieces of the projects that came from a layout go.</summary>
    internal LayoutPlans Layouts => layouts ??= new LayoutPlans(this);

    /// <summary>Gets the Shopping Planner's figures (plan Phase 4).</summary>
    internal ShoppingPlanner Planner => planner ??= new ShoppingPlanner(this);

    internal CropBook Crops { get; } = new();

    /// <summary>Gets the clock all of Gardening goes by.</summary>
    internal GardenTime GardenTime { get; } = new();

    /// <summary>Gets what tends the garden for the player.</summary>
    internal GardenTender Gardener => gardens.Gardener;

    /// <summary>Gets the rounds through several gardens.</summary>
    internal GardenRounds Rounds => gardens.Rounds;

    /// <summary>Gets the player's crossbreeding plans.</summary>
    internal CrossPlans CrossPlans => gardens.Plans;

    /// <summary>Gets what the player's gardens could do better.</summary>
    internal GardenAdviser Adviser => gardens.Adviser;

    /// <summary>Gets the supplies of those plans, and their shopping lists.</summary>
    internal GardenSupplies Supplies => gardens.Supplies;

    /// <summary>Gets what has another plugin gather for the growing plans.</summary>
    internal GardenGathering Gathering => gardens.Gathering;

    /// <summary>Gets the home with a garden the player stands at, and whether that's in its yard.</summary>
    internal (Core.Estates.Estate Home, bool Outside)? GardenStanding => mainWindow.GardenStanding();

    /// <summary>Gets the places this build has, in their order. Gardening can be held back (<see cref="Features.Gardening"/>).</summary>
    internal static IReadOnlyList<Core.Dashboard.MainPlace> PlacesShown { get; } = [.. Core.Dashboard.Places.All.Where(Shows)];

    private static bool Shows(Core.Dashboard.MainPlace place) => Features.Gardening || place != Core.Dashboard.MainPlace.Gardening;

    /// <summary>Gets the pages last open, the latest first, but for those of a place that this build doesn't have.</summary>
    internal IReadOnlyList<string> RecentPages => Features.Gardening ? Configuration.RecentPages : Core.Dashboard.Places.Without(Core.Dashboard.MainPlace.Gardening, Configuration.RecentPages);

    /// <summary>Gets where the main window opens. It's where the player left off when they chose a place that this build doesn't have.</summary>
    internal Core.Dashboard.OpensAt OpensAt => Openings.Exists(o => o.At == Configuration.OpensAt) ? Configuration.OpensAt : Core.Dashboard.OpensAt.WhereILeftOff;

    /// <summary>Gets where the main window can open, with the choices' names.</summary>
    internal static List<(Core.Dashboard.OpensAt At, string Name)> Openings { get; } =
        [(Core.Dashboard.OpensAt.WhereILeftOff, "Where I left off"), .. PlacesShown.Select(p => (Core.Dashboard.Places.Opening(p), Core.Dashboard.Places.Name(p)))];

    internal FurnitureCatalog Furniture => furniture.Value;

    /// <summary>Gets every market board item, for the Shopping tab.</summary>
    internal MarketCatalog Market => market.Value;

    /// <summary>Gets where furnishings come from (recipes and shops), read from game data the first time it's needed.</summary>
    internal ItemSources Sources => sources.Value;

    internal WorldDirectory Worlds => worlds ??= new WorldDirectory();

    private ProjectPlans? plans;
    private LayoutPlans? layouts;
    private readonly Lazy<MarketCatalog> market;
    private HashSet<uint>? shoppingListIds;
    private long shoppingListIdsUntil;
    private ShoppingPlanner? planner;
    private long liveTickAt;
    private Dictionary<uint, int>? ownedCache;
    private HashSet<uint>? furnishingIdCache;
    private HashSet<uint>? materialIds;
    private long materialIdsUntil;
    private long ownedCacheUntil;

    /// <summary>Gets every owned furnishing with its count across all remembered places, refreshed at most once a second.</summary>
    internal IReadOnlyDictionary<uint, int> OwnedFurnishings
    {
        get
        {
            if (ownedCache is null || Environment.TickCount64 >= ownedCacheUntil)
            {
                // Snapshots also hold craft materials (Phase 2); only furnishings count here.
                var furnishingIds = furnishingIdCache ??= Furniture.AllIds();
                ownedCache = Core.Decorating.FurnishingInventory.Totals(Store.Data.Furnishings)
                    .Where(p => furnishingIds.Contains(p.Key))
                    .ToDictionary(p => p.Key, p => p.Value);
                ownedCacheUntil = Environment.TickCount64 + 1_000;
            }

            return ownedCache;
        }
    }

    /// <summary>
    /// Gets the materials (and their own materials) of every craftable wishlist item, so the furnishing watcher can
    /// remember them in bags and retainers too (plan: material snapshots). Refreshed at most every 10 seconds.
    /// </summary>
    internal HashSet<uint> MaterialIds
    {
        get
        {
            if (materialIds is null || Environment.TickCount64 >= materialIdsUntil)
            {
                var ids = new HashSet<uint>();
                var queue = new Queue<uint>(Store.Data.Wishlist.Where(w => w.ItemId != 0).Select(w => w.ItemId));
                var seen = new HashSet<uint>();
                while (queue.Count > 0)
                {
                    var id = queue.Dequeue();
                    if (!seen.Add(id) || Sources.Recipe(id) is not { } recipe)
                    {
                        continue;
                    }

                    foreach (var (material, _) in recipe.Ingredients)
                    {
                        ids.Add(material);
                        queue.Enqueue(material);
                    }
                }

                materialIds = ids;
                materialIdsUntil = Environment.TickCount64 + 10_000;
            }

            return materialIds;
        }
    }

    /// <summary>Gets the Shopping tab list an item is on, or null for a Decorate item.</summary>
    internal Core.Decorating.DecorProject? ShoppingListOf(Core.Money.WishlistItem item) =>
        item.ProjectId is { } id && Store.Data.DecorProjects.FirstOrDefault(p => p.Id == id) is { IsShoppingList: true } list ? list : null;

    /// <summary>
    /// Gets the quality a Shopping tab line buys and counts, or null for a Decorate item, whose runs keep buying NQ
    /// listings as before (general shopping, 2026-12-17).
    /// </summary>
    internal Core.Shopping.ItemQuality? ShoppingQuality(Core.Money.WishlistItem item) => ShoppingListOf(item) is null ? null : item.Quality;

    /// <summary>Gets the items on Shopping tab lists, which the furnishing watcher also remembers. Refreshed at most every 2 seconds.</summary>
    internal HashSet<uint> ShoppingListIds
    {
        get
        {
            if (shoppingListIds is null || Environment.TickCount64 >= shoppingListIdsUntil)
            {
                var lists = Store.Data.DecorProjects.Where(p => p.IsShoppingList).Select(p => p.Id).ToHashSet();
                shoppingListIds = [.. Store.Data.Wishlist.Where(w => w.ItemId != 0 && w.ProjectId is { } id && lists.Contains(id)).Select(w => w.ItemId)];
                shoppingListIdsUntil = Environment.TickCount64 + 2_000;
            }

            return shoppingListIds;
        }
    }

    /// <summary>
    /// Gets how many of a craft material count as owned: what the current character carries now, plus what the
    /// remembered places hold that Settings › Homes counts (retainers by default; other characters only when
    /// switched on).
    /// </summary>
    internal int MaterialHave(uint itemId, int inBagsNow)
    {
        var options = new Core.Decorating.AvailabilityOptions
        {
            RetrievalCounts = Configuration.DecorCountRetrieval,
            PlacedElsewhereCounts = false,
            OtherCharactersCount = Configuration.DecorCountOtherCharacters,
        };
        var me = PlayerState.IsLoaded ? PlayerState.ContentId : 0;
        var remembered = 0;
        foreach (var stock in Store.Data.Furnishings)
        {
            if (!stock.Items.TryGetValue(itemId, out var count) || count <= 0)
            {
                continue;
            }

            var state = Core.Decorating.Availability.StateOf(stock, me, null);
            if (state != Core.Decorating.OwnershipState.AvailableNow && Core.Decorating.Availability.Counts(state, options))
            {
                remembered += count;
            }
        }

        return inBagsNow + remembered;
    }

    /// <summary>
    /// Gets what a wishlist item still costs, from its acquisition plan, so goal budgets, Decorate and the shopping card
    /// show the same figure.
    /// </summary>
    internal long WishCost(Core.Money.WishlistItem item) => Plans.CostAlone(item);

    /// <summary>Gets the automatic shopping run, set up the first time it's needed.</summary>
    internal ShoppingRun Shopping => shopping ??= CreateShopping();

    /// <summary>
    /// Hides the main window, for the shopping run's "Hide the main EstateKeeper window". A minimised one is out of the way
    /// already.
    /// </summary>
    internal void HideMainWindow()
    {
        if (mainWindow.Folded)
        {
            return;
        }

        mainHiddenByRun |= mainWindow.IsOpen;
        mainWindow.IsOpen = false;
    }

    /// <summary>Opens the main window again, from the run window's "Open EstateKeeper".</summary>
    internal void ShowMainWindow()
    {
        mainHiddenByRun = false;
        mainWindow.OpenWhole();
    }

    /// <summary>
    /// Gets a value indicating whether the Shopping tab prepared the review just now. When another tab is showing, the
    /// review prepares itself, so it never shows a plan from before an edit made elsewhere (restructure phase 5).
    /// </summary>
    internal bool ShoppingTabPrepared => mainWindow.ShoppingTabPrepared;

    /// <summary>Gets a value indicating whether the main window is open, and not minimised.</summary>
    internal bool MainWindowOpen => mainWindow is { IsOpen: true, Folded: false };

    /// <summary>Gets where the main window is, or null while it isn't open or hasn't been drawn yet.</summary>
    internal (System.Numerics.Vector2 At, System.Numerics.Vector2 Size)? MainWindowPlace => MainWindowOpen && mainWindow.Place is { Size.X: > 0 } place ? place : null;

    /// <summary>Shows or hides the main window, from the button in the run window's header.</summary>
    internal void ToggleMainWindow()
    {
        if (MainWindowOpen)
        {
            mainHiddenByRun = false;
            mainWindow.IsOpen = false;
        }
        else
        {
            ShowMainWindow();
        }
    }

    /// <summary>Gets a value indicating whether the mini window is on. With the main window open, it comes back when that one closes.</summary>
    internal bool MiniOn => miniWindow.IsOpen;

    /// <summary>Closes the main window and leaves the mini window instead.</summary>
    /// <param name="pressed">The middle of the button that was pressed for it, or null.</param>
    internal void ShowMini(System.Numerics.Vector2? pressed = null)
    {
        mainHiddenByRun = false;
        mainWindow.IsOpen = false;
        miniWindow.Open(pressed);
    }

    // For "/estate mini". While the main window covers for it, or only its bar shows, this brings it up.
    private void ToggleMini()
    {
        if (miniWindow is { IsOpen: true, Folded: false } && !mainWindow.IsOpen)
        {
            miniWindow.IsOpen = false;
            return;
        }

        ShowMini();
        if (!Configuration.MiniInDuties && MainWindow.InDuty())
        {
            ChatGui.Print("The mini window is on. It shows as soon as you leave the duty, unless Settings, Appearance says it shows in duties too.", "EstateKeeper");
        }
    }

    // Whether the shopping run hid the main window, so it comes back when the run ends (Renomaly, 2026-12-14).
    private bool mainHiddenByRun;

    /// <summary>Gets or sets the plan of the project shown in the Decorate tab, for the run window before it starts.</summary>
    internal ShoppingWindow.Preview? ShoppingPreview { get; set; }

    /// <summary>Opens the shopping run window on a past run's report.</summary>
    internal void ShowShoppingReport(Core.Decorating.ShoppingRunRecord record)
    {
        shoppingWindow.ShowPlan = false;
        shoppingWindow.Viewing = record;
        shoppingWindow.OpenWhole();
    }

    /// <summary>Opens the main window on a list's Shopping Planner; null is the unsorted wishlist.</summary>
    internal void OpenShoppingPlanner(Guid? projectId)
    {
        mainWindow.OpenShoppingPlanner(projectId);
        ShowMainWindow();
    }

    /// <summary>Gets the first project of a shopping run that has pieces in the player's bags, and how many, or null.</summary>
    internal (Guid Project, int Pieces)? ReadyAfter(Core.Decorating.ShoppingRunRecord record) => mainWindow.ReadyAfter(record);

    /// <summary>Opens the main window on what a project has ready to place.</summary>
    internal void OpenReady(Guid project)
    {
        mainWindow.OpenReady(project);
        ShowMainWindow();
    }

    /// <summary>
    /// Opens the main window on a past run's plan, its sources ticked as they were (restructure phase 5). Returns the
    /// source it opened on, or null when every source of the run was deleted.
    /// </summary>
    internal Core.Decorating.ShoppingSource? ReopenRun(Core.Decorating.ShoppingRunRecord record)
    {
        var open = mainWindow.ReopenRun(record);
        if (open is not null)
        {
            ShowMainWindow();
        }

        return open;
    }

    /// <summary>
    /// Says whether an interrupted run can be picked up again: it left something to buy for a list that still exists,
    /// no purchase is in doubt, and it wasn't continued already (Renomaly approved estatekeeper/continue-run-concept.png,
    /// 2026-12-15).
    /// </summary>
    internal bool CanContinue(Core.Decorating.ShoppingRunRecord record) =>
        Features.AutomaticShopping && record.CutOff && record.ContinuedAt is null
        && Core.Decorating.RunLedgers.NothingInDoubt(Store.Data, record)
        && OutOfReach(record) is var dear && record.Unresolved().Any(m => m.ItemId != 0 && !dear.ContainsKey(m.ItemId))
        && Core.Decorating.ShoppingSources.Reopen(record, Store.Data.DecorProjects) is not null;

    /// <summary>
    /// Gets what a run left that the player can't pay for one piece of at its exchange. Going on with only those led to an
    /// empty review (DalamudQA on PR 157).
    /// </summary>
    internal Dictionary<uint, (string Currency, long Held)> OutOfReach(Core.Decorating.ShoppingRunRecord record) =>
        ShoppingWindow.OutOfReach(record, item => Sources.ReachableCurrencyOffers(item).FirstOrDefault() is { } offer ? (offer.Short, offer.Each, ShoppingWindow.CurrencyHeld(offer.Currency)) : null);

    /// <summary>Opens the review for what an interrupted run didn't buy, with fresh prices.</summary>
    internal void ContinueRun(Core.Decorating.ShoppingRunRecord record)
    {
        var open = ReopenRun(record);
        Planner.Continue(record, open?.ProjectId);
        ShowShoppingPlan();
    }

    /// <summary>Opens the main window on the Shopping tab's plan for the review's own selection, else the one open.</summary>
    internal void OpenReviewedPlan(Guid? projectId, bool pinned)
    {
        mainWindow.OpenReviewedPlan(projectId, pinned);
        ShowMainWindow();
    }

    /// <summary>Has the planner prepare the review for the open list, whether or not the main window is being drawn.</summary>
    internal void RefreshShoppingPreview() => mainWindow.RefreshShoppingPreview();

    /// <summary>Gets a value indicating whether a shopping run is under way (its data centre trips log out and in).</summary>
    internal bool ShoppingBusy => shopping is { Running: true } || shopping is { TravelLogout: true };

    /// <summary>Gets when the last shopping run ended, or null before the first one.</summary>
    internal DateTimeOffset? RunEndedAt => shopping?.ReportAt;

    /// <summary>
    /// Gets why Travel can't start a trip now, or null when it can. One trip at a time, and none during a shopping run,
    /// which is on its own way somewhere.
    /// </summary>
    internal string? TravelBlocked => LifestreamTravel.IsAvailable ? LeavingBlocked : "Install Lifestream to travel in one click.";

    /// <summary>
    /// Gets why the trip to a summoning bell can't start now, or null when it can. Only the way home from another world
    /// takes Lifestream.
    /// </summary>
    internal string? BellBlocked =>
#if QA_BUILD
        "The QA build doesn't travel.";
#else
        LeavingBlocked is { } why ? why
        : !LifestreamTravel.IsAvailable && PlayerState.CurrentWorld.RowId != PlayerState.HomeWorld.RowId
            ? "Your retainers are on your home world. Install Lifestream to go there in one click."
        : null;
#endif

    private string? LeavingBlocked => !PlayerState.IsLoaded ? "Log in to travel."
        : ShoppingBusy && shopping is not { Paused: true } ? "A shopping run is under way. Pause or stop it to travel."
        : LifestreamTravel.Travelling ? "You're already travelling. Stop that trip first, or wait until it's over."
        : LifestreamTravel.InTheWay;

    /// <summary>Opens the shopping run window.</summary>
    internal void ShowShoppingWindow()
    {
        shoppingWindow.Viewing = null;
        shoppingWindow.ShowPlan = false;
        shoppingWindow.OpenWhole();
    }

    /// <summary>Opens the shopping run window on the plan, before the run starts (the card's "View plan").</summary>
    internal void ShowShoppingPlan()
    {
        shoppingWindow.ShowPlan = true;
        shoppingWindow.OpenWhole();

        // Continue and Retry open the main window on the same plan, which would come up over the review.
        shoppingWindow.StayInFront(mainWindow);
    }

    /// <summary>Opens the review of one trip for some lists, whichever tab or list is open. A round and a growing plan's page ask for it.</summary>
    /// <param name="lists">The lists, the one that goes first in front.</param>
    internal void ReviewLists(IReadOnlyList<Guid> lists)
    {
        if (lists.Count == 0 || shopping is { Running: true })
        {
            return;
        }

        Planner.ClearRetry();
        Planner.SetExtras(lists[0], lists.Skip(1));
        Planner.Pin(lists[0]);
        ShowShoppingPlan();
    }

    private ShoppingRun CreateShopping()
    {
#if QA_BUILD
        // The QA build's run only ever gets the simulated game (DalamudQA Phase 3c).
        var run = new ShoppingRun(this, Qa.ShoppingSimulation.Game, new Shopping.PluginShoppingHost(this), Features.Shopping);
#else
        var run = new ShoppingRun(this, new Shopping.GameShopping(), new Shopping.PluginShoppingHost(this), Features.Shopping);
#endif
#if DEV_BUILD
        run.TestLimit = realRunLimit;
#endif
        run.Started += () =>
        {
            shoppingWindow.ShowPlan = false;
            shoppingWindow.OpenWhole();
            if (Configuration.ShoppingHideMain)
            {
                HideMainWindow();
            }
        };
        run.Finished += () =>
        {
            if (mainHiddenByRun && !disposed)
            {
                ShowMainWindow();

                // The run's report is what the player looks at now (DalamudQA on PR 129: the main window covered it).
                shoppingWindow.StayInFront(mainWindow);
            }
        };
        return run;
    }

    /// <summary>Gets what the character has done since the game's daily reset, or null before it's known.</summary>
    internal Core.Estates.DayCount? Today => housework?.Today;

    /// <inheritdoc/>
    /// <summary>Gets the last time the player was away, or null when EstateKeeper hasn't seen them come back yet.</summary>
    internal Core.Dashboard.TimeAway? Away => notifier.Away;

    /// <summary>Gets what became of the watched plots since then.</summary>
    /// <param name="now">Now.</param>
    internal IReadOnlyList<Core.Dashboard.SummaryRow> WatchesSinceAway(DateTimeOffset now) => notifier.WatchesSinceAway(now);

    public void Dispose()
    {
        disposed = true;

        // The shopping run stops first, so nothing keeps walking or travelling while the rest unloads, and each part is
        // disposed on its own, so one failing can't skip the final save (release audit, 2026-12-16).
        Safely(() => shopping?.Unload("the plugin was switched off or reloaded, or the game was closed"));
        Safely(() => shopping?.Dispose());
        Safely(() => Gathering.LeaveOff());
#if !QA_BUILD
        Safely(() => LifestreamTravel.Bell?.Stop());
        Safely(() => LifestreamTravel.SharedHouse?.Stop());
        Safely(WardHop.Shutdown);
#endif
        Safely(() => Framework.Update -= OnFrameworkUpdate);
#if DEV_BUILD || QA_BUILD
        Safely(loadWatch.Dispose);
#endif
        Safely(() => ClientState.Logout -= OnLogout);
        Safely(codeWarmup.Dispose);
#if DEV_BUILD
        Safely(() => garden?.Dispose());
        Safely(() => walkTrail?.Dispose());
#endif
        Safely(capture.Dispose);
        Safely(placardPrompt.Detach);
        Safely(placards.Dispose);
        Safely(chores.Dispose);
        Safely(housework.Dispose);
        Safely(day.Dispose);
        Safely(() => gardenWatcher?.Dispose());
        Safely(live.Dispose);
        Safely(prices.Dispose);
        Safely(() =>
        {
#if QA_BUILD
            PluginInterface.UiBuilder.Draw -= DrawQaMode;
            PluginInterface.UiBuilder.Draw -= EndQaDraw;
            qaIpc?.Dispose();
            EndQaLottery();
            EndQaGarden();
#endif
#if DEV_BUILD
            PluginInterface.UiBuilder.Draw -= DrawDevMode;
            devRecord?.Dispose();
            devIpc?.Dispose();
#endif
            PluginInterface.UiBuilder.Draw -= windowSystem.Draw;
            PluginInterface.UiBuilder.Draw -= toasts.Draw;
            PluginInterface.UiBuilder.Draw -= DrawFloatingButtons;
            PluginInterface.UiBuilder.Draw -= mainWindow.DrawPhotoViewer;
            PluginInterface.UiBuilder.Draw -= Caretaker.Draw;
            PluginInterface.UiBuilder.Draw -= paintings.Tidy;
            PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
            PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        });
        Safely(friends.Dispose);
        Safely(photos.Dispose);
        Safely(() => CommandManager.RemoveHandler(CommandName));
        Safely(windowSystem.RemoveAllWindows);
        Safely(Fonts.Dispose);
        Safely(paintings.Dispose);
        Safely(Caretaker.Dispose);
        Safely(() =>
        {
            if (saveSettingsAt is not null)
            {
                SaveConfiguration();
            }
        });
        Safely(Store.Dispose);
        Safely(LetGo);
    }

    // Dalamud keeps every version of a plugin it has loaded in memory until the game closes, because saving a plugin's
    // settings has .NET remember their type for good. What a static field still holds then stays as well: all the plugin's
    // data, about 30 MB with every reload or update (DalamudQA's log of 28 December). So none may lead to this plugin.
    private void LetGo()
    {
        Features.Settings = null;
        FoldingWindow.Settings = ([], () => { });
        ThemedWindow.Ready = () => true;
        Theme.Settings = null!;
        Theme.Fonts = null!;
        Landscape.Paintings = null!;
        CaretakerLight.Shutdown();
        LifestreamTravel.OwnHouse = null;
        LifestreamTravel.IsShared = null;
#if QA_BUILD
        Qa.QaStage.Fonts = () => [];
        Qa.ShoppingSimulation.Game.Bought -= QaBought;
#else
        LifestreamTravel.Bell = null;
        LifestreamTravel.SharedHouse = null;
        TripStopper.Shutdown();
#endif
    }

    private static void Safely(Action dispose)
    {
        try
        {
            dispose();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Part of EstateKeeper couldn't unload cleanly; carrying on with the rest.");
        }
    }

    /// <summary>The settings' safety copy, which stable 0.1.0.349 and earlier leave alone (see <see cref="Core.Storage.SettingsRecovery"/>).</summary>
    internal const string SettingsSafetyCopyName = "settings.safety-copy.json";

    private static readonly Newtonsoft.Json.JsonSerializerSettings SettingsFormat = new()
    {
        // As Dalamud writes the settings file, so the safety copy can stand in for it.
        TypeNameAssemblyFormatHandling = Newtonsoft.Json.TypeNameAssemblyFormatHandling.Simple,
        TypeNameHandling = Newtonsoft.Json.TypeNameHandling.Objects,
    };

    // When the settings are written, for a change that can wait.
    private long? saveSettingsAt;

    /// <summary>
    /// Saves the settings in a moment, for something that is only remembered, such as the page last open: writing them takes
    /// long enough to notice in the frame that opens a page.
    /// </summary>
    internal void SaveConfigurationSoon() => saveSettingsAt ??= Environment.TickCount64 + 2_000;

    internal void SaveConfiguration()
    {
        saveSettingsAt = null;
        Configuration.KeepOnlyUnknownSettings();
        Configuration.SaveStamp = Guid.NewGuid().ToString("N");
        PluginInterface.SavePluginConfig(Configuration);
        try
        {
            var path = Path.Combine(PluginInterface.GetPluginConfigDirectory(), SettingsSafetyCopyName);
            File.WriteAllText(path + ".tmp", Newtonsoft.Json.JsonConvert.SerializeObject(Configuration, Newtonsoft.Json.Formatting.Indented, SettingsFormat));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"Couldn't write the settings safety copy: {ex.GetType().Name}");
        }
    }

    /// <summary>
    /// Loads the settings without ever starting over on top of a file that couldn't be read, and puts back settings an
    /// older EstateKeeper (stable 0.1.0.349 or earlier) left out when it saved.
    /// </summary>
    private static Configuration LoadConfiguration(string settingsFile, string folder, out Core.Storage.SaveNotice? notice, out bool repaired)
    {
        notice = null;
        repaired = false;
        var safetyCopy = Path.Combine(folder, SettingsSafetyCopyName);
        Configuration? config;
        try
        {
            config = PluginInterface.GetPluginConfig() as Configuration;
        }
        catch (Exception ex)
        {
            // Keep the unreadable file before anything can save over it. If even the copy fails, the plugin doesn't
            // load and the file stays as it is.
            var aside = Path.Combine(folder, $"settings.unreadable-{DateTime.UtcNow:yyyyMMddTHHmmssZ}.json");
            File.Copy(settingsFile, aside, overwrite: true);
            Log.Warning($"Settings could not be read ({ex.GetType().Name}); kept a copy as {Path.GetFileName(aside)}.");
            config = ReadSafetyCopy(safetyCopy);
            repaired = true;
            notice = new Core.Storage.SaveNotice(
                "EstateKeeper couldn't read its settings",
                config is null
                    ? $"The settings file was damaged, so EstateKeeper started with default settings. The old file is kept as {Path.GetFileName(aside)} in EstateKeeper's settings folder. Your lottery, estate and decorating data are not affected."
                    : $"The settings file was damaged, so EstateKeeper used its last safety copy instead. The damaged file is kept as {Path.GetFileName(aside)} in EstateKeeper's settings folder.",
                true);
            config?.KeepOnlyUnknownSettings();
            return config ?? new Configuration();
        }

        config ??= new Configuration();
        repaired = config.KeepOnlyUnknownSettings();
        if (!File.Exists(settingsFile) || !File.Exists(safetyCopy))
        {
            return config;
        }

        try
        {
            var missing = Core.Storage.SettingsRecovery.MissingSettings(File.ReadAllText(settingsFile), File.ReadAllText(safetyCopy), nameof(Configuration.SaveStamp));
            if (missing is not null)
            {
                Newtonsoft.Json.JsonConvert.PopulateObject(missing, config, new Newtonsoft.Json.JsonSerializerSettings { ObjectCreationHandling = Newtonsoft.Json.ObjectCreationHandling.Replace });
                repaired = true;
                Log.Information("An older EstateKeeper saved the settings and left out settings it didn't know; restored them from the safety copy.");
            }
        }
        catch (Exception ex)
        {
            // Putting back what an older version dropped is a help, never a reason not to start: whatever goes wrong
            // here, the settings that were read are used as they are.
            Log.Warning($"Couldn't check the settings safety copy: {ex.GetType().Name}");
        }

        repaired |= config.KeepOnlyUnknownSettings();
        return config;
    }

    private static Configuration? ReadSafetyCopy(string path)
    {
        try
        {
            return File.Exists(path) ? Newtonsoft.Json.JsonConvert.DeserializeObject<Configuration>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Newtonsoft.Json.JsonException)
        {
            Log.Warning($"The settings safety copy couldn't be read either: {ex.GetType().Name}");
            return null;
        }
    }

    /// <summary>
    /// Opens or closes the main window, for /estate and Dalamud's Open button. It opens where the player chose, and a
    /// minimised one as it was.
    /// </summary>
    internal void ToggleMainUi()
    {
        if (setup.IsOpen && !Configuration.SetupDone)
        {
            // Until it's answered or skipped, a new player's setup would be under the main window (DalamudQA on PR 127).
            setup.BringToFront();
        }
        else if (MainWindowOpen)
        {
            mainWindow.Toggle();
        }
        else
        {
            OpenMainUi();

            // Run again from Settings, it isn't covered either (DalamudQA on PR 128).
            setup.StayInFront(mainWindow);
        }
    }

    /// <summary>Opens the main window where the player chose, and a minimised one as it was.</summary>
    internal void OpenMainUi()
    {
        if (!mainWindow.IsOpen)
        {
            mainWindow.GoToOpeningPage();
        }

        ShowMainWindow();
    }

    /// <summary>Gets the first-time setup wizard.</summary>
    internal SetupWindow Setup => setup;

    /// <summary>Opens the main window at a target.</summary>
    internal void OpenMain(Core.Dashboard.NavTarget target) => mainWindow.Navigate(target);

    /// <summary>Opens the note on where Release 16's pages are now.</summary>
    internal void ShowWhatMoved() => whatsNew.ShowMoved();

    /// <summary>Opens the "what's new" window if there's an update the player hasn't seen.</summary>
    internal void ShowWhatsNewIfUnseen()
    {
#if QA_BUILD
        if (Qa.QaProbe.Commands.Background)
        {
            return; // It would cover the page a test is about to check.
        }

#endif
        if (whatsNew.HasUnseen)
        {
            whatsNew.ShowUnseen();
        }
    }

    /// <summary>
    /// Opens Settings on top of everything; if it's open but behind another window, brings it forward instead of closing it.
    /// Only a Settings window already in front closes (Renomaly, 2026-12-12).
    /// </summary>
    internal int ConfigLastFocusedFrame => configWindow.IsOpen ? configWindow.LastFocusedFrame : -1;

    internal void ToggleConfigUi() => ToggleConfigUi(configWindow.IsFocused);

    /// <summary>Opens the automatic shopping (beta) warning.</summary>
    internal void ShowShoppingBeta(bool fromSwitch) => shoppingBeta.Show(fromSwitch);

    /// <summary>Opens Settings › Housing › Worlds, to add a world to watch.</summary>
    internal void OpenWorldSettings() => configWindow.OpenWorlds();

    /// <summary>Opens Settings.</summary>
    internal void OpenSettings() => ToggleConfigUi(false);

    /// <summary>Gets the settings that a question may be about, with how to open each.</summary>
    internal IReadOnlyList<(string Name, string Where, Action Open)> FindSettings(string question, int most) => configWindow.Find(question, most);

    /// <summary>Opens Settings on the Shopping page, where automatic shopping (beta) is turned on.</summary>
    internal void OpenShoppingSettings() => configWindow.OpenShopping();

    /// <summary>Opens Settings on one of the tabs of Shopping, at a row.</summary>
    internal void OpenShoppingSetting(int tab, string row) => configWindow.OpenShopping(tab, row);

    /// <summary>Opens Settings on the Appearance page.</summary>
    internal void OpenAppearance() => configWindow.OpenAppearance();

    /// <summary>Opens Settings on one of the tabs with what EstateKeeper tells the player: Lottery or Homes.</summary>
    internal void OpenNotificationSettings(int tab) => configWindow.OpenNotifications(tab);

    /// <summary>Opens Settings › Help and about › Predictions at "Reading the numbers", from the ? beside a plot's projections.</summary>
    internal void OpenPredictionsHelp() => configWindow.OpenPredictionsHelp();

    internal void ToggleConfigUi(bool onTop)
    {
        if (configWindow is { IsOpen: true, Folded: false } && onTop)
        {
            configWindow.IsOpen = false;
            return;
        }

        configWindow.Raise();
    }

    private void OnCommand(string command, string args)
    {
        var arg = args.Trim();
        if (arg.Equals("config", StringComparison.OrdinalIgnoreCase))
        {
            ToggleConfigUi();
        }
        else if (arg.Equals("mini", StringComparison.OrdinalIgnoreCase))
        {
            ToggleMini();
        }
#if DEV_BUILD
        else if (arg.Equals(Dev.DevMode.CopyArgument, StringComparison.OrdinalIgnoreCase))
        {
            Dev.DevMode.RequestCopy();
        }
        else if (arg.Equals(Dev.PlacedPiecesProbe.Argument, StringComparison.OrdinalIgnoreCase))
        {
            ChatGui.Print(new Dev.PlacedPiecesProbe(this).Run(), "EstateKeeper Dev");
        }
        else if (arg.Equals(Dev.GardenRecording.Argument, StringComparison.OrdinalIgnoreCase))
        {
            ChatGui.Print((garden ??= new Dev.GardenRecording(capture)).Toggle(), "EstateKeeper Dev");
        }
        else if (arg.Equals(Dev.WalkCheck.Argument, StringComparison.OrdinalIgnoreCase))
        {
            ChatGui.Print((walkCheck ??= new Dev.WalkCheck()).Toggle(), "EstateKeeper Dev");
        }
        else if (arg.Equals("dailyclose", StringComparison.OrdinalIgnoreCase))
        {
            ChatGui.Print(live.TestDailyClose(DateTimeOffset.UtcNow), "EstateKeeper Dev");
        }
        else if (arg.Equals(Dev.FrontGate.Argument, StringComparison.OrdinalIgnoreCase))
        {
            ChatGui.Print(Dev.FrontGate.Toggle(), "EstateKeeper Dev");
        }
        else if (arg.Equals(Dev.WalkTrail.Argument, StringComparison.OrdinalIgnoreCase))
        {
            ChatGui.Print((walkTrail ??= new Dev.WalkTrail(() => walkCheck?.Spots ?? [])).Toggle(), "EstateKeeper Dev");
        }
#endif
        else if (arg.Equals("capture", StringComparison.OrdinalIgnoreCase))
        {
            capture.Toggle();
        }
        else if (arg.Equals("backtest", StringComparison.OrdinalIgnoreCase))
        {
            RunBacktest();
        }
#if QA_BUILD
        else if (arg.StartsWith("sim", StringComparison.OrdinalIgnoreCase) && (arg.Length == 3 || arg[3] == ' '))
        {
            var name = arg.Length > 3 ? arg[4..].Trim() : string.Empty;
            ChatGui.Print(name.Length == 0
                ? $"Shopping scenarios: {(Qa.ShoppingSimulation.Available.Count == 0 ? "none" : string.Join(", ", Qa.ShoppingSimulation.Available))}. Loaded: {Qa.ShoppingSimulation.Game.Scenario?.Name ?? "none"}. Use {CommandName} sim <name>, or {CommandName} sim off."
                : SimulateShopping(name), "EstateKeeperQA");
        }
#endif
        else if (arg.Equals("shop", StringComparison.OrdinalIgnoreCase))
        {
            if (shoppingWindow is { IsOpen: true, Folded: false })
            {
                shoppingWindow.IsOpen = false;
            }
            else
            {
                shoppingWindow.OpenWhole();
            }
        }
        else if (arg.Equals("shopcheck", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("shopcheck ", StringComparison.OrdinalIgnoreCase))
        {
            ShopCheck.Run(this, arg["shopcheck".Length..]);
        }
        else if (arg.Equals("pricecheck", StringComparison.OrdinalIgnoreCase))
        {
            PriceCheck();
        }
        else if (arg.Equals("pricedrops", StringComparison.OrdinalIgnoreCase))
        {
            // Checks wishlist prices for drops now instead of waiting up to 3 hours (for testing in game).
            ChatGui.Print(priceDrops.CheckNow() ? "Checking your wishlist prices for drops now." : "Price drop alerts are off, or a check is already running.", "EstateKeeper");
        }
        else if (arg.Equals("routecheck", StringComparison.OrdinalIgnoreCase))
        {
            RouteCheck();
        }
        else if (arg.Equals("timers", StringComparison.OrdinalIgnoreCase))
        {
            var text = estates.DescribeGameTimers();
            ChatGui.Print(text, "EstateKeeper");
            Log.Information($"[timers] {text}");
        }
        else
        {
            ToggleMainUi();
        }
    }

    // Replays finished lotteries on this install's own data and writes a Markdown report to the config folder.
    // Nothing is uploaded; the report is only what this install's data shows.
    private bool measuringPerformance;
    // The first check waits a minute after loading: it copies the whole history on the game thread, and loading is busy
    // enough (DalamudQA's ~150 ms framework update at load, PR 55). MeasureSoon still runs it straight away.
    private DateTimeOffset nextPerformanceCheck = DateTimeOffset.UtcNow.AddMinutes(1);

    private long loadedAtTicks;

    private void RunBacktest()
    {
        if (backtestRunning)
        {
            ChatGui.Print("The backtest is still running.", "EstateKeeper");
            return;
        }

        backtestRunning = true;
        var now = DateTimeOffset.UtcNow;
        var snapshot = Store.SnapshotWithShared(now);
        var clock = Store.Clock;
        var folder = PluginInterface.GetPluginConfigDirectory();
        ChatGui.Print("Backtest started. This can take a minute.", "EstateKeeper");
        _ = Task.Run(() =>
        {
            string message;
            try
            {
                var report = Core.Evaluation.Evaluator.Run(snapshot, clock, now);
                var versions = Core.History.Backtest.ScoreVersions(snapshot.Predictions ?? [], snapshot.Outcomes ?? []);
                var text = new System.Text.StringBuilder(report.ToMarkdown());
                text.AppendLine().AppendLine("## Recorded live projections by model version").AppendLine();
                if (versions.Count == 0)
                {
                    text.AppendLine("No recorded projection has a confirmed final count yet.");
                }
                else
                {
                    text.AppendLine("| Version | Projections | MAE | Bias | Coverage |").AppendLine("| --- | --- | --- | --- | --- |");
                    foreach (var (version, m) in versions)
                    {
                        text.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"| {version} | {m.Count}{(m.Reliable ? string.Empty : "*")} | {m.MeanAbsoluteError:0.0} | {m.Bias:+0.0;-0.0;0.0} | {m.Coverage:P0} |");
                    }
                }

                var path = Path.Combine(folder, $"backtest-{now:yyyyMMdd-HHmm}.md");
                File.WriteAllText(path, text.ToString());
                message = $"Backtest done: {report.Cycles} finished lotteries, {report.Cases} forecasts evaluated. Report saved as {Path.GetFileName(path)} in EstateKeeper's data folder.";
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Backtest failed");
                message = "The backtest couldn't finish. Details are in the Dalamud log.";
            }

            Framework.RunOnFrameworkThread(() =>
            {
                backtestRunning = false;
                if (disposed)
                {
                    return;
                }

                ChatGui.Print(message, "EstateKeeper");
            });
        });
    }

    /// <summary>On a fresh install, watches the logged-in character's home world for open plots.</summary>
    private void SeedWatchedWorlds()
    {
        if (Configuration.WorldsSeeded || !ClientState.IsLoggedIn || ObjectTable.LocalPlayer is not { } player || !player.HomeWorld.IsValid)
        {
            return;
        }

        var home = player.HomeWorld.Value.Name.ToString();
        if (home.Length == 0)
        {
            return;
        }

        Configuration.WatchedWorlds.Add(home);
        Configuration.WorldsSeeded = true;
        SaveConfiguration();
    }

    // .NET reads the PC's time zone once and keeps it, so a time zone changed while the
    // game runs would leave every shown date in the old zone. Re-read it once a minute.
    private DateTimeOffset nextTimeZoneRefresh = DateTimeOffset.MinValue;

    private void RefreshTimeZone(DateTimeOffset now)
    {
        if (now < nextTimeZoneRefresh)
        {
            return;
        }

        nextTimeZoneRefresh = now.AddMinutes(1);
        TimeZoneInfo.ClearCachedData();
    }

    /// <summary>
    /// Counts how fresh the market data for the wishlist is, under the freshness setting and two looser historical
    /// limits, so the approved defaults can be checked against real Universalis coverage (Renomaly, 2026-12-13).
    /// Run after "Cheapest in" so the prices are loaded.
    /// </summary>
    private void PriceCheck()
    {
        var ids = Store.Data.Wishlist.Where(w => w.ItemId != 0 && Furniture.IsMarketable(w.ItemId)).Select(w => w.ItemId).Distinct().ToList();
        if (ids.Count == 0)
        {
            ChatGui.Print("No market items on the wishlist.", "EstateKeeper");
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var book = prices.Book;
        var rules = prices.Rules;
        foreach (var historical in new[] { rules.Historical, TimeSpan.FromHours(48), TimeSpan.FromHours(72) })
        {
            book.Rules = rules with { Historical = historical };
            var census = book.FreshnessCensus(ids, now);
            var line = $"[pricecheck] {ids.Count} items, historical after {historical.TotalHours:0} h: "
                + string.Join(", ", census.Select(c => $"{c.Key} {c.Value}"))
                + $" -> {census[Core.Money.PriceFreshness.Historical] + census[Core.Money.PriceFreshness.Unknown]} not usable";
            Log.Information(line);
            ChatGui.Print(line, "EstateKeeper");
        }

        book.Rules = rules;
        var live = $"[pricecheck] {prices.Live.Describe()}";
        Log.Information(live);
        ChatGui.Print(live, "EstateKeeper");
        var drops = $"[pricecheck] {priceDrops.Describe()}";
        Log.Information(drops);
        ChatGui.Print(drops, "EstateKeeper");
    }

    /// <summary>
    /// "/estate routecheck" (plan Phase 3): plans the open project's market purchases with the three strategies and
    /// prints each one's total, worlds, transfers and savings, so the planner can be checked in game before it gets a
    /// screen in Phase 4. Reads only; buys and changes nothing. Planning runs off the game's thread.
    /// </summary>
    private void RouteCheck()
    {
        var projectId = mainWindow.OpenDecorProject;
        var projectName = projectId is { } pid ? Store.Data.DecorProjects.FirstOrDefault(p => p.Id == pid)?.Name ?? "project" : "Unsorted wishlist";
        var items = Core.Decorating.DecorProjects.ItemsOf(Store.Data.Wishlist, projectId, Store.Data.DecorProjects).Where(w => w.ItemId != 0).ToList();
        var me = ObjectTable.LocalPlayer;
        var home = me is not null && me.HomeWorld.IsValid ? me.HomeWorld.Value.Name.ToString() : string.Empty;
        var current = me is not null && me.CurrentWorld.IsValid ? me.CurrentWorld.Value.Name.ToString() : home;
        if (home.Length == 0 || Worlds.RegionOf(home) is not { } region)
        {
            ChatGui.Print("Log in first, so EstateKeeper knows your home world.", "EstateKeeper");
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var book = prices.Book;
        var needs = new List<Core.Decorating.RouteNeed>();
        var noListings = 0;
        foreach (var group in items.GroupBy(w => w.ItemId))
        {
            // What the acquisition plan sends to the market board; owned pieces and merchant purchases are left out.
            var quantity = group.Sum(w => Plans.TripLine(w).Lines.Where(l => l.Kind == Core.Decorating.SourceKind.Market).Sum(l => l.Quantity)
                + (Plans.TripLine(w).Unresolved is { Reason: Core.Decorating.UnresolvedReason.Unpriced } gap && Furniture.IsMarketable(w.ItemId) ? gap.Quantity : 0));
            if (quantity <= 0)
            {
                continue;
            }

            if (book.Market(group.Key, region) is not { } market)
            {
                noListings++;
                continue;
            }

            var usable = market.Listings.Where(l => Core.Money.FreshnessRules.Actionable(book.Rules.Of(market.UploadOf(l.World), now))).ToList();
            var homeFresh = book.Rules.Of(market.UploadOf(home), now) is Core.Money.PriceFreshness.Fresh or Core.Money.PriceFreshness.Warning;
            needs.Add(new Core.Decorating.RouteNeed(group.Key, ItemSources.Name(group.Key), quantity, usable, homeFresh)
            {
                MerchantUnit = group.Any(w => Plans.ChoosesSource(w)) ? null : Shopping.ReachableMerchantPrice(group.Key),
            });
        }

        if (needs.Count == 0)
        {
            ChatGui.Print($"Nothing to plan for {projectName}. Open it in Shopping first, so the listings are loaded.", "EstateKeeper");
            return;
        }

        var config = Configuration;
        var options = new Core.Decorating.RouteOptions
        {
            CurrentWorld = current,
            HomeWorld = home,
            DataCentreOf = Worlds.DataCenterOf,
            MaxExcess = Math.Max(0, config.ShoppingMaxExcess),
            ReturnHome = config.ShoppingReturnHome,
        };
        var pieces = needs.Sum(n => n.Quantity);
        ChatGui.Print($"Planning {needs.Count} items ({pieces} pieces) for {projectName}…", "EstateKeeper");
        _ = Task.Run(() =>
        {
            var comparison = Core.Decorating.StrategyComparison.Compare(needs, options);
            var lines = new List<string>
            {
                $"[routecheck] {projectName}: {needs.Count} items, {pieces} pieces, from {current} (home {home}), thresholds {options.WorldThreshold:N0} a world and {options.TransferThreshold:N0} a transfer"
                    + (noListings > 0 ? $", {noListings} items skipped with no listings loaded" : string.Empty),
            };
            foreach (var result in comparison.Results)
            {
                var plan = result.Plan;
                if (result.CoverageNote is { } note)
                {
                    lines.Add($"[routecheck] {note}");
                }

                lines.Add($"[routecheck] {Core.Decorating.StrategyResult.Label(plan.Strategy)}: {plan.Cost:N0} gil, {plan.Worlds} world{(plan.Worlds == 1 ? string.Empty : "s")}, "
                    + $"{plan.Transfers} transfer{(plan.Transfers == 1 ? string.Empty : "s")}, {plan.Covered} bought, {plan.Missing} missing, {plan.Merchant.Sum(m => m.Quantity)} from merchants. {result.SavingsText(comparison.Items)}");
                lines.Add($"[routecheck]   route: {(plan.Stops.Count == 0 ? "none" : string.Join(" > ", plan.Stops.Select(s => $"{s.World} ({s.Lines.Count} item{(s.Lines.Count == 1 ? string.Empty : "s")}, {s.Cost:N0})")))}");
            }

            lines.Add($"[routecheck] home world only ({home}): {comparison.Home.Cost:N0} gil, {comparison.Home.Covered} bought, {comparison.Home.Missing} missing");
            return lines;
        }).ContinueWith(
            done => Framework.RunOnFrameworkThread(() =>
            {
                if (done.IsFaulted)
                {
                    Log.Warning(done.Exception, "[routecheck] failed");
                    ChatGui.PrintError("The route check failed. The reason is in /xllog.", "EstateKeeper");
                    return;
                }

                foreach (var line in done.Result)
                {
                    Log.Information(line);
                    ChatGui.Print(line, "EstateKeeper");
                }
            }),
            TaskScheduler.Default);
    }

#if DEV_BUILD
    private void DrawDevMode()
    {
        Qa.QaProbe.BeginFrame();
        Dev.DevMode.MarkWindows(windowSystem);
        Qa.QaWindows.BeginFrame(windowSystem, Qa.QaProbe.Commands.Background);
    }

    /// <summary>What DalamudQA's real shopping runs check. Values only, and only the lists such a run makes itself.</summary>
    private object DevState()
    {
        var run = shopping;
        return new
        {
            plugin = PluginInterface.InternalName,
            build = "Dev",
            automaticShopping = Features.AutomaticShopping,
            shopping = new
            {
                commands = realRunLimit.On,
                limit = realRunLimit.Limit,
                counted = realRunLimit.Counted,
                gil = PlayerState.IsLoaded ? Shopping.TestGil : (uint?)null,
                running = run?.Running ?? false,
                paused = run?.Paused ?? false,
                status = run?.Status,
                report = run?.Report?.Select(r => new { item = r.Name, wanted = r.Wanted, bought = r.Bought, spent = r.Spent, where = r.Where, problem = r.Problem }),
                unresolved = run?.Unresolved.Count ?? 0,
                lists = Store.Data.DecorProjects
                    .Where(p => p.IsShoppingList && p.Name.StartsWith("QA real run", StringComparison.Ordinal))
                    .Select(p => new
                    {
                        name = p.Name,
                        items = Store.Data.Wishlist.Where(i => i.ProjectId == p.Id).Select(i => new { itemId = i.ItemId, wanted = i.Quantity, missing = Plans.Left(i) }),
                    }),
            },
            mainWindow = new { open = mainWindow.IsOpen, title = mainWindow.WindowName, tab = mainWindow.QaTabName },
            miniWindow = new { on = miniWindow.IsOpen, shows = miniWindow.Shows, minimised = miniWindow.Folded },
            runWindow = new { open = shoppingWindow.IsOpen, minimised = shoppingWindow.Folded },
            windows = windowSystem.Windows.Select(w => new { name = w.WindowName, open = w.IsOpen }),
        };
    }

#endif
#if QA_BUILD
    /// <summary>Read-only state for DalamudQA's structured assertions. Values only; nothing here changes anything.</summary>
    private object QaState()
    {
        var requests = QA.SimulatedNetwork.Handler.Requests;
        return new
        {
            plugin = PluginInterface.InternalName,
            build = "QA",
            configFolder = Qa.QaMode.Paths.ConfigFolder,
            halted = Qa.QaMode.Halted,
            automaticShopping = new { effective = Features.AutomaticShopping, setting = Configuration.AutomaticShoppingOn },
            liveFeed = new { simulatedOffline = true, lastError = live.LastError },
            network = new
            {
                scripted = QA.SimulatedNetwork.Handler.ScriptedCount,
                fixtureFiles = Qa.QaMode.FixtureFiles,
                requests = requests.Count,
                answered = requests.Count(r => r.Answered),
                refused = requests.Count(r => !r.Answered),
                recent = requests.TakeLast(20).Select(r => new { method = r.Method, url = r.Url, answered = r.Answered }),
            },
            shopping = QaShopping(),
            lottery = QaLotteryState(),
            garden = QaGardenState(),
            home = QaHomeState(),
            mainWindow = new { open = mainWindow.IsOpen, minimised = mainWindow.Folded, title = mainWindow.WindowName, tab = mainWindow.QaTabName, place = mainWindow.QaPlaceName },
            miniWindow = new { on = miniWindow.IsOpen, shows = miniWindow.Shows, minimised = miniWindow.Folded },
            runWindow = new { open = shoppingWindow.IsOpen, minimised = shoppingWindow.Folded },
            windows = windowSystem.Windows.Select(w => new { name = w.WindowName, open = w.IsOpen }),
            pointer = Qa.QaStage.Pointer.Where,
            scale = new { shown = Qa.QaStage.DrawnScale, forced = Qa.QaStage.Scale },
        };
    }

    // The simulated shopping run, for DalamudQA's structured assertions (Phase 3c).
    private object QaShopping()
    {
        var sim = Qa.ShoppingSimulation.Game;
        var run = shopping;
        return new
        {
            scenario = sim.Scenario?.Name,
            scenarios = Qa.ShoppingSimulation.Available,
            scenarioError = Qa.QaMode.ScenarioError,
            world = sim.Scenario is null ? null : sim.CurrentWorld,
            gil = sim.Scenario is null ? (uint?)null : sim.Gil,
            running = run?.Running ?? false,
            paused = run?.Paused ?? false,
            status = run?.Status,
            report = run?.Report?.Select(r => new { item = r.Name, wanted = r.Wanted, bought = r.Bought, spent = r.Spent, where = r.Where, problem = r.Problem }),
            unresolved = run?.Unresolved.Count ?? 0,
            actions = sim.Actions.TakeLast(60).Select(a => new { at = a.AtMs, what = a.What, detail = a.Detail }),
            chat = sim.Chat.TakeLast(20),
        };
    }

    private object QaLotteryState()
    {
        var state = Store.Clock.StateAt(DateTimeOffset.UtcNow);
        return new
        {
            moved = qaLottery.Moved,
            phase = state.Phase.ToString(),
            phaseEndsAt = state.PhaseEndsAt,
            placard = placards.Last?.Info.Label,
            entries = Store.Entries.All.Select(e => new
            {
                plot = e.PlotLabel, size = e.Size.ToString(), buyer = e.Buyer.ToString(), deposit = e.Deposit, number = e.LotteryNumber, outcome = e.Outcome.ToString(), detected = e.Detected,
            }),
        };
    }

    private object QaGardenState()
    {
        var now = GardenTime.Now;
        return new
        {
            pretends = qaGarden.Pretends,
            world = qaWorld.State(),
            standing = qaGarden.Standing,
            research = mainWindow.QaResearch,
            guide = mainWindow.QaGuide,
            round = Rounds.Tour is { } tour ? new { phase = tour.Phase.ToString(), stop = tour.Stop, of = tour.Homes.Count, comesBack = tour.ComesBack, fellShort = Rounds.FellShort } : null,
            button = Configuration.GardenButton.ToString(),
            tending = Gardener.Last is var (_, run) ? new { working = Gardener.Working, end = run.End.ToString(), paused = run.Paused, steps = run.Items.Select(i => $"{i.Step.Job} {i.Step.Bed.Number}: {i.Stand}") } : null,
            homes = Store.Estates.All.Concat(Store.Estates.Shared).Where(h => h.Garden is not null).Select(h => new
            {
                home = Core.Estates.HomeText.Name(h), counts = Core.Gardening.GardenCounts.Of(h.Garden!, now),
            }),
        };
    }

    // What EstateKeeper has made of the character's homes and belongings, pretend or real. Names of homes stay out of it.
    private object QaHomeState() => new
    {
        pretends = qaHome.Pretends,
        homes = Store.Estates.All.Concat(Store.Estates.Shared).Select(h => new
        {
            kind = h.Kind.ToString(), shared = h.Shared, district = h.District.ToString(), ward = h.Ward, plot = h.Plot, room = h.Room, gone = h.NotListedSince is not null,
            visited = h.LastVisitSource.ToString(), visitedAt = h.LastVisitAt, deadline = h.GameDeadline,
            deadlineDays = h.GameDeadline is { } ends ? (int?)Math.Round((ends - DateTimeOffset.UtcNow).TotalDays) : null, planters = h.Garden?.Planters.Count ?? 0,
            garden = h.Garden?.Planters.Select(p => new
            {
                kind = p.Kind.ToString(), number = p.Number,
                beds = p.Beds.Select(b => new { look = b.Look.ToString(), crop = b.Crop, soil = b.Soil, planted = b.PlantedAt is not null, watered = b.WateredAt is not null, fertilized = b.Fertilized }),
            }),
        }),

        read = Store.Data.Furnishings.Concat(Store.Data.SharedFurnishings ?? []).Select(s => s.Key[(s.EstateId is null ? 0 : s.Key.LastIndexOf(':') + 1)..].Split(':')[0]).Distinct().Order(StringComparer.Ordinal),

        // "bags", "retainer", or what of a home and which one, as in "placed_1", "yard_storeroom_2".
        places = Store.Data.Furnishings.Concat(Store.Data.SharedFurnishings ?? [])
            .GroupBy(s => s.EstateId is { } home ? $"{s.Key[(s.Key.LastIndexOf(':') + 1)..].Replace('-', '_')}_{Store.Estates.All.Concat(Store.Estates.Shared).ToList().FindIndex(h => h.Id == home) + 1}" : s.Key[..s.Key.IndexOf(':', StringComparison.Ordinal)])
            .ToDictionary(g => g.Key, g => new { label = g.First().Label, items = g.First().Items, dyed = g.First().Dyed }),
        gil = Store.Data.Gil.FirstOrDefault(g => g.CharacterId == PlayerState.ContentId) is { } gil ? new { has = gil.Gil, retainers = gil.RetainerGil } : null,
        seen = qaSeen.TakeLast(10),
        day = Today is { } today ? new { roulettes = today.Roulettes, quests = today.Quests } : null,
    };

    // What the game would have said, in its own words, to the code that reads the real thing: the placard can't be
    // opened without a real mouse, and a result comes once in nine days. Nothing is sent to the game.
    private string? QaPretend(Qa.QaCommandRequest request)
    {
        if (request.Op == "lottery")
        {
            if (qaLottery.MoveTo(request.Id, DateTimeOffset.UtcNow) is { } why)
            {
                return why;
            }

            placards.Clear();
            return null;
        }

        if (request.Op == "world")
        {
            return QaPretendWorld(request);
        }

        if (request.Op == "home")
        {
            if (request.Id == "login")
            {
                // As after a login: the homes are asked for at the next look, and not only two minutes later.
                estates.Reset();
                return null;
            }

            return qaHome.Do(request.Id, request.Text);
        }

        if (request.Op == "outfit")
        {
            // What Caretaker wears at any time of the year. Without a name, it goes by the game again.
            var named = Enum.TryParse(request.Id, true, out CaretakerSeason wears);
            if (!named && !string.IsNullOrEmpty(request.Id))
            {
                return $"say one of {string.Join(", ", Enum.GetNames<CaretakerSeason>())}";
            }

            Caretaker.QaWears = named ? wears : null;
            Caretaker.Dress();
            return null;
        }

        if (request is { Op: "garden", Id: "remind" })
        {
            return notifier.QaRemindOfGardens(GardenTime.Now) > 0 ? null : "no garden needs anything";
        }

        if (request.Op == "garden")
        {
            if (qaWorld.Stands)
            {
                return "a pretend world stands: end it first";
            }

            var no = request.Id switch
            {
                "stand" => qaGarden.Stand(request.Text),
                "hinder" => qaGarden.Hands.Hinder(request.Text),
                _ => qaGarden.Put(request.Id, GardenTime.Now),
            };
            if (request.Id is not ("stand" or "hinder"))
            {
                // The pretend gardener works in the pretend gardens, and never in the game.
                Gardener.Stop(GardenTime.Now);
                Gardener.Hands = qaGarden.Pretends ? qaGarden.Hands : null;
                Gardener.Held = qaGarden.Pretends ? qaGarden.Hands.Held : GardenTender.InBags;
                Store.Data.Rounds = null;
            }

            mainWindow.QaStanding = qaGarden is { Standing: { } where, First: { } first } ? (where == "away" ? null : first, where == "yard") : null;
            mainWindow.QaGardenChanged();
            return no;
        }

        if (!PlayerState.IsLoaded)
        {
            return "no character is logged in";
        }

        var text = request.Text ?? string.Empty;
        if (text.Length == 0 && request.Id is not "close")
        {
            return "say the words";
        }

        switch (request.Id)
        {
            case "open":
                // Beside a placard in the middle of the screen.
                var screen = Dalamud.Bindings.ImGui.ImGui.GetMainViewport();
                placards.Read(text.Split('\n'), screen.Pos + (screen.Size / 2));
                return placards.Last is null ? "no placard for sale in those words" : null;
            case "close":
                placards.Closed();
                return null;
            case "line":
                placards.Said(57, text);
                return null;
            case "gil":
                placards.Said(62, text);
                return null;
            case "prompt":
                placards.Asked(text);
                return null;
            case "deposit":
                placards.AskedToDeposit(text);
                return null;
            case "name" when text.Split('\n', 2) is [var where, var called] && Core.Housing.PlacardReader.ParseAddress([where]) is { } at:
                // The placard of one of the player's homes: its address, and the estate's name on the next line.
                if (Store.Estates.All.Concat(Store.Estates.Shared).FirstOrDefault(h => h.IsHouse && (h.District, h.Ward, h.Plot) == (at.District, at.Ward, at.Plot)) is not { } house)
                {
                    return "none of the homes is there";
                }

                placards.TakeName(house.World, new Core.Estates.HouseAddress(0, at.District, at.Ward, at.Plot, 0, false, false), called);
                return null;
            case "chore" when Enum.TryParse<Core.Estates.Housework>(text, out var work):
                // As if the player had just done it, at the home a chore of it is for, or else at the first.
                var only = Store.Chores.Find(c => c.HomeId is not null && ((Core.Estates.ChoreTicks.WorkOf(c) | Core.Estates.ChoreTicks.SoundsLike(c.Title)) & work) != 0)?.HomeId;
                housework.Did(work, only is { } id0 ? Store.Estates.Find(id0) : Store.Estates.All.Concat(Store.Estates.Shared).FirstOrDefault());
                return null;
            case "log" when uint.TryParse(text, out var id):
                placards.Logged(id);
                return null;
            default:
                return "say open, close, name, line, gil, prompt, deposit, chore or log";
        }
    }

    // A pretend world, in which whole growing plans run in minutes. Its shops are the simulated shopping run's.
    private string? QaPretendWorld(Qa.QaCommandRequest request)
    {
        if (request.Id == "end")
        {
            EndQaGarden();
            return null;
        }

        if (request.Id == "shop")
        {
            if (qaWorld.Shops() is not { } shops)
            {
                return "no pretend world stands: start one";
            }

            if (shopping?.Running == true)
            {
                return "a shopping run is under way";
            }

            OpenQaShops(shops);
            return null;
        }

        if (request.Id == "start")
        {
            Gardener.Stop(GardenTime.Now);
            qaGarden.SetAside();
        }

        if (request.Id == "restart")
        {
            // A trip breaks off, and is found again in what was saved.
            shopping?.Dispose();
            shopping = null;
        }

        var no = qaWorld.Do(request.Id, request.Text);
        gardens = qaWorld.Work ?? gardens;
        if (request.Id == "start" && qaWorld.Shops() is { } opens && shopping?.Running != true)
        {
            // Automatic shopping counts as on while there are simulated shops, so a plan can have its supplies bought.
            OpenQaShops(opens);
        }

        FollowQaShops(atOnce: true);
        mainWindow.QaStanding = qaWorld.Stands ? qaWorld.Standing : null;
        mainWindow.QaGardenChanged();
        return no;
    }

    private void OpenQaShops(Qa.ShoppingScenario shops)
    {
        UseShops(() => Qa.ShoppingSimulation.Use(shops), running: false);
        qaShops = qaWorld.ShopsBasis;
    }

    // The world's shops, bags and gil change with every command and every bed. Shopping sees that before it plans the next
    // trip.
    private void FollowQaShops(bool atOnce = false)
    {
        qaGarden.NoteLists();
        var ticks = Environment.TickCount64;
        if (!qaWorld.Stands || Qa.ShoppingSimulation.Game.Scenario?.Name != Qa.QaWorldShops.Name || shopping?.Running == true || (!atOnce && ticks - qaShopsAt < 1_000))
        {
            return;
        }

        qaShopsAt = ticks;
        var basis = qaWorld.ShopsBasis;
        if (basis != qaShops)
        {
            qaShops = basis;
            Qa.ShoppingSimulation.Restock(qaWorld.Shops()!);
            Qa.ShoppingSimulation.IsolateStocks(Store.Data.Furnishings, PlayerState.IsLoaded ? PlayerState.ContentId : 0);
            ownedCache = null;
            Planner.Invalidate();
        }
    }

    // What the simulated run buys in a world's shops goes into that world's bags.
    private void QaBought(uint item, int count, uint gil)
    {
        if (Qa.ShoppingSimulation.Game.Scenario?.Name == Qa.QaWorldShops.Name)
        {
            qaWorld.Bought(item, count, gil);
        }
    }

    // The homes' own gardens come back as soon as the test session is over.
    private void EndQaGarden()
    {
        if (qaWorld.End())
        {
            gardens = NewGardens(new PluginGardenHost(this));
            if (Qa.ShoppingSimulation.Game.Scenario?.Name == Qa.QaWorldShops.Name)
            {
                shopping?.Stop("The pretend world is gone.");
                SimulateShopping("off");
            }
        }

        mainWindow.QaStanding = null;
        Caretaker.QaWears = null;
        Gardener.Stop(GardenTime.Now);
        (Gardener.Hands, Gardener.Held) = (null, GardenTender.InBags);
        if (qaGarden.PutBack())
        {
            mainWindow.QaGardenChanged();
            Store.Save();
        }
    }

    // The store's own schedule and entries come back as soon as the test session is over.
    private void EndQaLottery()
    {
        if (qaLottery.PutBack())
        {
            placards.Clear();
            Store.Save();
        }
    }

    // Loads a simulated shopping scenario, or "off" (DalamudQA Phase 3c). Only ever touches the simulated game.
    private string SimulateShopping(string name)
    {
        var running = shopping?.Running == true;
        return UseShops(() => Qa.ShoppingSimulation.Use(name.Trim(), running), running);
    }

    private string UseShops(Func<string> use, bool running)
    {
        var message = use();
        if (!running)
        {
            // The run reads the game's aetherytes once, and another scenario can have others.
            shopping?.Dispose();
            shopping = null;
        }

        Qa.ShoppingSimulation.IsolateStocks(Store.Data.Furnishings, PlayerState.IsLoaded ? PlayerState.ContentId : 0);
        ownedCache = null;
        Planner.Invalidate();
        return message;
    }

    private void DrawQaMode()
    {
        Qa.QaProbe.BeginFrame();
        if (!Qa.QaProbe.Commands.Background)
        {
            EndQaLottery();
            EndQaGarden();
        }
        else if (qaWorld.Stands && mainWindow.QaStanding != qaWorld.Standing)
        {
            // They got to a home on a round.
            mainWindow.QaStanding = qaWorld.Standing;
            mainWindow.QaGardenChanged();
        }

        FollowQaShops();

        Qa.QaMode.MarkWindows(windowSystem);
        Qa.QaWindows.BeginFrame(windowSystem, Qa.QaProbe.Commands.Background);
        Qa.QaMode.DrawBanner();
        Qa.QaStage.Begin(Qa.QaProbe.Commands);
    }

    // The game typefaces the windows use, so their text can be read too.
    private IEnumerable<Dalamud.Bindings.ImGui.ImFontPtr> QaFonts()
    {
        foreach (var handle in new[] { Fonts.Body, Fonts.Medium, Fonts.Strong, Fonts.Note, Fonts.NoteMedium, Fonts.NoteStrong, Fonts.Banner, Fonts.Display, Fonts.Title, Fonts.Hero, Fonts.Heading, Fonts.Stat, Fonts.Lead })
        {
            if (handle.Available)
            {
                using (handle.Push())
                {
                    yield return Dalamud.Bindings.ImGui.ImGui.GetFont();
                }
            }
        }

        yield return Dalamud.Interface.UiBuilder.IconFont;
    }

    private void EndQaDraw() => Qa.QaStage.End(Qa.QaProbe.Commands);

    // The windows a test may place, by the names DalamudQA's suites use.
    private Window? QaWindow(string id) => id switch
    {
        "main" => mainWindow,
        "mini" => miniWindow,
        "run" => shoppingWindow,
        "settings" => configWindow,
        "details" => mainWindow.Details,
        "layout" => mainWindow.Layout,
        "whats-new" => whatsNew,
        _ => null,
    };

#endif
    /// <summary>
    /// What EstateKeeper does every frame, in this order. Each service's first tick is a lot of first-time work, ~150 ms for
    /// all of them in one frame (DalamudQA on PR 57), so they start a frame apart.
    /// </summary>
    private Core.Performance.FrameParts EveryFrame() => new(
    [
        new("walking", 0, _ => NavmeshWalker.Tick()),
#if DEV_BUILD
        new("walk check", 0, _ => walkCheck?.Tick()),
        new("walk trail", 0, _ => walkTrail?.Tick()),
#endif

        // A saved run that was cut off is looked at once after login, even if the run hasn't been used this session.
        new("shopping", 2, _ => (shopping ?? (Store.Data.ActiveRun is not null || Store.Data.OtherRuns is not null ? Shopping : null))?.Tick()),
#if !QA_BUILD
        new("trips", 0, _ =>
        {
            WardHop.Tick();
            LifestreamTravel.Bell?.Tick();
            LifestreamTravel.SharedHouse?.Tick();
            TripStopper.Tick();
        }),
#endif
        new("Caretaker's trip", 0, _ => mainWindow.FollowTrip()),

        // Its first looks held the game up for 50 ms beside a garden while their code was being compiled (DalamudQA on PR 165).
        new("garden", 1, _ =>
        {
            if (Features.Gardening && codeWarmup.Done)
            {
                gardenWatcher?.Tick();
                gardens.Tick();
            }
        }),
        new("prices", 0, _ =>
        {
            if (Environment.TickCount64 >= liveTickAt)
            {
                liveTickAt = Environment.TickCount64 + 1_000;
                prices.Live.Tick();
            }
        }),
        new("character and worlds", 0, now =>
        {
            // With one character, "Assuming you enter once" goes without saying.
            Core.Planning.PlotOutlook.AssumptionIsObvious = Store.Characters.All.Count <= 1;
            RefreshTimeZone(now);
            ObserveCurrentCharacter(now);
            SeedWatchedWorlds();
        }),
        new("setup", 0, _ => OfferSetup()),

        // Its first check took 111 ms while its code was being compiled (DalamudQA on PR 128), and it can wait for that.
        new("notifier", 3, WhenLoggedIn(now =>
        {
            if (codeWarmup.Done)
            {
                notifier.Tick(now);
            }
        })),
        new("price drops", 8, WhenLoggedIn(now => priceDrops.Tick(now, notifier.SummaryPending, notifier.Present))),
        new("quiet hours", 9, WhenLoggedIn(quiet.Tick)),
        new("live plots", 1, OnceCompiled(now => live.Tick(now, mainWindow.IsOpen))),
        new("estates", 4, OnceCompiled(estates.Tick)),
        new("housework", 4, WhenLoggedIn(housework.Tick)),
        new("visitors", 5, WhenLoggedIn(now =>
        {
            if (Features.VisitorAlerts)
            {
                visitors.Tick(now);
            }
        })),
        new("gil", 6, gil.Tick),
        new("furnishings", 7, OnceCompiled(furnishings.Tick)),
        new("performance check", 0, MaybeMeasurePerformance),
        new("history save", 0, Store.MaybeSaveHistory),
        new("saving", 0, now =>
        {
            WatchSaving(now);
            if (Environment.TickCount64 >= saveSettingsAt)
            {
                SaveConfiguration();
            }
        }),
    ],
    PartFailed,
    PartTookLong);

    private static Action<DateTimeOffset> WhenLoggedIn(Action<DateTimeOffset> tick) => now =>
    {
        if (ClientState.IsLoggedIn)
        {
            tick(now);
        }
    };

    // For the two that look at a home, and live plots: their code is compiled first in the background, and not on the game's
    // own thread (25 to 110 ms for each of the two after loading, and 96 to 459 ms for the first download of a world, in
    // DalamudQA's log of 28 December).
    private Action<DateTimeOffset> OnceCompiled(Action<DateTimeOffset> tick) => now =>
    {
        if (codeWarmup.FirstReady || CodeReady)
        {
            tick(now);
        }
    };

    /// <summary>
    /// Gets a value indicating whether the background is done compiling the plugin's code, or took so long that nothing should
    /// wait for it any more.
    /// </summary>
    private bool CodeReady => codeWarmup.Done || Environment.TickCount64 - loadedAtTicks > 30_000;

    // The buttons are the first thing drawn after loading, with all the code that takes. They come once it's compiled.
    private void DrawFloatingButtons()
    {
        if (!CodeReady)
        {
            return;
        }

#if DEV_BUILD || QA_BUILD
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        mainWindow.DrawDirectoryButton();
        if (Features.Gardening)
        {
            mainWindow.DrawGardenButton();
        }

#if DEV_BUILD || QA_BUILD
        if (System.Diagnostics.Stopwatch.GetElapsedTime(started) is { TotalMilliseconds: >= 10 } took)
        {
            Log.Information($"[perf] floating buttons drew in {took.TotalMilliseconds:F0} ms");
        }
#endif
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
#if DEV_BUILD || QA_BUILD
        loadWatch.Frame();
#endif
#if QA_BUILD
        if (Qa.QaMode.CheckHalted(PluginInterface))
        {
            return;
        }

#endif
        // The services wait for the shopping catalogs (DalamudQA recheck: a service touching them while they built in the
        // background waited on the build, 490-1,727 ms), or 15 s if building them is slow or failed.
        var frame = startupFrame;
        if (startupFrame < StartupFrames && (catalogsReady || Environment.TickCount64 - loadedAtTicks > 15_000))
        {
            startupFrame++;
        }

        everyFrame.Run(frame, DateTimeOffset.UtcNow);
    }

    // Tells the player what they'd miss with the window closed.
    private GardenWork NewGardens(IGardenHost host)
    {
        var made = new GardenWork(host);
        made.Gardener.Ended += TellOfGardening;
        made.Plans.Done += use => ChatGui.Print($"Your plan is {(use.Keeps ? "finished" : "done")}: {Core.Gardening.CrossPage.TitleOf(use, Crops.Names)}.", "EstateKeeper");
        return made;
    }

    // The page and the garden button's window say what was done. Chat says what the player has to do themselves, because
    // they may have both closed.
    private void TellOfGardening(Guid id, Core.Gardening.TendRun run)
    {
        if (Store.Estates.All.Concat(Store.Estates.Shared).FirstOrDefault(h => h.Id == id) is not { Garden: { } garden } home)
        {
            return;
        }

        var page = new Core.Gardening.GardenPage(garden, GardenTime.Now, TimeZoneInfo.Local, Crops.Name);
        if (new Core.Gardening.TendPage(run, page).Trouble is { Length: > 0 } trouble)
        {
            ChatGui.Print($"{Core.Estates.HomeText.Name(home)}'s garden: {trouble}", "EstateKeeper");
        }
    }

    private void OfferSetup()
    {
        // Nobody waits for it, so it comes once its code is compiled (DalamudQA on PR 129: it held the game up for 132 ms).
        if (ClientState.IsLoggedIn && !setupOffered && !Configuration.SetupDone && PlayerState.IsLoaded && (codeWarmup.Done || Environment.TickCount64 - loadedAtTicks > 15_000))
        {
            // First use: offer the setup wizard once per session until it's finished or closed.
            setupOffered = true;
            setup.Open();
        }

        // Once after the update, so everyone knows the beta is there (Renomaly, 2026-12-16). It stays off unless they tick the
        // box and turn it on. A new player hears of it the next time they play: right after the setup it's one window too many.
        if (!Configuration.AutomaticShoppingIntroduced && !setupOffered && ClientState.IsLoggedIn && PlayerState.IsLoaded && !setup.IsOpen && !shoppingBeta.IsOpen)
        {
            Configuration.AutomaticShoppingIntroduced = true;
            SaveConfiguration();
            if (Configuration.AutomaticShoppingAcknowledgedAt is null)
            {
                shoppingBeta.Show(fromSwitch: false);
            }
        }
    }

    // When each part of the framework update last logged a failure, and how many failures since.
    private readonly Dictionary<string, (long LoggedAt, int Since)> partFailures = new(StringComparer.Ordinal);

    // Dev and QA builds only: for the first minute after loading, names each part of a framework update that takes 10 ms or
    // more, to find the ~150 ms update DalamudQA saw at every load (PR 55). After that only what holds the game up: two updates
    // in the night of 29 December took 116 and 202 ms, and nothing said what they were doing.
    private void PartTookLong(string part, TimeSpan took)
    {
#if DEV_BUILD || QA_BUILD
        if (took.TotalMilliseconds >= (Environment.TickCount64 - loadedAtTicks < 60_000 ? 10 : 50))
        {
            Log.Information($"[perf] framework update: {part} took {took.TotalMilliseconds:F0} ms");
        }
#endif
    }

    // Logs a part of the framework update that threw: with its stack trace the first time, then at most once a minute with a count,
    // so a part that fails every frame doesn't flood the log.
    private void PartFailed(string part, Exception ex)
    {
        Troubles.Note(ex);
        var at = Environment.TickCount64;
        if (!partFailures.TryGetValue(part, out var last))
        {
            partFailures[part] = (at, 0);
            // No exception message: a file error's message holds the full path, which holds the local user name.
            Log.Error($"EstateKeeper's {part} update failed; the rest carries on. {ex.GetType().Name}\n{ex.StackTrace}");
            return;
        }

        if (at - last.LoggedAt < 60_000)
        {
            partFailures[part] = (last.LoggedAt, last.Since + 1);
            return;
        }

        partFailures[part] = (at, 0);
        Log.Error($"EstateKeeper's {part} update failed again ({last.Since + 1} times in the last minute or more): {ex.GetType().Name}");
    }

    // Frames since the shopping catalogs were ready, counted up to StartupFrames: services start one per frame then
    // (see EveryFrame).
    private const int StartupFrames = 9;
    private int startupFrame;

    private readonly Core.Performance.FrameParts everyFrame;

    // Set by WarmCatalogs once the shopping catalogs are built (or building them failed).
    private volatile bool catalogsReady;

    /// <summary>Gets a value indicating whether the shopping catalogs are built, so asking for prices and sources is quick.</summary>
    internal bool CatalogsReady => catalogsReady;

    // Saving can fail (a full disk, the file open in another program, no permission). Keep retrying, tell the player
    // when it isn't over in a few seconds, remind them while it lasts, and say when it works again: unsaved entries and
    // visits would be lost.
    private void WatchSaving(DateTimeOffset now)
    {
        var health = Store.SaveHealth;
        if (health.RetryDue(now))
        {
            Store.Save();
        }

        while (health.Next(now) is { } notice)
        {
            if (notice.IsError)
            {
                // A card that stays until saving works again (Renomaly, 2026-12-11).
                var folder = PluginInterface.GetPluginConfigDirectory();
                toasts.Add(new AlertToast(AlertTone.Risk, Dalamud.Interface.FontAwesomeIcon.Save, "Your data", notice.Title, notice.Body, Core.Dashboard.NavTarget.Open(Core.Dashboard.MainTab.Overview))
                {
                    Key = "save-error",
                    Prop = Core.Look.Props.AlertProp.FullChest,
                    Duration = null,
                    Buttons = [new AlertButton("Open folder", () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true }), Primary: true, Closes: false)],
                });
            }
            else
            {
                toasts.Dismiss("save-error");
                NotificationManager.AddNotification(new Notification
                {
                    Title = notice.Title,
                    Content = notice.Body,
                    MinimizedText = notice.Short,
                    Type = NotificationType.Success,
                    InitialDuration = TimeSpan.FromSeconds(8),
                });
            }

            if (notice.IsError)
            {
                ChatGui.PrintError($"{notice.Title}: {notice.Body}", "EstateKeeper");
            }
            else if (notice.Solved)
            {
                // The red line stays in chat, so say there too that it's over.
                ChatGui.Print($"{notice.Title}: {notice.Body}", "EstateKeeper");
            }
        }
    }

    // Measures how projections did on finished lotteries (in the background, at most once a day, and again after a
    // model change), so ranges are calibrated and confidence reflects real results. Nothing is uploaded.
    private volatile bool disposed;

    /// <summary>Asks for projection performance to be measured again at the next opportunity (after a rebuild or clear).</summary>
    internal void MeasureSoon() => nextPerformanceCheck = DateTimeOffset.MinValue;

    private void MaybeMeasurePerformance(DateTimeOffset now)
    {
        if (measuringPerformance || now < nextPerformanceCheck)
        {
            return;
        }

        nextPerformanceCheck = now.AddMinutes(10);
        var current = Store.Data.Performance;
        if (current is not null && current.ModelVersion == Core.Planning.EntryProjection.ModelVersion && now - current.MeasuredAt < TimeSpan.FromDays(1))
        {
            return;
        }

        measuringPerformance = true;
        var snapshot = Store.SnapshotWithShared(now);
        var clock = Store.Clock;
        _ = Task.Run(() =>
        {
            Core.Evaluation.PredictionPerformance? measured = null;
            try
            {
                measured = Core.Evaluation.PredictionPerformance.Measure(snapshot, clock, now);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Measuring projection performance failed");
            }

            Framework.RunOnFrameworkThread(() =>
            {
                measuringPerformance = false;
                if (disposed)
                {
                    return;
                }

                if (measured is null)
                {
                    nextPerformanceCheck = DateTimeOffset.UtcNow.AddHours(6);
                }
                else
                {
                    Store.SetPerformance(measured);
                    Log.Information($"Projection performance measured: {measured.Lotteries} finished lotteries, {measured.Forecasts} projections.");
                }
            });
        });
    }

    private void ObserveCurrentCharacter(DateTimeOffset now)
    {
        if (!PlayerState.IsLoaded || PlayerState.ContentId == 0 || PlayerState.ContentId == lastObservedContentId)
        {
            return;
        }

        var homeWorld = PlayerState.HomeWorld;
        var worldName = homeWorld.IsValid ? homeWorld.Value.Name.ToString() : string.Empty;
        Store.Characters.Observe(PlayerState.ContentId, PlayerState.CharacterName, homeWorld.RowId, worldName, now);
        lastObservedContentId = PlayerState.ContentId;
        Store.Save();
    }

    private void OnLogout(int type, int code)
    {
        // A trip to another data centre logs the character out and back in. That logout belongs to the run, so it
        // must not end the run or abort the trip (Renomaly's report, 2026-12-15: left on the login screen).
        if (shopping is { TravelLogout: true })
        {
            Log.Information("[shopping] logged out by the data centre transfer; the run carries on");
        }
        else
        {
            shopping?.Unload("you logged out");
        }

        lastObservedContentId = 0;
        estates.Reset();
        notifier.LoggedOut();
        priceDrops.LoggedOut();

        // His answers are about the character who left, and where the player put him he'd stay without a window (DalamudQA on
        // PR 213, 2026-12-31: still out on the title screen). A trip to another data centre goes on, and so does he.
        if (shopping is not { TravelLogout: true } && !LifestreamTravel.Travelling)
        {
            Caretaker.Leave();
        }
    }
}
