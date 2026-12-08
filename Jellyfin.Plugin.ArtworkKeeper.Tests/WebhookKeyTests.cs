using System.Text;
using Jellyfin.Plugin.ArtworkKeeper.Api;

namespace Jellyfin.Plugin.ArtworkKeeper.Tests;

public class WebhookKeyTests
{
    private const string Key = "0123abcd";

    private static string Basic(string userPass) => "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(userPass));

    [Fact]
    public void QueryKeyWorks() => Assert.True(WebhookKey.Matches(Key, Key, null));

    [Theory]
    [InlineData("radarr:" + Key)]
    [InlineData(":" + Key)]
    public void BasicAuthPasswordWorksWithAnyUsername(string userPass) => Assert.True(WebhookKey.Matches(Key, null, Basic(userPass)));

    [Theory]
    [InlineData("wrong", null)]
    [InlineData(null, "Basic bm90LWJhc2U2NA==")]
    [InlineData(null, "Basic !!!")]
    [InlineData(null, "MediaBrowser Token=\"0123abcd\"")]
    [InlineData(null, null)]
    public void AnythingElseIsRefused(string? query, string? authorization) => Assert.False(WebhookKey.Matches(Key, query, authorization));

    [Fact]
    public void NoKeyConfiguredRefusesEverything() => Assert.False(WebhookKey.Matches(string.Empty, string.Empty, Basic("a:")));
}
