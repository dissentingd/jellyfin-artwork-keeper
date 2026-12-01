namespace Jellyfin.Plugin.ArtworkKeeper.Keeper;

/// <summary>One stored image file.</summary>
public sealed class StoredImage
{
    /// <summary>Gets or sets the image type name.</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>Gets or sets the position among images of that type.</summary>
    public int Index { get; set; }

    /// <summary>Gets or sets the file name inside the item's store folder.</summary>
    public string File { get; set; } = string.Empty;

    /// <summary>Gets or sets where Jellyfin had the image.</summary>
    public string SourcePath { get; set; } = string.Empty;

    /// <summary>Gets or sets the source's last-write time when it was stored.</summary>
    public DateTime SourceModified { get; set; }

    /// <summary>Gets or sets how it was stored.</summary>
    public StoreMode Mode { get; set; }
}

/// <summary>An item's stored artwork: a mirror while the item exists, a snapshot once it's removed.</summary>
public sealed class ArtworkManifest
{
    /// <summary>Gets or sets the Jellyfin item id.</summary>
    public Guid ItemId { get; set; }

    /// <summary>Gets or sets the item kind.</summary>
    public ItemKind Kind { get; set; }

    /// <summary>Gets or sets the display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the identity keys.</summary>
    public List<MatchKey> Keys { get; set; } = [];

    /// <summary>Gets or sets the library id, if known.</summary>
    public Guid? LibraryId { get; set; }

    /// <summary>Gets or sets when the item was removed (snapshots only).</summary>
    public DateTime? RemovedAt { get; set; }

    /// <summary>Gets or sets the stored images.</summary>
    public List<StoredImage> Images { get; set; } = [];
}

/// <summary>An item Jellyfin added recently — a candidate to receive a removed copy's artwork.</summary>
public sealed class RecentAddition
{
    /// <summary>Gets or sets when it was added.</summary>
    public DateTime AddedAt { get; set; }

    /// <summary>Gets or sets its keys, once known (null until its metadata has been read).</summary>
    public List<MatchKey>? Keys { get; set; }
}

/// <summary>A restore that happened, for the status page.</summary>
/// <param name="At">When.</param>
/// <param name="Name">Title.</param>
/// <param name="FromId">Removed item's id.</param>
/// <param name="ToId">Replacement item's id.</param>
/// <param name="Images">Images restored.</param>
public sealed record RestoreRecord(DateTime At, string Name, Guid FromId, Guid ToId, int Images);

/// <summary>Result of a full mirror pass.</summary>
/// <param name="At">When it finished.</param>
/// <param name="Items">Items with artwork mirrored.</param>
/// <param name="Linked">Files hard-linked.</param>
/// <param name="Copied">Files copied (no hard link possible).</param>
/// <param name="Unstored">Internal files that could be neither linked nor copied.</param>
public sealed record SyncSummary(DateTime At, int Items, int Linked, int Copied, int Unstored);

/// <summary>Persistent state other than the per-item folders.</summary>
public sealed class StoreState
{
    /// <summary>Gets or sets recent additions by item id.</summary>
    public Dictionary<Guid, RecentAddition> RecentAdditions { get; set; } = [];

    /// <summary>Gets or sets the latest restores, newest first.</summary>
    public List<RestoreRecord> Restores { get; set; } = [];

    /// <summary>Gets or sets the last full mirror pass.</summary>
    public SyncSummary? LastSync { get; set; }
}

/// <summary>Matching and storage options.</summary>
/// <param name="Window">How long a removed item's artwork waits, and how far apart removal and addition may be.</param>
/// <param name="SameLibraryOnly">Only match copies in the same library.</param>
/// <param name="AllowCopy">Copy internal artwork when it can't be hard-linked.</param>
public sealed record KeeperOptions(TimeSpan Window, bool SameLibraryOnly, bool AllowCopy);

/// <summary>Counts of what one item's mirror sync stored.</summary>
/// <param name="Linked">Files hard-linked.</param>
/// <param name="Copied">Files copied.</param>
/// <param name="Unstored">Internal files not stored.</param>
public readonly record struct MirrorCounts(int Linked, int Copied, int Unstored);
