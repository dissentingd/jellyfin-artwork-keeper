# Changelog

## 0.2.0

- **Keeps NFO and artwork files next to the media too.** Radarr and Sonarr delete a movie folder's
  posters and `movie.nfo`, and an episode's `-thumb.jpg`/`.nfo`, together with the old file on an
  upgrade (they adopt them as the file's extras on rescan). The plugin now copies those when the delete
  webhook arrives, and puts them back next to the new file when the import or rename webhook arrives,
  before Jellyfin scans. Files named after the media file are renamed to match it. Existing files are
  never overwritten. New setting *Keep NFO and artwork files* (on by default).
- Restores are named after the kept item (they often run before Jellyfin has identified the new one).

## 0.1.0

- First version. Listens to Radarr and Sonarr webhooks (file delete for upgrade, import, rename), keeps
  the old Jellyfin item's artwork before Jellyfin scans the change, and puts it on the item for the new
  file when Jellyfin adds it. Matches by the webhook's old → new file paths, or (when only a delete
  arrived) by same folder plus TMDb/IMDb/TVDb id.
- Path mappings for Radarr/Sonarr paths that differ from Jellyfin's; kept artwork waits up to 30 days
  (configurable) and survives restarts; a settings page shows the webhook URL, waiting artwork and recent
  restores.
