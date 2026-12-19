# Contributing

Issues and pull requests are welcome. This page covers reading the game's code, building, and testing a change.

For what RevaMP is, how it is installed and what it does to the game, see
[DEVELOPERS.md](DEVELOPERS.md). The player-facing introduction is in the [README](../README.md).

For the current state of the project (what is built, what is tested, what is still missing) see
[PROJECT-STATUS.md](PROJECT-STATUS.md). `tools/verify.sh` runs every unit project.

## Read the game's code: decompile it yourself

Most of the mod is Harmony patches on the game's own methods, so you will want the game's code next to the mod's. The
repository never contains it (no game files, no decompiled code: that code belongs to the game's developers), but you
can decompile your own copy, and we recommend it before working on anything that patches the game.

The game is a Unity Mono build, so its scripts are plain .NET assemblies in `TheLongDrive_Data/Managed/`:
`Assembly-CSharp.dll` (almost everything) and `Assembly-CSharp-firstpass.dll`.

With [ILSpy](https://github.com/icsharpcode/ILSpy)'s command line (any OS with the .NET SDK):

```sh
dotnet tool install -g ilspycmd
GAME="$HOME/.local/share/Steam/steamapps/common/The Long Drive"     # your install
ilspycmd -p -o ~/tld-revamp-cache/game-src "$GAME/TheLongDrive_Data/Managed/Assembly-CSharp.dll"
```

`-p` writes a project with one `.cs` file per type, which you can open in an editor or IDE and search. The ILSpy GUI
(Windows) or dnSpyEx work too. Some starting points: `mainscript` (the game's main state, `mainscript.s`),
`carscript` (cars), `objGenScript` (world generation and streaming), `menuhandler` / `DataFromMenuScript` (menu, seed).

Rules for the decompiled output:

- Keep it **outside this repository** (as above, or anywhere else) and never commit it, attach it or paste it into
  issues or pull requests. Refer to code by type and method name (`carscript.Update`) instead.
- It is for reading. The mod's code is written anew; don't copy the game's methods into it. A fix that changes part
  of a game method changes the game's own method at runtime instead: a transpiler that swaps only the calls it
  changes (`src/TLDRevamp/Fixes/GamePatch.cs`), or a Harmony reverse patch when the game's method has to run
  somewhere else (a worker thread). The source keeps no copy of the game's code, and a game update that moves a
  patched call leaves the method as the game has it (logged, counted in the bridge's `ping`).
- Decompile again after a game update. `tools/gamediff.py` does that into its own cache and lists which methods the
  mod patches or calls have changed (see [tools/README.md](../tools/README.md)).

## Build

The game must be on Steam's **beta** branch, with BepInEx 5.4.23. Then, as in [DEVELOPERS.md](DEVELOPERS.md#building-from-source):

```sh
tools/libs.sh     # copies the game's and BepInEx's reference assemblies into lib/ (never committed)
tools/build.sh    # builds, copies the DLLs into the game's BepInEx/plugins/TLDRevamp/, turns the debug bridge on
```

`TLD_DIR=/path/to/The Long Drive` points both at an install outside Steam's default library. `build.sh` turns the
debug bridge on in that install's config; set `Bridge = false` in `BepInEx/config/tldrevamp.core.cfg` again before
playing normally there.

## Test

`tools/doctor.py` checks your setup, read-only. [tools/README.md](../tools/README.md) explains the test tools: launching the game, seeded test worlds, benchmarks and
the two-machine multiplayer scenarios. A pull request is easiest to review with the test you ran, or a new script in
`tools/` that shows the bug and the fix.

## Pull requests

The **Mods** list (the Mods button on the main menu and in the pause menu) uses `packaging/mods.json` (format 1,
unknown fields ignored). Versions are newest first; URLs must be HTTPS GitHub release assets. `file` names the exact
DLL inside a ZIP; omit it for a bare DLL. `size` is the download size; `sha256` hashes the DLL, not the archive.
`revamp` is the oldest RevaMP the release works with: an older RevaMP does not offer that release (it offers the
newest one that fits, or shows `Needs RevaMP <version>`). Optional `tags` (at most six, up to 24 characters each)
show in the list and are searched. Optional pictures (an `icon` and up to six `screenshots`, each with its sha256 and
size) show on the mod's row and card: make them with `tools/modimages.py`, from the mod itself in the game
(docs/MODDING-MULTIPLAYER.md, "Mod pictures").

**Adding pictures for your mod** takes one pull request: the `mods.json` entry and its folder. The pictures live in this
repository, in `packaging/mod-images/<mod id>/` (the catalog's `imageBase` is `mod-images/`, so an entry names
`<mod id>/icon.png`, `<mod id>/1.jpg` ... `6.jpg`). Make the folder with
`tools/modimages.py <mod id> <icon> <screenshot>... --captions "first|second" --out packaging/mod-images`: it cuts the icon
square at 256x256, fits the screenshots to 1920x1080 JPEGs under 1 MB (EXIF and the like left out) and prints the
`icon`, `iconSha256`, `iconSize` and `screenshots` lines to paste into the entry. The pictures must show the mod itself
in the game: no adverts, no other mods' work. `python3 tools/validate_manifest.py` checks every picture in the folder
(it exists, its size and sha256 match the entry, within the limits, no metadata) and CI runs it, so a mismatch fails the
pull request. Keep the whole folder small: six pictures per mod at most, and replace a picture rather than adding a
second version of it.
The catalog is the list of installable releases: the downloaded DLL must match its catalog SHA-256. Publishing a
new catalog entry makes that release available without a RevaMP update (players read the catalog live from `dev`).
Players may also take a listed mod's newer GitHub releases before they are in the catalog, with the Unverified switch on
its Versions card (docs/DEVELOPERS.md); those are unchecked, so the catalog stays the approved list. Joiners install matching releases from the
catalog; the host never sends files. Hand-installed mods load as usual. Keep third-party DLLs out of the repository. Run `dotnet run --project tools/unit/ModCatalogTest.csproj` for the offline browser tests.
To try an unpublished catalog in game, set `[Mods] CatalogUrl` to a `file:///absolute/path/to/packaging/mods.json`
URI in `BepInEx/config/tldrevamp.core.cfg` (or type it in Settings → Revamp → Mods → Mod catalog address), then open Mods. Downloads still have to be GitHub release assets, and
each DLL must match the SHA-256 in the catalog you point at.

CI checks every pull request: the tools compile (Python 3.9 and the latest) and their helper tests pass, every unit
project in `tools/unit` passes (`tools/unit/run-all.sh` runs them the same way), the installer scripts pass a lint and
an install, repair and uninstall on a stand-in game folder, the package audit passes on a package-shaped fixture, and
`tools/privacy_scan.py` finds nothing. Run that scan before you push; it looks at what git tracks.

## Making a release

The version lives in one place: `BaseVersion` in `src/TLDRevamp/Plugin.cs`. The
build refuses to make a zip whose DLL version differs from it, so bump that first.
Two documents show it too, and need the same number: the placeholder in
`.github/ISSUE_TEMPLATE/bug_report.yml` and the table at the top of
`docs/NEXUS.md` (the version and the zip's name; `NexusDocTest` checks it). In
`docs/PROTOCOL.md`, mark the top number "Released in vX.Y.Z" and add it to the
sentence that says which release carries which number; if the top number was
already released and the wire changed since, raise `Protocol.Version` first
(that file says when). Commit all of it before `tools/package.sh`: a zip built
from uncommitted files is marked as such.

```sh
tools/libs.sh                                  # the reference assemblies into lib/ (never committed)
tools/package.sh                                # dist/TLD-RevaMP-<version>.zip
python3 tools/package_audit.py                  # the manifest, the licences, the version and INSTALL.txt agree
tools/pin-installer.sh                          # pin installer/install.sh and install.ps1 to that zip
sh tools/installer-test.sh sh                   # install, repair and uninstall on a stand-in game folder
```

`tools/package.sh` writes the zip; `tools/pin-installer.sh` writes the version,
the download URL and the SHA-256 into both installers and refuses to continue if
the zip's BepInEx files differ from the official BepInEx release. The licence
texts for everything bundled (`packaging/licenses/`) go into the zip as
`BepInEx/licenses/`; add a file there whenever a new third-party component is
bundled, and `tools/package_audit.py` checks that the zip really carries them.

`tools/package_audit.py` **fails closed**: with no package to inspect it reports a
problem and exits non-zero, because an audit that checked no package has proved
nothing about the package. Build one first (`tools/package.sh`), or pass
`--zip <path>`; `--repo-only` checks the repository's own files and says plainly
that the package was NOT checked.

Releases are tagged on `dev` (`vX.Y.Z`). After tagging, merge `dev` into `main`
and push it, so `main` always has the latest release: it is the branch GitHub
shows first, and its contributors list and commit count only count `main`.

```sh
git fetch origin && git switch main
git merge --no-ff origin/dev                    # a real merge commit: no squash or rebase, so every author is kept
git push origin main
python3 tools/releasemain.py                    # the newest release tag is reachable from origin/main
```

If the merge conflicts, take `dev`'s version of the file, but keep the AI notice
at the top of `README.md`, which only `main` has.

The Nexus Mods listing copy and the checklist for publishing it are in
[docs/NEXUS.md](NEXUS.md).

- One change per pull request, and say what you saw in game before and after.
- Contributions are under the project's licence, GPL-3.0 ([COPYING](../COPYING)).
- Multiplayer changes: everyone in a session runs the same version, so describe what happens with players on
  different machines (who owns the object, what the other player sees).
- No game files, decompiled code, other mods' DLLs or personal data (paths, Steam IDs, addresses) in commits.
