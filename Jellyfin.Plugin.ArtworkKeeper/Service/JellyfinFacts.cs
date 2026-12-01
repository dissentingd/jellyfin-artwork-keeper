using Jellyfin.Plugin.ArtworkKeeper.Keeper;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.ArtworkKeeper.Service;

/// <summary>Reads what the keeper needs from Jellyfin items.</summary>
internal static class JellyfinFacts
{
    /// <summary>Whether an item is covered, and as what.</summary>
    /// <param name="item">The item.</param>
    /// <param name="includeEpisodes">Whether episodes are covered.</param>
    /// <returns>The kind, or null when the item isn't covered.</returns>
    public static ItemKind? KindOf(BaseItem item, bool includeEpisodes)
    {
        if (item.IsVirtualItem || item.ExtraType is not null)
        {
            return null;
        }

        return item switch
        {
            Movie => ItemKind.Movie,
            Episode when includeEpisodes => ItemKind.Episode,
            _ => null,
        };
    }

    /// <summary>Reads an item's facts.</summary>
    /// <param name="item">The item.</param>
    /// <param name="kind">Its kind.</param>
    /// <param name="libraryManager">Library manager (for the item's library).</param>
    /// <param name="internalMetadataPath">Jellyfin's internal metadata folder.</param>
    /// <returns>The facts.</returns>
    public static ItemFacts From(BaseItem item, ItemKind kind, ILibraryManager libraryManager, string internalMetadataPath)
    {
        IReadOnlyList<MatchKey> keys = item switch
        {
            Episode episode => MatchKey.ForEpisode(SeriesIds(episode), episode.ParentIndexNumber, episode.IndexNumber, episode.IndexNumberEnd),
            _ => MatchKey.ForMovie(item.ProviderIds ?? []),
        };

        return new ItemFacts(item.Id, kind, DisplayName(item), keys, LibraryOf(item, libraryManager), Images(item, internalMetadataPath));
    }

    /// <summary>Lists an item's local images with their per-type index (as Jellyfin numbers them).</summary>
    /// <param name="item">The item.</param>
    /// <param name="internalMetadataPath">Jellyfin's internal metadata folder.</param>
    /// <returns>The images.</returns>
    public static IReadOnlyList<ImageRef> Images(BaseItem item, string internalMetadataPath)
    {
        var result = new List<ImageRef>();
        var counts = new Dictionary<ImageType, int>();
        foreach (var info in item.ImageInfos ?? [])
        {
            var index = counts.GetValueOrDefault(info.Type);
            counts[info.Type] = index + 1;
            if (info.Type == ImageType.Chapter || !info.IsLocalFile || string.IsNullOrEmpty(info.Path))
            {
                continue;
            }

            result.Add(new ImageRef(info.Type.ToString(), index, info.Path, IsInternal(info.Path, internalMetadataPath)));
        }

        return result;
    }

    /// <summary>Whether a path is inside Jellyfin's internal metadata folder.</summary>
    /// <param name="path">The path.</param>
    /// <param name="internalMetadataPath">The folder.</param>
    /// <returns>True when inside.</returns>
    public static bool IsInternal(string path, string internalMetadataPath) =>
        !string.IsNullOrEmpty(internalMetadataPath)
        && Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(internalMetadataPath)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, string> SeriesIds(Episode episode)
    {
        try
        {
            return episode.Series?.ProviderIds ?? [];
        }
        catch (Exception ex) when (ex is NullReferenceException or InvalidOperationException)
        {
            // The series may already be gone when its episodes are announced as removed.
            return [];
        }
    }

    private static Guid? LibraryOf(BaseItem item, ILibraryManager libraryManager)
    {
        try
        {
            return libraryManager.GetCollectionFolders(item).FirstOrDefault()?.Id;
        }
        catch (Exception ex) when (ex is NullReferenceException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static string DisplayName(BaseItem item) => item switch
    {
        Episode e => FormattableString.Invariant($"{e.SeriesName} S{e.ParentIndexNumber ?? 0:00}E{e.IndexNumber ?? 0:00} {e.Name}").Trim(),
        _ when item.ProductionYear is { } year => FormattableString.Invariant($"{item.Name} ({year})"),
        _ => item.Name ?? string.Empty,
    };
}
