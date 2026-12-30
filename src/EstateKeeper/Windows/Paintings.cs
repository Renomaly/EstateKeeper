using System.Numerics;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Look.Props;

namespace EstateKeeper.Windows;

/// <summary>One of the shipped paintings (Renomaly approved all of them, 2026-12-23).</summary>
/// <param name="Name">The file's name.</param>
/// <param name="Pixels">The file's width.</param>
/// <param name="Width">Its width where it's drawn at size 1, at 100% UI scale.</param>
/// <param name="Height">Its height there.</param>
internal readonly record struct Picture(string Name, int Pixels, float Width, float Height)
{
    /// <summary>
    /// Gets how much of the painting is empty at the top: above a home's treetops and roofs left of the window's buttons, or
    /// above everything on an island.
    /// </summary>
    public float? Above { get; init; }

    /// <summary>Gets how far right of its middle the house on an island stands, when it's shown on its own.</summary>
    public float Right { get; init; }

    /// <summary>Gets the market, for Shopping.</summary>
    public static Picture Market => Place("market");

    /// <summary>Gets the storeroom, for everything the player owns.</summary>
    public static Picture Storeroom => Place("store");

    /// <summary>Gets the terrace, for browsing furnishings.</summary>
    public static Picture Terrace => Place("terrace");

    /// <summary>Gets the kitchen garden, for Gardening (Renomaly chose it, 2026-12-26).</summary>
    public static Picture Garden => Place("garden");

    /// <summary>Gets the empty plot, for a project without a home.</summary>
    public static Picture Plot => new("home-plot", 1600, 1200, 326) { Above = 39 };

    /// <summary>Gets Caretaker's face, for the button that calls it.</summary>
    public static Picture CaretakerFace => new("caretaker-head", 256, 31, 31);

    /// <summary>Gets a home in its district.</summary>
    public static Picture Home(ResidentialDistrict district, bool night) =>
        new($"home-{NameOf(district)}{(night ? "-night" : string.Empty)}", 1600, 1200, 326)
        {
            Above = district switch
            {
                ResidentialDistrict.LavenderBeds => 28,
                ResidentialDistrict.Goblet => 43,
                ResidentialDistrict.Shirogane => 46,
                ResidentialDistrict.Empyreum => 40,
                _ => 35,
            },
        };

    /// <summary>Gets a district as an island.</summary>
    public static Picture Island(ResidentialDistrict district, bool night) =>
        new($"isle-{NameOf(district)}-{(night ? "night" : "day")}", 700, 460, 330);

    /// <summary>Gets the island of a new home, for the picture behind a win. The Goblet's was painted for it, with its lights on.</summary>
    public static Picture Win(ResidentialDistrict district) => district switch
    {
        ResidentialDistrict.Goblet => new("isle-goblet-win", 1400, 460, 380) { Above = 106, Right = 20 },
        ResidentialDistrict.LavenderBeds => Island(district, night: true) with { Above = 107, Right = 11 },
        ResidentialDistrict.Shirogane => Island(district, night: true) with { Above = 163, Right = -11 },
        ResidentialDistrict.Empyreum => Island(district, night: true) with { Above = 100, Right = -6 },
        _ => Island(district, night: true) with { Above = 110, Right = 3 },
    };

    /// <summary>Gets the small round painting of a district.</summary>
    public static Picture Disc(ResidentialDistrict district) => new($"disc-{NameOf(district)}", 96, 48, 48);

    /// <summary>Gets a district's front door, for the card about visitors: its frame, the door and the path, side by side.</summary>
    public static Picture Door(ResidentialDistrict district) => new($"door-{NameOf(district)}", 660, 330, 150);

    /// <summary>Gets a visitor: two frames of waving and two of walking away, side by side.</summary>
    public static Picture Visitor(VisitorLook look) => new(look.Painting, 880, 440, 150);

    /// <summary>Gets a thing on a card, with its parts side by side.</summary>
    public static Picture Prop(PropSheet sheet) => new(sheet.Name, 220 * sheet.Cells, PropSheet.CellWide * sheet.Cells, PropSheet.CellTall);

    /// <summary>Gets a round white glow that gets weaker outwards, to be drawn in the colour of a light.</summary>
    public static Picture Glow => new("glow", 128, 64, 64);

    /// <summary>Gets the sea, by "day", at "dawn" or by "night".</summary>
    public static Picture Sea(string light) => new($"sea-{light}", 1600, 1500, 104);

    /// <summary>Gets the clouds, by "day", at "dawn" or by "night", or "soft" ones over a home.</summary>
    public static Picture Clouds(string light) => new($"cloud-{light}", 1200, 1200, 360);

    /// <summary>Gets the same place by night, for the market, the storeroom, the terrace and the garden.</summary>
    public Picture AtNight => this with { Name = Name + "-night" };

    private static Picture Place(string name) => new($"place-{name}", 1600, 1200, 240);

    private static string NameOf(ResidentialDistrict district) => district switch
    {
        ResidentialDistrict.LavenderBeds => "lavender",
        ResidentialDistrict.Goblet => "goblet",
        ResidentialDistrict.Shirogane => "shirogane",
        ResidentialDistrict.Empyreum => "empyreum",
        _ => "mist",
    };
}

/// <summary>
/// The paintings and the player's own pictures in memory: read when they are first drawn, away from the game's own work,
/// and let go again once they haven't been drawn for a while. A picture drawn small is kept small, which also keeps it
/// from flickering as it moves.
/// </summary>
internal sealed class Paintings : IDisposable
{
    private const long KeepMs = 10_000;

    private readonly string folder = Path.Combine(Plugin.PluginInterface.AssemblyLocation.DirectoryName!, "images", "paintings");
    // By name, and by how often a painting is halved, or how wide one of the player's own pictures is made at most.
    private readonly Dictionary<(string Name, int Size), Held> all = [];

    // The player's own pictures that couldn't be read.
    private readonly HashSet<string> unreadable = new(StringComparer.OrdinalIgnoreCase);
    private long tidiedAt;

    /// <summary>Gets a painting for where it's drawn, or null until it has been read.</summary>
    /// <param name="picture">The painting.</param>
    /// <param name="width">How wide it's drawn, in pixels.</param>
    public IDalamudTextureWrap? Get(Picture picture, float width)
    {
        var halvings = Painting.HalvingsFor(picture.Pixels, width);
        return Find((picture.Name, halvings), () => LoadAsync(Path.Combine(folder, picture.Name + ".png"), halvings));
    }

    /// <summary>Gets one of the player's own pictures for where it's drawn, or null until it has been read.</summary>
    /// <param name="file">The file's full path.</param>
    /// <param name="width">How wide it's drawn, in pixels.</param>
    public IDalamudTextureWrap? Photo(string file, float width)
    {
        // Every width up to a power of two shares one, so it isn't read again at every step of dragging the window.
        var across = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Clamp(width, 64, 4096));
        var found = Find((file, across), () => LoadPhotoAsync(file, across));
        if (found is not null)
        {
            unreadable.Remove(file);
        }
        else if (all[(file, across)].Loading.IsCompleted)
        {
            unreadable.Add(file);
        }

        return found;
    }

    /// <summary>Gets how wide one of the player's own pictures is for its height, or null until it has been read.</summary>
    /// <param name="file">The file's full path.</param>
    public float? ShapeOf(string file)
    {
        foreach (var ((name, _), held) in all)
        {
            if (name == file && held.Ready is { Height: > 0 } ready)
            {
                return (float)ready.Width / ready.Height;
            }
        }

        return null;
    }

    /// <summary>Gets a value indicating whether one of the player's own pictures couldn't be read when it was last drawn.</summary>
    /// <param name="file">The file's full path.</param>
    public bool CantRead(string file) => unreadable.Contains(file);

    private IDalamudTextureWrap? Find((string Name, int Size) key, Func<Task<IDalamudTextureWrap?>> load)
    {
        var now = Environment.TickCount64;
        if (!all.TryGetValue(key, out var held))
        {
            held = new Held(Task.Run(load));
            all[key] = held;
        }

        held.DrawnAt = now;
        if (held.Ready is { } ready)
        {
            return ready;
        }

        // The size it had a moment ago, so it doesn't blink while the window is dragged larger or smaller.
        foreach (var ((name, _), other) in all)
        {
            if (name == key.Name && other.Ready is { } instead)
            {
                other.DrawnAt = now;
                return instead;
            }
        }

        return null;
    }

    /// <summary>Lets go of the paintings that aren't drawn any more. Called every frame; looks once a second.</summary>
    public void Tidy()
    {
        var now = Environment.TickCount64;
        if (now - tidiedAt < 1_000)
        {
            return;
        }

        tidiedAt = now;
        foreach (var (key, held) in all.Where(p => p.Value.Loading.IsCompleted && now - p.Value.DrawnAt > KeepMs).ToList())
        {
            all.Remove(key);
            held.Ready?.Dispose();
        }
    }

    public void Dispose()
    {
        foreach (var held in all.Values)
        {
            held.Loading.ContinueWith(t => t.Result?.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        }

        all.Clear();
    }

    private static async Task<IDalamudTextureWrap?> LoadAsync(string file, int halvings)
    {
        try
        {
            var painting = Painting.Read(await File.ReadAllBytesAsync(file).ConfigureAwait(false));
            for (var i = 0; i < halvings; i++)
            {
                painting = painting.Half();
            }

            return await Plugin.TextureProvider
                .CreateFromRawAsync(RawImageSpecification.Rgba32(painting.Width, painting.Height), painting.Pixels, Path.GetFileName(file))
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The header still has its sky.
            Plugin.Log.Warning(ex, $"The painting {Path.GetFileName(file)} couldn't be loaded");
            return null;
        }
    }

    // The player's own picture can be any kind of file, so Dalamud reads it, and the graphics card makes it smaller.
    private static async Task<IDalamudTextureWrap?> LoadPhotoAsync(string file, int across)
    {
        try
        {
            var photo = await Plugin.TextureProvider.CreateFromImageAsync(await File.ReadAllBytesAsync(file).ConfigureAwait(false), Path.GetFileName(file)).ConfigureAwait(false);
            return await Smaller(photo, across).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning($"The picture {Path.GetFileName(file)} couldn't be loaded: {ex.GetType().Name} {ex.HResult:X8}");
            return null;
        }
    }

    /// <summary>Makes a picture smaller, in steps that keep its fine lines, and lets go of the larger one.</summary>
    /// <param name="photo">The picture.</param>
    /// <param name="across">How wide it's to be. One that is no wider stays as it is.</param>
    public static async Task<IDalamudTextureWrap> Smaller(IDalamudTextureWrap photo, int across)
    {
        foreach (var (width, height) in OwnPicture.Steps(photo.Width, photo.Height, across))
        {
            // Some screenshot tools leave see-through dots in their pictures.
            photo = await Plugin.TextureProvider
                .CreateFromExistingTextureAsync(photo, new TextureModificationArgs { NewWidth = width, NewHeight = height, MakeOpaque = true }, leaveWrapOpen: false)
                .ConfigureAwait(false);
        }

        return photo;
    }

    private sealed class Held(Task<IDalamudTextureWrap?> loading)
    {
        public Task<IDalamudTextureWrap?> Loading { get; } = loading;

        public long DrawnAt { get; set; }

        public IDalamudTextureWrap? Ready => Loading.IsCompletedSuccessfully ? Loading.Result : null;
    }
}
