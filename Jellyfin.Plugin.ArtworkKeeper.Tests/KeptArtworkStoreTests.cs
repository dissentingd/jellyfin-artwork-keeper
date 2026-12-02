using Jellyfin.Plugin.ArtworkKeeper.Keeper;

namespace Jellyfin.Plugin.ArtworkKeeper.Tests;

public sealed class KeptArtworkStoreTests : IDisposable
{
    private static readonly DateTime _t0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly MatchKey[] _keys = [new("Tmdb", "603")];
    private const string OldPath = "/data/Movies/The Matrix (1999)/The Matrix (1999) Bluray-1080p.mkv";
    private const string NewPath = "/data/Movies/The Matrix (1999)/The Matrix (1999) Remux-2160p.mkv";

    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void KeepCopiesTheImagesSoTheyOutliveTheOriginals()
    {
        var store = new KeptArtworkStore(_dir.Sub("store"));
        var poster = _dir.File("metadata/a/poster.jpg", "custom poster");
        var backdrop = _dir.File("metadata/a/backdrop.jpg", "backdrop");

        var entry = store.Keep(Facts(Guid.NewGuid(), (poster, "Primary", 0), (backdrop, "Backdrop", 0)), OldPath, _t0, "Radarr MovieFileDelete");
        File.Delete(poster);
        File.Delete(backdrop);

        Assert.NotNull(entry);
        var files = store.Files(entry).ToDictionary(f => f.Type, f => f.Paths);
        Assert.Equal("custom poster", File.ReadAllText(Assert.Single(files["Primary"])));
        Assert.Equal("backdrop", File.ReadAllText(Assert.Single(files["Backdrop"])));
    }

    [Fact]
    public void KeepingTheSameFileTwiceKeepsTheFirst()
    {
        var store = new KeptArtworkStore(_dir.Sub("store"));
        var poster = _dir.File("metadata/a/poster.jpg", "first");
        var first = store.Keep(Facts(Guid.NewGuid(), (poster, "Primary", 0)), OldPath, _t0, "delete");
        File.WriteAllText(poster, "second");

        var again = store.Keep(Facts(Guid.NewGuid(), (poster, "Primary", 0)), OldPath, _t0.AddMinutes(1), "download");

        Assert.Equal(first!.Id, again!.Id);
        Assert.Equal("first", File.ReadAllText(store.Files(again).Single().Paths.Single()));
    }

    [Fact]
    public void NothingKeptWithoutImageFiles()
    {
        var store = new KeptArtworkStore(_dir.Sub("store"));

        Assert.Null(store.Keep(Facts(Guid.NewGuid(), ("/nowhere/poster.jpg", "Primary", 0)), OldPath, _t0, "delete"));
        Assert.Empty(store.Entries());
    }

    [Fact]
    public void BoundArtworkGoesToTheExactNewFile()
    {
        var store = new KeptArtworkStore(_dir.Sub("store"));
        var entry = Keep(store, OldPath);

        Assert.NotNull(store.Bind(OldPath, NewPath));
        Assert.Null(store.Bind("/elsewhere.mkv", NewPath));
        Assert.True(store.IsAwaited(NewPath));

        // Even a different title id: the webhook said this file replaced that one.
        var target = Facts(Guid.NewGuid()) with { Keys = [new("Tmdb", "999")] };
        Assert.Equal(entry.Id, store.FindFor(target, NewPath, matchInSameFolder: false)?.Id);
        Assert.Null(store.FindFor(target, "/data/Movies/Other/other.mkv", matchInSameFolder: true));
    }

    [Fact]
    public void UnboundArtworkNeedsSameFolderAndTitle()
    {
        var store = new KeptArtworkStore(_dir.Sub("store"));
        var entry = Keep(store, OldPath);
        var target = Facts(Guid.NewGuid());

        Assert.True(store.HasUnboundInFolder(NewPath));
        Assert.Equal(entry.Id, store.FindFor(target, NewPath, matchInSameFolder: true)?.Id);
        Assert.Null(store.FindFor(target, NewPath, matchInSameFolder: false));
        Assert.Null(store.FindFor(target with { Keys = [new("Tmdb", "604")] }, NewPath, true));
        Assert.Null(store.FindFor(target, "/data/Movies/Elsewhere/x.mkv", true));
        Assert.Null(store.FindFor(target with { Kind = ItemKind.Episode }, NewPath, true));
        Assert.Null(store.FindFor(target with { Id = entry.ItemId }, NewPath, true));
    }

    [Fact]
    public void ConsumeRecordsAndDeletes()
    {
        var store = new KeptArtworkStore(_dir.Sub("store"));
        var entry = Keep(store, OldPath);

        store.Consume(entry, new RestoreRecord(_t0, "The Matrix (1999)", NewPath, 1));

        Assert.Empty(store.Entries());
        Assert.Single(store.Restores());
        Assert.Empty(Directory.EnumerateDirectories(store.Root));
    }

    [Fact]
    public void SurvivesReload()
    {
        var root = _dir.Sub("store");
        var store = new KeptArtworkStore(root);
        var entry = Keep(store, OldPath);
        store.Bind(OldPath, NewPath);
        var other = Keep(store, "/data/Movies/B/b.mkv");
        store.Consume(other, new RestoreRecord(_t0, "B", "/data/Movies/B/b2.mkv", 1));

        var reloaded = new KeptArtworkStore(root);

        var waiting = Assert.Single(reloaded.Entries());
        Assert.Equal((entry.Id, NewPath), (waiting.Id, waiting.NewPath));
        Assert.Single(reloaded.Restores());
        Assert.True(File.Exists(reloaded.Files(waiting).Single().Paths.Single()));
    }

    [Fact]
    public void PruneAndRemove()
    {
        var store = new KeptArtworkStore(_dir.Sub("store"));
        Keep(store, OldPath);
        var fresh = store.Keep(Facts(Guid.NewGuid(), (_dir.File("m/2.jpg", "2"), "Primary", 0)), "/data/Movies/B/b.mkv", _t0.AddDays(20), "delete")!;

        Assert.Equal(1, store.Prune(_t0.AddDays(31), TimeSpan.FromDays(30)));
        Assert.True(store.Remove(fresh.Id));
        Assert.False(store.Remove(fresh.Id));
        Assert.Empty(store.Entries());
    }

    private static ItemFacts Facts(Guid id, params (string Path, string Type, int Index)[] images) =>
        new(id, ItemKind.Movie, "The Matrix (1999)", _keys, null, [.. images.Select(i => new ImageRef(i.Type, i.Index, i.Path, true))]);

    private KeptArtwork Keep(KeptArtworkStore store, string oldPath) =>
        store.Keep(Facts(Guid.NewGuid(), (_dir.File($"metadata/{Guid.NewGuid():N}/poster.jpg", "p"), "Primary", 0)), oldPath, _t0, "delete")!;
}
