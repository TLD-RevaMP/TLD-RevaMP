# RevaMP automatic updates: plan

> **Changed 2026-12-22, before 0.70.0:** updates are not signed. The parts about keys and signatures below are not built.
> See docs/RELEASE-CHECKLIST.md for what protects players and how a release is published.

2026-12-15, revised the same day with Volkan's decisions (always ask, one kind of release, no preview channel, two maintainers sign). A plan only: nothing here is built.

## Recommendation in short

RevaMP should update itself in two halves, both built from code it already has. The game checks during play and asks the player, it downloads only after they agree, and the preloader swaps the files at the next start. This is the same "queue now, apply at next start" pattern the mod browser uses today (`ModActions`). It reaches Windows and Proton players through the same code.

- **Check in game, then ask.** After the plugin loads, it fetches one signed manifest over HTTPS, the same way the mod catalog is fetched today. A newer version is always offered, never installed silently: "RevaMP 0.70.1 is available", with what is fixed or changed, and *Update*, *Later* and *Skip this version*.
- **Download only after *Update*.** The game then downloads the release zip, checks it, and stages RevaMP's own files.
- **Swap in the preloader.** At the next start, before any RevaMP DLL is loaded, the files go in. The previous version is kept, and two failed starts in a row roll back to it automatically.
- **Trust comes from the maintainers' ed25519 keys, Volkan's and Yujiro's.** Their public keys are compiled into the DLL. GitHub only hosts the files, so a hijacked repository or account cannot push an update.
- **One kind of release, one channel.** Every release, whether it fixes or adds things, gets the same prompt, the same flow and the same gate. There is no preview channel: testing happens on our own builds.
- **Multiplayer stays exact-build.** When versions differ, the refusal names who is behind, and the player who is behind is offered the update at once.
- **A maintainer's go is their signature.** A release session prepares and tests a release; it reaches players only when Volkan or Yujiro runs one signing command. No release can happen without one of them.
- **RevaMP only at first.** Catalog mods keep their own updater until the catalog is signed with the same key (M5).

## Today: how RevaMP reaches players

Today every update is a manual zip copy, so a fix reaches a player only when that player downloads and copies it. Everything below was read from public `dev` at f8363eb (2026-12-15) and from the GitHub releases list.

| Piece | How it works now | Where |
| --- | --- | --- |
| Version | `BaseVersion = "0.69.5"` is the single source. Build metadata adds `-dev.<commit>` or `-preview.N`, plus the source commit, a dirty flag and the edition. | `src/TLDRevamp/Plugin.cs` |
| Releases | Tag `vX.Y.Z` on `dev`, then `gh release` with `TLD-RevaMP-X.Y.Z.zip` and `SHA256SUMS` only. `dev` is then merged into `main` (`tools/releasemain.py`). 0.69.2 to 0.69.5 shipped between 11-20 and 12-02. | `docs/CONTRIBUTING.md` "Making a release" |
| Build | Done on a developer machine: `libs.sh` copies the game's own assemblies into `lib/`, which is never committed. Then `package.sh`, `package_audit.py`, `pin-installer.sh`, `installer-test.sh`. Public CI cannot build the DLLs because it has no `lib/`; it runs tools, unit, privacy and installer checks only. | `tools/`, `.github/workflows/checks.yml` |
| Zip layout | Official BepInEx 5, unmodified (`winhttp.dll`, doorstop files, `BepInEx/core`). `BepInEx/patchers/TLDRevamp/TLDRevamp.Preloader.dll`. `BepInEx/plugins/TLDRevamp/` holds `TLDRevamp.dll`, `TLDRevamp.Multiplayer.dll`, `TLDLoader.dll` (shim) and `COPYING`. Plus licences and `INSTALL.txt`. 0.69.5 is 1.96 MB. | `tools/package.sh` |
| Install and update | Copy the whole zip over the game folder. Proton players also add the launch option `WINEDLLOVERRIDES="winhttp=n,b"`. An update is the same copy again. `installer/install.sh` and `install.ps1` exist, are pinned and CI-tested, but have not been attached to a release since 0.69.4. | `packaging/INSTALL.txt`, `installer/` |
| Editions | The player edition (`-p:RevampEdition=player`) is in every zip. It hides the Debugging settings and developer keys and has no bridge. The dev edition adds `TLDRevamp.Dev.dll`, which never ships. | `src/TLDRevamp/PlayerEdition.cs` |
| Preloader | Two patchers. `LoaderAliases` renames for TLD Loader mods. `ModActions` applies the mod browser's queued enable, disable and remove at start, before plugins load: intent is written first, every move is a replayable same-volume rename, and a failure never stops the start. | `src/TLDRevamp.Preloader/` |
| Other builds | `devrelease.py` makes `X-dev.<commit>` drafts. `previewrelease.py` makes `X-preview.N` pre-releases, never marked latest. | `tools/` |
| TLD Copies | A developer and tester tool, not for players. Source copies with `UpdateBeforeLaunch` (on by default) rebuild the newest commit before launching, which needs .NET and the game's assemblies. Release copies install GitHub zips, checked against their SHA-256 via the releases API. | `tools/installs/` |
| Mods catalog | `packaging/mods.json` on `dev`, read from raw.githubusercontent.com: format 1, 14 mods, 37 versions. Each version is a GitHub release asset with a DLL sha256, a size and an optional `revamp` minimum. In game, a start-up check (Settings > Revamp > Mods, on by default) asks "Update now?" and installs through `ModActions` at the next start. The catalog file is not signed; its trust is HTTPS plus push access to `dev`. | `src/TLDRevamp/Net/ModCatalog*.cs` |
| Multiplayer | `Protocol.Version` is 64 (v0.69.5) and changes at most once per public release. A join needs the same base version, the same protocol, and the same build: the same clean source commit, or the identical DLL (`BuildCheck`). Two different releases therefore never play together. The friends list marks a host red only when the protocol differs, not when the version does. | `docs/PROTOCOL.md`, `Net/JoinChecks`, `Net/BuildCheck.cs`, `Net/MpScreen.cs` |

Reach is small and measurable: on GitHub, the 0.69.5 zip has 535 downloads in 13 days, 0.69.4 has 210 and 0.69.1 has 646. Nexus pages are drafted but not uploaded.

## Design

Each point below leads with the recommendation, then the reason and the rejected alternatives in a line or two.

```
Release side:   Fix on dev -> fixrelease.py (build, checks, draft, smoke + upgrade test)
                -> A maintainer signs (signrelease.py, their passphrase) -> Published (zip on GitHub, signed update.json)
                                                                        |  read over HTTPS, no ids sent
Player's game:  Main menu? (yes: ok / 2 fails: roll back) <- Next start (preloader swaps, keeps previous)
                <- After Update (download, check hashes, stage files) <- Game start (fetches the manifest, asks the player)
```

The top row runs on our side and ends at a maintainer's signature. The bottom row runs in each player's game, and no step there needs us.

### Where the check runs

**The plugin checks and asks the player. After Update it downloads and stages, and the preloader applies the files at the next start.**

- **Why not all in the preloader.** The preloader is the only place that can swap RevaMP's DLLs, because plugins are not loaded yet. But it runs before Unity's TLS provider is set up, so HTTPS from Mono there may fail. A network wait there would also delay every game start. M0 checks the TLS question; the design does not depend on the answer.
- **Why not all in game.** Windows locks loaded DLLs, and so does Proton, so a running game cannot replace its own RevaMP files.
- **Why not a separate launcher.** Steam's Play button bypasses a launcher. It would be one more program for players to install, with Windows and Linux builds. TLD Copies stays a developer tool.
- **The check starts in the plugin's `Awake`.** It runs isolated in its own try/catch, ahead of the rest of RevaMP, so it still works when a TLD beta update breaks something later in loading. Its result shows on the main menu. It uses `UnityWebRequest`, which the mod browser already uses on Windows and under Proton.
- **The game never restarts itself.** After Update and the download, the main menu says "RevaMP 0.70.1 is ready and installs when you next start the game" and offers *Quit now*.
- **Windows and Proton run the same code.** All of it is managed code in the game's Mono. Wine's `Z:\` paths and mount points are already handled by `ModActivation.Safe`.

### Source and trust

**One signed manifest decides what to install. Where the bytes come from does not matter, because every file is checked against the manifest's hashes.**

- **Where the manifest lives.** It is `packaging/update.json` plus `update.json.sig` on `dev`, read from raw.githubusercontent.com. That is the same host and pattern as `mods.json`, so it changes without a new tag. raw.githubusercontent.com is not subject to the 60-requests-per-hour limit of the unauthenticated GitHub API.
- **One source: GitHub.** The manifest and its signature are read from GitHub only (raw.githubusercontent.com). Builds ignore manifest fields they don't know, so a later format can name a second source without breaking older builds. The tldrevamp.com mirror is in the Backlog.
- **What the manifest holds.** One entry for the newest release: its version, the protocol, the release zip URL (GitHub release assets only, as `ModCatalog.ReleaseUrl` already enforces), the zip's size and sha256, the sha256 of each RevaMP file to take from the zip, and the player-facing notes the prompt shows. It also says whether that release changes the save format. A `seq` number only ever grows, so an old signed manifest cannot be replayed to hold players on a bad version. A `withdrawn` list names versions to leave. A `keys` list allows the key to be rotated.
- **Only RevaMP's own files change.** The updater replaces `plugins/TLDRevamp/*` and `patchers/TLDRevamp/*`. BepInEx and Doorstop stay as installed. A BepInEx upgrade remains a manual zip, stated in that release's notes.
- **The signature.** It is ed25519 over the exact manifest bytes. Two public keys are compiled in: the release key, and an offline recovery key used only to rotate it. Unity's Mono has no ed25519, so the plan vendors a small public-domain verify-only implementation, tested in `tools/unit` against the RFC 8032 vectors and against forged signatures. The built-in RSA classes would avoid vendored code, but their keys and tooling are clumsier, and the verify code is small and testable.
- **When GitHub is down or slow.** There is one check per game start with a 15 s timeout, in the background. On failure a log line is written, the game is never blocked, and the next start tries again.
- **No telemetry.** The request is a plain GET with no query string, cookies, ids or version in the URL. Only the default Unity User-Agent goes out. GitHub sees the IP, as for any download. GitHub's asset download counts stay the only usage number. `docs/TELEMETRY.md` gets a paragraph saying exactly this.

```json
{
  "format": 1, "seq": 12, "issued": "2026-12-20T12:00:00Z",
  "keys": ["<release public key>"],
  "release": {
    "version": "0.70.1", "protocol": 65, "savesChanged": false,
    "zip": "https://github.com/TLD-RevaMP/TLD-RevaMP/releases/download/v0.70.1/TLD-RevaMP-0.70.1.zip",
    "size": 1961889, "sha256": "<zip sha256>",
    "files": [ { "path": "BepInEx/plugins/TLDRevamp/TLDRevamp.dll", "sha256": "<sha256>" },
               { "path": "BepInEx/patchers/TLDRevamp/TLDRevamp.Preloader.dll", "sha256": "<sha256>" } ],
    "notes": "Fixed: trailers no longer fall through the ground at load."
  },
  "withdrawn": ["0.70.0"]
}
```

### Releases and version numbers

**Every release is the same kind: same prompt, same flow, same gate. There is one channel and no preview.**

- **Version numbers keep their meaning, not their weight.** A patch number (0.70.1) for a release of fixes and a minor number (0.71.0) when it adds features. That tells players what to expect; it does not change how the release installs.
- **The prompt is the same for every release.** "RevaMP 0.70.1 is available", the release's notes (what is fixed, what changed), then *Update* (download now, install at next start), *Later* (asks again at the next start) and *Skip this version* (asks again only for a newer one).
- **No preview or pre-release channel.** Testing happens on our own builds: TLD Copies, the bench and `devrelease.py` drafts. `previewrelease.py` stays a manual tool outside the updater.
- **Dev builds (`-dev.<commit>`) never update themselves.** They join only the identical commit, and the updater is off in them.
- **The first updater release is 0.70.0.** It has to be installed by hand once.

### Multiplayer

**Keep the exact-build join. Make the update the way out of a mismatch.**

- **What stays.** Joins compare the build, not just the protocol, because records can decode differently between commits even when the protocol is the same (`BuildCheck`). A release that keeps the protocol still cannot join the release before it. With the prompt, a player who is behind is one Update and one restart away from the newest version, so loosening this is not worth the risk.
- **What a release may change without a protocol bump.** Anything off the wire: physics, load holds, UI, performance, local saves of the player's own settings. A new or changed message or record format adds a line to `PROTOCOL.md` and raises the number if the top one was released. That is allowed in any release.
- **The joiner is older.** The refusal reads "The host plays 0.70.1, you 0.70.0". The joiner's game fetches the manifest at once and shows the usual prompt for 0.70.1. After Update and the download it says "0.70.1 is ready: restart the game to join."
- **The host is older.** The refusal reads "The host plays 0.70.0, you 0.70.1. The host needs to restart their game to update."
- **The friends list.** It also compares the version that `Session` already puts in the lobby data, and shows "Host on 0.70.1: restart to update" before anyone presses Join. Today it marks only protocol differences.
- **Dedicated servers.** They never auto-update (`DedicatedServer.Enabled`), as the mod start-up check already skips them. They log one line when a newer version exists.

### Safety

**An update can fail at any step and the install still starts, either on the new version or on the old one.**

- **Nothing without the player's yes.** No file is downloaded, staged or replaced until the player presses *Update*. *Later* and *Skip this version* change nothing on disk.
- **Staging.** Download to a `.part` file, check the size and sha256 against the signed manifest, and extract only the listed files. Check each file's sha256, then write the staged manifest last; that write is the commit point. Everything lives under `BepInEx/revamp-update/`.
- **Atomic swap.** The preloader writes its intent first, moves the current files to `previous/<version>/` and moves the staged files in. These are same-volume renames, replayed after a crash, as `ModActivation` does today.
- **The preloader's own DLL.** It is loaded while it runs, so replacing it may be refused on Windows or Wine. M0 tests renaming it aside. The fallback is to apply the new preloader at the following start.
- **Rollback.** The preloader marks the start a *trial*, and the plugin writes *ok* once the main menu shows. Two trial starts with no *ok* roll back to `previous/` and mark the version skipped. The main menu then says "0.70.1 failed to start; you are back on 0.70.0." A version in the manifest's `withdrawn` list is offered as "Go back to 0.70.0: 0.70.1 was withdrawn", with the same three buttons.
- **Never mid-session.** Files change only at game start. The prompt shows on the main menu only, and downloads run only on the main menu or in single player, never while hosting or joined.
- **Settings > Revamp > Updates.** *Check for updates at start*: on by default, or off. *Check now*. *Go back to 0.70.0* (shown while a previous version is kept). A skipped version is not asked about at start again; *Check now* offers the newest release even if it was skipped. The current version and the time of the last check. The section is visible in the player edition.
- **Saves.** When a release changes the save format, the manifest's `savesChanged` says so, the prompt says it too, and *Go back* across that release is refused with the reason.
- **Third-party mods.** A release that changes `MpApi` raises the API level and says so in its notes. Mods that declare a minimum RevaMP keep working on newer versions. Catalog mods' `revamp` field already follows the newest release. The release gate loads every current catalog mod on the new build. Workshop and TLD Loader mods are checked by the existing `LoaderModCheck`; the shim DLL updates together with RevaMP.

### Release side

**A session prepares and tests the release. A maintainer's signature publishes it. CI checks it but neither builds nor signs.**

1. A fix lands on `dev` as now, with its own targeted test.
2. A maintainer (Volkan or Yujiro) says "release". A session runs a new `tools/fixrelease.py`. It bumps the version (patch for fixes, minor when features are in), builds the player edition locally (CI has no game assemblies), and runs `package_audit.py`, `privacy_scan.py` and the unit projects. For the notes, it lists any diff that touches `Protocol.cs`, settings rows, `MpApi` or save code, and sets `savesChanged`. It then runs under Proton on the bench a smoke start (main menu reached, catalog mods loaded, 0 errors) and an upgrade test (the previous release updates itself to this one and starts). Finally it makes a *draft* GitHub release with the zip, `SHA256SUMS` and the unsigned manifest, plus a one-screen summary.
3. That maintainer reads the summary and runs `tools/signrelease.py vX.Y.Z` on their own machine, Linux or Windows. It asks for their key's passphrase, signs, publishes the release, and pushes `update.json` and its signature. That command is the release gate.
4. A CI job checks the published manifest: the signature, the zip hash and the links, extending `validate_manifest.py`. Then `dev` is merged into `main` as now.

**One gate for every release, lighter than today's.** It needs automated checks green, each change's own test, the smoke start, the upgrade test (under Proton every time, and on Windows by Yujiro), and a maintainer's signature. When the protocol changed, it also needs the two-player test. The rule is the same for every release; only that step depends on what the release changed.

**Key handling.** Each maintainer has their own release key: an encrypted key file on their own machine, unlocked by their own passphrase. Both public keys are compiled in, and the manifest says which key signed it. No key is ever in GitHub secrets or the repo, and `privacy_scan` refuses a key file. An offline recovery key, plus backups of the release keys, stay with Volkan. A lost or stolen release key is replaced by a manifest that the recovery key signs, naming the new key list; that needs the key-list field in the format from day one.

### Mods catalog

**RevaMP only at first. The catalog joins once it is signed.** Catalog mods already have a working updater: a start-up check that asks, then installs through `ModActions`. Their real gap is trust: `mods.json` is unsigned. M5 signs `mods.json` with the same key and lists catalog mod updates in the same prompt (Update, Later, Skip), reusing the staging and rollback code. Hand-installed and Workshop mods are never touched.

## Milestones

Each milestone proves one thing before the next one builds on it. Nothing reaches players before M4, which is a release a maintainer asks for.

| Milestone | What it builds | What it proves |
| --- | --- | --- |
| M0 spike | Throwaway code in a test copy, run under Proton here and on Windows by Yujiro: the preloader renames and replaces plugin DLLs and its own DLL; HTTPS from the preloader; `UnityWebRequest` from `Awake`; ed25519 verify in the game's Mono. | The swap works on both platforms, and how the preloader's own update is handled. |
| M1 updater core | Manifest parse and verify, staging, the journalled swap, trial and *ok* markers, rollback. Tested in `tools/unit` on a stand-in game folder (like `installer-test.sh`), including a kill at every step. | An interrupted or bad update never leaves a game that cannot start. |
| M2 in game | Settings > Revamp > Updates, the update prompt (Update, Later, Skip this version), the main-menu line after a download, go back; join refusals that name who is behind; version shown in the friends list. A test manifest URL (a `file://` address, as the mod catalog allows) drives it. | Players can see and control every update, and a version mismatch tells them what to do. |
| M3 release tooling | Keys made by Volkan and Yujiro, `fixrelease.py`, `signrelease.py` and the CI manifest check. A dry run against a test manifest that no player reads. | One command from either maintainer ships, and nothing ships without one. |
| M4 first real use | 0.70.0, installed by hand, carries the updater. The next release, 0.70.1, then goes out through it. | Players say yes and move up with one click. Measured only by the GitHub download counts of the 0.70.1 zip against 0.70.0's. |
| M5 catalog | Signed `mods.json`, and catalog mod updates in the same prompt, on the same code. | One trust model for everything RevaMP installs. |

## Risks

| Risk | What limits it |
| --- | --- |
| A bad release reaches every player who presses Update | The smoke start and upgrade test in the gate; rollback after two failed starts; `withdrawn` in the manifest. |
| Proton differs from Windows (file locks, renames, Z:\ paths, TLS), and AI-written code tends to assume Windows | Proton is tested first: M0 and every release's smoke and upgrade tests run under Proton on the bench. Yujiro tests on Windows. |
| The preloader cannot replace its own DLL | The new preloader is applied at the following start (M0 decides). |
| A maintainer's key is lost or stolen | The offline recovery key replaces it. GitHub access alone can never sign. |
| Players on 0.69.5 and older never get the updater | One manual update to 0.70.0, announced in the release notes and on tldrevamp.com. |
| A TLD beta update breaks RevaMP before the main menu | The check starts first in `Awake` and runs isolated. If the plugin does not load at all, only a manual update helps. |
| Windows antivirus distrusts a game that writes DLLs | Files are written only inside the game's own `BepInEx` folder, from GitHub release assets; watch for reports after M4. |
| A release changes the save format | Going back across it is refused, with the reason shown. |

## Backlog

These wait for a later pass and are not part of M0 to M5.

- **tldrevamp.com as a second source.** This waits until the site has been consolidated and Yujiro, who owns the domain, agrees. It needs:
    - `update.json` and its signature at a fixed path;
    - the release script pushing them through the websites repo;
    - no bot challenge on that path, plus an exception if Bot Fight Mode or Under Attack is ever switched on;
    - `Cache-Control: no-cache` for it, set in a `_headers` file.

    Today the site already serves files to a game-like request with no challenge and `max-age=0`. No format change is needed: the signature makes the host irrelevant, and older builds ignore a new sources field.

## Decisions

Volkan settled every open point on 2026-12-15; none remain.

- The game always asks before updating (Update, Later, Skip this version). Nothing installs silently.
- Every release is the same kind: same prompt, same flow, same gate.
- There is no preview or pre-release channel; testing happens on our own builds.
- Either maintainer, Volkan or Yujiro, can release, each signing with their own key.
- Volkan tests under Proton on Linux and Yujiro on Windows. Proton gets the closest look, because AI-written code tends to assume Windows.
- GitHub is the only source for now. tldrevamp.com gets consolidated in a later pass first, so its mirror is in the Backlog.
