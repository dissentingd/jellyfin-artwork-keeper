namespace Jellyfin.Plugin.ArtworkKeeper.Keeper;

/// <summary>A file next to a media file worth keeping when the media file is replaced.</summary>
/// <param name="Path">Where it is.</param>
/// <param name="Suffix">For a file named after the media file, what follows the media file's name
/// (<c>-thumb.jpg</c>, <c>.nfo</c>); null for a folder-wide file (<c>poster.jpg</c>, <c>movie.nfo</c>),
/// which keeps its own name.</param>
public sealed record SidecarRef(string Path, string? Suffix);

/// <summary>
/// Finds the NFO and artwork files that belong to a media file. Radarr and Sonarr delete these with
/// the old file on an upgrade (they adopt them as extras on rescan), and files named after the media
/// file stop matching once it's renamed.
/// </summary>
public static class Sidecars
{
    /// <summary>Extensions treated as sidecars: metadata and artwork, not subtitles or media.</summary>
    public static readonly IReadOnlySet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".nfo", ".jpg", ".jpeg", ".png", ".webp", ".gif", ".tbn",
    };

    /// <summary>Files larger than this aren't kept (nothing legitimate is; it guards against surprises).</summary>
    public const long MaxBytes = 50L * 1024 * 1024;

    /// <summary>Finds a media file's sidecars. The media file itself may already be gone.</summary>
    /// <param name="mediaPath">The media file.</param>
    /// <param name="includeFolderFiles">Also take folder-wide files — only right when the folder holds
    /// this one title (a movie in its own folder), never for an episode in a season folder.</param>
    /// <returns>The sidecars.</returns>
    public static IReadOnlyList<SidecarRef> Find(string mediaPath, bool includeFolderFiles)
    {
        var dir = Path.GetDirectoryName(mediaPath);
        if (dir is null || !Directory.Exists(dir))
        {
            return [];
        }

        var baseName = Path.GetFileNameWithoutExtension(mediaPath);
        var result = new List<SidecarRef>();
        foreach (var file in Directory.EnumerateFiles(dir))
        {
            var name = Path.GetFileName(file);
            if (!Extensions.Contains(Path.GetExtension(name)) || new FileInfo(file).Length > MaxBytes)
            {
                continue;
            }

            if (name.Length > baseName.Length
                && name.StartsWith(baseName, StringComparison.Ordinal)
                && name[baseName.Length] is '.' or '-')
            {
                result.Add(new SidecarRef(file, name[baseName.Length..]));
            }
            else if (includeFolderFiles)
            {
                result.Add(new SidecarRef(file, null));
            }
        }

        return result;
    }

    /// <summary>Where a kept sidecar goes for the new media file.</summary>
    /// <param name="name">Its original file name.</param>
    /// <param name="suffix">Its suffix, if it was named after the old media file.</param>
    /// <param name="newMediaPath">The new media file.</param>
    /// <returns>The destination path.</returns>
    public static string Destination(string name, string? suffix, string newMediaPath)
    {
        var dir = Path.GetDirectoryName(newMediaPath) ?? string.Empty;
        return suffix is null
            ? Path.Combine(dir, name)
            : Path.Combine(dir, Path.GetFileNameWithoutExtension(newMediaPath) + suffix);
    }
}
