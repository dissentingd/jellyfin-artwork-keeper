using System.Collections.Concurrent;
using Jellyfin.Plugin.ArtworkKeeper.Keeper;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Net;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ArtworkKeeper.Service;

/// <summary>
/// Watches the library. Keeps each covered item's artwork mirrored; when an item is removed, turns
/// its mirror into a snapshot; when another copy of the same title is added within the window,
/// puts the snapshot's artwork on it. Work is batched (30 s after the last event) so a library
/// scan becomes a few passes, and restores happen after Jellyfin has read the new copy's ids.
/// </summary>
/// <param name="libraryManager">Library manager.</param>
/// <param name="providerManager">Provider manager (saves images the way Jellyfin does).</param>
/// <param name="paths">Server paths.</param>
/// <param name="store">The artwork store.</param>
/// <param name="context">The plugin's settings.</param>
/// <param name="logger">Logger.</param>
public sealed class KeeperService(
    ILibraryManager libraryManager,
    IProviderManager providerManager,
    IServerApplicationPaths paths,
    ArtworkStore store,
    IKeeperContext context,
    ILogger<KeeperService> logger) : IHostedService, IDisposable
{
    private static readonly TimeSpan _delay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _pruneInterval = TimeSpan.FromHours(1);
    private readonly ConcurrentDictionary<Guid, byte> _pending = new();
    private readonly CancellationTokenSource _stopping = new();
    private Timer? _timer;
    private Timer? _pruneTimer;
    private int _running;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        libraryManager.ItemAdded += OnItemAdded;
        libraryManager.ItemUpdated += OnItemUpdated;
        libraryManager.ItemRemoved += OnItemRemoved;
        _timer = new Timer(_ => _ = FlushAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _pruneTimer = new Timer(_ => Prune(), null, _pruneInterval, _pruneInterval);
        logger.LogInformation("Artwork Keeper store: {Path}", store.Root);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        libraryManager.ItemAdded -= OnItemAdded;
        libraryManager.ItemUpdated -= OnItemUpdated;
        libraryManager.ItemRemoved -= OnItemRemoved;
        _stopping.Cancel();
        _timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _pruneTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        store.Flush();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _timer?.Dispose();
        _pruneTimer?.Dispose();
        _stopping.Dispose();
    }

    /// <summary>Processes one item now: restores a removed copy's artwork if it's due one, then mirrors it.</summary>
    /// <param name="id">Item id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The restore that happened, if any.</returns>
    internal async Task<RestoreRecord?> ProcessAsync(Guid id, CancellationToken cancellationToken)
    {
        var item = libraryManager.GetItemById(id);
        if (item is null || JellyfinFacts.KindOf(item, context.Configuration.IncludeEpisodes) is not { } kind)
        {
            return null;
        }

        var facts = JellyfinFacts.From(item, kind, libraryManager, paths.InternalMetadataPath);
        RestoreRecord? restored = null;
        if (store.AddedAt(id) is { } addedAt && facts.Keys.Count > 0)
        {
            store.SetAddedKeys(id, facts.Keys);
            var now = DateTime.UtcNow;
            if (store.FindSnapshot(facts, addedAt, now, context.Options()) is { } snapshot)
            {
                var count = await RestoreAsync(item, snapshot, cancellationToken).ConfigureAwait(false);
                restored = new RestoreRecord(now, facts.Name, snapshot.ItemId, item.Id, count);
                store.Consume(snapshot, restored);
                logger.LogInformation("Artwork Keeper restored {Count} image(s) to {Name} from its removed copy", count, facts.Name);
                facts = JellyfinFacts.From(item, kind, libraryManager, paths.InternalMetadataPath);
            }
        }

        store.SyncMirror(facts, context.Configuration.AllowCopyFallback);
        return restored;
    }

    /// <summary>Handles a removal: snapshots the item's artwork and re-checks recent additions against it.</summary>
    /// <param name="item">The removed item.</param>
    internal void HandleRemoved(BaseItem item)
    {
        if (JellyfinFacts.KindOf(item, context.Configuration.IncludeEpisodes) is not { } kind)
        {
            return;
        }

        var facts = JellyfinFacts.From(item, kind, libraryManager, paths.InternalMetadataPath);
        if (store.Snapshot(facts, DateTime.UtcNow) is { } snapshot)
        {
            logger.LogDebug("Artwork Keeper kept {Count} image(s) of removed {Name}", snapshot.Images.Count, snapshot.Name);

            // A replacement found in the same scan may already be in the library.
            foreach (var id in store.RecentAdditionsFor(snapshot))
            {
                Queue(id);
            }
        }
    }

    /// <summary>
    /// Puts a snapshot's images on an item through Jellyfin's own image saver (so they land where the
    /// library keeps artwork), then drops any extra backdrops Jellyfin had downloaded for it.
    /// </summary>
    private async Task<int> RestoreAsync(BaseItem item, ArtworkManifest snapshot, CancellationToken cancellationToken)
    {
        var count = 0;
        foreach (var (typeName, files) in store.SnapshotFiles(snapshot))
        {
            if (!Enum.TryParse<ImageType>(typeName, out var type))
            {
                continue;
            }

            var multiple = item.AllowsMultipleImages(type);
            var wanted = multiple ? files.Count : Math.Min(files.Count, 1);
            for (var i = 0; i < wanted; i++)
            {
                // Read into memory first: Jellyfin overwrites image files in place, and the saved file
                // must not share its inode with the one being written.
                var bytes = await File.ReadAllBytesAsync(files[i], cancellationToken).ConfigureAwait(false);
                var stream = new MemoryStream(bytes);
                await providerManager.SaveImage(item, stream, MimeTypes.GetMimeType(files[i], "image/jpeg"), type, multiple ? i : null, cancellationToken).ConfigureAwait(false);
                count++;
            }

            if (multiple)
            {
                for (var extra = item.GetImages(type).Count() - 1; extra >= wanted; extra--)
                {
                    // Only drop images Jellyfin fetched into its own folder; never delete files next to the media.
                    if (item.GetImageInfo(type, extra) is { IsLocalFile: true } info && JellyfinFacts.IsInternal(info.Path, paths.InternalMetadataPath))
                    {
                        await item.DeleteImageAsync(type, extra).ConfigureAwait(false);
                    }
                }
            }
        }

        await item.UpdateToRepositoryAsync(ItemUpdateType.ImageUpdate, cancellationToken).ConfigureAwait(false);
        return count;
    }

    private void OnItemAdded(object? sender, ItemChangeEventArgs e)
    {
        if (Covered(e.Item))
        {
            store.MarkAdded(e.Item.Id, DateTime.UtcNow);
            Queue(e.Item.Id);
        }
    }

    private void OnItemUpdated(object? sender, ItemChangeEventArgs e)
    {
        if (Covered(e.Item))
        {
            Queue(e.Item.Id);
        }
    }

    private void OnItemRemoved(object? sender, ItemChangeEventArgs e)
    {
        if (!context.Configuration.Enabled)
        {
            return;
        }

        try
        {
            HandleRemoved(e.Item);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Artwork Keeper couldn't keep the artwork of removed {Name}", e.Item.Name);
        }
    }

    private bool Covered(BaseItem item) =>
        context.Configuration.Enabled && JellyfinFacts.KindOf(item, context.Configuration.IncludeEpisodes) is not null;

    private void Queue(Guid id)
    {
        _pending.TryAdd(id, 0);
        _timer?.Change(_delay, Timeout.InfiniteTimeSpan);
    }

    private void Prune()
    {
        try
        {
            store.Prune(DateTime.UtcNow, context.Options().Window, liveIds: null);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Artwork Keeper prune failed");
        }
    }

    private async Task FlushAsync()
    {
        if (Interlocked.Exchange(ref _running, 1) == 1)
        {
            _timer?.Change(_delay, Timeout.InfiniteTimeSpan);
            return;
        }

        try
        {
            var ids = _pending.Keys.ToList();
            foreach (var id in ids)
            {
                _pending.TryRemove(id, out _);
            }

            foreach (var id in ids)
            {
                try
                {
                    await ProcessAsync(id, _stopping.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Artwork Keeper failed on item {Id}", id);
                }
            }

            store.Flush();
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }
}
