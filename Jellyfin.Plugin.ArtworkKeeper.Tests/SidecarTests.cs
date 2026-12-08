using Jellyfin.Plugin.ArtworkKeeper.Keeper;

namespace Jellyfin.Plugin.ArtworkKeeper.Tests;

public sealed class SidecarTests : IDisposable
{
    private static readonly DateTime _t0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void EpisodeKeepsOnlyFilesNamedAfterIt()
    {
        var season = "TV/Show/Season 01/";
        var episode = _dir.File(season + "Show - S01E02 - Two [HDTV].mkv", "video");
        _dir.File(season + "Show - S01E02 - Two [HDTV]-thumb.jpg", "thumb");
        _dir.File(season + "Show - S01E02 - Two [HDTV].nfo", "nfo");
        _dir.File(season + "Show - S01E02 - Two [HDTV].en.srt", "subs");
        _dir.File(season + "Show - S01E02 - Two [HDTV] part 2.jpg", "not ours");
        _dir.File(season + "Show - S01E03 - Three [HDTV]-thumb.jpg", "another episode");
        _dir.File(season + "folder.jpg", "season poster");

        var found = Sidecars.Find(episode, includeFolderFiles: false);

        Assert.Equal(
            new[] { "-thumb.jpg", ".nfo" }.Order(),
            found.Select(f => f.Suffix).Order());
    }

    [Fact]
    public void MovieInOwnFolderKeepsFolderFilesToo()
    {
        var folder = "Movies/Film (2025)/";
        var movie = _dir.File(folder + "Film (2025) WEBDL-1080p.mkv", "video");
        _dir.File(folder + "poster.jpg", "poster");
        _dir.File(folder + "movie.nfo", "nfo");
        _dir.File(folder + "Film (2025) WEBDL-1080p.nfo", "radarr nfo");
        _dir.File(folder + "Film (2025) WEBDL-1080p.en.srt", "subs");
        File.Delete(movie); // Radarr deletes the old file before the webhook.

        var found = Sidecars.Find(movie, includeFolderFiles: true);

        Assert.Equal(
            new[] { "Film (2025) WEBDL-1080p.nfo|.nfo", "movie.nfo|", "poster.jpg|" }.Order(),
            found.Select(f => $"{Path.GetFileName(f.Path)}|{f.Suffix}").Order());
    }

    [Fact]
    public void DestinationRenamesFilesNamedAfterTheMediaOnly()
    {
        var newPath = Path.Combine("m", "Film (2025) Bluray-2160p.mkv");

        Assert.Equal(Path.Combine("m", "Film (2025) Bluray-2160p-thumb.jpg"), Sidecars.Destination("Film (2025) WEBDL-1080p-thumb.jpg", "-thumb.jpg", newPath));
        Assert.Equal(Path.Combine("m", "poster.jpg"), Sidecars.Destination("poster.jpg", null, newPath));
    }

    [Fact]
    public void KeptSidecarsArePutBackRenamedWithoutOverwriting()
    {
        var folder = "Movies/Film (2025)/";
        var oldMovie = _dir.Sub(folder + "Film (2025) WEBDL-1080p.mkv");
        var poster = _dir.File(folder + "poster.jpg", "custom poster");
        var nfo = _dir.File(folder + "movie.nfo", "<movie>edited</movie>");
        var named = _dir.File(folder + "Film (2025) WEBDL-1080p.nfo", "<movie>radarr</movie>");
        var store = new KeptArtworkStore(_dir.Sub("store"));
        var facts = new ItemFacts(Guid.NewGuid(), ItemKind.Movie, "Film (2025)", [new("Tmdb", "1")], null, []);

        var entry = store.Keep(facts, oldMovie, _t0, "Radarr MovieFileDelete", Sidecars.Find(oldMovie, includeFolderFiles: true));

        // Radarr deletes the folder's files with the old movie file; Jellyfin has written nothing yet,
        // except a new movie.nfo already in place, which must survive.
        File.Delete(poster);
        File.Delete(named);
        File.WriteAllText(nfo, "<movie>new</movie>");
        var newMovie = _dir.File(folder + "Film (2025) Bluray-2160p.mkv", "new video");

        Assert.NotNull(entry);
        Assert.Equal(3, entry.Sidecars.Count);
        Assert.Equal(new SidecarPlacement(2, 0), store.PlaceSidecars(entry, newMovie));
        Assert.Equal("custom poster", File.ReadAllText(poster));
        Assert.Equal("<movie>radarr</movie>", File.ReadAllText(_dir.Sub(folder + "Film (2025) Bluray-2160p.nfo")));
        Assert.Equal("<movie>new</movie>", File.ReadAllText(nfo));
        Assert.False(File.Exists(named));
        Assert.Empty(Directory.EnumerateFiles(_dir.Sub(folder), "*.tmp"));

        // Repeating is harmless.
        Assert.Equal(new SidecarPlacement(0, 0), store.PlaceSidecars(entry, newMovie));
    }

    [Fact]
    public void SidecarsAloneAreWorthKeeping()
    {
        var episode = _dir.Sub("TV/Show/Season 01/Show - S01E01.mkv");
        _dir.File("TV/Show/Season 01/Show - S01E01.nfo", "nfo");
        var store = new KeptArtworkStore(_dir.Sub("store"));
        var facts = new ItemFacts(Guid.NewGuid(), ItemKind.Episode, "Show S01E01", [new("Tvdb", "1/S01E01")], null, []);

        var entry = store.Keep(facts, episode, _t0, "delete", Sidecars.Find(episode, includeFolderFiles: false));

        Assert.NotNull(entry);
        Assert.Single(new KeptArtworkStore(_dir.Sub("store")).Entries().Single().Sidecars);
    }
}
