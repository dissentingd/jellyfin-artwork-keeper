using Jellyfin.Data.Enums;
using Jellyfin.Plugin.ArtworkKeeper.Configuration;
using Jellyfin.Plugin.ArtworkKeeper.Keeper;
using Jellyfin.Plugin.ArtworkKeeper.Service;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Jellyfin.Plugin.ArtworkKeeper.Tests;

/// <summary>
/// Service tests set Jellyfin's static <see cref="BaseItem.LibraryManager"/> and
/// <see cref="BaseItem.FileSystem"/>, so they run one at a time.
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
    private const string OldFile = "/movies/The Matrix (1999)/The Matrix (1999) Bluray-1080p.mkv";
    private const string NewFile = "/movies/The Matrix (1999)/The Matrix (1999) Remux-2160p.mkv";

    private readonly TempDir _dir = new();
    private readonly Mock<ILibraryManager> _library = new();
    private readonly Mock<IProviderManager> _providers = new();
    private readonly List<BaseItem> _items = [];
    private readonly List<(Guid Item, ImageType Type, int? Index, string Content)> _saved = [];
    private readonly PluginConfiguration _config = new() { PathMappings = "/movies => /data/Movies" };
    private readonly KeptArtworkStore _store;
    private readonly KeeperService _service;
    private readonly string _metadata;

    public KeeperServiceTests()
    {
        _metadata = _dir.Sub("metadata");
        Directory.CreateDirectory(_metadata);
        _library.Setup(m => m.GetItemById(It.IsAny<Guid>())).Returns((Guid id) => _items.FirstOrDefault(i => i.Id == id)!);
        _library.Setup(m => m.FindByPath(It.IsAny<string>(), It.IsAny<bool?>())).Returns((string path, bool? _) => _items.FirstOrDefault(i => i.Path == path)!);
        _library.Setup(m => m.GetCollectionFolders(It.IsAny<BaseItem>())).Returns([]);
        _library.Setup(m => m.UpdateItemAsync(It.IsAny<BaseItem>(), It.IsAny<BaseItem>(), It.IsAny<ItemUpdateType>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        BaseItem.LibraryManager = _library.Object;
        var fileSystem = new Mock<IFileSystem>();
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
        _store = new KeptArtworkStore(_dir.Sub("store"));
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
        var old = Movie(Mapped(OldFile), "603", ("Primary", "custom poster"), ("Backdrop", "bd one"), ("Backdrop", "bd two"));

        // Radarr deletes the old file and says so; the plugin keeps the artwork.
        var deleted = _service.HandleWebhook(new ArrEvent("MovieFileDelete", "Radarr", [OldFile], []));
        Assert.Equal(1, deleted.Kept);

        // Jellyfin's next scan removes the old item and its own copies of the artwork.
        Directory.Delete(Path.Combine(_metadata, old.Id.ToString("N")), recursive: true);
        _items.Remove(old);

        // Radarr reports the import; later Jellyfin adds the new copy with freshly fetched artwork.
        var imported = _service.HandleWebhook(new ArrEvent("Download", "Radarr", [OldFile], [(OldFile, NewFile)]));
        Assert.Equal((1, 1), (imported.Kept, imported.Bound));
        var upgrade = Movie(Mapped(NewFile), "603", ("Primary", "fetched poster"), ("Backdrop", "f1"), ("Backdrop", "f2"), ("Backdrop", "f3"));
        var restore = await _service.ProcessAsync(upgrade.Id, CancellationToken.None);

        Assert.NotNull(restore);
        Assert.Equal(3, restore.Images);
        Assert.Contains((upgrade.Id, ImageType.Primary, (int?)null, "custom poster"), _saved);
        Assert.Contains((upgrade.Id, ImageType.Backdrop, (int?)0, "bd one"), _saved);
        Assert.Contains((upgrade.Id, ImageType.Backdrop, (int?)1, "bd two"), _saved);
        Assert.Equal(2, upgrade.GetImages(ImageType.Backdrop).Count());
        Assert.Empty(_store.Entries());
    }

    [Fact]
    public async Task ArtworkNextToTheMediaIsNotRewritten()
    {
        var folderPoster = _dir.File("media/The Matrix (1999)/folder.jpg", "custom poster");
        var old = Movie(Mapped(OldFile), "603");
        old.ImageInfos = [new ItemImageInfo { Type = ImageType.Primary, Path = folderPoster }];
        _service.HandleWebhook(new ArrEvent("Download", "Radarr", [OldFile], [(OldFile, NewFile)]));
        _items.Remove(old);

        // The new copy picked up the same folder.jpg by itself.
        var upgrade = Movie(Mapped(NewFile), "603");
        upgrade.ImageInfos = [new ItemImageInfo { Type = ImageType.Primary, Path = folderPoster }];
        var restore = await _service.ProcessAsync(upgrade.Id, CancellationToken.None);

        Assert.Equal(1, restore!.Images);
        Assert.Empty(_saved);
    }

    [Fact]
    public async Task DeleteOnlyMatchesSameFolderAndTitle()
    {
        Movie(Mapped(OldFile), "603", ("Primary", "custom poster"));
        _service.HandleWebhook(new ArrEvent("MovieFileDelete", "Radarr", [OldFile], []));
        _items.RemoveAt(0);

        var otherTitle = Movie(Mapped(NewFile), "604", ("Primary", "p"));
        Assert.Null(await _service.ProcessAsync(otherTitle.Id, CancellationToken.None));

        var sameTitle = Movie(Mapped(NewFile).Replace("Remux", "WEB", StringComparison.Ordinal), "603", ("Primary", "fetched"));
        Assert.NotNull(await _service.ProcessAsync(sameTitle.Id, CancellationToken.None));
        Assert.Contains((sameTitle.Id, ImageType.Primary, (int?)null, "custom poster"), _saved);
    }

    [Fact]
    public void UpgradeWebhooksPutNfoAndArtworkFilesBackBeforeJellyfinScans()
    {
        var media = _dir.Sub("media").Replace('\\', '/');
        _config.PathMappings = "/movies => " + media;
        var folder = media + "/The Matrix (1999)";
        _dir.File("media/The Matrix (1999)/poster.jpg", "custom poster");
        _dir.File("media/The Matrix (1999)/movie.nfo", "<movie><title>My edit</title></movie>");
        _dir.File("media/The Matrix (1999)/The Matrix (1999) Bluray-1080p-thumb.jpg", "thumb");
        Movie(folder + "/The Matrix (1999) Bluray-1080p.mkv", "603", ("Primary", "custom poster"));

        // Radarr: delete-for-upgrade webhook, then it deletes the folder's files as the old copy's extras.
        var deleted = _service.HandleWebhook(new ArrEvent("MovieFileDelete", "Radarr", [OldFile], []));
        File.Delete(folder + "/poster.jpg");
        File.Delete(folder + "/movie.nfo");
        File.Delete(folder + "/The Matrix (1999) Bluray-1080p-thumb.jpg");

        // Import webhook: the files are back before Jellyfin has even seen the new file.
        var imported = _service.HandleWebhook(new ArrEvent("Download", "Radarr", [OldFile], [(OldFile, NewFile)]));

        Assert.Equal(1, deleted.Kept);
        Assert.Equal(3, imported.FilesPlaced);
        Assert.Equal("custom poster", File.ReadAllText(folder + "/poster.jpg"));
        Assert.Equal("<movie><title>My edit</title></movie>", File.ReadAllText(folder + "/movie.nfo"));
        Assert.Equal("thumb", File.ReadAllText(folder + "/The Matrix (1999) Remux-2160p-thumb.jpg"));
    }

    [Fact]
    public void SidecarsCanBeTurnedOff()
    {
        var media = _dir.Sub("media").Replace('\\', '/');
        _config.PathMappings = "/movies => " + media;
        _config.KeepSidecars = false;
        _dir.File("media/The Matrix (1999)/movie.nfo", "nfo");
        Movie(media + "/The Matrix (1999)/The Matrix (1999) Bluray-1080p.mkv", "603", ("Primary", "p"));

        _service.HandleWebhook(new ArrEvent("MovieFileDelete", "Radarr", [OldFile], []));

        Assert.Empty(_store.Entries().Single().Sidecars);
    }

    [Fact]
    public void UnknownPathsAreReported()
    {
        var result = _service.HandleWebhook(new ArrEvent("MovieFileDelete", "Radarr", ["/movies/Missing/missing.mkv"], []));

        Assert.Equal(["/data/Movies/Missing/missing.mkv"], result.NotFound);
        Assert.Empty(_store.Entries());
    }

    [Fact]
    public async Task MetadataAndLockedFieldsGoOntoTheNewCopy()
    {
        var old = Movie(Mapped(OldFile), "603", ("Primary", "p"));
        old.Overview = "My own overview";
        old.Tags = ["favourite"];
        old.LockedFields = [MetadataField.Overview];
        var cast = new List<PersonInfo> { new() { Name = "Keanu Reeves", Role = "Neo", Type = PersonKind.Actor, SortOrder = 0 } };
        _library.Setup(m => m.GetPeople(It.Is<BaseItem>(i => i.Id == old.Id))).Returns(cast);
        IReadOnlyList<PersonInfo>? savedPeople = null;
        _library
            .Setup(m => m.UpdatePeopleAsync(It.IsAny<BaseItem>(), It.IsAny<IReadOnlyList<PersonInfo>>(), It.IsAny<CancellationToken>()))
            .Callback((BaseItem _, IReadOnlyList<PersonInfo> people, CancellationToken _) => savedPeople = people)
            .Returns(Task.CompletedTask);

        _service.HandleWebhook(new ArrEvent("Download", "Radarr", [OldFile], [(OldFile, NewFile)]));
        _items.Remove(old);
        var upgrade = Movie(Mapped(NewFile), "603");
        upgrade.Overview = "Fetched overview";
        var restore = await _service.ProcessAsync(upgrade.Id, CancellationToken.None);

        Assert.True(restore!.Metadata);
        Assert.Equal("My own overview", upgrade.Overview);
        Assert.Equal(["favourite"], upgrade.Tags);
        Assert.Contains(MetadataField.Overview, upgrade.LockedFields);
        Assert.Equal(("Keanu Reeves", "Neo", PersonKind.Actor), (savedPeople!.Single().Name, savedPeople!.Single().Role, savedPeople!.Single().Type));
    }

    [Fact]
    public async Task MetadataCanBeTurnedOff()
    {
        _config.KeepMetadata = false;
        var old = Movie(Mapped(OldFile), "603", ("Primary", "p"));
        old.Overview = "My own overview";
        _service.HandleWebhook(new ArrEvent("Download", "Radarr", [OldFile], [(OldFile, NewFile)]));
        _items.Remove(old);
        var upgrade = Movie(Mapped(NewFile), "603");
        upgrade.Overview = "Fetched overview";

        var restore = await _service.ProcessAsync(upgrade.Id, CancellationToken.None);

        Assert.False(restore!.Metadata);
        Assert.Equal("Fetched overview", upgrade.Overview);
    }

    [Fact]
    public void UnknownPathsGetASuggestedMapping()
    {
        var media = _dir.Sub("media").Replace('\\', '/');
        Directory.CreateDirectory(media + "/Movies/The Matrix (1999)");
        _config.PathMappings = string.Empty;
        _library.Setup(m => m.GetVirtualFolders()).Returns([new VirtualFolderInfo { Locations = [media + "/Movies"] }]);

        var result = _service.HandleWebhook(new ArrEvent("MovieFileDelete", "Radarr", [OldFile], []));

        Assert.Equal(["/movies => " + media + "/Movies"], result.SuggestedMappings);
        Assert.Equal("/movies => " + media + "/Movies", _service.Suggestions().Single().Rule);
        Assert.Equal("/movies => " + media + "/Movies", _service.CheckPath(OldFile).Suggestion);

        // Once the mapping is configured, the suggestion goes and the path check finds the folder.
        _config.PathMappings = "/movies => " + media + "/Movies";
        Assert.Empty(_service.Suggestions());
        Assert.True(_service.CheckPath(OldFile).FolderExists);
    }

    [Fact]
    public void ReadOnlyMediaFoldersAreReported()
    {
        var media = _dir.Sub("media").Replace('\\', '/');
        _config.PathMappings = "/movies => " + media;
        var folder = media + "/The Matrix (1999)";
        _dir.File("media/The Matrix (1999)/movie.nfo", "nfo");
        Movie(folder + "/The Matrix (1999) Bluray-1080p.mkv", "603", ("Primary", "p"));
        _service.HandleWebhook(new ArrEvent("MovieFileDelete", "Radarr", [OldFile], []));
        File.Delete(folder + "/movie.nfo");

        // Something that can't be replaced sits where the file would go: a folder by that name.
        Directory.CreateDirectory(folder + "/movie.nfo.artworkkeeper.tmp");
        var imported = _service.HandleWebhook(new ArrEvent("Download", "Radarr", [OldFile], [(OldFile, NewFile)]));

        Assert.Equal((0, 1), (imported.FilesPlaced, imported.FilesNotWritten));
    }

    [Fact]
    public async Task ItemsNobodyWaitsForAreLeftAlone()
    {
        var item = Movie(Mapped(NewFile), "603", ("Primary", "p"));

        Assert.Null(await _service.ProcessAsync(item.Id, CancellationToken.None));
        Assert.Empty(_saved);
    }

    private static string Mapped(string path) => path.Replace("/movies", "/data/Movies", StringComparison.Ordinal);

    private Movie Movie(string path, string tmdb, params (string Type, string Content)[] images)
    {
        var movie = new Movie { Id = Guid.NewGuid(), Name = "The Matrix", ProductionYear = 1999, Path = path };
        movie.SetProviderId(MetadataProvider.Tmdb, tmdb);
        var index = new Dictionary<string, int>();
        movie.ImageInfos = [.. images.Select(i =>
        {
            var n = index.GetValueOrDefault(i.Type);
            index[i.Type] = n + 1;
            var file = _dir.File($"metadata/{movie.Id:N}/{i.Type}{n}.jpg", i.Content);
            return new ItemImageInfo { Type = Enum.Parse<ImageType>(i.Type), Path = file, DateModified = DateTime.UtcNow };
        })];
        _items.Add(movie);
        return movie;
    }
}
