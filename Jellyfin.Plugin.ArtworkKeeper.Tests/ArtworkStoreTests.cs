using Jellyfin.Plugin.ArtworkKeeper.Keeper;

namespace Jellyfin.Plugin.ArtworkKeeper.Tests;

public sealed class ArtworkStoreTests : IDisposable
{
    private static readonly DateTime _t0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly KeeperOptions _options = new(TimeSpan.FromHours(24), SameLibraryOnly: true, AllowCopy: true);
    private static readonly MatchKey[] _keys = [new("Tmdb", "603")];

    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void MirrorSurvivesJellyfinDeletingTheOriginal()
    {
        var store = new ArtworkStore(_dir.Sub("store"));
        var poster = _dir.File("metadata/a/poster.jpg", "old poster");
        var a = Facts(Guid.NewGuid(), [new ImageRef("Primary", 0, poster, Internal: true)]);

        var counts = store.SyncMirror(a, allowCopy: true);
        Assert.Equal(1, counts.Linked + counts.Copied);

        File.Delete(poster);
        var snapshot = store.Snapshot(a with { Images = [] }, _t0);

        Assert.NotNull(snapshot);
        var (type, files) = Assert.Single(store.SnapshotFiles(snapshot));
        Assert.Equal("Primary", type);
        Assert.Equal("old poster", File.ReadAllText(Assert.Single(files)));
    }

    [Fact]
    public void MirrorFollowsChangedImagesAndDropsRemovedOnes()
    {
        var store = new ArtworkStore(_dir.Sub("store"));
        var id = Guid.NewGuid();
        var poster = _dir.File("metadata/a/poster.jpg", "v1");
        var backdrop = _dir.File("metadata/a/backdrop.jpg", "bd");
        store.SyncMirror(Facts(id, [new("Primary", 0, poster, true), new("Backdrop", 0, backdrop, true)]), true);

        File.Delete(poster);
        var newPoster = _dir.File("metadata/a/poster2.png", "v2");
        store.SyncMirror(Facts(id, [new("Primary", 0, newPoster, true)]), true);
        File.Delete(newPoster);
        File.Delete(backdrop);

        var snapshot = store.Snapshot(Facts(id, []), _t0)!;
        var (_, files) = Assert.Single(store.SnapshotFiles(snapshot));
        Assert.Equal("v2", File.ReadAllText(Assert.Single(files)));
    }

    [Fact]
    public void SnapshotPicksUpArtworkNextToTheMediaAndDetachesLinks()
    {
        var store = new ArtworkStore(_dir.Sub("store"));
        var id = Guid.NewGuid();
        var folderPoster = _dir.File("media/Movie (1999)/poster.jpg", "media poster");
        var facts = Facts(id, [new ImageRef("Primary", 0, folderPoster, Internal: false)]);
        store.SyncMirror(facts, allowCopy: false);

        var snapshot = store.Snapshot(facts, _t0)!;

        // Jellyfin later rewrites the media-folder poster in place for the new copy.
        File.WriteAllText(folderPoster, "new copy's poster");
        var (_, files) = Assert.Single(store.SnapshotFiles(snapshot));
        Assert.Equal("media poster", File.ReadAllText(Assert.Single(files)));
    }

    [Fact]
    public void NothingKeptWithoutImagesOrKeys()
    {
        var store = new ArtworkStore(_dir.Sub("store"));
        var poster = _dir.File("metadata/a/poster.jpg", "p");

        Assert.Null(store.Snapshot(Facts(Guid.NewGuid(), []), _t0));
        Assert.Null(store.Snapshot(Facts(Guid.NewGuid(), [new("Primary", 0, poster, true)]) with { Keys = [] }, _t0));
        Assert.Empty(store.Snapshots());
    }

    [Fact]
    public void FindsMatchWithinWindowInSameLibrary()
    {
        var store = new ArtworkStore(_dir.Sub("store"));
        var library = Guid.NewGuid();
        var removed = Snapshot(store, library);
        var target = Facts(Guid.NewGuid(), []) with { LibraryId = library };

        Assert.Equal(removed, store.FindSnapshot(target, _t0.AddHours(1), _t0.AddHours(1), _options)?.ItemId);

        // Added shortly before the old copy was removed (both in one scan) still counts.
        Assert.NotNull(store.FindSnapshot(target, _t0.AddMinutes(-5), _t0.AddMinutes(1), _options));

        // Too late, or too long apart.
        Assert.Null(store.FindSnapshot(target, _t0.AddHours(25), _t0.AddHours(25), _options));
        Assert.Null(store.FindSnapshot(target, _t0.AddHours(-30), _t0.AddHours(1), _options));

        // Different library, title or kind.
        Assert.Null(store.FindSnapshot(target with { LibraryId = Guid.NewGuid() }, _t0, _t0, _options));
        Assert.NotNull(store.FindSnapshot(target with { LibraryId = Guid.NewGuid() }, _t0, _t0, _options with { SameLibraryOnly = false }));
        Assert.Null(store.FindSnapshot(target with { Keys = [new("Tmdb", "604")] }, _t0, _t0, _options));
        Assert.Null(store.FindSnapshot(target with { Kind = ItemKind.Episode }, _t0, _t0, _options));

        // Never onto the removed item itself.
        Assert.Null(store.FindSnapshot(target with { Id = removed }, _t0, _t0, _options));
    }

    [Fact]
    public void ConsumeRecordsAndDeletes()
    {
        var store = new ArtworkStore(_dir.Sub("store"));
        var removed = Snapshot(store, null);
        var snapshot = store.Snapshots().Single();

        store.Consume(snapshot, new RestoreRecord(_t0, "The Matrix (1999)", removed, Guid.NewGuid(), 1));

        Assert.Empty(store.Snapshots());
        Assert.Single(store.Restores());
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(store.Root, "snapshots")));
    }

    [Fact]
    public void StateSurvivesReload()
    {
        var root = _dir.Sub("store");
        var store = new ArtworkStore(root);
        var removed = Snapshot(store, null);
        var added = Guid.NewGuid();
        store.MarkAdded(added, _t0);
        store.Flush();

        var reloaded = new ArtworkStore(root);

        Assert.Equal(removed, reloaded.Snapshots().Single().ItemId);
        Assert.Equal(_t0, reloaded.AddedAt(added));
    }

    [Fact]
    public void RecentAdditionsForSnapshotUsesKnownKeys()
    {
        var store = new ArtworkStore(_dir.Sub("store"));
        Guid unknown = Guid.NewGuid(), same = Guid.NewGuid(), other = Guid.NewGuid();
        store.MarkAdded(unknown, _t0);
        store.MarkAdded(same, _t0);
        store.MarkAdded(other, _t0);
        store.SetAddedKeys(same, _keys);
        store.SetAddedKeys(other, [new("Tmdb", "1")]);
        Snapshot(store, null);

        Assert.Equal(new[] { unknown, same }.Order(), store.RecentAdditionsFor(store.Snapshots().Single()).Order());
    }

    [Fact]
    public void PruneDropsExpiredAndOrphans()
    {
        var store = new ArtworkStore(_dir.Sub("store"));
        Snapshot(store, null);
        var live = Guid.NewGuid();
        var gone = Guid.NewGuid();
        store.SyncMirror(Facts(live, [new("Primary", 0, _dir.File("m/1.jpg", "1"), true)]), true);
        store.SyncMirror(Facts(gone, [new("Primary", 0, _dir.File("m/2.jpg", "2"), true)]), true);
        store.MarkAdded(Guid.NewGuid(), _t0);

        var (snapshots, mirrors) = store.Prune(_t0.AddHours(25), TimeSpan.FromHours(24), new HashSet<Guid> { live });

        Assert.Equal((1, 1), (snapshots, mirrors));
        Assert.Empty(store.Snapshots());
        Assert.Equal(1, store.MirrorCount());
    }

    private static ItemFacts Facts(Guid id, IReadOnlyList<ImageRef> images) =>
        new(id, ItemKind.Movie, "The Matrix (1999)", _keys, null, images);

    private Guid Snapshot(ArtworkStore store, Guid? library)
    {
        var id = Guid.NewGuid();
        var poster = _dir.File($"metadata/{id:N}/poster.jpg", "p");
        store.SyncMirror(Facts(id, [new("Primary", 0, poster, true)]) with { LibraryId = library }, true);
        File.Delete(poster);
        Assert.NotNull(store.Snapshot(Facts(id, []), _t0));
        return id;
    }
}
