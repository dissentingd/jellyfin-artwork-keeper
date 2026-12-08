using Jellyfin.Data.Enums;
using Jellyfin.Plugin.ArtworkKeeper.Keeper;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.ArtworkKeeper.Service;

/// <summary>Takes an item's metadata from Jellyfin, and puts it on another item.</summary>
internal static class MetadataCopier
{
    /// <summary>Reads an item's metadata and people.</summary>
    /// <param name="item">The item.</param>
    /// <param name="libraryManager">Library manager (people live there).</param>
    /// <returns>The metadata.</returns>
    public static KeptMetadata Snapshot(BaseItem item, ILibraryManager libraryManager) => new()
    {
        Name = item.Name,
        OriginalTitle = item.OriginalTitle,
        ForcedSortName = item.ForcedSortName,
        Overview = item.Overview,
        Tagline = item.Tagline,
        OfficialRating = item.OfficialRating,
        CustomRating = item.CustomRating,
        HomePageUrl = item.HomePageUrl,
        CommunityRating = item.CommunityRating,
        CriticRating = item.CriticRating,
        PremiereDate = item.PremiereDate,
        EndDate = item.EndDate,
        ProductionYear = item.ProductionYear,
        Genres = [.. item.Genres ?? []],
        Tags = [.. item.Tags ?? []],
        Studios = [.. item.Studios ?? []],
        ProductionLocations = [.. item.ProductionLocations ?? []],
        ProviderIds = new(item.ProviderIds ?? [], StringComparer.OrdinalIgnoreCase),
        LockedFields = [.. (item.LockedFields ?? []).Select(f => f.ToString())],
        IsLocked = item.IsLocked,
        People = [.. People(item, libraryManager).Select(p => new KeptPerson { Name = p.Name, Role = p.Role, Type = p.Type.ToString(), SortOrder = p.SortOrder })],
    };

    /// <summary>
    /// Puts kept metadata on an item. Fields the old item had replace the new item's; provider ids
    /// are merged (the old ones win); locked fields are added, so the user's edits stay protected
    /// from later refreshes. Doesn't save the item.
    /// </summary>
    /// <param name="item">The new item.</param>
    /// <param name="kept">The kept metadata.</param>
    /// <param name="libraryManager">Library manager (people live there).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    public static async Task ApplyAsync(BaseItem item, KeptMetadata kept, ILibraryManager libraryManager, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(kept.Name))
        {
            item.Name = kept.Name;
        }

        item.OriginalTitle = kept.OriginalTitle ?? item.OriginalTitle;
        item.ForcedSortName = kept.ForcedSortName ?? item.ForcedSortName;
        item.Overview = kept.Overview ?? item.Overview;
        item.Tagline = kept.Tagline ?? item.Tagline;
        item.OfficialRating = kept.OfficialRating ?? item.OfficialRating;
        item.CustomRating = kept.CustomRating ?? item.CustomRating;
        item.HomePageUrl = kept.HomePageUrl ?? item.HomePageUrl;
        item.CommunityRating = kept.CommunityRating ?? item.CommunityRating;
        item.CriticRating = kept.CriticRating ?? item.CriticRating;
        item.PremiereDate = kept.PremiereDate ?? item.PremiereDate;
        item.EndDate = kept.EndDate ?? item.EndDate;
        item.ProductionYear = kept.ProductionYear ?? item.ProductionYear;
        if (kept.Genres.Count > 0)
        {
            item.Genres = [.. kept.Genres];
        }

        if (kept.Tags.Count > 0)
        {
            item.Tags = [.. kept.Tags];
        }

        if (kept.Studios.Count > 0)
        {
            item.Studios = [.. kept.Studios];
        }

        if (kept.ProductionLocations.Count > 0)
        {
            item.ProductionLocations = [.. kept.ProductionLocations];
        }

        foreach (var (provider, id) in kept.ProviderIds)
        {
            item.SetProviderId(provider, id);
        }

        var locked = (item.LockedFields ?? []).ToHashSet();
        foreach (var name in kept.LockedFields)
        {
            if (Enum.TryParse<MetadataField>(name, out var field))
            {
                locked.Add(field);
            }
        }

        item.LockedFields = [.. locked];
        item.IsLocked |= kept.IsLocked;

        if (kept.People.Count > 0)
        {
            var people = kept.People
                .Select(p => new PersonInfo
                {
                    Name = p.Name,
                    Role = p.Role,
                    Type = Enum.TryParse<PersonKind>(p.Type, out var kind) ? kind : PersonKind.Unknown,
                    SortOrder = p.SortOrder,
                })
                .ToList();
            await libraryManager.UpdatePeopleAsync(item, people, cancellationToken).ConfigureAwait(false);
        }
    }

    private static IReadOnlyList<PersonInfo> People(BaseItem item, ILibraryManager libraryManager)
    {
        try
        {
            return libraryManager.GetPeople(item) ?? [];
        }
        catch (Exception ex) when (ex is NullReferenceException or InvalidOperationException or ArgumentException)
        {
            return [];
        }
    }
}
