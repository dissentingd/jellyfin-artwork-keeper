# Design

## Why a mirror, not a copy at removal time

In Jellyfin 12.4, `LibraryManager.DeleteItem` deletes the item's internal metadata folder (where
downloaded and hand-picked artwork lives) **before** it raises `ItemRemoved`. By the time a plugin
hears about the removal, the files are gone. So artwork has to be kept ahead of time.

Copying every item's artwork ahead of time would double its disk use. Hard links don't: a link is a
second name for the same file, and the data stays until the last name is deleted. The store keeps one
link per image (`mirror/{itemId}/{Type}_{index}.ext` plus `manifest.json`), so when Jellyfin deletes
its name, ours keeps the file.

Hard links only work within one filesystem. If the store is on another drive, the plugin copies
instead (setting: *Copy when hard links aren't possible*) and logs a warning. Artwork next to the media
(e.g. `poster.jpg` in the movie folder) outlives the item anyway, so it is only linked when that's
possible and otherwise copied once at removal time.

## Lifecycle

| Event | Action |
|---|---|
| `ItemAdded` (movie/episode) | Record it as a recent addition; queue it. |
| `ItemUpdated` | Queue it. |
| Queue flush (30 s after the last event) | If it's a recent addition with keys, look for a matching snapshot and restore it; then sync its mirror. |
| `ItemRemoved` | Move `mirror/{id}` → `snapshots/{id}`, copy in any surviving media-folder artwork, stamp `RemovedAt`. Re-queue recent additions that could match (a replacement found in the same scan). |
| Hourly | Drop expired snapshots and recent additions. |
| *Mirror artwork* task (startup + daily) | Sync every covered item's mirror; delete mirrors of items that no longer exist. |

## Matching

- Keys: TMDb, IMDb, TVDb ids (normalised, lower-case). Episodes: the series' ids + `/S01E02[-E03]`.
- The first provider both items have decides, so a title that was re-identified to a different TMDb
  entry isn't matched through a shared lower-ranked id.
- Target must be a **recent addition** (we saw its `ItemAdded`), with
  `|addedAt − removedAt| ≤ window` and `now − removedAt ≤ window`. This stops artwork from landing on
  long-standing copies (alternate versions, or the same title in another library).
- *Same library only* (default on) compares the collection folder recorded in the mirror.
- The most recently removed matching snapshot wins. It's deleted after a restore.

## Restore

Each snapshot image is read into memory and passed to `IProviderManager.SaveImage(item, stream, …)`,
so it lands wherever the library saves artwork (internal folder or next to the media). The image is
read into memory first because Jellyfin overwrites image files in place (`FileMode.Create`), and a
store file must never share its inode with the file being written. For the same reason, links whose
original still exists are turned into independent copies at snapshot time.

For multi-image types (backdrops), extra images beyond the snapshot's count are deleted, but only
ones in Jellyfin's internal folder. Files next to the media are never deleted. The item is then saved
with `ItemUpdateType.ImageUpdate`.

## Not covered (yet)

- Series, seasons and other item types.
- Restoring other metadata (titles, tags, locks).
- Remote (URL-only) images.
