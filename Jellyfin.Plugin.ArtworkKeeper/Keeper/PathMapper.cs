namespace Jellyfin.Plugin.ArtworkKeeper.Keeper;

/// <summary>
/// Translates Radarr/Sonarr paths into Jellyfin's (they usually run in different containers with
/// different mount points). Rules are <c>from =&gt; to</c> prefixes, one per line; the longest
/// matching prefix wins; a path no rule matches is used as is. Either side may be a Windows path
/// (<c>D:\Movies</c>, <c>\\nas\media</c>): those match case-insensitively, and a Windows target
/// gets backslashes.
/// </summary>
public sealed class PathMapper
{
    private readonly List<Rule> _rules;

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
            .Select(p => new Rule(Normalise(p[0]), Normalise(p[1]), IsWindows(p[0]), IsWindows(p[1])))
            .OrderByDescending(r => r.From.Length)];
    }

    /// <summary>Gets the number of rules.</summary>
    public int Count => _rules.Count;

    /// <summary>Maps a path.</summary>
    /// <param name="path">A Radarr/Sonarr path.</param>
    /// <returns>The Jellyfin path.</returns>
    public string Map(string path)
    {
        var normalised = path.Replace('\\', '/');
        foreach (var rule in _rules)
        {
            var comparison = rule.FromWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (normalised.Equals(rule.From, comparison) || normalised.StartsWith(rule.From + "/", comparison))
            {
                var mapped = rule.To + normalised[rule.From.Length..];
                return rule.ToWindows ? mapped.Replace('/', '\\') : mapped;
            }
        }

        return path;
    }

    /// <summary>Whether a path is written Windows-style: a drive letter or a UNC share.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True for <c>D:\…</c>, <c>D:/…</c> or <c>\\server\…</c>.</returns>
    public static bool IsWindows(string path) =>
        (path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':') || path.StartsWith(@"\\", StringComparison.Ordinal);

    private static string Normalise(string prefix) => prefix.Replace('\\', '/').TrimEnd('/');

    private sealed record Rule(string From, string To, bool FromWindows, bool ToWindows);
}
