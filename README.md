# Artwork Keeper

A Jellyfin plugin that keeps a movie's or episode's artwork when its file is replaced by another copy,
such as an upgrade or downgrade from Radarr or Sonarr, or a file you swap by hand.

## The problem

Jellyfin derives an item's id from its file path. When an upgrade replaces `Movie (1999) 720p.mkv`
with `Movie (1999) 2160p.mkv`, Jellyfin removes the old item and adds a new one. It deletes the old
item's artwork and downloads fresh artwork for the new one. Any poster or backdrop you picked by hand
is lost.

## What it does

1. **Mirror.** Each covered item's images are kept in the plugin's store as hard links. A hard link
   shares the original's disk space, so this takes almost no room while the item exists.
2. **Snapshot.** When Jellyfin removes the item (and deletes its own copy of the artwork), the hard
   links keep the files alive. The plugin also copies any artwork next to the media that it couldn't
   link.
3. **Restore.** When another copy of the same title is added within the window, its artwork is
   replaced with the snapshot's, using Jellyfin's own image saver. Backdrops Jellyfin downloaded
   beyond the old copy's count are dropped.

Titles are matched by TMDb id, then IMDb, then TVDb: the first provider both copies have decides.
Episodes match on their series' id plus season and episode number. Only items Jellyfin has
**just added** can receive artwork, and by default only within the same library. A title that sits in
both a 1080p and a 4K library never swaps artwork between them.

## Settings

| Setting | Default | |
|---|---|---|
| Enabled | on | |
| Include episodes | on | Movies are always covered. |
| Window (hours) | 24 | How long removed artwork waits for a new copy. A copy added up to this long *before* the old one disappears counts too. |
| Same library only | on | |
| Copy when hard links aren't possible | on | Hard links need the store on the same drive as Jellyfin's metadata folder; otherwise artwork is copied and uses real space. |
| Store path | blank | Blank = inside the plugin's data folder. Change it to a folder on the metadata drive if links fail. Takes effect after a restart. |

The settings page also shows the store's status, artwork waiting for a replacement, and recent restores.

The **Mirror artwork** scheduled task (at startup and daily) mirrors the whole library. Library events
keep the mirror current in between. The task also clears out mirrors of items that no longer exist.

## Install

Add this repository in Jellyfin (*Dashboard → Plugins → Repositories*):

```
https://raw.githubusercontent.com/dissentingd/jellyfin-artwork-keeper/main/manifest.json
```

Then install **Artwork Keeper** from the catalog and restart Jellyfin. Requires Jellyfin 12.4.

## Limits

- Only artwork is kept: no other metadata. Watch state already follows the title in Jellyfin.
- Items must have provider ids (or, for episodes, series ids and numbering) to be matched.
- An item removed before the first mirror pass only keeps the artwork that was next to its media.

## Build

```
dotnet build jellyfin-artwork-keeper.sln
dotnet test jellyfin-artwork-keeper.sln
dotnet publish Jellyfin.Plugin.ArtworkKeeper -c Release -o out
```

See [docs/DESIGN.md](docs/DESIGN.md) for how it works.

## License

MIT
