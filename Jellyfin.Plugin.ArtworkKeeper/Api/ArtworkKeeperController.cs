using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.ArtworkKeeper.Keeper;
using Jellyfin.Plugin.ArtworkKeeper.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ArtworkKeeper.Api;

/// <summary>The Radarr/Sonarr webhook, the generic replace call, and admin endpoints behind the settings page.</summary>
/// <param name="service">The keeper service.</param>
/// <param name="store">Kept artwork.</param>
/// <param name="context">The plugin's settings.</param>
[ApiController]
[Route("ArtworkKeeper")]
[Authorize(Policy = "RequiresElevation")]
public class ArtworkKeeperController(KeeperService service, KeptArtworkStore store, IKeeperContext context) : ControllerBase
{
    /// <summary>
    /// Receives a Radarr or Sonarr webhook. Add it in Radarr/Sonarr under Settings → Connect →
    /// Webhook, with the URL shown on the plugin's settings page.
    /// </summary>
    /// <param name="key">The plugin's webhook key.</param>
    /// <returns>What was done.</returns>
    [HttpPost("Webhook")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public Task<ActionResult<WebhookResult>> Webhook([FromQuery] string? key) =>
        Receive(key, ArrWebhook.Parse, "Not a Radarr/Sonarr webhook payload.");

    /// <summary>
    /// Tells the plugin a media file is being, or was, replaced or renamed by any other tool (Tdarr,
    /// Unmanic, FileBot, a script). Body: <c>{"old": "…", "new": "…"}</c>; <c>new</c> may be left out
    /// to keep the artwork before the file is replaced, and <c>{"files": [ … ]}</c> sends several.
    /// Same key and path mappings as the Radarr/Sonarr webhook.
    /// </summary>
    /// <param name="key">The plugin's webhook key.</param>
    /// <returns>What was done.</returns>
    [HttpPost("Replace")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public Task<ActionResult<WebhookResult>> Replace([FromQuery] string? key) =>
        Receive(key, ReplaceRequest.Parse, "Expected {\"old\": \"…\", \"new\": \"…\"} or {\"files\": [ … ]}.");

    private async Task<ActionResult<WebhookResult>> Receive(string? key, Func<string, ArrEvent> parse, string badRequest)
    {
        if (!WebhookKey.Matches(context.Configuration.WebhookKey, key, Request.Headers.Authorization.ToString()))
        {
            return Unauthorized();
        }

        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        ArrEvent arrEvent;
        try
        {
            arrEvent = parse(body);
        }
        catch (JsonException)
        {
            return BadRequest(badRequest);
        }

        if (!context.Configuration.Enabled || arrEvent.IsEmpty)
        {
            return new WebhookResult(arrEvent.EventType, 0, 0, []);
        }

        return service.HandleWebhook(arrEvent);
    }

    /// <summary>Gets the kept artwork waiting for a new copy, and recent restores.</summary>
    /// <returns>The status.</returns>
    [HttpGet("Status")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<KeeperStatus> GetStatus()
    {
        var retention = TimeSpan.FromDays(Math.Max(1, context.Configuration.RetentionDays));
        return new KeeperStatus(
            [.. store.Entries().Select(e => new WaitingArtwork(e.Id, e.Name, e.OldPath, e.NewPath, e.Trigger, e.KeptAt, e.KeptAt + retention, e.Images.Count, e.Sidecars.Count, e.Metadata is not null))],
            store.Restores(),
            service.Suggestions());
    }

    /// <summary>Shows what the plugin makes of a Radarr/Sonarr path: the mapped path, the Jellyfin item there, and a suggested mapping if there's none.</summary>
    /// <param name="path">A media file path as Radarr/Sonarr sees it.</param>
    /// <returns>The result.</returns>
    [HttpGet("CheckPath")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult<PathCheck> CheckPath([FromQuery] string? path) =>
        string.IsNullOrWhiteSpace(path) ? BadRequest("Give a path.") : service.CheckPath(path.Trim());

    /// <summary>Discards kept artwork.</summary>
    /// <param name="id">Entry id.</param>
    /// <returns>No content, or not found.</returns>
    [HttpDelete("Kept/{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult Discard([FromRoute] Guid id) => store.Remove(id) ? NoContent() : NotFound();
}

/// <summary>Kept artwork and restore history.</summary>
/// <param name="Waiting">Artwork waiting for a new copy.</param>
/// <param name="Restores">Latest restores.</param>
/// <param name="Suggestions">Path mappings worked out from recent paths Jellyfin didn't know.</param>
public sealed record KeeperStatus(IReadOnlyList<WaitingArtwork> Waiting, IReadOnlyList<RestoreRecord> Restores, IReadOnlyList<SuggestedMapping> Suggestions);

/// <summary>A replaced item's artwork waiting for its new copy.</summary>
/// <param name="Id">Entry id.</param>
/// <param name="Name">Title.</param>
/// <param name="OldPath">Old media file.</param>
/// <param name="NewPath">New media file, if known.</param>
/// <param name="Trigger">What triggered it.</param>
/// <param name="KeptAt">When it was kept.</param>
/// <param name="ExpiresAt">When it will be dropped.</param>
/// <param name="Images">Images kept.</param>
/// <param name="Files">NFO/artwork files kept.</param>
/// <param name="Metadata">Whether its metadata was kept.</param>
public sealed record WaitingArtwork(Guid Id, string Name, string OldPath, string? NewPath, string Trigger, DateTime KeptAt, DateTime ExpiresAt, int Images, int Files, bool Metadata);
