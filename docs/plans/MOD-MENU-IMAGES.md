# Mod pictures in the Mods list: plan

2026-12-15. Goal (Volkan): "actual screenshots or icons of mods in the mod menu... players as of now don't know how
mods look before they install them", every piece in the UI language the Mods list already has.

## What is there today (dev f8363eb)

- The catalog (`packaging/mods.json`, format 1) has an optional `"icon"`: any https PNG/JPEG of at most 256 KB.
  The list fetches it one at a time, decodes it on the main thread (`ImageConversion.LoadImage`), keeps the file a
  week in `BepInEx/cache/tldrevamp-modicons/` and shows it in the row's 169 px square; without one the row shows the
  mod's initials on a coloured square. **No catalog mod has an icon yet.** Textures are never freed.
- There is no per-mod view: a row is everything (name, author, state, two lines of description, numbers, buttons).
- The UI language, as the code has it (`ModsScreen.List.cs`, `.Settings.cs`, `.VersionIcon.cs`): the game's own
  Save/Load pieces only. Backdrop `#323232` at 200/255; overlay cards (Versions, Settings, questions) are the Save/Load
  index card's top (`CardTop`, sliced) tinted Paper `#FFF3D0` over a black 55% backdrop, centred, 1320-1400 wide;
  title bold 46-50 px Ink `#282828` at 50 px from the left; faded text `#6E6650`; body `#3C3C3C`; buttons are clones
  of the game's Back button with coloured labels (grey `#828282`, green `#4FB81E`, orange `#FF6400`, red `#C85050`),
  squares get the bevel squeezed by `Corners`; the font has no arrow glyphs ("/" instead); layout in a 1920-wide frame,
  80 px side margins, 20 px between toolbar pieces, rows 178 px with 14 px spacing.

## Catalog format (still format 1: old RevaMP ignores the new fields)

```json
{
  "format": 1,
  "imageBase": "https://raw.githubusercontent.com/TLD-RevaMP/mod-images/main/",
  "imageMirror": "https://tldrevamp.com/mod-images/",
  "mods": [{
    "id": "tldrevamp.headunit",
    "icon": "tldrevamp.headunit/icon.png",
    "iconSha256": "<64 hex>", "iconSize": 41213,
    "screenshots": [
      { "url": "tldrevamp.headunit/1.jpg",
        "sha256": "<64 hex>", "size": 301877, "caption": "The radio in the dash" }
    ]
  }]
}
```

- `icon`: as today, plus a path relative to the catalog's own address (so a `file://` test catalog or a catalog next
  to its images works). With `iconSha256` and `iconSize` it is checked and kept by its hash (below); without them it
  behaves exactly as now (kept a week), so existing catalogs keep working.
- `screenshots`: at most 6. `url` (https, or relative), `sha256` and `size` are required; an entry missing one is
  dropped. `caption` optional, at most 80 characters. A PNG or JPEG of at most 1 MB and at most 2560x1440 px
  (recommended: 1920x1080 JPEG at quality ~85, 200-450 KB).
- No query string, fragment or user info in any image URL (nothing that could carry an id or a token).
- `imageBase` (catalog root, optional): where relative picture paths are read from, an https folder ending in `/` or a
  folder relative to the catalog (`"mod-images/"`); without it, the catalog's own address. The one setting the hosting
  choice changes: a repository of their own (`https://raw.githubusercontent.com/TLD-RevaMP/mod-images/main/`) or a folder
  next to the catalog in this repository (`"mod-images/"`); the entries stay `"<mod id>/<file>"` either way.
- `imageMirror` (catalog root, optional): an https base; when an image can't be had from its `url`, the client asks
  for `<imageMirror><sha256>` once. The hash check makes the mirror unable to serve anything else.
- Old RevaMP (0.69.5 and older) ignores `screenshots`, `iconSha256`, `iconSize` and `imageMirror` (the
  DataContract reader skips unknown fields), and a relative `icon` fails its https check: initials, as now.
- The future signed catalog (auto-update plan, M5) signs these hashes with everything else: images get the same
  trust as the DLLs without signing each image.

## Where images live

- **Decided 2026-12-19 (Volkan: one repository is easier for others to PR to): in this repository, `packaging/mod-images/`,
  next to the catalog**; the catalog's `imageBase` is `mod-images/`. What follows is the separate-repository option, kept
  for its reasoning (clone size: ~4 MB for our first six mods, to be watched).
- A separate repository, `TLD-RevaMP/mod-images`, folder per mod id: `icon.png` (256x256) and `1.jpg`..`6.jpg`.
  Keeps the RevaMP repository's clone small (6 shots x 14 mods is ~20 MB, growing with every change) and image PRs
  apart from code PRs. Served from raw.githubusercontent.com (no API quota; the hash-keyed cache means each player
  fetches each image once, not once per visit).
- The mirror: the same files by hash on tldrevamp.com (Yujiro's site, the auto-update plan's mirror). It answers when
  GitHub throttles unauthenticated raw requests (HTTP 429) or is down. Not needed on day one.
- `tools/modimages.py`: checks a mod's folder (format, size, pixels), re-encodes without metadata (EXIF can carry a
  camera, a location, a user name), and prints the catalog lines with hashes and sizes. The unit test that reads the
  real catalog also checks every image entry's shape.

## Who supplies images

- Mod authors, through a PR to `mod-images` and the catalog line in the same review that adds or updates the mod
  (`catalog-mod-review`: the pictures must show what the mod does, no ads, no other mods' content).
- We make our own mods' pictures (Head Unit, Car Trailer, World Map, Trailer Hitches, TV Browser, Road End; Biomes and
  Roadkill when they join the catalog). Yujiro's mods: his call.
- Other authors' mods: we never make promo pictures for them (`no-porting-others-mods`); we may ask them once.
  Until they add some, their row keeps the initials and the detail card says "No pictures yet".

## Loading

- Lazy: an icon is asked for when its row is built; screenshots only when that mod's detail card opens (the first
  one first, then the rest for the strip).
- Disk cache `BepInEx/cache/tldrevamp-modimages/<sha256>.img`, content-addressed: a cached image is never fetched
  again. Size cap 48 MB, oldest-used files go first (checked when the list opens). Unhashed icons keep the old folder.
- Downloads: at most 2 at a time, 20 s timeout, stopped past the entry's `size` (the existing `LimitedDownload`),
  hash and size checked, then written to the cache; a failed image is not asked again in that game run.
- Decoding off the main thread: the cached file is read through `UnityWebRequestTexture` (`file://`), whose
  `DownloadHandlerTexture` decodes the JPEG/PNG on Unity's worker threads and uploads a non-readable texture (no CPU
  copy). Pictures larger than shown are scaled once on the GPU (`Graphics.Blit`) to a small texture: icons to 256 px,
  strip thumbnails to 384 px; the big picture is the decoded texture itself.
- Placeholders, no layout jumps: every picture has a fixed box from the start (row square, 16:9 frame, strip cells);
  a picture appears in it when ready, letterboxed, never resizing anything. While loading the box shows the backdrop
  colour; failed or missing shows "No pictures yet" / the initials.
- Memory: all textures belong to the open list; closing the Mods list destroys them (the disk cache stays). At most 3
  full-size screenshots are kept at once (shown, next, previous): ~8 MB each at 1920x1080.

## Privacy

Plain GETs with Unity's default headers: no query string, cookies, ids, version or catalog position in any image
request. Image hosts are whatever the reviewed catalog names (GitHub raw, the tldrevamp.com mirror); they see the
player's IP, as for any download. Written down in docs/MODDING-MULTIPLAYER.md ("Mod pictures"); docs/TELEMETRY.md
is about what the game records locally, so it is not the place.

## Where images show

- **List rows**: the icon in the existing square (unchanged layout); initials without one. A small "pictures" mark is
  not added: the row itself opens the detail card.
- **Detail card** (new): clicking a row's picture, name or text opens a paper card over the list, built like the
  Versions and Settings cards. It has the gallery (big picture with left/right buttons, a strip of thumbnails, the
  caption), the full description, author, tags and numbers, and the row's own main button (Install, Update...). Close
  at the bottom.
- **Enlarged picture**: clicking the big picture fills the screen with it (darker backdrop), left/right and the
  counter "2 / 5"; a click or Esc returns.
- Keys: Left/Right change picture, Esc closes the enlarged picture, then the card. The game's menus have no
  controller navigation (mouse only); nothing to match there.

## Big look choice (for Volkan, with in-game shots at 1080p and 1440p)

The card has one layout (picture left, text right, as built): a stacked card (picture on top) leaves no room for the
description at 1080 lines without a taller card than the screen. The real choice is the list itself:
**A** (default) rows as today with the icon only; the screenshots are on the card. **B** each row also shows its first
screenshot beside the text (more to see at a glance; every row fetches a screenshot on first open, and the text gets
narrower).

Decided 2026-12-19: **A**. B stays a developer switch (bridge `mods view rowshots=on`), off for players.

## Pieces (one commit each, branch feat/mod-menu-images)

1. Catalog: parse and check `screenshots`, `iconSha256`/`iconSize`, relative URLs, `imageMirror` (+ unit tests).
2. Image cache: content-addressed store with the size cap and pruning, pure C# (+ unit tests).
3. Loader: downloads, hash check, off-thread decode, GPU downscale, release on close; icons move onto it.
4. Detail card and gallery, enlarged view, keys; bridge `mods view detail=<id>` for tests.
5. `tools/modimages.py`, docs (MODDING-MULTIPLAYER.md catalog section, TELEMETRY.md).

## Checks in game (own copy on the bench, a local test catalog with our own mods' pictures)

Open/close the list 50 times (texture count and memory flat); detail card open/close and paging through all
pictures; a slow server (throttled), a server that fails (404, wrong hash, too big); a mod with no pictures; the
cache cap; frame times while pictures decode.
