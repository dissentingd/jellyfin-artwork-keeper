# Changelog

## 0.1.0

- First version. Listens to Radarr and Sonarr webhooks (file delete for upgrade, import, rename), keeps
  the old Jellyfin item's artwork before Jellyfin scans the change, and puts it on the item for the new
  file when Jellyfin adds it. Matches by the webhook's old → new file paths, or (when only a delete
  arrived) by same folder plus TMDb/IMDb/TVDb id.
- Path mappings for Radarr/Sonarr paths that differ from Jellyfin's; kept artwork waits up to 30 days
  (configurable) and survives restarts; a settings page shows the webhook URL, waiting artwork and recent
  restores.
