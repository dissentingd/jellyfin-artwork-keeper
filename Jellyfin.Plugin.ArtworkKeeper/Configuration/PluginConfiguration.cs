using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.ArtworkKeeper.Configuration;

/// <summary>Plugin settings.</summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Gets or sets a value indicating whether webhooks are acted on.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the key Radarr/Sonarr must send (<c>?key=</c>) to the webhook URL. Generated on
    /// first start.
    /// </summary>
    public string WebhookKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets path mappings from Radarr/Sonarr's paths to Jellyfin's, one per line as
    /// <c>/movies =&gt; /data/Movies</c>. The longest matching prefix wins.
    /// </summary>
    public string PathMappings { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether NFO and artwork files next to the old media file are
    /// kept too (all of a movie's folder-wide ones, plus any named after the media file), and put back
    /// next to the new file — Radarr and Sonarr delete them with the old file on an upgrade.
    /// </summary>
    public bool KeepSidecars { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the old item's metadata (title, overview, people, tags,
    /// ratings, provider ids, locked fields) goes onto the new item too, so hand edits survive even
    /// where no NFO can be written next to the media.
    /// </summary>
    public bool KeepMetadata { get; set; } = true;

    /// <summary>Gets or sets how many days kept artwork waits for its new copy before it's dropped.</summary>
    public int RetentionDays { get; set; } = 30;

    /// <summary>
    /// Gets or sets a value indicating whether artwork kept without a known new file (only a delete
    /// webhook arrived) goes to a new item in the same folder with the same TMDb/IMDb/TVDb id.
    /// </summary>
    public bool MatchInSameFolder { get; set; } = true;
}
