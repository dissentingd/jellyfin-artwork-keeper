using Jellyfin.Plugin.ArtworkKeeper.Keeper;
using Jellyfin.Plugin.ArtworkKeeper.Service;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.ArtworkKeeper;

/// <summary>Registers the plugin's services.</summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<IKeeperContext, KeeperContext>();
        serviceCollection.AddSingleton(sp => new KeptArtworkStore(Path.Combine(sp.GetRequiredService<IKeeperContext>().DataFolderPath, "kept")));
        serviceCollection.AddSingleton<KeeperService>();
        serviceCollection.AddHostedService(sp => sp.GetRequiredService<KeeperService>());
    }
}
