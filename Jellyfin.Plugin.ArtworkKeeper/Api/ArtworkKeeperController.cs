using Jellyfin.Plugin.ArtworkKeeper.Keeper;
using Jellyfin.Plugin.ArtworkKeeper.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ArtworkKeeper.Api;

/// <summary>Admin endpoints behind the settings page.</summary>
/// <param name="store">The artwork store.</param>
/// <param name="context">The plugin's settings.</param>
[ApiController]
[Route("ArtworkKeeper")]
[Authorize(Policy = "RequiresElevation")]
public class ArtworkKeeperController(ArtworkStore store, IKeeperContext context) : ControllerBase
{
    /// <summary>Gets the store's state: where it is, what's mirrored, what's waiting, what was restored.</summary>
    /// <returns>The status.</returns>
    [HttpGet("Status")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<KeeperStatus> GetStatus()
    {
        var window = context.Options().Window;
        return new KeeperStatus(
            store.Root,
            context.StorePath() != store.Root,
            store.MirrorCount(),
            store.LastSync(),
            [.. store.Snapshots().Select(s => new WaitingSnapshot(s.Name, s.ItemId, s.RemovedAt, s.RemovedAt + window, s.Images.Count))],
            store.Restores());
    }
}

/// <summary>The store's state.</summary>
/// <param name="StorePath">Where the store is.</param>
/// <param name="RestartNeeded">True when the configured store path differs from the one in use.</param>
/// <param name="MirroredItems">Items with mirrored artwork.</param>
/// <param name="LastSync">The last full mirror pass.</param>
/// <param name="Waiting">Removed items' artwork waiting for a replacement.</param>
/// <param name="Restores">Latest restores.</param>
public sealed record KeeperStatus(
    string StorePath,
    bool RestartNeeded,
    int MirroredItems,
    SyncSummary? LastSync,
    IReadOnlyList<WaitingSnapshot> Waiting,
    IReadOnlyList<RestoreRecord> Restores);

/// <summary>A removed item's artwork waiting for a replacement.</summary>
/// <param name="Name">Title.</param>
/// <param name="ItemId">Removed item's id.</param>
/// <param name="RemovedAt">When it was removed.</param>
/// <param name="ExpiresAt">When the artwork will be dropped.</param>
/// <param name="Images">Images kept.</param>
public sealed record WaitingSnapshot(string Name, Guid ItemId, DateTime? RemovedAt, DateTime? ExpiresAt, int Images);
