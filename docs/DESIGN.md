# Design

## Why webhooks

In Jellyfin 12.4, `LibraryManager.DeleteItem` deletes an item's internal metadata folder (where
downloaded and hand-picked artwork lives) **before** it raises `ItemRemoved`. No event fires earlier,
so a plugin that waits for Jellyfin to notice a replaced file is always too late.

Radarr and Sonarr know earlier. Their webhooks fire when they replace or rename a file, and Jellyfin
hasn't scanned the change yet, so the old item and its artwork still exist. Keeping only the items a
webhook names keeps the store tiny. Using Jellyfin's own APIs in-process means it doesn't matter where
artwork lives (metadata folder or next to the media), which drive, or mergerfs.

(The `hardlink-mirror` branch has the earlier approach: hard-link every item's artwork ahead of
time. It covers swaps by hand but needs the store on the same filesystem as the artwork, which fails
for artwork saved next to media on pooled drives.)

## Events used

Payloads from Radarr/Sonarr v3+ (`src/NzbDrone.Core/Notifications/Webhook/`). Property and enum casing
is not relied on.

| Event | Sent | Used |
|---|---|---|
| `MovieFileDelete` / `EpisodeFileDelete` (`deleteReason: upgrade`, needs "For Upgrade") | Right after the old file goes to the recycle bin, before the new one is moved in (`UpgradeMediaFileService`) | Keep `movieFile.path` / `episodeFile.path` |
| `Download` (import, `isUpgrade`) | After the import | Keep each `deletedFiles[].path` (if not already); bind it to `movieFile.path` / `episodeFile.path` |
| `Rename` | After renaming | Keep and bind each `previousPath` → `path` |
| anything else (`Test`, `Grab`, …) | | Ignored, 200 OK |

Other tools use `POST /ArtworkKeeper/Replace?key=…` (`ReplaceRequest`): `{"old", "new"}` keeps `old`
and binds it to `new`, like a rename; `old` alone keeps it, like a delete for upgrade. `{"files": […]}`
or a top-level array carries several. Same key, path mappings and handling as the webhook.

Paths are mapped from Radarr/Sonarr's view to Jellyfin's with `from => to` prefix rules (longest wins).

## Flow

1. `POST /ArtworkKeeper/Webhook?key=…` (anonymous, key compared in constant time) → parse → for each
   old path: `FindByPath` → copy the item's local image files to `kept/{entryId}/` + `manifest.json`
   (old path, item id, title keys, images). Done before the response is sent.
2. Moves bind an entry to its new path. If the new item already exists, it's queued at once.
3. `ItemAdded` / `ItemUpdated` for a movie or episode whose path is awaited (or, with same-folder
   matching on, whose folder has an unbound entry) → queued; processed 30 s after the last event.
4. Restore: the entry awaiting that exact path (one whose title keys match is preferred, for
   multi-episode files). Otherwise an unbound entry from the same folder with matching keys (TMDb, then
   IMDb, then TVDb decides). Each image is read into memory and saved with
   `IProviderManager.SaveImage(item, stream, …)`, skipping ones identical to what the item already
   has. Extra multi-images (backdrops) beyond the kept count are deleted, but only from Jellyfin's
   internal folder. Then `ItemUpdateType.ImageUpdate`, and the entry is deleted and logged in
   `restores.json`.
5. Housekeeping, 3 min after startup and then hourly: drop entries older than the retention period, and
   re-queue entries whose new file is already in the library (e.g. added while Jellyfin was down).

## NFO and artwork files next to the media (sidecars)

Radarr and Sonarr adopt the files in a media folder as the current file's extras on every rescan
(Radarr: `ExistingOtherExtraImporter` for any extension, plus metadata files matching any consumer's
names even when it's disabled; Sonarr: files that parse to an episode). `ExtraFileService.HandleAsync
(…FileDeletedEvent)` deletes them with the old file on an upgrade. Webhooks are sent by a synchronous
handler, and `EventAggregator` starts async handlers only after all sync ones return, so the plugin's
copy (done before it replies) always comes first unless the webhook fails.

Kept on the delete/import/rename webhook (`Sidecars.Find`): files with `.nfo .jpg .jpeg .png .webp
.gif .tbn` (≤ 50 MB) named `<media file name>.` or `<media file name>-…` (suffix kept), and, for a
movie not in a mixed folder, every such file in the folder (name kept). Put back (`PlaceSidecars`) as
soon as a webhook binds the new path, and again before the image restore for anything still missing.
Never overwrites; writes via a temp file and a no-overwrite move.

## Not covered

- File swaps done by hand. Jellyfin's own events come after the artwork is deleted.
- Metadata not in an NFO.
- Series, seasons and other item types.
