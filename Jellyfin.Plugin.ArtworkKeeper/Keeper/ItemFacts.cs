namespace Jellyfin.Plugin.ArtworkKeeper.Keeper;

/// <summary>The kinds of item whose artwork is kept.</summary>
public enum ItemKind
{
    /// <summary>A movie.</summary>
    Movie,

    /// <summary>A TV episode.</summary>
    Episode,
}

/// <summary>One of an item's images, as Jellyfin has it.</summary>
/// <param name="Type">Image type name (Jellyfin's <c>ImageType</c>, e.g. <c>Primary</c>, <c>Backdrop</c>).</param>
/// <param name="Index">Position among the item's images of that type (backdrops can have several).</param>
/// <param name="Path">Local file path.</param>
/// <param name="Internal">True when the file is in Jellyfin's internal metadata folder, which Jellyfin
/// deletes together with the item; false for artwork next to the media, which outlives it.</param>
public sealed record ImageRef(string Type, int Index, string Path, bool Internal);

/// <summary>What the keeper needs to know about a library item, independent of Jellyfin's types.</summary>
/// <param name="Id">Jellyfin item id.</param>
/// <param name="Kind">Movie or episode.</param>
/// <param name="Name">Display name, for logs and the status page.</param>
/// <param name="Keys">Identity keys used to recognise another copy of the same title.</param>
/// <param name="LibraryId">The library (collection folder) it belongs to, if known.</param>
/// <param name="Images">Its local images.</param>
public sealed record ItemFacts(
    Guid Id,
    ItemKind Kind,
    string Name,
    IReadOnlyList<MatchKey> Keys,
    Guid? LibraryId,
    IReadOnlyList<ImageRef> Images);
