using System.Collections.Concurrent;
using Jellyfin.Plugin.ArtworkKeeper.Keeper;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Net;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ArtworkKeeper.Service;

/// <summary>What a webhook did, returned to the caller (shows up in Radarr/Sonarr's logs).</summary>
/// <param name="Event">Event type.</param>
/// <param name="Kept">Items whose artwork was kept (or already was).</param>
/// <param name="Bound">Kept artwork now waiting for a known new file.</param>
/// <param name="NotFound">Old files with no Jellyfin item (wrong path mapping, or already scanned away).</param>
/// <param name="FilesPlaced">Kept NFO/artwork files put back next to new files.</param>
public sealed record WebhookResult(string Event, int Kept, int Bound, IReadOnlyList<string> NotFound, int FilesPlaced = 0);

/// <summary>
/// Keeps a replaced item's artwork when Radarr/Sonarr says its file is being replaced or renamed —
/// before Jellyfin's next scan removes the item — and puts it on the new copy when that appears.
/// New items are processed 30 s after their last event, so Jellyfin has finished creating them.
/// </summary>
/// <param name="libraryManager">Library manager.</param>
/// <param name="providerManager">Provider manager (saves images the way Jellyfin does).</param>
/// <param name="paths">Server paths.</param>
/// <param name="store">Kept artwork.</param>
/// <param name="context">The plugin's settings.</param>
/// <param name="logger">Logger.</param>
public sealed class KeeperService(
    ILibraryManager libraryManager,
    IProviderManager providerManager,
    IServerApplicationPaths paths,
    KeptArtworkStore store,
    IKeeperContext context,
    ILogger<KeeperService> logger) : IHostedService, IDisposable
{
    private static readonly TimeSpan _delay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _housekeepingInterval = TimeSpan.FromHours(1);
    private readonly ConcurrentDictionary<Guid, byte> _pending = new();
    private readonly CancellationTokenSource _stopping = new();
    private Timer? _timer;
    private Timer? _housekeeping;
    private int _running;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        libraryManager.ItemAdded += OnItemChanged;
        libraryManager.ItemUpdated += OnItemChanged;
        _timer = new Timer(_ => _ = FlushAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        // First run a few minutes after startup: anything whose new copy arrived while Jellyfin was
        // down (or before a restart cut a restore short) is restored then.
        _housekeeping = new Timer(_ => Housekeeping(), null, TimeSpan.FromMinutes(3), _housekeepingInterval);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        libraryManager.ItemAdded -= OnItemChanged;
        libraryManager.ItemUpdated -= OnItemChanged;
        _stopping.Cancel();
        _timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _housekeeping?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _timer?.Dispose();
        _housekeeping?.Dispose();
        _stopping.Dispose();
    }

    /// <summary>
    /// Acts on a webhook: keeps the artwork of each old file's Jellyfin item, and records where
    /// each old file went. Runs before the response is sent, so the artwork is safe by the time
    /// Radarr/Sonarr carries on.
    /// </summary>
    /// <param name="arrEvent">The parsed webhook.</param>
    /// <returns>What happened.</returns>
    public WebhookResult HandleWebhook(ArrEvent arrEvent)
    {
        var mapper = new PathMapper(context.Configuration.PathMappings);
        var now = DateTime.UtcNow;
        var trigger = $"{arrEvent.Source} {arrEvent.EventType}";
        int kept = 0, bound = 0, placed = 0;
        var notFound = new List<string>();

        foreach (var oldPath in arrEvent.Keep.Select(mapper.Map).Distinct())
        {
            // Usually kept already by the delete webhook; the old item may be gone by now.
            if (store.IsKept(oldPath))
            {
                kept++;
                continue;
            }

            var item = libraryManager.FindByPath(oldPath, false);
            if (item is null || JellyfinFacts.KindOf(item, includeEpisodes: true) is not { } kind)
            {
                notFound.Add(oldPath);
                continue;
            }

            // Folder-wide files (poster.jpg, movie.nfo) only for a movie in its own folder; files named
            // after the media file for anything.
            IReadOnlyList<SidecarRef> sidecars = context.Configuration.KeepSidecars
                ? Sidecars.Find(oldPath, includeFolderFiles: item is Movie && !item.IsInMixedFolder)
                : [];
            if (store.Keep(JellyfinFacts.From(item, kind, libraryManager, paths.InternalMetadataPath), oldPath, now, trigger, sidecars) is { } entry)
            {
                kept++;
                logger.LogInformation(
                    "Artwork Keeper kept {Count} image(s) and {Files} NFO/artwork file(s) of {Name} ({Trigger})",
                    entry.Images.Count,
                    entry.Sidecars.Count,
                    entry.Name,
                    trigger);
            }
        }

        foreach (var (from, to) in arrEvent.Moves.Select(m => (mapper.Map(m.From), mapper.Map(m.To))))
        {
            if (store.Bind(from, to) is { } entry)
            {
                bound++;

                // Put the NFO and artwork files back now, before Jellyfin scans the new file, so it
                // reads them as the new item's own (metadata edits included) instead of fetching new.
                var files = store.PlaceSidecars(entry, to);
                placed += files;
                if (files > 0)
                {
                    logger.LogInformation("Artwork Keeper put {Files} NFO/artwork file(s) of {Name} next to {Path}", files, entry.Name, to);
                }

                // The new copy may already be in the library (scanned before this webhook arrived).
                if (libraryManager.FindByPath(to, false) is { } newItem)
                {
                    Queue(newItem.Id);
                }
            }
        }

        if (notFound.Count > 0)
        {
            logger.LogWarning(
                "Artwork Keeper: no Jellyfin item at {Paths} ({Trigger}). Check the path mappings, and that Jellyfin hadn't already scanned the change",
                string.Join(", ", notFound),
                trigger);
        }

        return new WebhookResult(arrEvent.EventType, kept, bound, notFound, placed);
    }

    /// <summary>Restores kept artwork onto an item if some is meant for it.</summary>
    /// <param name="id">Item id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The restore that happened, if any.</returns>
    internal async Task<RestoreRecord?> ProcessAsync(Guid id, CancellationToken cancellationToken)
    {
        var item = libraryManager.GetItemById(id);
        if (item?.Path is not { } path || JellyfinFacts.KindOf(item, includeEpisodes: true) is not { } kind)
        {
            return null;
        }

        var facts = JellyfinFacts.From(item, kind, libraryManager, paths.InternalMetadataPath);
        if (store.FindFor(facts, path, context.Configuration.MatchInSameFolder) is not { } entry)
        {
            return null;
        }

        // The new item is often restored before Jellyfin has read its metadata (no title or episode
        // numbers yet), so name it after the kept item.
        // Files still missing (no move webhook came, or something deleted them after the webhook) go
        // back first; files already there are left alone.
        var files = store.PlaceSidecars(entry, path);
        var count = await RestoreAsync(item, entry, cancellationToken).ConfigureAwait(false);
        var record = new RestoreRecord(DateTime.UtcNow, entry.Name, path, count, files);
        store.Consume(entry, record);
        logger.LogInformation("Artwork Keeper restored {Count} image(s) and put back {Files} file(s) to {Name} ({Path}) from its replaced copy", count, files, entry.Name, path);
        return record;
    }

    /// <summary>
    /// Puts kept images on an item through Jellyfin's own image saver (so they land where the
    /// library keeps artwork), skipping ones it already has, then drops any extra backdrops
    /// Jellyfin downloaded for it.
    /// </summary>
    private async Task<int> RestoreAsync(BaseItem item, KeptArtwork entry, CancellationToken cancellationToken)
    {
        var count = 0;
        foreach (var (typeName, files) in store.Files(entry))
        {
            if (!Enum.TryParse<ImageType>(typeName, out var type))
            {
                continue;
            }

            var multiple = item.AllowsMultipleImages(type);
            var wanted = multiple ? files.Count : Math.Min(files.Count, 1);
            for (var i = 0; i < wanted; i++)
            {
                var bytes = await File.ReadAllBytesAsync(files[i], cancellationToken).ConfigureAwait(false);
                count++;

                // Artwork next to the media (folder.jpg, backdrop.jpg) usually survives the swap and
                // is already the new item's; don't rewrite an identical file.
                if (item.GetImageInfo(type, i) is { IsLocalFile: true } current && SameContent(current.Path, bytes))
                {
                    continue;
                }

                await providerManager.SaveImage(item, new MemoryStream(bytes), MimeTypes.GetMimeType(files[i], "image/jpeg"), type, multiple ? i : null, cancellationToken).ConfigureAwait(false);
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

    private static bool SameContent(string path, byte[] bytes)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists && info.Length == bytes.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void OnItemChanged(object? sender, ItemChangeEventArgs e)
    {
        if (context.Configuration.Enabled
            && e.Item.Path is { } path
            && JellyfinFacts.KindOf(e.Item, includeEpisodes: true) is not null
            && (store.IsAwaited(path) || (context.Configuration.MatchInSameFolder && store.HasUnboundInFolder(path))))
        {
            Queue(e.Item.Id);
        }
    }

    private void Queue(Guid id)
    {
        _pending.TryAdd(id, 0);
        _timer?.Change(_delay, Timeout.InfiniteTimeSpan);
    }

    private void Housekeeping()
    {
        try
        {
            var pruned = store.Prune(DateTime.UtcNow, TimeSpan.FromDays(Math.Max(1, context.Configuration.RetentionDays)));
            if (pruned > 0)
            {
                logger.LogInformation("Artwork Keeper dropped {Count} kept item(s) whose new copy never appeared", pruned);
            }

            foreach (var entry in store.Entries())
            {
                if (entry.NewPath is { } newPath && libraryManager.FindByPath(newPath, false) is { } item)
                {
                    Queue(item.Id);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Artwork Keeper housekeeping failed");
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
                    logger.LogError(ex, "Artwork Keeper failed to restore artwork on item {Id}", id);
                }
            }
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
