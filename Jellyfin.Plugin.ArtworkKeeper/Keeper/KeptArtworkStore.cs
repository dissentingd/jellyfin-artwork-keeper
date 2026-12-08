using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.ArtworkKeeper.Keeper;

/// <summary>One kept image file.</summary>
public sealed class KeptImage
{
    /// <summary>Gets or sets the image type name (Jellyfin's <c>ImageType</c>).</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>Gets or sets the position among images of that type.</summary>
    public int Index { get; set; }

    /// <summary>Gets or sets the file name in the entry's folder.</summary>
    public string File { get; set; } = string.Empty;

    /// <summary>Gets or sets where Jellyfin had it.</summary>
    public string SourcePath { get; set; } = string.Empty;
}

/// <summary>A kept NFO or artwork file from next to the old media file.</summary>
public sealed class KeptSidecar
{
    /// <summary>Gets or sets the file name in the entry's folder.</summary>
    public string File { get; set; } = string.Empty;

    /// <summary>Gets or sets its original file name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets what followed the old media file's name, for files named after it; null for folder-wide files.</summary>
    public string? Suffix { get; set; }
}

/// <summary>A replaced item's artwork, waiting to go onto its new copy.</summary>
public sealed class KeptArtwork
{
    /// <summary>Gets or sets the entry id (also its folder name).</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the old Jellyfin item's id.</summary>
    public Guid ItemId { get; set; }

    /// <summary>Gets or sets the old item's kind.</summary>
    public ItemKind Kind { get; set; }

    /// <summary>Gets or sets the display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the old media file's path (Jellyfin's view).</summary>
    public string OldPath { get; set; } = string.Empty;

    /// <summary>Gets or sets the new media file's path, once a webhook has said where it went.</summary>
    public string? NewPath { get; set; }

    /// <summary>Gets or sets the old item's identity keys.</summary>
    public List<MatchKey> Keys { get; set; } = [];

    /// <summary>Gets or sets when it was kept.</summary>
    public DateTime KeptAt { get; set; }

    /// <summary>Gets or sets what triggered it (e.g. <c>Radarr MovieFileDelete</c>).</summary>
    public string Trigger { get; set; } = string.Empty;

    /// <summary>Gets or sets the images.</summary>
    public List<KeptImage> Images { get; set; } = [];

    /// <summary>Gets or sets the NFO and artwork files from next to the old media file.</summary>
    public List<KeptSidecar> Sidecars { get; set; } = [];

    /// <summary>Gets or sets the old item's metadata, as Jellyfin had it.</summary>
    public KeptMetadata? Metadata { get; set; }
}

/// <summary>What putting kept NFO/artwork files back did.</summary>
/// <param name="Written">Files put back.</param>
/// <param name="Failed">Files that couldn't be written (e.g. the media folder is read-only to Jellyfin).</param>
public sealed record SidecarPlacement(int Written, int Failed);

/// <summary>A restore that happened, for the status page.</summary>
/// <param name="At">When.</param>
/// <param name="Name">Title.</param>
/// <param name="NewPath">The new copy's file.</param>
/// <param name="Images">Images put on it.</param>
/// <param name="Files">NFO/artwork files put back next to it.</param>
/// <param name="FilesNotWritten">NFO/artwork files that couldn't be written next to it.</param>
/// <param name="Metadata">Whether the old item's metadata was put on it.</param>
public sealed record RestoreRecord(DateTime At, string Name, string NewPath, int Images, int Files = 0, int FilesNotWritten = 0, bool Metadata = false);

/// <summary>
/// Kept artwork on disk: <c>{root}/{entryId}/</c> holds copies of a replaced item's images and a
/// <c>manifest.json</c>; <c>{root}/restores.json</c> holds the restore history. Only items a
/// webhook names are kept, so the store stays small. All methods are thread-safe.
/// </summary>
public sealed class KeptArtworkStore
{
    private const string ManifestFile = "manifest.json";
    private const int MaxRestoreRecords = 50;

    private static readonly JsonSerializerOptions _json = new() { Converters = { new JsonStringEnumConverter() } };
    private static readonly StringComparison _pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, KeptArtwork> _entries = [];
    private readonly string _restoresPath;
    private List<RestoreRecord> _restores = [];

    /// <summary>Initializes a new instance of the <see cref="KeptArtworkStore"/> class and loads it.</summary>
    /// <param name="root">The store's folder.</param>
    public KeptArtworkStore(string root)
    {
        Root = root;
        _restoresPath = Path.Combine(root, "restores.json");
        Directory.CreateDirectory(root);
        Load();
    }

    /// <summary>Gets the store's folder.</summary>
    public string Root { get; }

    /// <summary>
    /// Copies an item's images into the store. If artwork for the same old file is already kept
    /// (the delete webhook came first, then the import), that entry is returned unchanged.
    /// </summary>
    /// <param name="facts">The item about to be replaced.</param>
    /// <param name="oldPath">Its media file (Jellyfin's view).</param>
    /// <param name="now">Current time.</param>
    /// <param name="trigger">What triggered it.</param>
    /// <param name="sidecars">NFO and artwork files next to the old media file to keep as well.</param>
    /// <param name="metadata">The item's metadata to keep as well.</param>
    /// <returns>The entry, or null when there's nothing to keep.</returns>
    public KeptArtwork? Keep(ItemFacts facts, string oldPath, DateTime now, string trigger, IReadOnlyList<SidecarRef>? sidecars = null, KeptMetadata? metadata = null)
    {
        lock (_gate)
        {
            if (FindByOldPath(oldPath) is { } existing)
            {
                return existing;
            }

            var entry = new KeptArtwork
            {
                Id = Guid.NewGuid(),
                ItemId = facts.Id,
                Kind = facts.Kind,
                Name = facts.Name,
                OldPath = oldPath,
                Keys = [.. facts.Keys],
                KeptAt = now,
                Trigger = trigger,
                Metadata = metadata,
            };
            var dir = EntryDir(entry.Id);
            Directory.CreateDirectory(dir);
            foreach (var image in facts.Images)
            {
                var file = FormattableString.Invariant($"{image.Type}_{image.Index}{Path.GetExtension(image.Path).ToLowerInvariant()}");
                try
                {
                    File.Copy(image.Path, Path.Combine(dir, file), overwrite: true);
                    entry.Images.Add(new KeptImage { Type = image.Type, Index = image.Index, File = file, SourcePath = image.Path });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Gone or unreadable: keep the rest.
                }
            }

            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var sidecar in sidecars ?? [])
            {
                var name = Path.GetFileName(sidecar.Path);
                var file = "sidecar_" + name;
                if (!used.Add(file))
                {
                    continue;
                }

                try
                {
                    File.Copy(sidecar.Path, Path.Combine(dir, file), overwrite: true);
                    entry.Sidecars.Add(new KeptSidecar { File = file, Name = name, Suffix = sidecar.Suffix });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Gone or unreadable: keep the rest.
                }
            }

            if (entry.Images.Count == 0 && entry.Sidecars.Count == 0 && entry.Metadata is null)
            {
                DeleteDir(dir);
                return null;
            }

            WriteManifest(entry);
            _entries[entry.Id] = entry;
            return entry;
        }
    }

    /// <summary>Whether artwork for this old file is already kept.</summary>
    /// <param name="oldPath">Old media file.</param>
    /// <returns>True when it is.</returns>
    public bool IsKept(string oldPath)
    {
        lock (_gate)
        {
            return FindByOldPath(oldPath) is not null;
        }
    }

    /// <summary>Records where a kept item's file went.</summary>
    /// <param name="oldPath">Old media file.</param>
    /// <param name="newPath">New media file.</param>
    /// <returns>The entry for the old file, or null when there is none.</returns>
    public KeptArtwork? Bind(string oldPath, string newPath)
    {
        lock (_gate)
        {
            if (FindByOldPath(oldPath) is not { } entry)
            {
                return null;
            }

            entry.NewPath = newPath;
            WriteManifest(entry);
            return entry;
        }
    }

    /// <summary>
    /// Puts an entry's kept NFO and artwork files next to the new media file: files named after the
    /// old media file get the new one's name, folder-wide files keep theirs. Files already there are
    /// never overwritten, so this is safe to repeat and never clobbers what the new copy came with.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="newPath">The new media file.</param>
    /// <returns>How many files were written, and how many couldn't be.</returns>
    public SidecarPlacement PlaceSidecars(KeptArtwork entry, string newPath)
    {
        lock (_gate)
        {
            int written = 0, failed = 0;
            var dir = EntryDir(entry.Id);
            foreach (var sidecar in entry.Sidecars)
            {
                var source = Path.Combine(dir, sidecar.File);
                var destination = Sidecars.Destination(sidecar.Name, sidecar.Suffix, newPath);
                if (!File.Exists(source) || File.Exists(destination) || !Directory.Exists(Path.GetDirectoryName(destination)))
                {
                    continue;
                }

                var temp = destination + ".artworkkeeper.tmp";
                try
                {
                    File.Copy(source, temp, overwrite: true);
                    File.Move(temp, destination, overwrite: false);
                    written++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Not writable (read-only media), or raced with something writing the same file.
                    if (!File.Exists(destination))
                    {
                        failed++;
                    }
                }
                finally
                {
                    try
                    {
                        File.Delete(temp);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                }
            }

            return new SidecarPlacement(written, failed);
        }
    }

    /// <summary>Whether any kept artwork is waiting for this exact file.</summary>
    /// <param name="path">A media file path.</param>
    /// <returns>True when some is.</returns>
    public bool IsAwaited(string path)
    {
        lock (_gate)
        {
            return _entries.Values.Any(e => e.NewPath is { } p && string.Equals(p, path, _pathComparison));
        }
    }

    /// <summary>Whether unbound kept artwork (no new file known) is waiting in this file's folder.</summary>
    /// <param name="path">A media file path.</param>
    /// <returns>True when some is.</returns>
    public bool HasUnboundInFolder(string path)
    {
        var dir = Path.GetDirectoryName(path);
        lock (_gate)
        {
            return _entries.Values.Any(e => e.NewPath is null && string.Equals(Path.GetDirectoryName(e.OldPath), dir, _pathComparison));
        }
    }

    /// <summary>
    /// Picks the kept artwork for a new item: first, entries waiting for its exact file (preferring
    /// one whose title matches, for multi-episode files); then, if allowed, an unbound entry from
    /// the same folder whose title matches. Never the item's own artwork.
    /// </summary>
    /// <param name="target">The new item.</param>
    /// <param name="path">Its media file.</param>
    /// <param name="matchInSameFolder">Whether the same-folder fallback is allowed.</param>
    /// <returns>The entry, or null.</returns>
    public KeptArtwork? FindFor(ItemFacts target, string path, bool matchInSameFolder)
    {
        lock (_gate)
        {
            var candidates = _entries.Values.Where(e => e.ItemId != target.Id && e.Kind == target.Kind).ToList();
            var awaited = candidates
                .Where(e => e.NewPath is { } p && string.Equals(p, path, _pathComparison))
                .OrderByDescending(e => MatchKey.Matches(e.Keys, target.Keys))
                .ThenByDescending(e => e.KeptAt)
                .FirstOrDefault();
            if (awaited is not null || !matchInSameFolder)
            {
                return awaited;
            }

            var dir = Path.GetDirectoryName(path);
            return candidates
                .Where(e => e.NewPath is null
                    && string.Equals(Path.GetDirectoryName(e.OldPath), dir, _pathComparison)
                    && !string.Equals(e.OldPath, path, _pathComparison)
                    && MatchKey.Matches(e.Keys, target.Keys))
                .OrderByDescending(e => e.KeptAt)
                .FirstOrDefault();
        }
    }

    /// <summary>Gets an entry's image files by type, in index order.</summary>
    /// <param name="entry">The entry.</param>
    /// <returns>Type → full paths.</returns>
    public IReadOnlyList<(string Type, IReadOnlyList<string> Paths)> Files(KeptArtwork entry)
    {
        var dir = EntryDir(entry.Id);
        return [.. entry.Images
            .GroupBy(i => i.Type)
            .Select(g => (g.Key, (IReadOnlyList<string>)[.. g.OrderBy(i => i.Index).Select(i => Path.Combine(dir, i.File))]))];
    }

    /// <summary>Deletes an entry that has been restored, and records the restore.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="record">What happened.</param>
    public void Consume(KeptArtwork entry, RestoreRecord record)
    {
        lock (_gate)
        {
            _entries.Remove(entry.Id);
            DeleteDir(EntryDir(entry.Id));
            _restores.Insert(0, record);
            if (_restores.Count > MaxRestoreRecords)
            {
                _restores.RemoveRange(MaxRestoreRecords, _restores.Count - MaxRestoreRecords);
            }

            WriteAtomic(_restoresPath, JsonSerializer.Serialize(_restores, _json));
        }
    }

    /// <summary>Deletes one entry (from the status page).</summary>
    /// <param name="id">Entry id.</param>
    /// <returns>True when it existed.</returns>
    public bool Remove(Guid id)
    {
        lock (_gate)
        {
            if (!_entries.Remove(id))
            {
                return false;
            }

            DeleteDir(EntryDir(id));
            return true;
        }
    }

    /// <summary>Deletes entries older than the retention period.</summary>
    /// <param name="now">Current time.</param>
    /// <param name="retention">How long entries are kept.</param>
    /// <returns>How many were deleted.</returns>
    public int Prune(DateTime now, TimeSpan retention)
    {
        lock (_gate)
        {
            var expired = _entries.Values.Where(e => now - e.KeptAt > retention).Select(e => e.Id).ToList();
            foreach (var id in expired)
            {
                _entries.Remove(id);
                DeleteDir(EntryDir(id));
            }

            return expired.Count;
        }
    }

    /// <summary>Gets all waiting entries, newest first.</summary>
    /// <returns>The entries.</returns>
    public IReadOnlyList<KeptArtwork> Entries()
    {
        lock (_gate)
        {
            return [.. _entries.Values.OrderByDescending(e => e.KeptAt)];
        }
    }

    /// <summary>Gets the latest restores, newest first.</summary>
    /// <returns>The restores.</returns>
    public IReadOnlyList<RestoreRecord> Restores()
    {
        lock (_gate)
        {
            return [.. _restores];
        }
    }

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

    private KeptArtwork? FindByOldPath(string oldPath) =>
        _entries.Values.FirstOrDefault(e => string.Equals(e.OldPath, oldPath, _pathComparison));

    private string EntryDir(Guid id) => Path.Combine(Root, id.ToString("N"));

    private void WriteManifest(KeptArtwork entry) =>
        WriteAtomic(Path.Combine(EntryDir(entry.Id), ManifestFile), JsonSerializer.Serialize(entry, _json));

    private void Load()
    {
        foreach (var dir in Directory.EnumerateDirectories(Root))
        {
            KeptArtwork? entry = null;
            try
            {
                var manifest = Path.Combine(dir, ManifestFile);
                entry = File.Exists(manifest) ? JsonSerializer.Deserialize<KeptArtwork>(File.ReadAllText(manifest), _json) : null;
            }
            catch (JsonException)
            {
            }

            if (entry is not null && Guid.TryParse(Path.GetFileName(dir), out var id) && entry.Id == id)
            {
                _entries[id] = entry;
            }
            else
            {
                DeleteDir(dir);
            }
        }

        if (File.Exists(_restoresPath))
        {
            try
            {
                _restores = JsonSerializer.Deserialize<List<RestoreRecord>>(File.ReadAllText(_restoresPath), _json) ?? [];
            }
            catch (JsonException)
            {
                _restores = [];
            }
        }
    }
}
