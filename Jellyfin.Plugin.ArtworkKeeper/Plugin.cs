using Jellyfin.Plugin.ArtworkKeeper.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.ArtworkKeeper;

/// <summary>
/// Keeps a movie's or episode's artwork when its file is replaced by another copy (an upgrade or a
/// downgrade), which Jellyfin otherwise treats as a brand-new item with brand-new artwork.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>Initializes a new instance of the <see cref="Plugin"/> class.</summary>
    /// <param name="applicationPaths">Application paths.</param>
    /// <param name="xmlSerializer">XML serializer.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <summary>Gets the running instance.</summary>
    public static Plugin? Instance { get; private set; }

    /// <inheritdoc />
    public override string Name => "Artwork Keeper";

    /// <inheritdoc />
    public override Guid Id => Guid.Parse("6aef5d64-88ff-475c-89c8-fadeeaebe9cd");

    /// <inheritdoc />
    public override string Description => "Keeps a movie's or episode's artwork when its file is upgraded or downgraded to another copy.";

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages() =>
    [
        new PluginPageInfo
        {
            Name = Name,
            EmbeddedResourcePath = $"{GetType().Namespace}.Configuration.configPage.html",
        },
    ];
}
