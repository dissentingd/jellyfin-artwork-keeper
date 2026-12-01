using Jellyfin.Plugin.ArtworkKeeper.Keeper;

namespace Jellyfin.Plugin.ArtworkKeeper.Tests;

public class MatchKeyTests
{
    [Fact]
    public void MovieKeysAreNormalisedAndSkipBlanks()
    {
        var keys = MatchKey.ForMovie(new Dictionary<string, string> { ["tmdb"] = " 603 ", ["Imdb"] = "TT0133093", ["Tvdb"] = "0" });

        Assert.Equal([new MatchKey("Tmdb", "603"), new MatchKey("Imdb", "tt0133093")], keys);
    }

    [Fact]
    public void FirstSharedProviderDecides()
    {
        var a = MatchKey.ForMovie(new Dictionary<string, string> { ["Tmdb"] = "1", ["Imdb"] = "tt1" });
        var differentTmdbSameImdb = MatchKey.ForMovie(new Dictionary<string, string> { ["Tmdb"] = "2", ["Imdb"] = "tt1" });
        var imdbOnly = MatchKey.ForMovie(new Dictionary<string, string> { ["Imdb"] = "tt1" });

        Assert.False(MatchKey.Matches(a, differentTmdbSameImdb));
        Assert.True(MatchKey.Matches(a, imdbOnly));
        Assert.False(MatchKey.Matches(a, []));
    }

    [Fact]
    public void EpisodesMatchOnSeriesAndNumbering()
    {
        var series = new Dictionary<string, string> { ["Tvdb"] = "81189" };
        var s1e2 = MatchKey.ForEpisode(series, 1, 2, null);

        Assert.Equal([new MatchKey("Tvdb", "81189/S01E02")], s1e2);
        Assert.True(MatchKey.Matches(s1e2, MatchKey.ForEpisode(series, 1, 2, 2)));
        Assert.False(MatchKey.Matches(s1e2, MatchKey.ForEpisode(series, 1, 3, null)));
        Assert.False(MatchKey.Matches(s1e2, MatchKey.ForEpisode(series, 1, 2, 3)));
        Assert.Empty(MatchKey.ForEpisode(series, null, 2, null));
    }
}
