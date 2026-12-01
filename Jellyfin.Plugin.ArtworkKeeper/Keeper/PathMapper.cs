namespace Jellyfin.Plugin.ArtworkKeeper.Keeper;

/// <summary>
/// Translates Radarr/Sonarr paths into Jellyfin's (they usually run in different containers with
/// different mount points). Rules are <c>from =&gt; to</c> prefixes, one per line; the longest
/// matching prefix wins; a path no rule matches is used as is.
/// </summary>
public sealed class PathMapper
{
    private readonly List<(string From, string To)> _rules;

    /// <summary>Initializes a new instance of the <see cref="PathMapper"/> class.</summary>
    /// <param name="rules">Rules text: lines of <c>from =&gt; to</c>; blank lines and <c>#</c> comments are ignored.</param>
    public PathMapper(string? rules)
    {
        _rules = [.. (rules ?? string.Empty)
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split("=>", 2, StringSplitOptions.TrimEntries))
            .Where(p => p.Length == 2 && p[0].Length > 0 && p[1].Length > 0)
            .Select(p => (Trim(p[0]), Trim(p[1])))
            .OrderByDescending(r => r.Item1.Length)];
    }

    /// <summary>Gets the number of rules.</summary>
    public int Count => _rules.Count;

    /// <summary>Maps a path.</summary>
    /// <param name="path">A Radarr/Sonarr path.</param>
    /// <returns>The Jellyfin path.</returns>
    public string Map(string path)
    {
        var normalised = path.Replace('\\', '/');
        foreach (var (from, to) in _rules)
        {
            if (normalised.Equals(from, StringComparison.Ordinal) || normalised.StartsWith(from + "/", StringComparison.Ordinal))
            {
                return to + normalised[from.Length..];
            }
        }

        return path;
    }

    private static string Trim(string prefix) => prefix.Replace('\\', '/').TrimEnd('/');
}
