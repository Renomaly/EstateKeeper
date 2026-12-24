using System.Text.Json.Serialization;

namespace EstateKeeper.Core.Look;

/// <summary>
/// How one home's page looks, where the player chose something else for it than in Settings (approved with the Homes
/// proposal, 2026-12-23: "any home can have its own from the picture button"). What is null follows Settings. A change
/// makes a new one (<see cref="For"/>), so an Undo can put the old one back.
/// </summary>
public sealed class HomeLook
{
    /// <summary>Gets or sets how much of the window goes to the picture.</summary>
    public DisplayOption? Display { get; set; }

    /// <summary>Gets or sets the light on its district's landscape.</summary>
    public PictureLight? Light { get; set; }

    /// <summary>Gets or sets whether the player's own picture takes the landscape's place.</summary>
    public bool? OwnPicture { get; set; }

    /// <summary>Gets or sets the file name of the player's own picture of it, kept by EstateKeeper, or null when there's none.</summary>
    public string? Picture { get; set; }

    /// <summary>Gets or sets the file name of the screenshot that picture was made from, to show which one is chosen.</summary>
    public string? PictureFrom { get; set; }

    /// <summary>Gets or sets whether its name stands on the picture.</summary>
    public bool? ShowName { get; set; }

    /// <summary>Gets or sets whether its address does.</summary>
    public bool? ShowAddress { get; set; }

    /// <summary>Gets a value indicating whether nothing is chosen, so that there's nothing to keep.</summary>
    [JsonIgnore]
    public bool IsEmpty => this is { Display: null, Light: null, OwnPicture: null, Picture: null, ShowName: null, ShowAddress: null };

    /// <summary>
    /// Gets what to keep for a home. A choice that is the same as in Settings isn't kept, so the home goes on following it.
    /// </summary>
    /// <param name="own">What it has now, or null. Its picture stays.</param>
    /// <param name="settings">How a home without choices of its own looks.</param>
    /// <param name="chosen">How this one is to look.</param>
    /// <returns>Its choices, or null when there's nothing to keep.</returns>
    public static HomeLook? For(HomeLook? own, PageLook settings, PageLook chosen)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(chosen);
        var look = new HomeLook
        {
            Display = chosen.Display == settings.Display ? null : chosen.Display,
            Light = chosen.Light == settings.Light ? null : chosen.Light,
            OwnPicture = chosen.OwnPicture == settings.OwnPicture ? null : chosen.OwnPicture,
            Picture = own?.Picture,
            PictureFrom = own?.PictureFrom,
            ShowName = chosen.ShowName == settings.ShowName ? null : chosen.ShowName,
            ShowAddress = chosen.ShowAddress == settings.ShowAddress ? null : chosen.ShowAddress,
        };
        return look.IsEmpty ? null : look;
    }

    /// <summary>Gets what to keep for a home that has a new picture, which it shows from now on.</summary>
    /// <param name="own">What it has now, or null.</param>
    /// <param name="settings">How a home without choices of its own looks.</param>
    /// <param name="picture">The picture's file name, as EstateKeeper keeps it.</param>
    /// <param name="from">The file name of the screenshot it was made from.</param>
    /// <returns>Its choices.</returns>
    public static HomeLook WithPicture(HomeLook? own, PageLook settings, string picture, string from)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var look = For(own, settings, settings.For(own) with { OwnPicture = true }) ?? new HomeLook();
        (look.Picture, look.PictureFrom) = (picture, from);
        return look;
    }
}

/// <summary>How a page looks, with every choice made.</summary>
/// <param name="Display">How much of the window goes to the picture.</param>
/// <param name="Light">The light on a home's landscape.</param>
/// <param name="OwnPicture">Whether the player's own picture takes the landscape's place where a home has one.</param>
/// <param name="ShowName">Whether a home's name stands on the picture.</param>
/// <param name="ShowAddress">Whether its address does.</param>
/// <param name="Picture">The file name of the home's own picture, or null when it has none.</param>
public sealed record PageLook(DisplayOption Display, PictureLight Light, bool OwnPicture, bool ShowName, bool ShowAddress, string? Picture = null)
{
    /// <summary>Gets the picture to show in place of the landscape, or null for the landscape.</summary>
    public string? Shown => OwnPicture && Picture is { Length: > 0 } ? Picture : null;

    /// <summary>Gets the look of one home: its own choices, and these for the rest.</summary>
    /// <param name="own">The home's own choices, or null when it has none.</param>
    /// <returns>The look.</returns>
    public PageLook For(HomeLook? own) => own is null ? this : new PageLook(
        own.Display ?? Display,
        own.Light ?? Light,
        own.OwnPicture ?? OwnPicture,
        own.ShowName ?? ShowName,
        own.ShowAddress ?? ShowAddress,
        own.Picture);
}
