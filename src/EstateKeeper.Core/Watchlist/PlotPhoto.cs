namespace EstateKeeper.Core.Watchlist;

/// <summary>A screenshot the player attached to a watched plot. EstateKeeper keeps its own copy of the file.</summary>
public sealed class PlotPhoto
{
    /// <summary>Gets or sets the photo's id, which is also its file name in EstateKeeper's photos folder.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the file's extension, such as ".png".</summary>
    public string Extension { get; set; } = ".png";

    /// <summary>Gets or sets the player's caption, or an empty string.</summary>
    public string Caption { get; set; } = string.Empty;

    /// <summary>Gets or sets when the screenshot was taken.</summary>
    public DateTimeOffset TakenAt { get; set; }

    /// <summary>Gets the photo's file name in EstateKeeper's photos folder.</summary>
    public string FileName => Id.ToString("N") + Extension;
}
