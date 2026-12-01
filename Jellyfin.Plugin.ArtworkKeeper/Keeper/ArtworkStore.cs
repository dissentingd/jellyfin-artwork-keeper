using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.ArtworkKeeper.Keeper;

/// <summary>
/// The on-disk artwork store. Jellyfin deletes an item's internal metadata folder (where its artwork
/// lives) <em>before</em> it announces the removal, so the artwork has to be kept ahead of time:
/// <list type="bullet">
/// <item><c>mirror/{id}/</c> holds a hard link to each image of every covered item. A hard link
/// shares the original's disk space, so this costs (almost) nothing until Jellyfin deletes the
/// original — then the link keeps the file alive.</item>
/// <item>When the item is removed its mirror is moved to <c>snapshots/{id}/</c> and waits there
/// for another copy of the same title to be added, or for the window to expire.</item>
/// </list>
/// All methods are thread-safe.
/// </summary>
public sealed class ArtworkStore
{
    private const string ManifestFile = "manifest.json";
    private const int MaxRestoreRecords = 50;

    private static readonly JsonSerializerOptions _json = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Lock _gate = new();
    private readonly string _mirrorRoot;
    private readonly string _snapshotRoot;
    private readonly string _statePath;
    private readonly Dictionary<Guid, ArtworkManifest> _snapshots = [];
    private StoreState _state = new();

    /// <summary>Initializes a new instance of the <see cref="ArtworkStore"/> class and loads it.</summary>
    /// <param name="root">The store's folder.</param>
    public ArtworkStore(string root)
    {
        Root = root;
        _mirrorRoot = Path.Combine(root, "mirror");
        _snapshotRoot = Path.Combine(root, "snapshots");
        _statePath = Path.Combine(root, "state.json");
        Directory.CreateDirectory(_mirrorRoot);
        Directory.CreateDirectory(_snapshotRoot);
        Load();
    }

    /// <summary>Gets the store's folder.</summary>
    public string Root { get; }

    /// <summary>
    /// Brings an item's mirror in line with its current images: links new or changed ones, drops ones
    /// it no longer has. Artwork next to the media is only linked when that's possible (it outlives
    /// the item anyway, and copying a whole library's posters off a NAS isn't worth it).
    /// </summary>
    /// <param name="facts">The item.</param>
    /// <param name="allowCopy">Copy internal artwork when it can't be hard-linked.</param>
    /// <returns>What was stored.</returns>
    public MirrorCounts SyncMirror(ItemFacts facts, bool allowCopy)
    {
        lock (_gate)
        {
            var dir = MirrorDir(facts.Id);
            var existing = ReadManifest(dir);
            var images = new List<StoredImage>();
            int linked = 0, copied = 0, unstored = 0;

            foreach (var image in facts.Images)
            {
                if (!File.Exists(image.Path))
                {
                    continue;
                }

                Directory.CreateDirectory(dir);
                var file = FileName(image);
                var destination = Path.Combine(dir, file);
                var modified = File.GetLastWriteTimeUtc(image.Path);
                var previous = existing?.Images.FirstOrDefault(i => i.File == file);
                StoreMode mode;
                if (previous is not null && previous.SourcePath == image.Path && previous.SourceModified == modified && File.Exists(destination))
                {
                    mode = previous.Mode;
                }
                else
                {
                    mode = Store(image.Path, destination, image.Internal && allowCopy);
                }

                switch (mode)
                {
                    case StoreMode.Linked: linked++; break;
                    case StoreMode.Copied: copied++; break;
                    default:
                        if (image.Internal)
                        {
                            unstored++;
                        }

                        continue;
                }

                images.Add(new StoredImage { Type = image.Type, Index = image.Index, File = file, SourcePath = image.Path, SourceModified = modified, Mode = mode });
            }

            if (images.Count == 0)
            {
                DeleteDir(dir);
                return new MirrorCounts(0, 0, unstored);
            }

            foreach (var stale in Directory.EnumerateFiles(dir).Where(f => Path.GetFileName(f) != ManifestFile && images.All(i => i.File != Path.GetFileName(f))))
            {
                File.Delete(stale);
            }

            WriteManifest(dir, new ArtworkManifest
            {
                ItemId = facts.Id,
                Kind = facts.Kind,
                Name = facts.Name,
                Keys = facts.Keys.Count > 0 ? [.. facts.Keys] : existing?.Keys ?? [],
                LibraryId = facts.LibraryId ?? existing?.LibraryId,
                Images = images,
            });
            return new MirrorCounts(linked, copied, unstored);
        }
    }

    /// <summary>
    /// Turns a removed item's mirror into a snapshot, adding any of its images still on disk that
    /// weren't mirrored (artwork next to the media). Keys and library come from the mirror when the
    /// item no longer knows them (an episode whose series was removed with it).
    /// </summary>
    /// <param name="removed">The removed item, as Jellyfin last had it.</param>
    /// <param name="now">Removal time.</param>
    /// <returns>The snapshot, or null when there was nothing to keep or no way to match it.</returns>
    public ArtworkManifest? Snapshot(ItemFacts removed, DateTime now)
    {
        lock (_gate)
        {
            var mirror = MirrorDir(removed.Id);
            var snapshot = SnapshotDir(removed.Id);
            var manifest = ReadManifest(mirror) ?? new ArtworkManifest { ItemId = removed.Id, Kind = removed.Kind };
            if (manifest.Keys.Count == 0)
            {
                manifest.Keys = [.. removed.Keys];
            }

            manifest.LibraryId ??= removed.LibraryId;
            if (string.IsNullOrEmpty(manifest.Name))
            {
                manifest.Name = removed.Name;
            }

            DeleteDir(snapshot);
            if (Directory.Exists(mirror))
            {
                Directory.Move(mirror, snapshot);
            }
            else
            {
                Directory.CreateDirectory(snapshot);
            }

            manifest.Images = [.. manifest.Images.Where(i => File.Exists(Path.Combine(snapshot, i.File)))];

            // A link whose original still exists (artwork next to the media) shares its file, and
            // Jellyfin rewrites images in place — so the new copy's artwork could overwrite the one
            // kept here. Give those their own file.
            foreach (var image in manifest.Images.Where(i => i.Mode == StoreMode.Linked && File.Exists(i.SourcePath)))
            {
                var path = Path.Combine(snapshot, image.File);
                File.Copy(path, path + ".tmp", overwrite: true);
                File.Move(path + ".tmp", path, overwrite: true);
                image.Mode = StoreMode.Copied;
            }

            foreach (var image in removed.Images.Where(r => !manifest.Images.Any(i => i.Type == r.Type && i.Index == r.Index)))
            {
                var file = FileName(image);
                var mode = Store(image.Path, Path.Combine(snapshot, file), allowCopy: true);
                if (mode != StoreMode.None)
                {
                    manifest.Images.Add(new StoredImage { Type = image.Type, Index = image.Index, File = file, SourcePath = image.Path, Mode = mode });
                }
            }

            _snapshots.Remove(removed.Id);
            if (manifest.Images.Count == 0 || manifest.Keys.Count == 0)
            {
                DeleteDir(snapshot);
                return null;
            }

            manifest.RemovedAt = now;
            WriteManifest(snapshot, manifest);
            _snapshots[removed.Id] = manifest;
            return manifest;
        }
    }

    /// <summary>
    /// Finds the removed copy whose artwork <paramref name="target"/> should get: same kind, matching
    /// keys, removed within the window of both now and the target's addition, and (optionally) in the
    /// same library. The most recently removed wins.
    /// </summary>
    /// <param name="target">The newly added item.</param>
    /// <param name="addedAt">When it was added.</param>
    /// <param name="now">Current time.</param>
    /// <param name="options">Options.</param>
    /// <returns>The snapshot, or null.</returns>
    public ArtworkManifest? FindSnapshot(ItemFacts target, DateTime addedAt, DateTime now, KeeperOptions options)
    {
        if (target.Keys.Count == 0)
        {
            return null;
        }

        lock (_gate)
        {
            return _snapshots.Values
                .Where(s => s.ItemId != target.Id
                    && s.Kind == target.Kind
                    && s.RemovedAt is { } removedAt
                    && now - removedAt <= options.Window
                    && (addedAt - removedAt).Duration() <= options.Window
                    && !(options.SameLibraryOnly && s.LibraryId is { } a && target.LibraryId is { } b && a != b)
                    && MatchKey.Matches(s.Keys, target.Keys))
                .OrderByDescending(s => s.RemovedAt)
                .FirstOrDefault();
        }
    }

    /// <summary>Gets the full paths of a snapshot's images, by type, in index order.</summary>
    /// <param name="snapshot">The snapshot.</param>
    /// <returns>Type → file paths.</returns>
    public IReadOnlyList<(string Type, IReadOnlyList<string> Paths)> SnapshotFiles(ArtworkManifest snapshot)
    {
        var dir = SnapshotDir(snapshot.ItemId);
        return [.. snapshot.Images
            .GroupBy(i => i.Type)
            .Select(g => (g.Key, (IReadOnlyList<string>)[.. g.OrderBy(i => i.Index).Select(i => Path.Combine(dir, i.File))]))];
    }

    /// <summary>Deletes a snapshot whose artwork has been restored, and records the restore.</summary>
    /// <param name="snapshot">The snapshot.</param>
    /// <param name="record">What happened.</param>
    public void Consume(ArtworkManifest snapshot, RestoreRecord record)
    {
        lock (_gate)
        {
            _snapshots.Remove(snapshot.ItemId);
            DeleteDir(SnapshotDir(snapshot.ItemId));
            _state.Restores.Insert(0, record);
            if (_state.Restores.Count > MaxRestoreRecords)
            {
                _state.Restores.RemoveRange(MaxRestoreRecords, _state.Restores.Count - MaxRestoreRecords);
            }

            SaveState();
        }
    }

    /// <summary>Records that Jellyfin added an item.</summary>
    /// <param name="id">Item id.</param>
    /// <param name="now">When.</param>
    public void MarkAdded(Guid id, DateTime now)
    {
        lock (_gate)
        {
            _state.RecentAdditions.TryAdd(id, new RecentAddition { AddedAt = now });
        }
    }

    /// <summary>Gets when an item was added, if it's a recent addition.</summary>
    /// <param name="id">Item id.</param>
    /// <returns>The addition time, or null.</returns>
    public DateTime? AddedAt(Guid id)
    {
        lock (_gate)
        {
            return _state.RecentAdditions.TryGetValue(id, out var a) ? a.AddedAt : null;
        }
    }

    /// <summary>Remembers a recent addition's keys, so a later removal can find it without asking Jellyfin.</summary>
    /// <param name="id">Item id.</param>
    /// <param name="keys">Its keys.</param>
    public void SetAddedKeys(Guid id, IReadOnlyList<MatchKey> keys)
    {
        lock (_gate)
        {
            if (_state.RecentAdditions.TryGetValue(id, out var a))
            {
                a.Keys = [.. keys];
            }
        }
    }

    /// <summary>Recent additions that could be another copy of a snapshot's title (or whose keys aren't known yet).</summary>
    /// <param name="snapshot">The snapshot.</param>
    /// <returns>Item ids.</returns>
    public IReadOnlyList<Guid> RecentAdditionsFor(ArtworkManifest snapshot)
    {
        lock (_gate)
        {
            return [.. _state.RecentAdditions
                .Where(kv => kv.Key != snapshot.ItemId && (kv.Value.Keys is null || MatchKey.Matches(kv.Value.Keys, snapshot.Keys)))
                .Select(kv => kv.Key)];
        }
    }

    /// <summary>Records the result of a full mirror pass.</summary>
    /// <param name="summary">The summary.</param>
    public void SetLastSync(SyncSummary summary)
    {
        lock (_gate)
        {
            _state.LastSync = summary;
            SaveState();
        }
    }

    /// <summary>
    /// Deletes expired snapshots and recent additions, and — when the full list of live items is
    /// given — mirrors of items that no longer exist (removed while the plugin wasn't running).
    /// </summary>
    /// <param name="now">Current time.</param>
    /// <param name="window">The window.</param>
    /// <param name="liveIds">Ids of every covered item, or null to leave mirrors alone.</param>
    /// <returns>Snapshots and mirrors deleted.</returns>
    public (int Snapshots, int Mirrors) Prune(DateTime now, TimeSpan window, IReadOnlySet<Guid>? liveIds)
    {
        lock (_gate)
        {
            var expired = _snapshots.Values.Where(s => s.RemovedAt is not { } r || now - r > window).Select(s => s.ItemId).ToList();
            foreach (var id in expired)
            {
                _snapshots.Remove(id);
                DeleteDir(SnapshotDir(id));
            }

            foreach (var id in _state.RecentAdditions.Where(kv => now - kv.Value.AddedAt > window).Select(kv => kv.Key).ToList())
            {
                _state.RecentAdditions.Remove(id);
            }

            var orphans = 0;
            if (liveIds is not null)
            {
                foreach (var dir in Directory.EnumerateDirectories(_mirrorRoot).ToList())
                {
                    if (!Guid.TryParse(Path.GetFileName(dir), out var id) || !liveIds.Contains(id))
                    {
                        DeleteDir(dir);
                        orphans++;
                    }
                }
            }

            SaveState();
            return (expired.Count, orphans);
        }
    }

    /// <summary>Persists recent additions and restore history.</summary>
    public void Flush()
    {
        lock (_gate)
        {
            SaveState();
        }
    }

    /// <summary>Gets the snapshots waiting for a replacement, newest first.</summary>
    /// <returns>The snapshots.</returns>
    public IReadOnlyList<ArtworkManifest> Snapshots()
    {
        lock (_gate)
        {
            return [.. _snapshots.Values.OrderByDescending(s => s.RemovedAt)];
        }
    }

    /// <summary>Gets the latest restores, newest first.</summary>
    /// <returns>The restores.</returns>
    public IReadOnlyList<RestoreRecord> Restores()
    {
        lock (_gate)
        {
            return [.. _state.Restores];
        }
    }

    /// <summary>Gets the last full mirror pass.</summary>
    /// <returns>The summary, or null if none has run.</returns>
    public SyncSummary? LastSync()
    {
        lock (_gate)
        {
            return _state.LastSync;
        }
    }

    /// <summary>Gets how many items have a mirror.</summary>
    /// <returns>The count.</returns>
    public int MirrorCount() => Directory.EnumerateDirectories(_mirrorRoot).Count();

    internal static string FileName(ImageRef image) =>
        FormattableString.Invariant($"{image.Type}_{image.Index}{Path.GetExtension(image.Path).ToLowerInvariant()}");

    private static StoreMode Store(string source, string destination, bool allowCopy)
    {
        try
        {
            return FileLinker.Store(source, destination, allowCopy);
        }
        catch (IOException)
        {
            return StoreMode.None;
        }
        catch (UnauthorizedAccessException)
        {
            return StoreMode.None;
        }
    }

    private static ArtworkManifest? ReadManifest(string dir)
    {
        var path = Path.Combine(dir, ManifestFile);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ArtworkManifest>(File.ReadAllText(path), _json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void WriteManifest(string dir, ArtworkManifest manifest) =>
        WriteAtomic(Path.Combine(dir, ManifestFile), JsonSerializer.Serialize(manifest, _json));

    private static void WriteAtomic(string path, string content)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, content);
        File.Move(temp, path, overwrite: true);
    }

    private static void DeleteDir(string dir)
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private string MirrorDir(Guid id) => Path.Combine(_mirrorRoot, id.ToString("N"));

    private string SnapshotDir(Guid id) => Path.Combine(_snapshotRoot, id.ToString("N"));

    private void Load()
    {
        foreach (var dir in Directory.EnumerateDirectories(_snapshotRoot))
        {
            if (ReadManifest(dir) is { } m && Guid.TryParse(Path.GetFileName(dir), out var id) && m.ItemId == id)
            {
                _snapshots[id] = m;
            }
            else
            {
                DeleteDir(dir);
            }
        }

        if (File.Exists(_statePath))
        {
            try
            {
                _state = JsonSerializer.Deserialize<StoreState>(File.ReadAllText(_statePath), _json) ?? new();
            }
            catch (JsonException)
            {
                _state = new();
            }
        }
    }

    private void SaveState() => WriteAtomic(_statePath, JsonSerializer.Serialize(_state, _json));
}
