# Artwork Keeper

A Jellyfin plugin that keeps a movie's or episode's artwork when Radarr or Sonarr upgrades,
downgrades or renames its file, or when any other tool that can send a webhook (Tdarr, Unmanic,
FileBot, a script) replaces or renames it.

## The problem

Jellyfin derives an item's id from its file path. When Radarr replaces
`The Matrix (1999) Bluray-1080p.mkv` with `The Matrix (1999) Remux-2160p.mkv`, or renames a file,
Jellyfin's next scan removes the old item and adds a new one with new artwork. A poster you picked by
hand, or an episode thumbnail, is lost. So are the old item's artwork files that are named after the
video file (`<file>-thumb.jpg`), which no longer match anything.

## How it works

Radarr and Sonarr already tell you when a file is replaced. This plugin listens to their webhooks:

1. **Before the scan.** When Radarr/Sonarr deletes the old file for an upgrade, or reports an import
   that replaced files, or a rename, the plugin finds the old file's Jellyfin item. It still exists,
   because Jellyfin hasn't scanned yet. The plugin copies the item's images into its data folder
   before replying to the webhook. Only the affected items are kept, so this takes almost no space.
2. **After the scan.** When Jellyfin adds the item for the new file, the plugin puts the kept images on
   it through Jellyfin's own image saver. They land wherever that library keeps artwork: Jellyfin's
   metadata folder or next to the media. Images the new item already has (e.g. the same `folder.jpg`)
   are left as they are, and extra backdrops Jellyfin downloaded are dropped.

The webhooks say exactly which file replaced which, so nothing is guessed. If only a delete webhook
arrives, the artwork goes to a new item **in the same folder with the same TMDb/IMDb/TVDb id**
(episodes: same series and episode number). This can be turned off.

Kept artwork waits for its new copy (default 30 days), and survives Jellyfin restarts. It doesn't
matter how Jellyfin learns about the new file: autopulse, a targeted-scan plugin, Radarr's own
Jellyfin connection, or a scheduled scan all work.

### Radarr and Sonarr delete your artwork too

When a movie or episode file is upgraded, Radarr and Sonarr delete the old file's "extra files" with it.
On every rescan they adopt the artwork and NFOs in the media folder as extras or metadata of the current
file: `poster.jpg`, `fanart.jpg`, `folder.jpg`, `movie.nfo`, `<episode>-thumb.jpg` and so on. This
happens whether or not you write metadata from Radarr/Sonarr. So with artwork saved next to the media,
an upgrade deletes it, permanently if no recycle bin is set.

The plugin still gets there first. Radarr/Sonarr send webhooks (and wait for the reply) before they
start deleting extras, and the plugin copies the files before replying. **Tick "On … File Delete for
Upgrade"** and keep Jellyfin reachable: if the webhook fails, the deletion goes ahead.

So besides the images Jellyfin uses, the plugin keeps the **NFO and artwork files next to the old file**:
for a movie in its own folder, all of the folder's `.nfo`/`.jpg`/`.png`/… files; for anything, the
files named after the media file (`<file>.nfo`, `<file>-thumb.jpg`). When the import or rename webhook
says where the new file is, it puts them straight back, before Jellyfin scans. Files named after the
old media file are renamed to match the new one. Jellyfin then reads them as the new item's own,
including any metadata edits in the NFO. Files already there are never overwritten. Subtitles are left
to Radarr/Sonarr. This is all plain file copies through Jellyfin's own view of the media, so it works
on any filesystem (mergerfs, NFS, …). It can be turned off.

## Setup

1. Install the plugin and restart Jellyfin. Requires Jellyfin 12.4.
2. Open the plugin's settings page and copy the **webhook URL** (it contains a private key).
3. In each Radarr and Sonarr instance, add *Settings → Connect → Webhook*, method **POST**, with that
   URL, and tick:
   - **On Import** / **On File Import** and **On Upgrade** / **On File Upgrade**
   - **On Rename**
   - **On Movie File Delete** / **On Episode File Delete** and **… For Upgrade**
4. If Radarr/Sonarr see your media under different paths from Jellyfin (different containers), add
   **path mappings**, e.g. `/movies => /data/Movies`.

### Other tools (Tdarr, Unmanic, FileBot, scripts)

Anything that replaces or renames media files can tell the plugin directly. POST JSON to the
**replace URL** from the settings page (same key and path mappings as the webhook):

```
{"old": "/movies/Film (1999)/Film.avi", "new": "/movies/Film (1999)/Film.mkv", "source": "Tdarr"}
```

- Send it **before Jellyfin scans the change**, or the old item is already gone. Best is a call with
  only `old` *before* the file is replaced (that keeps the artwork) and one with `old` and `new`
  afterwards (that says where it goes). If only the first one comes, the artwork goes to a new item in
  the same folder with the same TMDb/IMDb/TVDb id.
- Several files at once: `{"files": [{"old": "…", "new": "…"}, …]}`.
- `source` is optional; it names the tool in the log and on the settings page.

For example, with curl:

```
curl -X POST -H 'Content-Type: application/json'   -d '{"old": "/movies/Film (1999)/Film.avi", "new": "/movies/Film (1999)/Film.mkv"}'   'http://jellyfin:8096/ArtworkKeeper/Replace?key=…'
```

The settings page lists the artwork waiting for a new copy (with a Discard button) and recent restores.
The webhook's reply (visible in Radarr/Sonarr's logs) says what was kept and which paths had no
Jellyfin item. That usually means a missing path mapping.

## Limits

- **Turn off Jellyfin's real-time monitoring** for these libraries, or at least don't rely on it.
  With it on, Jellyfin may scan the change away before the webhook arrives. The delete-for-upgrade
  webhook gives the most margin.
- **Only changes Radarr/Sonarr or a replace call report are covered.** If you swap a file by hand
  without telling the plugin, Jellyfin deletes
  the old item's artwork before telling any plugin about it. Artwork stored next to the media
  survives that anyway, but artwork in Jellyfin's metadata folder doesn't.
- NFO and artwork files next to the media are carried over (see above), but Jellyfin-side metadata
  that isn't in an NFO (edits in a library that doesn't save NFOs) is not. Watch state already follows
  the title in Jellyfin.

## Install

Add this repository in Jellyfin (*Dashboard → Plugins → Repositories*):

```
https://raw.githubusercontent.com/dissentingd/jellyfin-artwork-keeper/main/manifest.json
```

## Build

```
dotnet build jellyfin-artwork-keeper.sln
dotnet test jellyfin-artwork-keeper.sln
dotnet publish Jellyfin.Plugin.ArtworkKeeper -c Release -o out
```

See [docs/DESIGN.md](docs/DESIGN.md) for how it works. An earlier design that kept hard links to every
item's artwork, which also covers swaps by hand, is on the `hardlink-mirror` branch.

## License

MIT
