namespace Jellyfin.Plugin.ArtworkKeeper.Keeper;

/// <summary>A person credited on a kept item.</summary>
public sealed class KeptPerson
{
    /// <summary>Gets or sets the name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the role (character, for actors).</summary>
    public string? Role { get; set; }

    /// <summary>Gets or sets the kind (Jellyfin's <c>PersonKind</c>: Actor, Director, Writer…).</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>Gets or sets the billing order.</summary>
    public int? SortOrder { get; set; }
}

/// <summary>
/// A replaced item's metadata, as Jellyfin had it: what an NFO would hold, plus the fields the user
/// locked. Put on the new item so hand edits survive even where no NFO can be written next to the
/// media (read-only media, or a library that doesn't save NFOs).
/// </summary>
public sealed class KeptMetadata
{
    /// <summary>Gets or sets the title.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets the original title.</summary>
    public string? OriginalTitle { get; set; }

    /// <summary>Gets or sets the sort title the user set.</summary>
    public string? ForcedSortName { get; set; }

    /// <summary>Gets or sets the overview.</summary>
    public string? Overview { get; set; }

    /// <summary>Gets or sets the tagline.</summary>
    public string? Tagline { get; set; }

    /// <summary>Gets or sets the parental rating.</summary>
    public string? OfficialRating { get; set; }

    /// <summary>Gets or sets the custom rating.</summary>
    public string? CustomRating { get; set; }

    /// <summary>Gets or sets the home page.</summary>
    public string? HomePageUrl { get; set; }

    /// <summary>Gets or sets the community rating.</summary>
    public float? CommunityRating { get; set; }

    /// <summary>Gets or sets the critic rating.</summary>
    public float? CriticRating { get; set; }

    /// <summary>Gets or sets the premiere date.</summary>
    public DateTime? PremiereDate { get; set; }

    /// <summary>Gets or sets the end date.</summary>
    public DateTime? EndDate { get; set; }

    /// <summary>Gets or sets the production year.</summary>
    public int? ProductionYear { get; set; }

    /// <summary>Gets or sets the genres.</summary>
    public List<string> Genres { get; set; } = [];

    /// <summary>Gets or sets the tags.</summary>
    public List<string> Tags { get; set; } = [];

    /// <summary>Gets or sets the studios.</summary>
    public List<string> Studios { get; set; } = [];

    /// <summary>Gets or sets the production locations.</summary>
    public List<string> ProductionLocations { get; set; } = [];

    /// <summary>Gets or sets the provider ids (a hand-fixed match included).</summary>
    public Dictionary<string, string> ProviderIds { get; set; } = [];

    /// <summary>Gets or sets the fields the user locked (Jellyfin's <c>MetadataField</c> names).</summary>
    public List<string> LockedFields { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the whole item was locked.</summary>
    public bool IsLocked { get; set; }

    /// <summary>Gets or sets the people.</summary>
    public List<KeptPerson> People { get; set; } = [];
}
