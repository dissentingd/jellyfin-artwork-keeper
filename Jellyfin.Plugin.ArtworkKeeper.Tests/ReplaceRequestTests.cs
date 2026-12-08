using System.Text.Json;
using Jellyfin.Plugin.ArtworkKeeper.Keeper;

namespace Jellyfin.Plugin.ArtworkKeeper.Tests;

public class ReplaceRequestTests
{
    [Fact]
    public void ReplaceKeepsAndMoves()
    {
        var e = ReplaceRequest.Parse("""{"old":"/movies/A (1999)/A.avi","new":"/movies/A (1999)/A.mkv","source":"Tdarr"}""");

        Assert.Equal("Replace", e.EventType);
        Assert.Equal("Tdarr", e.Source);
        Assert.Equal(["/movies/A (1999)/A.avi"], e.Keep);
        Assert.Equal([("/movies/A (1999)/A.avi", "/movies/A (1999)/A.mkv")], e.Moves);
    }

    [Fact]
    public void OldAloneOnlyKeeps()
    {
        var e = ReplaceRequest.Parse("""{"Old":"/movies/a.avi"}""");

        Assert.Equal("Keep", e.EventType);
        Assert.Equal("Script", e.Source);
        Assert.Equal(["/movies/a.avi"], e.Keep);
        Assert.Empty(e.Moves);
    }

    [Fact]
    public void SamePathIsNothingToDo()
    {
        var e = ReplaceRequest.Parse("""{"old":"/movies/a.mkv","new":"/movies/a.mkv"}""");

        Assert.True(e.IsEmpty);
    }

    [Fact]
    public void FilesListAndTopLevelArrayCarrySeveral()
    {
        var list = ReplaceRequest.Parse("""{"source":"FileBot","files":[{"old":"/tv/a.mkv","new":"/tv/b.mkv"},{"old":"/tv/c.mkv"}]}""");
        var array = ReplaceRequest.Parse("""[{"old":"/tv/a.mkv","new":"/tv/b.mkv"},{"old":"/tv/c.mkv"}]""");

        foreach (var e in new[] { list, array })
        {
            Assert.Equal(["/tv/a.mkv", "/tv/c.mkv"], e.Keep);
            Assert.Equal([("/tv/a.mkv", "/tv/b.mkv")], e.Moves);
        }

        Assert.Equal("FileBot", list.Source);
        Assert.Equal("Script", array.Source);
    }

    [Theory]
    [InlineData("""{"new":"/movies/a.mkv"}""")]
    [InlineData("""{"files":[{"old":"/a.mkv"},{"old":""}]}""")]
    [InlineData("\"/movies/a.mkv\"")]
    [InlineData("old=/movies/a.mkv")]
    public void BadPayloadsThrow(string json) => Assert.ThrowsAny<JsonException>(() => ReplaceRequest.Parse(json));
}
