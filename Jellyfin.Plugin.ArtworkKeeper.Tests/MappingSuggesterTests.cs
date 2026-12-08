using Jellyfin.Plugin.ArtworkKeeper.Keeper;

namespace Jellyfin.Plugin.ArtworkKeeper.Tests;

public class MappingSuggesterTests
{
    private static readonly HashSet<string> _folders =
    [
        "/data/Movies/Film (1999)",
        "/mnt/media/TV/Show/Season 01",
        @"D:\Movies\Film (1999)",
    ];

    private static SuggestedMapping? Suggest(string path, params string[] roots) =>
        MappingSuggester.Suggest(path, roots, _folders.Contains);

    [Fact]
    public void FindsTheMovieFolderUnderALibrary()
    {
        var s = Suggest("/movies/Film (1999)/Film.mkv", "/data/TV", "/data/Movies");

        Assert.Equal("/movies => /data/Movies", s?.Rule);
        Assert.Equal("/movies/Film (1999)/Film.mkv", s?.Example);
    }

    [Fact]
    public void KeepsAsMuchOfThePathAsMatches()
    {
        // Only "/tv" goes: the library folder holds TV/Show/…, so "TV" must stay.
        var s = Suggest("/tv/TV/Show/Season 01/e.mkv", "/mnt/media");

        Assert.Equal("/tv => /mnt/media", s?.Rule);
    }

    [Fact]
    public void WindowsLibraryAndArrPaths()
    {
        Assert.Equal(@"/movies => D:\Movies", Suggest("/movies/Film (1999)/Film.mkv", @"D:\Movies\")?.Rule);
        Assert.Equal(@"C:\Media\Films => /data/Movies", Suggest(@"C:\Media\Films\Film (1999)\Film.mkv", "/data/Movies")?.Rule);
    }

    [Fact]
    public void NoSuggestionWhenThePathAlreadyExistsOrNothingFits()
    {
        Assert.Null(Suggest("/data/Movies/Film (1999)/Film.mkv", "/data/Movies"));
        Assert.Null(Suggest("/movies/Other (2001)/Other.mkv", "/data/Movies"));
        Assert.Null(Suggest("Film.mkv", "/data/Movies"));
    }
}
