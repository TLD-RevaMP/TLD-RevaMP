# Release checklist: RevaMP 0.70.0

0.70.0 is the first release with the updater. Players install it by hand once, the same zip copy as before; from then on
RevaMP offers updates itself. Publishing needs Normal99's go. The gate is `tools/fixrelease.py`, signing is
`tools/signrelease.py` (docs/RELEASE-KEYS.md), and the step-by-step publish lines are what `signrelease.py` prints.

Status words: **done**, **open** (still to do), **decide** (Normal99's call).

## What 0.70.0 carries (dev since v0.69.5)

| Piece | State | Still to check before release |
| --- | --- | --- |
| Updater: ask before every update, install at next start, rollback, Go back, Settings > Revamp > Updates | on dev, game-tested under Proton (42/42) | Windows run (YujiroX2); a smoke start of the release build |
| Signed mod catalog (trust levels, RequireSignedCatalog off) | on dev, game-tested (9/9) | sign packaging/mods.json at release |
| Join errors: every failed join explains itself, with a code; Update to join | on dev, one-machine tests | two-player cases are written, not run |
| Mod sync M1-M4: the host's mods offered on join, Official and Third party | on dev, single-player bench runs | **no two-player run yet**; feat/mod-sync-polish not pushed; Official to use ModCatalog.Trust |
| Cinematic camera renders like the player camera | on dev | |
| Session-log counters, car mirrors without own sun shadows, mirror default | on dev | |
| Mods-menu images (icons, screenshots) | not on dev (feat/mod-menu-images) | decide: in or next release |
| Protocol 65 | on dev | everyone in a session needs 0.70.0 |

## Open GitHub issues (2026-12-19)

Triaged from the code and the commit history only; no game was run and no issue was touched. "Fixed in code" means code on
dev addresses the report; most of those fixes are covered by unit tests, not by a two-player game.

| # | Report | State on dev | Class | Why |
| --- | --- | --- | --- | --- |
| 12 | Hitching to someone's car flings you and wrecks it | fixed (d71ad45, hitch damage grace), the hitch checked in a two-game run 4/4 | **release-blocking if it comes back** | it kills the player and destroys a car; confirm with one fling + unhitch round (trailerhitch.py / hitchplayer.py) |
| 15 | Can't unhitch others' trailers | fixed in code (d71ad45: unhitch asks the car's owner) | should-fix | no game test of unhitching exists; the same round as #12 covers it |
| 27 | Trailer not taken over with its car | fixed in code (d71ad45 cascade, d1cc7f6) | should-fix | unit tests only; same round as #12 |
| 28 | Attach/detach on another's vehicle desyncs | attach fixed and game-checked; detach = #15 | should-fix | same round as #12 |
| 21 | A client owned many objects, 243 KB/s | partly: idle/dead objects silent, interest by distance (20bf587, 4cadc30, 1f646b3) | should-fix | needs a bandwidth reading in a real session |
| 23 | Taking an item out of inventory upsets the driver's car | fixed in code (1051b5d, cargo ghost rules) | should-fix | confirm with a passenger at speed |
| 9 | Bus passengers trail their seat | fixed (bc55f81, 0d24240), a stool checked at 0.00 m | later | a bus seat at speed not measured |
| 11 | Standing on a bus looks choppy | fixed in code (bc55f81, 50f6667) | later | synthetic test only |
| 14 | Items float on players coming into view | fixed in code (1051b5d, 7958f05) | later | unit tests only |
| 24 | Rabbits push over 100 KB/s | partly: quieter and capped at about 12 near you (e920ce0) | later | a flock's bandwidth not measured |
| 25 | Car doors update too slowly | fixed (4efe899, f960cd7): 19 to 28 updates/s measured | later | smoother, still under the 60/s goal |
| 26 | Glovebox, mirrors too slow | same path as #25 | later | |
| 29 | Things on doors don't move for others | fixed in code (4efe899) | later | unit tests only |
| 53 | Basket items move after loading a save | with the load-integrity session | should-fix | visible on every load that has it |
| 54 | Seated player loads standing | with the load-integrity session | should-fix | |
| 44 | TLD mods (Loader compatibility) | ongoing compatibility work | later | broad issue; each mod is its own fix |
| 33, 34, 35, 38, 41 | Enhancements (porting mods, MP settings, site forms, other platforms, VR rewrite) | | later | not release work; the site is consolidated another time |

Normal99's 12-18 reports (snowballs, a held item jittering, a remote car lagging, death in a car) are with the
join-error-messages and mp-motion-bugs sessions, outside this table.

- [ ] **decide**: one two-player session before release (the hitch round for #12/#15/#27/#28, plus mod sync's first
      two-player run). Two-player tests were postponed; the second Steam account exists now.

## Before the build

- [ ] **decide**: what goes in. Mod sync without a two-player run is the biggest risk; the alternative is to keep its
      prompt behind a switch for 0.70.0.
- [ ] **decide**: "Check for updates at start" default for players: on (it only asks) or off (Check now in Settings).
      Recommendation: on.
- [ ] **open**: keys. Normal99 and YujiroX2 each run `tools/updatekey.py create`, Normal99 also the recovery key; their public
      keys go into `UpdateKeys.Maintainers` (docs/RELEASE-KEYS.md).
- [ ] **open**: version bump to 0.70.0, in one commit:
      `BaseVersion` (src/TLDRevamp/Plugin.cs), the placeholder in .github/ISSUE_TEMPLATE/bug_report.yml, the table in
      docs/NEXUS.md, and docs/PROTOCOL.md: "Released in v0.70.0." under 65 and "v0.70.0 carries 65" in the carries
      sentence.
- [ ] **open**: release notes for players (draft below).
- [ ] **open**: the player guide "Keeping RevaMP's Unity version after the Godot release" (the godot-plan session writes it;
      TLD's Godot version comes out 2026-12-25). Link it prominently in the release notes (first line, below) and in the
      README. Placeholder until its doc lands on dev: `<GUIDE LINK>`; the gate must not pass with it still in the notes.
- [ ] **open**: the installers (installer/) are pinned to 0.69.5 and not attached to releases; leave them or re-pin
      (`tools/pin-installer.sh` after the zip exists).

## Release candidate for a person to play

A release candidate is the release build itself: BaseVersion 0.70.0 and nothing else changed (branch `rc/0.70.0-rc1`, one
commit on top of this branch), built with `tools/package.sh` (player edition, no test key, no maintainer keys, so the
updater stays inert), installed into a clean game copy the way INSTALL.txt says. **A version like `0.70.0-rc1` can't be
used**: BepInEx 5 skips a plugin whose version isn't a plain number ("its version is invalid"), and RevaMP doesn't load.

## The gate

- [x] **done**: `tools/fixrelease.py` exists and ran on dev as a dry run (results below).
- [ ] **open**: run it on the bumped commit: `TLD_DIR=<a copy with the official BepInEx> python3 tools/fixrelease.py --notes <notes.md>`.
      It must end with 0 FAIL. It writes dist/release/0.70.0/: the zip, SHA256SUMS, update.json (unsigned), SUMMARY.txt.
- [ ] **open**: a smoke start of the release zip on a bench copy (main menu, catalog mods load, 0 errors) and
      `tools/updater_test.py` on a copy of the release commit (the update path that 0.70.1 will take).
- [ ] **open**: Normal99 reads the notes and gives the go.

## Publishing (Normal99's go only)

`python3 tools/signrelease.py 0.70.0` asks the passphrase, signs update.json and packaging/mods.json, then prints the
steps, in this order:

1. Commit packaging/mods.json.sig.
2. Tag v0.70.0 and push dev with the tag.
3. `gh release create v0.70.0 --target dev --latest` with the zip and SHA256SUMS.
4. Then commit packaging/update.json and .sig and push dev. The game reads the manifest from dev on GitHub, so it must
   never name a zip that doesn't exist yet.
5. Merge dev into main (`tools/releasemain.py`). Update tldrevamp.com's download link (Normal99's OK) and the mod catalog
   minimums for new mod releases (mods target the newest RevaMP).

## What the updater needs at release time

- At least one maintainer key compiled in. Without keys, no update can ever be accepted, and the gate refuses.
- packaging/update.json + .sig on dev, published only after the release's zip exists. 0.70.0 needs none to work; the
  first manifest is for 0.70.1.
- A seq number that only grows: fixrelease.py takes the previous packaging/update.json's seq + 1.
- savesChanged set when a release changes the save format (`--saves-changed`).
- Fix releases after 0.70.0 go through the same gate. If one must be pulled, a manifest with it under "withdrawn"
  offers Go back to players on it.

## Draft notes for players

> **TLD's Godot version is coming on December 25: how to keep playing RevaMP on the Unity version: <GUIDE LINK>**
>
> Updates from inside the game, mods that follow you into a friend's game, and clear messages when a join fails.
> Everyone in a session needs 0.70.0.
>
> - RevaMP can update itself: it always asks first (Update, Later, Skip this version), installs at the next start and
>   keeps the version before it. Settings > Revamp > Updates.
> - Joining a friend who runs other mods: you see what the host runs and get the missing mods (from the RevaMP mod list,
>   or the host's own list with its address shown), then join again.
> - A failed join now says why, with a short code and what to do; when the host has a newer RevaMP, "Update to join".
> - The cinematic camera looks like the game's own (post-processing, clouds, fog).
> - Install: as before, copy the zip over the game folder. From now on, updates come through the game.

## Updater demo (hands-on, on the bench)

`tools/updater_demo.py` makes a test copy that plays the whole update by hand: it runs 0.70.0 (a test build) and a signed
manifest offers 0.70.1. Everything is on the bench copy `updatertest`; nothing is published and the test key never
leaves the machine that built it. Watch it over Moonlight.

Steps for the person at the screen:

1. Start the copy on the streamed desktop (a pause first if another test is running):
   `<the test bench's launcher> updatertest`
2. Main menu: a question appears, "RevaMP 0.70.1 is available", with the demo's notes. Press **Later**. Nothing is
   downloaded. Quit the game and start it again: the question comes back.
3. Press **Update**. The zip is checked and a "ready" question appears. Press **Quit now**.
4. Start the game again: the main menu shows 0.70.1 (Settings > Revamp shows the version). The old files are kept.
5. Settings > Revamp > Updates: the check at start, Check for an update now, and **Go back to 0.70.0**. Press it,
   quit, start: you are on 0.70.0 again.
6. To run it again from the first question: `python3 ~/sessions/updatertest/demo/demo.py reset --game ~/sessions/updatertest/game`.

Checked 2026-12-19 on a test copy (dev 053804a plus the release tooling): a start of the demo copy runs 0.70.0 and shows
the question for 0.70.1 with the demo notes; `tools/updater_test.py` (14 starts: Later, Update, install, trial ok, a broken
release rolled back, skip, HTTPS timing, Update to join, Go back, the settings page) passed **42/42**. The demo copy sits
at `~/tld-installs/UpdaterLand` (prepare with that copy's path as --target) and on the test bench at `~/sessions/updatertest`.
Not yet run: the demo with a person, and the Windows run.

What the demo does not cover: the real manifest on GitHub and a download over HTTPS (a release does that for the first time
with 0.70.1; `tools/updater_test.py` test 9 reads the real GitHub host), and Windows.

## Dry run of the gate on dev (2026-12-19)

`tools/fixrelease.py` on dev 053804a with the key and gate tooling on top (still version 0.69.5): 21 steps, 4 FAIL, and
those four are exactly the open release steps above.

| Step | Result |
| --- | --- |
| clean checkout; HEAD vs origin/dev | PASS; NOTE (the tooling commits on top) |
| version new (latest tag v0.69.5) | **FAIL**: the bump to 0.70.0 |
| bug_report.yml, NEXUS.md name the version | PASS (still 0.69.5: they follow the bump) |
| PROTOCOL.md: top number 65 / "Released in" / carries sentence | PASS / **FAIL** / **FAIL**: part of the bump |
| maintainers' keys compiled in | **FAIL**: docs/RELEASE-KEYS.md |
| tools/unit/run-all.sh | PASS: 121 passed, 0 failed |
| tool tests, privacy scan, catalog checks | PASS |
| catalog signature | NOTE: signed at release time by signrelease.py |
| package.sh (player edition, no test key), package_audit.py | PASS: 2.09 MB zip |
| update.json | PASS: seq 1, RevaMP's four DLLs with their hashes, the notes |
| bench smoke + upgrade test; the go | NOTE: by hand |

`tools/signrelease.py` was checked separately with a test key in a scratch copy: it refuses a key that isn't compiled in,
signs update.json and mods.json, and both signatures verify (`validate_manifest.py --pubkey` clean).
