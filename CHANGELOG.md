# Changelog

## Unreleased

- **Works with tools other than Radarr and Sonarr.** `POST /ArtworkKeeper/Replace?key=…` with
  `{"old": "…", "new": "…"}` (or `{"files": […]}`) lets Tdarr, Unmanic, FileBot or a script report a
  replaced or renamed file. Leave out `new` to keep the artwork before the file is replaced. Same key
  and path mappings as the webhook; the settings page shows the URL.

## 0.2.0

First release. Requires Jellyfin 12.4.

- **Keeps a movie's or episode's artwork when Radarr or Sonarr upgrades, downgrades or renames its
  file.** Jellyfin treats the new file as a new item and fetches new artwork. The plugin listens to
  Radarr/Sonarr webhooks (file delete for upgrade, import, rename), copies the old Jellyfin item's images
  before Jellyfin scans the change, and puts them on the item for the new file when Jellyfin adds it.
  Matches by the webhook's old → new file paths, or, when only a delete arrived, by same folder plus
  TMDb/IMDb/TVDb id.
- **Keeps NFO and artwork files next to the media too.** Radarr and Sonarr delete a movie folder's
  posters and `movie.nfo`, and an episode's `-thumb.jpg`/`.nfo`, together with the old file on an
  upgrade (they adopt them as the file's extras on rescan). The plugin copies those when the delete
  webhook arrives and puts them back next to the new file when the import or rename webhook arrives,
  before Jellyfin scans. Files named after the media file are renamed to match it. Existing files are
  never overwritten. Setting: *Keep NFO and artwork files* (on by default).
- Path mappings for Radarr/Sonarr paths that differ from Jellyfin's. Kept artwork waits up to 30 days
  (configurable) and survives restarts. The settings page shows the webhook URL, waiting artwork (with a
  Discard button) and recent restores.
- Works on any filesystem (mergerfs, NFS, …): everything goes through Jellyfin's own view of the media.

## 0.1.0

Not released. The first build, used for testing.
