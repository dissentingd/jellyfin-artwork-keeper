using System.Text.Json;

namespace Jellyfin.Plugin.ArtworkKeeper.Keeper;

/// <summary>What a Radarr/Sonarr webhook tells us to do.</summary>
/// <param name="EventType">The event, as sent (e.g. <c>Download</c>, <c>MovieFileDelete</c>).</param>
/// <param name="Source">Radarr or Sonarr, as far as the payload shows.</param>
/// <param name="Keep">Old file paths whose Jellyfin item's artwork should be kept now.</param>
/// <param name="Moves">Old path → new path pairs: where the kept artwork should go.</param>
public sealed record ArrEvent(string EventType, string Source, IReadOnlyList<string> Keep, IReadOnlyList<(string From, string To)> Moves)
{
    /// <summary>Gets a value indicating whether the event needs no action (a test, a grab, health…).</summary>
    public bool IsEmpty => Keep.Count == 0 && Moves.Count == 0;
}

/// <summary>
/// Reads Radarr and Sonarr webhook payloads (v3+; JSON property and enum casing is not relied on).
/// Only the events that replace or move a media file matter:
/// <list type="bullet">
/// <item><c>MovieFileDelete</c>/<c>EpisodeFileDelete</c>: sent as the old file is deleted — during
/// an upgrade, before the new file is moved in. Keep the old item's artwork.</item>
/// <item><c>Download</c> (import): the new file's path, plus <c>deletedFiles</c> when it replaced
/// files. Keep those (if not already) and point them at the new file.</item>
/// <item><c>Rename</c>: <c>previousPath</c> → <c>path</c> for each renamed file.</item>
/// </list>
/// </summary>
public static class ArrWebhook
{
    /// <summary>Parses a payload.</summary>
    /// <param name="json">The request body.</param>
    /// <returns>The event.</returns>
    /// <exception cref="JsonException">The body isn't JSON.</exception>
    public static ArrEvent Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var eventType = Str(root, "eventType") ?? string.Empty;
        var source = Has(root, "movie") ? "Radarr" : Has(root, "series") ? "Sonarr" : "Unknown";
        var keep = new List<string>();
        var moves = new List<(string, string)>();

        switch (eventType.ToLowerInvariant())
        {
            case "moviefiledelete":
            case "episodefiledelete":
                if (Str(Obj(root, "movieFile") ?? Obj(root, "episodeFile"), "path") is { } deleted)
                {
                    keep.Add(deleted);
                }

                break;

            case "download":
                var newPath = Str(Obj(root, "movieFile") ?? Obj(root, "episodeFile"), "path");
                foreach (var old in Arr(root, "deletedFiles").Select(f => Str(f, "path")).OfType<string>())
                {
                    keep.Add(old);
                    if (newPath is not null && !SamePath(old, newPath))
                    {
                        moves.Add((old, newPath));
                    }
                }

                break;

            case "rename":
                foreach (var file in Arr(root, "renamedMovieFiles").Concat(Arr(root, "renamedEpisodeFiles")))
                {
                    if (Str(file, "previousPath") is { } from && Str(file, "path") is { } to && !SamePath(from, to))
                    {
                        keep.Add(from);
                        moves.Add((from, to));
                    }
                }

                break;
        }

        return new ArrEvent(eventType, source, keep, moves);
    }

    internal static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);

    private static bool Has(JsonElement e, string name) => Obj(e, name) is not null;

    internal static JsonElement? Obj(JsonElement? e, string name)
    {
        if (e is not { ValueKind: JsonValueKind.Object } o)
        {
            return null;
        }

        foreach (var p in o.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind != JsonValueKind.Null)
            {
                return p.Value;
            }
        }

        return null;
    }

    internal static string? Str(JsonElement? e, string name) =>
        Obj(e, name) is { ValueKind: JsonValueKind.String } v && v.GetString() is { Length: > 0 } s ? s : null;

    internal static IEnumerable<JsonElement> Arr(JsonElement e, string name) =>
        Obj(e, name) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray().ToList() : [];
}
