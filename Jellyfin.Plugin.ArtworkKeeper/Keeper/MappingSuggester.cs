namespace Jellyfin.Plugin.ArtworkKeeper.Keeper;

/// <summary>A path mapping worked out from a path Jellyfin didn't know.</summary>
/// <param name="From">Radarr/Sonarr's prefix.</param>
/// <param name="To">Jellyfin's prefix (a library folder).</param>
/// <param name="Example">The path it was worked out from.</param>
public sealed record SuggestedMapping(string From, string To, string Example)
{
    /// <summary>Gets the mapping as a rule line.</summary>
    public string Rule => $"{From} => {To}";
}

/// <summary>
/// Works out a missing path mapping. Radarr/Sonarr and Jellyfin usually see the same folders under
/// different prefixes (<c>/movies/Film (1999)/…</c> and <c>/data/Movies/Film (1999)/…</c>), so
/// dropping leading folders from the unknown path until the rest exists under one of Jellyfin's
/// library folders gives the mapping.
/// </summary>
public static class MappingSuggester
{
    /// <summary>Suggests a mapping for a path that has no Jellyfin item.</summary>
    /// <param name="path">The (unmapped) Radarr/Sonarr path of a media file.</param>
    /// <param name="libraryFolders">Jellyfin's library folders.</param>
    /// <param name="directoryExists">Checks a folder exists (Jellyfin's view).</param>
    /// <returns>The mapping, or null when none fits, or the path needs none.</returns>
    public static SuggestedMapping? Suggest(string path, IEnumerable<string> libraryFolders, Func<string, bool> directoryExists)
    {
        var windows = PathMapper.IsWindows(path);
        var segments = path.Replace('\\', '/').Split('/');

        // segments: [prefix…, folder…, file]. The media file's own folder must survive the drop.
        var folders = segments.Length - 1;
        if (folders < 2 || directoryExists(string.Join('/', segments[..folders])))
        {
            return null;
        }

        var roots = libraryFolders
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => (Original: r.TrimEnd('/', '\\'), Windows: PathMapper.IsWindows(r)))
            .Where(r => r.Original.Length > 0)
            .ToList();

        // Drop as few leading folders as possible: the longest remaining path is the surest match.
        for (var drop = 1; drop < folders; drop++)
        {
            var rest = string.Join('/', segments[drop..folders]);
            if (rest.Length == 0)
            {
                continue;
            }

            foreach (var (root, rootWindows) in roots)
            {
                var candidate = root + "/" + rest;
                if (directoryExists(rootWindows ? candidate.Replace('/', '\\') : candidate))
                {
                    var from = string.Join('/', segments[..drop]);
                    if (from.Length == 0)
                    {
                        // The dropped part was only the leading "/": nothing to map.
                        continue;
                    }

                    return new SuggestedMapping(windows ? from.Replace('/', '\\') : from, root, path);
                }
            }
        }

        return null;
    }
}
