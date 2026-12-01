namespace Jellyfin.Plugin.ArtworkKeeper.Keeper;

/// <summary>
/// One provider's id for a title. For an episode the value is the series' id plus the season and
/// episode numbers (<c>12345/S01E02</c>), since episode-level ids are often missing.
/// </summary>
/// <param name="Provider">Provider name: <c>Tmdb</c>, <c>Imdb</c> or <c>Tvdb</c>.</param>
/// <param name="Value">Normalised id.</param>
public sealed record MatchKey(string Provider, string Value)
{
    /// <summary>Providers in the order they decide a match.</summary>
    public static readonly IReadOnlyList<string> Precedence = ["Tmdb", "Imdb", "Tvdb"];

    /// <summary>Builds a movie's keys from its provider ids.</summary>
    /// <param name="providerIds">Provider name → id (Jellyfin's <c>ProviderIds</c>).</param>
    /// <returns>The keys, in precedence order.</returns>
    public static IReadOnlyList<MatchKey> ForMovie(IReadOnlyDictionary<string, string> providerIds) =>
        [.. Precedence
            .Select(p => (Provider: p, Id: Normalise(Lookup(providerIds, p))))
            .Where(x => x.Id is not null)
            .Select(x => new MatchKey(x.Provider, x.Id!))];

    /// <summary>Builds an episode's keys from its series' provider ids and its numbering.</summary>
    /// <param name="seriesProviderIds">The series' provider ids.</param>
    /// <param name="season">Season number.</param>
    /// <param name="episode">Episode number.</param>
    /// <param name="episodeEnd">Last episode number, for a multi-episode file.</param>
    /// <returns>The keys, or none when the numbering is unknown.</returns>
    public static IReadOnlyList<MatchKey> ForEpisode(IReadOnlyDictionary<string, string> seriesProviderIds, int? season, int? episode, int? episodeEnd)
    {
        if (season is null || episode is null)
        {
            return [];
        }

        var suffix = FormattableString.Invariant($"S{season:00}E{episode:00}");
        if (episodeEnd is { } end && end != episode)
        {
            suffix += FormattableString.Invariant($"-E{end:00}");
        }

        return [.. ForMovie(seriesProviderIds).Select(k => k with { Value = $"{k.Value}/{suffix}" })];
    }

    /// <summary>
    /// Whether two sets of keys describe the same title. The first provider both have decides
    /// (TMDb, then IMDb, then TVDb), so a title matched to a different TMDb entry is never taken for
    /// the same one just because a lower-ranked id agrees.
    /// </summary>
    /// <param name="a">First item's keys.</param>
    /// <param name="b">Second item's keys.</param>
    /// <returns>True when they match.</returns>
    public static bool Matches(IReadOnlyList<MatchKey> a, IReadOnlyList<MatchKey> b)
    {
        foreach (var provider in Precedence)
        {
            var x = a.FirstOrDefault(k => k.Provider == provider);
            var y = b.FirstOrDefault(k => k.Provider == provider);
            if (x is not null && y is not null)
            {
                return x.Value == y.Value;
            }
        }

        return false;
    }

    private static string? Lookup(IReadOnlyDictionary<string, string> ids, string provider) =>
        ids.FirstOrDefault(kv => string.Equals(kv.Key, provider, StringComparison.OrdinalIgnoreCase)).Value;

    private static string? Normalise(string? id)
    {
        var trimmed = id?.Trim();
        return string.IsNullOrEmpty(trimmed) || trimmed == "0" ? null : trimmed.ToLowerInvariant();
    }
}
