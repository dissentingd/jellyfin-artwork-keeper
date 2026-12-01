using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.ArtworkKeeper.Configuration;

/// <summary>Plugin settings.</summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Gets or sets a value indicating whether artwork is restored onto replacement copies.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether episodes are covered as well as movies.</summary>
    public bool IncludeEpisodes { get; set; } = true;

    /// <summary>
    /// Gets or sets how many hours a removed item's artwork is kept, waiting for another copy of it to
    /// be added. The same window applies the other way round: a copy added up to this long before the
    /// old one disappears (both present during one scan) also gets the artwork.
    /// </summary>
    public int WindowHours { get; set; } = 24;

    /// <summary>
    /// Gets or sets a value indicating whether artwork only moves between copies in the same library,
    /// so a 1080p library's artwork never lands on the matching title in a separate 4K library.
    /// </summary>
    public bool SameLibraryOnly { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether artwork is copied when it can't be hard-linked (the
    /// store is on a different drive from Jellyfin's metadata folder). Copies use real disk space:
    /// about as much as the covered items' artwork.
    /// </summary>
    public bool AllowCopyFallback { get; set; } = true;

    /// <summary>
    /// Gets or sets where the artwork store lives. Blank = inside Jellyfin's plugin folder. Put it on
    /// the same drive as Jellyfin's metadata folder so artwork can be hard-linked (no extra space).
    /// </summary>
    public string StorePath { get; set; } = string.Empty;
}
