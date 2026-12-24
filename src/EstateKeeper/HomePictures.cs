using Dalamud.Interface.Textures.TextureWraps;
using EstateKeeper.Core.Look;
using EstateKeeper.Windows;

namespace EstateKeeper;

/// <summary>
/// The player's own pictures of their homes (Renomaly, 2026-12-23: "Their own GPose screenshot of their estate"). EstateKeeper
/// makes a copy of each in its own home-pictures folder, no larger than it needs, so tidying the game's screenshots folder
/// doesn't lose them. The files the player chooses are only read.
/// </summary>
internal sealed class HomePictures
{
    // As good as the original to the eye, at a tenth of its size.
    private const float Quality = 0.92f;

    private readonly Plugin plugin;
    private readonly string folder = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "home-pictures");
    private readonly HashSet<string> kept = new(StringComparer.OrdinalIgnoreCase);

    // The picture that is being copied, and how many were chosen so far: only the last one counts.
    private (Guid Home, string Source)? copying;
    private int chosen;

    public HomePictures(Plugin plugin)
    {
        this.plugin = plugin;
        Sweep();
    }

    /// <summary>Gets the home whose last picture couldn't be used, or null.</summary>
    public Guid? Failed { get; private set; }

    /// <summary>Gets the file of the picture a home shows in place of the landscape, or null for the landscape.</summary>
    /// <param name="look">How the home looks.</param>
    public string? Shown(PageLook look) => FileOf(look.Shown);

    /// <summary>Gets the full path of a home's own picture, or null when it has none or the file is gone.</summary>
    /// <param name="name">The file's name, as in <see cref="HomeLook.Picture"/>.</param>
    public string? FileOf(string? name)
    {
        if (name is null || !kept.Contains(name))
        {
            return null;
        }

        var file = Path.Combine(folder, name);
        return Landscape.Paintings.CantRead(file) ? null : file;
    }

    /// <summary>Gets the picture that is being copied for a home, or null.</summary>
    /// <param name="home">The home's id.</param>
    public string? CopyingFor(Guid home) => copying is { } now && now.Home == home ? now.Source : null;

    /// <summary>Forgets about the picture that is being copied, for a player who wants the landscape after all.</summary>
    public void StopCopying()
    {
        chosen++;
        copying = null;
    }

    /// <summary>Copies a picture and shows it on a home's page, a moment later.</summary>
    /// <param name="home">The home's id.</param>
    /// <param name="source">The full path of a picture, such as a screenshot.</param>
    public void Choose(Guid home, string source)
    {
        var number = ++chosen;
        copying = (home, source);
        Failed = null;
        _ = Task.Run(async () =>
        {
            string? name = null;
            try
            {
                name = await CopyAsync(source).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // By file name only: full paths hold the user name.
                Plugin.Log.Warning($"The picture {Path.GetFileName(source)} couldn't be used for a home ({ex.GetType().Name}).");
            }

            await Plugin.Framework.RunOnFrameworkThread(() => Finish(home, source, name, number)).ConfigureAwait(false);
        });
    }

    private void Finish(Guid id, string source, string? name, int number)
    {
        if (name is not null)
        {
            kept.Add(name);
        }

        // Another one was chosen meanwhile. This copy goes with the next start, like every one that isn't used.
        if (number != chosen)
        {
            return;
        }

        copying = null;
        if (name is null)
        {
            Failed = id;
            return;
        }

        if (plugin.Store.Estates.Find(id) is { } home)
        {
            home.Look = HomeLook.WithPicture(home.Look, plugin.Configuration.LookOf(null), name, Path.GetFileName(source));
            plugin.Store.Save();
        }
    }

    // Makes the copy and returns its file name.
    private async Task<string> CopyAsync(string source)
    {
        var photo = await Plugin.TextureProvider.CreateFromImageAsync(await File.ReadAllBytesAsync(source).ConfigureAwait(false), "home picture").ConfigureAwait(false);
        photo = await Paintings.Smaller(photo, OwnPicture.WidthToKeep(photo.Width, photo.Height)).ConfigureAwait(false);
        Directory.CreateDirectory(folder);
        var id = Guid.NewGuid().ToString("N");
        return await SaveAsync(photo, id + ".jpg").ConfigureAwait(false) ? id + ".jpg" : CopyAsItIs(source, id + Path.GetExtension(source).ToLowerInvariant());
    }

    private async Task<bool> SaveAsync(IDalamudTextureWrap photo, string name)
    {
        var file = Path.Combine(folder, name);
        try
        {
            var jpeg = Plugin.TextureReadback.GetSupportedImageEncoderInfos().First(i => i.MimeTypes.Contains("image/jpeg", StringComparer.OrdinalIgnoreCase));
            await Plugin.TextureReadback.SaveToFileAsync(photo, jpeg.ContainerGuid, file, new Dictionary<string, object> { ["ImageQuality"] = Quality }).ConfigureAwait(false);
            return new FileInfo(file) is { Exists: true, Length: > 0 };
        }
        catch (Exception ex)
        {
            // Not the problem's own words: they can hold the file's path, and that has the player's Windows name in it.
            Plugin.Log.Warning($"A picture couldn't be made smaller, so it's kept as it is ({ex.GetType().Name} {ex.HResult:X8}).");
            return false;
        }
    }

    // It could be read, so it's a picture, only a larger file than it needs to be.
    private string CopyAsItIs(string source, string name)
    {
        File.Copy(source, Path.Combine(folder, name), overwrite: true);
        return name;
    }

    // Finds the copies there are, and deletes those no home uses any more.
    private void Sweep()
    {
        try
        {
            if (!Directory.Exists(folder))
            {
                return;
            }

            var homes = plugin.Store.Estates.All.Concat(plugin.Store.Estates.Shared).ToList();
            var used = homes.Select(h => h.Look?.Picture).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                // Only EstateKeeper's own copies, named by an id, and none when there are no homes: then the data may just
                // have been lost, and a backup would want them back.
                var name = Path.GetFileName(file);
                if (used.Contains(name) || homes.Count == 0 || !Guid.TryParseExact(Path.GetFileNameWithoutExtension(name), "N", out _))
                {
                    kept.Add(name);
                }
                else
                {
                    File.Delete(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Plugin.Log.Warning($"Couldn't tidy the pictures of your homes: {ex.GetType().Name} {ex.HResult:X8}");
        }
    }
}
