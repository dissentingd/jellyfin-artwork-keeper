using System.Text.Json;
using Jellyfin.Plugin.ArtworkKeeper.Keeper;

namespace Jellyfin.Plugin.ArtworkKeeper.Tests;

public class ArrWebhookTests
{
    [Fact]
    public void RadarrDeleteForUpgradeKeepsTheOldFile()
    {
        var e = ArrWebhook.Parse("""
            {"eventType":"MovieFileDelete","deleteReason":"upgrade","instanceName":"Radarr",
             "movie":{"id":1,"title":"The Matrix","year":1999,"tmdbId":603,"folderPath":"/movies/The Matrix (1999)"},
             "movieFile":{"id":7,"relativePath":"The Matrix (1999) Bluray-1080p.mkv","path":"/movies/The Matrix (1999)/The Matrix (1999) Bluray-1080p.mkv"}}
            """);

        Assert.Equal("Radarr", e.Source);
        Assert.Equal(["/movies/The Matrix (1999)/The Matrix (1999) Bluray-1080p.mkv"], e.Keep);
        Assert.Empty(e.Moves);
    }

    [Fact]
    public void RadarrUpgradeImportKeepsAndMovesEachReplacedFile()
    {
        var e = ArrWebhook.Parse("""
            {"eventType":"Download","isUpgrade":true,
             "movie":{"id":1,"title":"The Matrix"},
             "movieFile":{"path":"/movies/The Matrix (1999)/The Matrix (1999) Remux-2160p.mkv"},
             "deletedFiles":[{"path":"/movies/The Matrix (1999)/The Matrix (1999) Bluray-1080p.mkv","recycleBinPath":"/recycle/x.mkv"}]}
            """);

        Assert.Equal(["/movies/The Matrix (1999)/The Matrix (1999) Bluray-1080p.mkv"], e.Keep);
        Assert.Equal([("/movies/The Matrix (1999)/The Matrix (1999) Bluray-1080p.mkv", "/movies/The Matrix (1999)/The Matrix (1999) Remux-2160p.mkv")], e.Moves);
    }

    [Fact]
    public void SonarrUpgradeImportAndCasingDoNotMatter()
    {
        var e = ArrWebhook.Parse("""
            {"EventType":"download","Series":{"Title":"Show","TvdbId":1},"Episodes":[{"SeasonNumber":1,"EpisodeNumber":2}],
             "EpisodeFile":{"Path":"/tv/Show/Season 01/Show - S01E02 - Two WEBDL-1080p.mkv"},
             "DeletedFiles":[{"Path":"/tv/Show/Season 01/Show - S01E02 - Two HDTV-720p.mkv"}]}
            """);

        Assert.Equal("Sonarr", e.Source);
        Assert.Single(e.Moves);
        Assert.Equal("/tv/Show/Season 01/Show - S01E02 - Two WEBDL-1080p.mkv", e.Moves[0].To);
    }

    [Fact]
    public void FirstImportHasNothingToKeep()
    {
        var e = ArrWebhook.Parse("""{"eventType":"Download","isUpgrade":false,"movie":{},"movieFile":{"path":"/movies/a.mkv"},"deletedFiles":[]}""");

        Assert.True(e.IsEmpty);
    }

    [Fact]
    public void RenameMovesEachFile()
    {
        var e = ArrWebhook.Parse("""
            {"eventType":"Rename","series":{"title":"Show"},
             "renamedEpisodeFiles":[{"previousPath":"/tv/Show/S01/old.mkv","path":"/tv/Show/Season 01/new.mkv"},
                                    {"previousPath":"/tv/Show/S01/same.mkv","path":"/tv/Show/S01/same.mkv"}]}
            """);

        Assert.Equal(["/tv/Show/S01/old.mkv"], e.Keep);
        Assert.Equal([("/tv/Show/S01/old.mkv", "/tv/Show/Season 01/new.mkv")], e.Moves);
    }

    [Theory]
    [InlineData("""{"eventType":"Test","movie":{"id":1}}""")]
    [InlineData("""{"eventType":"Grab","movie":{"id":1}}""")]
    [InlineData("""{"eventType":"Health","level":"warning"}""")]
    public void OtherEventsAreEmpty(string json) => Assert.True(ArrWebhook.Parse(json).IsEmpty);

    [Fact]
    public void NonJsonThrows() => Assert.ThrowsAny<JsonException>(() => ArrWebhook.Parse("eventType=Test"));
}
