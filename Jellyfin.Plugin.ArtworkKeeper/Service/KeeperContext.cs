using Jellyfin.Plugin.ArtworkKeeper.Configuration;
using Jellyfin.Plugin.ArtworkKeeper.Keeper;

namespace Jellyfin.Plugin.ArtworkKeeper.Service;

/// <summary>The plugin's settings, injected so services can be tested without a running plugin.</summary>
public interface IKeeperContext
{
    /// <summary>Gets the current configuration.</summary>
    PluginConfiguration Configuration { get; }

    /// <summary>Gets the plugin's data folder (the default store location).</summary>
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

/// <summary>Helpers over the configuration.</summary>
public static class KeeperContextExtensions
{
    /// <summary>Gets the matching and storage options.</summary>
    /// <param name="context">The context.</param>
    /// <returns>The options.</returns>
    public static KeeperOptions Options(this IKeeperContext context)
    {
        var c = context.Configuration;
        return new KeeperOptions(TimeSpan.FromHours(Math.Clamp(c.WindowHours, 1, 24 * 30)), c.SameLibraryOnly, c.AllowCopyFallback);
    }

    /// <summary>Gets where the store lives.</summary>
    /// <param name="context">The context.</param>
    /// <returns>The folder.</returns>
    public static string StorePath(this IKeeperContext context) =>
        string.IsNullOrWhiteSpace(context.Configuration.StorePath)
            ? Path.Combine(context.DataFolderPath, "store")
            : context.Configuration.StorePath.Trim();
}
