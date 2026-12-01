# Changelog

## 0.1.0

- First version. Keeps the artwork of movies and (optionally) episodes when their file is replaced by
  another copy: mirrors each item's images as hard links, snapshots them when the item is removed, and
  restores them onto a newly added copy of the same title (matched by TMDb, then IMDb, then TVDb id;
  episodes by series id plus season and episode number) within a configurable window (default 24 hours).
- Same-library-only matching (on by default), copy fallback when hard links aren't possible, a
  configurable store path, and a status panel listing waiting artwork and recent restores.
