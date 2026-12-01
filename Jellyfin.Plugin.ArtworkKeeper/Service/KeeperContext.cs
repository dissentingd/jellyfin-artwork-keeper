using Jellyfin.Plugin.ArtworkKeeper.Configuration;

namespace Jellyfin.Plugin.ArtworkKeeper.Service;

/// <summary>The plugin's settings, injected so services can be tested without a running plugin.</summary>
public interface IKeeperContext
{
    /// <summary>Gets the current configuration.</summary>
    PluginConfiguration Configuration { get; }

    /// <summary>Gets the plugin's data folder.</summary>
    string DataFolderPath { get; }
}

/// <summary>The running plugin's context.</summary>
public sealed class KeeperContext : IKeeperContext
{
    /// <inheritdoc />
    public PluginConfiguration Configuration => Plugin.Instance!.Configuration;

    /// <inheritdoc />
    public string DataFolderPath => Plugin.Instance!.DataFolderPath;
}
