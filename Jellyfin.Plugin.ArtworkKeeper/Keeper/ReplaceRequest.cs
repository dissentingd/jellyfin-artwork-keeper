using System.Text.Json;

namespace Jellyfin.Plugin.ArtworkKeeper.Keeper;

/// <summary>
/// Reads the generic "file replaced" payload, for tools other than Radarr/Sonarr (Tdarr, Unmanic,
/// FileBot, scripts) that replace or rename media files. JSON property casing is not relied on.
/// <list type="bullet">
/// <item><c>{"old": "/m/a.avi", "new": "/m/a.mkv"}</c>: keep the old file's artwork and put it on
/// the new file's item.</item>
/// <item><c>{"old": "/m/a.avi"}</c>: keep it now, before the file is replaced; a later call with
/// <c>new</c> (or the same-folder match) says where it goes.</item>
/// <item>Several at once: <c>{"files": [{"old": …, "new": …}, …]}</c> or a top-level array.</item>
/// </list>
/// An optional <c>source</c> names the tool in logs and the status page.
/// </summary>
public static class ReplaceRequest
{
    /// <summary>Parses a payload.</summary>
    /// <param name="json">The request body.</param>
    /// <returns>The event.</returns>
    /// <exception cref="JsonException">The body isn't JSON, or a file has no <c>old</c> path.</exception>
    public static ArrEvent Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        IEnumerable<JsonElement> files = root.ValueKind switch
        {
            JsonValueKind.Array => root.EnumerateArray().ToList(),
            JsonValueKind.Object when ArrWebhook.Obj(root, "files") is { ValueKind: JsonValueKind.Array } => ArrWebhook.Arr(root, "files"),
            JsonValueKind.Object => [root],
            _ => throw new JsonException("Expected a JSON object or array."),
        };

        var keep = new List<string>();
        var moves = new List<(string, string)>();
        var replaced = false;
        foreach (var file in files)
        {
            var old = ArrWebhook.Str(file, "old") ?? throw new JsonException("Each file needs an \"old\" path.");
            var replacement = ArrWebhook.Str(file, "new");
            if (replacement is null)
            {
                keep.Add(old);
            }
            else if (!ArrWebhook.SamePath(old, replacement))
            {
                // Same path: Jellyfin keeps the item (its id comes from the path), nothing to do.
                replaced = true;
                keep.Add(old);
                moves.Add((old, replacement));
            }
        }

        var source = root.ValueKind == JsonValueKind.Object ? ArrWebhook.Str(root, "source") : null;
        return new ArrEvent(replaced ? "Replace" : "Keep", source ?? "Script", keep, moves);
    }
}
