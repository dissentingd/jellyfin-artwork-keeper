using Jellyfin.Data.Enums;
using Jellyfin.Plugin.ArtworkKeeper.Keeper;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ArtworkKeeper.Service;

/// <summary>
/// Mirrors the artwork of every covered item (the library events keep it current afterwards), and
/// clears out mirrors of items that no longer exist and expired snapshots. Runs at startup and daily.
/// </summary>
/// <param name="libraryManager">Library manager.</param>
/// <param name="paths">Server paths.</param>
/// <param name="store">The artwork store.</param>
/// <param name="context">The plugin's settings.</param>
/// <param name="logger">Logger.</param>
public sealed class MirrorTask(
    ILibraryManager libraryManager,
    IServerApplicationPaths paths,
    ArtworkStore store,
    IKeeperContext context,
    ILogger<MirrorTask> logger) : IScheduledTask
{
    /// <inheritdoc />
    public string Name => "Mirror artwork";

    /// <inheritdoc />
    public string Key => "ArtworkKeeperMirror";

    /// <inheritdoc />
    public string Description => "Keeps a copy (hard link) of every movie's and episode's artwork so it can be put back if the file is replaced by another copy.";

    /// <inheritdoc />
    public string Category => "Artwork Keeper";

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var config = context.Configuration;
        if (!config.Enabled)
        {
            return Task.CompletedTask;
        }

        BaseItemKind[] kinds = config.IncludeEpisodes ? [BaseItemKind.Movie, BaseItemKind.Episode] : [BaseItemKind.Movie];
        var items = libraryManager.GetItemList(new InternalItemsQuery { IncludeItemTypes = kinds, IsVirtualItem = false, Recursive = true });
        var live = new HashSet<Guid>();
        int mirrored = 0, linked = 0, copied = 0, unstored = 0;
        for (var i = 0; i < items.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = items[i];
            if (JellyfinFacts.KindOf(item, config.IncludeEpisodes) is { } kind)
            {
                live.Add(item.Id);
                try
                {
                    var counts = store.SyncMirror(JellyfinFacts.From(item, kind, libraryManager, paths.InternalMetadataPath), config.AllowCopyFallback);
                    mirrored += counts.Linked + counts.Copied > 0 ? 1 : 0;
                    linked += counts.Linked;
                    copied += counts.Copied;
                    unstored += counts.Unstored;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning(ex, "Artwork Keeper couldn't mirror {Name}", item.Name);
                }
            }

            if (i % 200 == 0)
            {
                progress.Report(100.0 * i / Math.Max(items.Count, 1));
            }
        }

        var (snapshots, mirrors) = store.Prune(DateTime.UtcNow, context.Options().Window, live);
        store.SetLastSync(new SyncSummary(DateTime.UtcNow, mirrored, linked, copied, unstored));
        logger.LogInformation(
            "Artwork Keeper mirrored {Items} item(s): {Linked} linked, {Copied} copied, {Unstored} not stored; pruned {Snapshots} expired snapshot(s), {Mirrors} stale mirror(s)",
            mirrored,
            linked,
            copied,
            unstored,
            snapshots,
            mirrors);
        if (copied > 0 && linked == 0)
        {
            logger.LogWarning("Artwork Keeper can't hard-link into {Path} (different drive from Jellyfin's metadata?) so artwork is being copied. Set the store path to a folder on the metadata drive to save the space", store.Root);
        }

        progress.Report(100);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
    [
        new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger },
        new TaskTriggerInfo { Type = TaskTriggerInfoType.IntervalTrigger, IntervalTicks = TimeSpan.FromHours(24).Ticks },
    ];
}
