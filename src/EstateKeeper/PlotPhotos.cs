using System.Collections.Concurrent;
using Dalamud.Interface;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Watchlist;
using EstateKeeper.Windows;

namespace EstateKeeper;

/// <summary>
/// Plot photos (Renomaly approved the concept, 2026-12-12): screenshots attached to watched plots. EstateKeeper copies
/// each one into its own photos folder, so tidying the game's screenshots folder doesn't lose them. When the player
/// takes a screenshot within 15 minutes of opening a watched plot's placard, it offers to attach it.
/// </summary>
internal sealed class PlotPhotos : IDisposable
{
    private static readonly string[] Extensions = [".png", ".jpg", ".jpeg", ".bmp"];
    private static readonly TimeSpan OfferWindow = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan WritingTime = TimeSpan.FromSeconds(1.5);

    private readonly Plugin plugin;
    private readonly ConcurrentQueue<(string Path, DateTimeOffset At)> pending = new();
    private FileSystemWatcher? watcher;
    private string? watching;
    private (string World, PlacardInfo Info, DateTimeOffset At)? lastPlacard;
    private DateTimeOffset nextFolderCheck;

    public PlotPhotos(Plugin plugin)
    {
        this.plugin = plugin;
        Folder = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "photos");
        Directory.CreateDirectory(Folder);
        plugin.Placards.PlacardRead += OnPlacardRead;
        Plugin.Framework.Update += OnUpdate;
        Sweep();
    }

    /// <summary>Gets EstateKeeper's own photos folder.</summary>
    public string Folder { get; }

    /// <summary>Gets the game's screenshots folder, or null if it can't be found.</summary>
    public static string? ScreenshotFolder
    {
        get
        {
            try
            {
                if (Plugin.GameConfig.System.TryGetString("ScreenShotDir", out var configured) && !string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
                {
                    return configured;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
            {
                // Fall back to the default folder.
            }

            var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "FINAL FANTASY XIV - A Realm Reborn", "screenshots");
            return Directory.Exists(fallback) ? fallback : null;
        }
    }

    public void Dispose()
    {
        plugin.Placards.PlacardRead -= OnPlacardRead;
        Plugin.Framework.Update -= OnUpdate;
        watcher?.Dispose();
    }

    /// <summary>Gets the path of a photo's file.</summary>
    public string PathOf(PlotPhoto photo) => Path.Combine(Folder, photo.FileName);

    /// <summary>Gets a photo's texture, or null while it loads or if the file is gone.</summary>
    public static IDalamudTextureWrap? Texture(string path) =>
        File.Exists(path) ? Plugin.TextureProvider.GetFromFile(path).GetWrapOrDefault() : null;

    // The newest screenshots as of a moment ago: a menu that shows them asks in every frame, and there can be thousands.
    private const long LookAgainMs = 2_000;
    private static (long At, int Count, IReadOnlyList<FileInfo> Files) recent = (-LookAgainMs, 0, []);

    /// <summary>Gets the newest game screenshots, newest first.</summary>
    public static IReadOnlyList<FileInfo> Recent(int count)
    {
        var now = Environment.TickCount64;
        if (recent.Count != count || now - recent.At >= LookAgainMs)
        {
            recent = (now, count, Newest(count));
        }

        return recent.Files;
    }

    private static IReadOnlyList<FileInfo> Newest(int count)
    {
        if (ScreenshotFolder is not { } folder)
        {
            return [];
        }

        try
        {
            // The game needs a moment to finish writing the file.
            var written = DateTime.UtcNow - WritingTime;
            return new DirectoryInfo(folder).EnumerateFiles()
                .Where(f => Extensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase) && f.LastWriteTimeUtc <= written)
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Take(count)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Copies a screenshot into the photos folder and attaches it to the plot. Returns null if it couldn't be copied.</summary>
    public PlotPhoto? Attach(WatchedPlot plot, string source)
    {
        try
        {
            var info = new FileInfo(source);
            var photo = new PlotPhoto
            {
                Extension = info.Extension.ToLowerInvariant(),
                TakenAt = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero),
            };
            File.Copy(source, PathOf(photo), overwrite: true);
            plot.Photos.Add(photo);
            plugin.Store.Save();
            return photo;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Plugin.Log.Warning($"Couldn't attach a photo: {ex.GetType().Name} {ex.HResult:X8}");
            return null;
        }
    }

    /// <summary>Removes a photo from its plot and deletes EstateKeeper's copy.</summary>
    public void Remove(WatchedPlot plot, PlotPhoto photo)
    {
        plot.Photos.Remove(photo);
        plugin.Store.Save();
        TryDelete(PathOf(photo));
    }

    /// <summary>Deletes copies no watched plot uses any more, such as photos of plots that were unwatched.</summary>
    public void Sweep()
    {
        try
        {
            var used = plugin.Store.Watchlist.All.Concat(plugin.Store.Watchlist.Kept).SelectMany(p => p.Photos).Select(p => p.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(Folder))
            {
                var name = Path.GetFileName(file);
                // Only EstateKeeper's own copies (a 32-digit id and an image extension) are ever deleted.
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(name), "N", out _)
                    && Extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase)
                    && !used.Contains(name))
                {
                    TryDelete(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Plugin.Log.Warning($"Couldn't tidy the photos folder: {ex.GetType().Name} {ex.HResult:X8}");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Plugin.Log.Warning($"Couldn't delete a photo: {ex.GetType().Name} {ex.HResult:X8}");
        }
    }

    private void OnPlacardRead(SeenPlacard seen, System.Numerics.Vector2 at) => lastPlacard = (seen.World, seen.Info, DateTimeOffset.UtcNow);

    private void OnUpdate(IFramework framework)
    {
        var now = DateTimeOffset.UtcNow;
        if (now >= nextFolderCheck)
        {
            nextFolderCheck = now.AddSeconds(30);
            Watch(ScreenshotFolder);
        }

        // Give the game a moment to finish writing the file.
        while (pending.TryPeek(out var next) && now - next.At > WritingTime)
        {
            pending.TryDequeue(out _);
            Offer(next.Path, now);
        }
    }

    private void Watch(string? folder)
    {
        if (string.Equals(folder, watching, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        watcher?.Dispose();
        watcher = null;
        watching = folder;
        if (folder is null)
        {
            return;
        }

        try
        {
            watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = false, EnableRaisingEvents = true };
            watcher.Created += (_, e) => pending.Enqueue((e.FullPath, DateTimeOffset.UtcNow));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Plugin.Log.Warning($"Couldn't watch the screenshots folder: {ex.GetType().Name} {ex.HResult:X8}");
        }
    }

    private void Offer(string path, DateTimeOffset now)
    {
        if (!Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) || !File.Exists(path))
        {
            return;
        }

        if (!plugin.Configuration.OfferPlotPhotos || lastPlacard is not { } placard || now - placard.At > OfferWindow)
        {
            return;
        }

        var plot = plugin.Store.Watchlist.Find(placard.World, placard.Info);
        if (plot is null)
        {
            return;
        }

        var info = placard.Info;
        plugin.Toasts.Add(new AlertToast(
            AlertTone.Info,
            FontAwesomeIcon.Camera,
            "Plot photo",
            $"Attach to Ward {info.Ward}, Plot {info.Plot}?",
            "You took a screenshot near a plot on your watchlist.",
            Core.Dashboard.NavTarget.Plot(placard.World, info.District, info.Ward, info.Plot))
        {
            Key = "plot-photo",
            Image = path,
            Prop = Core.Look.Props.AlertProp.Camera,
            Duration = TimeSpan.FromSeconds(30),
            Plot = AlertPlot.ForSale(info),
            Buttons =
            [
                new AlertButton("Attach", () =>
                {
                    if (Attach(plot, path) is not null)
                    {
                        Plugin.NotificationManager.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
                        {
                            Title = "EstateKeeper",
                            Content = $"Photo attached to Ward {info.Ward}, Plot {info.Plot}",
                            Type = Dalamud.Interface.ImGuiNotification.NotificationType.Success,
                        });
                    }
                }, Primary: true),
                new AlertButton("Not now", () => { }),
                new AlertButton("Don't ask again", () =>
                {
                    plugin.Configuration.OfferPlotPhotos = false;
                    plugin.SaveConfiguration();
                    Plugin.ChatGui.Print("EstateKeeper won't offer to attach screenshots any more. Turn it back on in /estate config, Notifications.", "EstateKeeper");
                }),
            ],
        });
    }
}
