using Jellyfin.Plugin.ArtworkKeeper.Configuration;
using Jellyfin.Plugin.ArtworkKeeper.Keeper;
using Jellyfin.Plugin.ArtworkKeeper.Service;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Jellyfin.Plugin.ArtworkKeeper.Tests;

/// <summary>
/// Service tests set Jellyfin's static <see cref="BaseItem.LibraryManager"/>, so they run one at a time.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class JellyfinStaticsCollection
{
    /// <summary>The collection name.</summary>
    public const string Name = "Jellyfin statics";
}

[Collection(JellyfinStaticsCollection.Name)]
public sealed class KeeperServiceTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly Mock<ILibraryManager> _library = new();
    private readonly Mock<IProviderManager> _providers = new();
    private readonly List<BaseItem> _items = [];
    private readonly List<(Guid Item, ImageType Type, int? Index, string Content)> _saved = [];
    private readonly PluginConfiguration _config = new();
    private readonly ArtworkStore _store;
    private readonly KeeperService _service;
    private readonly string _metadata;

    public KeeperServiceTests()
    {
        _metadata = _dir.Sub("metadata");
        Directory.CreateDirectory(_metadata);
        _library.Setup(m => m.GetItemById(It.IsAny<Guid>())).Returns((Guid id) => _items.FirstOrDefault(i => i.Id == id)!);
        _library.Setup(m => m.GetCollectionFolders(It.IsAny<BaseItem>())).Returns([]);
        _library.Setup(m => m.UpdateItemAsync(It.IsAny<BaseItem>(), It.IsAny<BaseItem>(), It.IsAny<ItemUpdateType>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        BaseItem.LibraryManager = _library.Object;
        var fileSystem = new Mock<MediaBrowser.Model.IO.IFileSystem>();
        fileSystem.Setup(f => f.DeleteFile(It.IsAny<string>())).Callback((string path) => File.Delete(path));
        BaseItem.FileSystem = fileSystem.Object;

        _providers
            .Setup(m => m.SaveImage(It.IsAny<BaseItem>(), It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<ImageType>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .Returns((BaseItem item, Stream source, string _, ImageType type, int? index, CancellationToken _) =>
            {
                using var reader = new StreamReader(source);
                var content = reader.ReadToEnd();
                _saved.Add((item.Id, type, index, content));

                // Like Jellyfin: write into the item's metadata folder and point the item at it.
                var path = _dir.File($"metadata/{item.Id:N}/{type}{index}.jpg", content);
                item.SetImage(new ItemImageInfo { Type = type, Path = path, DateModified = DateTime.UtcNow }, index ?? 0);
                return Task.CompletedTask;
            });

        var paths = new Mock<IServerApplicationPaths>();
        paths.SetupGet(p => p.InternalMetadataPath).Returns(_metadata);
        var context = new Mock<IKeeperContext>();
        context.SetupGet(c => c.Configuration).Returns(_config);
        _store = new ArtworkStore(_dir.Sub("store"));
        _service = new KeeperService(_library.Object, _providers.Object, paths.Object, _store, context.Object, NullLogger<KeeperService>.Instance);
    }

    public void Dispose()
    {
        _service.Dispose();
        _dir.Dispose();
    }

    [Fact]
    public async Task UpgradeGetsTheOldCopysArtwork()
    {
        var old = Movie("603", ("Primary", "custom poster"), ("Backdrop", "bd one"), ("Backdrop", "bd two"));
        await _service.ProcessAsync(old.Id, CancellationToken.None);

        // Jellyfin deletes the old item's metadata folder, then announces the removal.
        Directory.Delete(Path.Combine(_metadata, old.Id.ToString("N")), recursive: true);
        _items.Remove(old);
        _service.HandleRemoved(old);

        var upgrade = Movie("603", ("Primary", "fetched poster"));
        _store.MarkAdded(upgrade.Id, DateTime.UtcNow);
        var restore = await _service.ProcessAsync(upgrade.Id, CancellationToken.None);

        Assert.NotNull(restore);
        Assert.Equal(3, restore.Images);
        Assert.Contains((upgrade.Id, ImageType.Primary, (int?)null, "custom poster"), _saved);
        Assert.Contains((upgrade.Id, ImageType.Backdrop, (int?)0, "bd one"), _saved);
        Assert.Contains((upgrade.Id, ImageType.Backdrop, (int?)1, "bd two"), _saved);
        Assert.Empty(_store.Snapshots());
    }

    [Fact]
    public async Task ExtraFetchedBackdropsAreDropped()
    {
        var old = Movie("603", ("Backdrop", "kept"));
        await _service.ProcessAsync(old.Id, CancellationToken.None);
        Directory.Delete(Path.Combine(_metadata, old.Id.ToString("N")), recursive: true);
        _items.Remove(old);
        _service.HandleRemoved(old);

        var upgrade = Movie("603", ("Backdrop", "fetched 1"), ("Backdrop", "fetched 2"));
        _store.MarkAdded(upgrade.Id, DateTime.UtcNow);
        await _service.ProcessAsync(upgrade.Id, CancellationToken.None);

        var backdrop = Assert.Single(upgrade.GetImages(ImageType.Backdrop));
        Assert.Equal("kept", File.ReadAllText(backdrop.Path));
    }

    [Fact]
    public async Task ItemsNotNewlyAddedAreLeftAlone()
    {
        var old = Movie("603", ("Primary", "custom poster"));
        await _service.ProcessAsync(old.Id, CancellationToken.None);
        _items.Remove(old);
        _service.HandleRemoved(old);

        // Same title in the library for a long time (another version, another library) — not a replacement.
        var existing = Movie("603", ("Primary", "its own poster"));
        Assert.Null(await _service.ProcessAsync(existing.Id, CancellationToken.None));
        Assert.Empty(_saved);
    }

    [Fact]
    public async Task DifferentTitleGetsNothing()
    {
        var old = Movie("603", ("Primary", "custom poster"));
        await _service.ProcessAsync(old.Id, CancellationToken.None);
        _items.Remove(old);
        _service.HandleRemoved(old);

        var other = Movie("604", ("Primary", "p"));
        _store.MarkAdded(other.Id, DateTime.UtcNow);
        Assert.Null(await _service.ProcessAsync(other.Id, CancellationToken.None));
    }

    private Movie Movie(string tmdb, params (string Type, string Content)[] images)
    {
        var movie = new Movie { Id = Guid.NewGuid(), Name = "The Matrix", ProductionYear = 1999 };
        movie.SetProviderId(MetadataProvider.Tmdb, tmdb);
        var index = new Dictionary<string, int>();
        movie.ImageInfos = [.. images.Select(i =>
        {
            var n = index.GetValueOrDefault(i.Type);
            index[i.Type] = n + 1;
            var path = _dir.File($"metadata/{movie.Id:N}/{i.Type}{n}.jpg", i.Content);
            return new ItemImageInfo { Type = Enum.Parse<ImageType>(i.Type), Path = path, DateModified = DateTime.UtcNow };
        })];
        _items.Add(movie);
        return movie;
    }
}
