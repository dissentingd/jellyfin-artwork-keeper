using Jellyfin.Plugin.ArtworkKeeper.Keeper;

namespace Jellyfin.Plugin.ArtworkKeeper.Tests;

public class PathMapperTests
{
    private readonly PathMapper _mapper = new("""
        # Radarr and Sonarr
        /movies => /data/Movies
        /movies/4k/ => /data/Movies4K/
        /tv=>/data/TV
        not a rule
        """);

    [Theory]
    [InlineData("/movies/A (1999)/a.mkv", "/data/Movies/A (1999)/a.mkv")]
    [InlineData("/movies/4k/A (1999)/a.mkv", "/data/Movies4K/A (1999)/a.mkv")]
    [InlineData("/tv/Show/S01/e.mkv", "/data/TV/Show/S01/e.mkv")]
    [InlineData("/moviesX/a.mkv", "/moviesX/a.mkv")]
    [InlineData("/other/a.mkv", "/other/a.mkv")]
    public void MapsLongestPrefixOnWholeFolders(string from, string to) => Assert.Equal(to, _mapper.Map(from));

    [Fact]
    public void IgnoresCommentsAndJunk() => Assert.Equal(3, _mapper.Count);

    [Fact]
    public void NoRulesLeavesPathsAlone() => Assert.Equal("/movies/a.mkv", new PathMapper(null).Map("/movies/a.mkv"));

    [Theory]
    [InlineData(@"C:\Media\Movies\A (1999)\a.mkv", @"D:\Movies\A (1999)\a.mkv")]
    [InlineData(@"c:\media\movies\A (1999)\a.mkv", @"D:\Movies\A (1999)\a.mkv")]
    [InlineData(@"\\nas\tv\Show\e.mkv", "/data/TV/Show/e.mkv")]
    [InlineData("/movies/A (1999)/a.mkv", @"\\server\Movies\A (1999)\a.mkv")]
    public void WindowsPathsMatchWithoutCaseAndKeepBackslashes(string from, string to)
    {
        var mapper = new PathMapper("""
            C:\Media\Movies => D:\Movies\
            \\nas\tv => /data/TV
            /movies => \\server\Movies
            """);

        Assert.Equal(to, mapper.Map(from));
    }

    [Fact]
    public void UnixPrefixesStayCaseSensitive() => Assert.Equal("/Movies/a.mkv", _mapper.Map("/Movies/a.mkv"));
}
