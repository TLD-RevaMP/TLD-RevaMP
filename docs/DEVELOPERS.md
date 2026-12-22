# TLD RevaMP for developers

The technical reference for TLD RevaMP: how the mod is installed, what it does to the game, how it is built and
released, and how the multiplayer protocol works. For a plain-language introduction and player instructions, see
the [README](../README.md). For how to contribute a change, see [CONTRIBUTING.md](CONTRIBUTING.md). For the test
tools that build, launch and drive the real game, see [tools/README.md](../tools/README.md).

**What is built, what is tested and what is still missing** is in
[PROJECT-STATUS.md](PROJECT-STATUS.md). The check entrypoint is `tools/verify.sh`.

## What RevaMP is

TLD RevaMP is a BepInEx 5 mod for **The Long Drive** (Steam, **beta branch**). It does two things:

- **Performance fixes.** Mirror refresh throttling, tiny distant part culling, grass camera throttling, sun shadow
  cascade reduction, and other trade-offs that are measured in game. Each has a default that was checked in game and
  chosen so the game looks the same as the original during normal play. The player-facing list of these, with the
  measured effect of each, is the **Settings → Revamp** tab (`src/TLDRevamp/RevampSettings.cs`), which is built by
  cloning the game's own *Misc* settings tab so it looks and behaves like a vanilla tab.
- **Multiplayer.** A from-scratch, seamless multiplayer implementation (`src/TLDRevamp/Net/`). The host's machine owns
  the world and the save; every machine simulates the objects near its own player.

Every change RevaMP makes to the game outside multiplayer (game bug fixes, performance, features, keeping the world the
same for everyone, VR) is listed in [FIXES.md](FIXES.md), by the folder of `src/TLDRevamp/Fixes/` it is in.

The repository contains only the mod's code, never game files.

## Installation, in detail

### The two installer scripts

`installer/install.sh` (Linux, Steam Deck) and `installer/install.ps1` (Windows) are the player-facing installers. They
are plain text and are meant to be read before they are run. Both support the same operations:

| Operation | `install.sh` | `install.ps1` |
| --- | --- | --- |
| Menu (install / update, repair, uninstall, quit) | default | default |
| Install or update without the menu | `--install` | `-Install` |
| Repair without the menu | `--repair` | `-Repair` |
| Uninstall without the menu | `--uninstall` | `-Uninstall` |
| Game folder, if Steam's own list does not find it | `--game-dir DIR` | `-GameDir DIR` |
| Proton prefix, if it is not next to the game | `--prefix DIR` | — |
| Use zips already downloaded instead of downloading | `--from DIR` | `-From DIR` |
| Don't ask "Go ahead?" | `--yes` (needs one of the three actions) | `-Yes` (needs one of the three switches) |
| Print the usage and exit | `--help` | — |

What an install does, in order (each step is printed as it happens):

1. **Finds the game.** `install.sh` reads Steam's own list of library folders
   (`steamapps/libraryfolders.vdf`, the normal, Flatpak and Snap locations), then the library holding
   `steamapps/appmanifest_1017180.acf` (The Long Drive's Steam app id is `1017180`), and takes
   `steamapps/common/<installdir>` if it holds `TheLongDrive.exe`. `install.ps1` does the same through the registry
   keys Steam uses (`HKCU:\Software\Valve\Steam` and the two 64-bit variants). A folder given with `--game-dir` /
   `-GameDir` is used instead. Both refuse to continue if that folder has no `TheLongDrive.exe`, and the PowerShell
   script refuses to run while the game is still open.
2. **Downloads two files and checks them.** BepInEx 5.4.23.5 from
   [BepInEx's own release](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.5) and the RevaMP zip from this
   repository's release. Each SHA-256 is written at the top of the script; a download that does not match stops the
   script before anything changes. `--from DIR` / `-From DIR` uses zips the user already downloaded, and they are
   still checked.
3. **Copies the files in.** All of BepInEx (`winhttp.dll`, `doorstop_config.ini`, `BepInEx/core`), plus from the
   RevaMP zip only `BepInEx/plugins/TLDRevamp` and the mod-action preloader `BepInEx/patchers/TLDRevamp`. A file it
   would replace that it did not put there itself is first copied to `RevaMP-installer/backup` in the game folder,
   and every file it adds is listed in `RevaMP-installer/installed-files.txt`. Nothing outside the game folder is
   touched except the game's own Proton prefix. No administrator or root rights are needed.
4. **On Linux, sets one Proton setting for this game only:** the line `"winhttp"="native,builtin"` in the game's own
   Proton prefix (`steamapps/compatdata/1017180/pfx/user.reg`, under `[Software\\Wine\\DllOverrides]`). This is the
   same thing as the launch option `WINEDLLOVERRIDES="winhttp=n,b" %command%`, so the launch option is not needed.
   Proton prefers its built-in `winhttp`, and the mod needs the game folder's own copy to load. If the prefix does not
   exist yet (the game has never been started), the script says so and asks for the launch option instead. The
   override that was there before is remembered in `RevaMP-installer/proton-override` and put back on uninstall.

**Repair** compares every installed file against the release and replaces the ones that are missing or different,
clears `BepInEx/cache` (a stale cache can stop BepInEx loading plugins), and moves any stray second copy of
RevaMP's own DLLs (`TLDRevamp.dll`, `TLDRevamp.Multiplayer.dll`, `TLDRevamp.Dev.dll`) found under `BepInEx/plugins`
into the backup folder rather than deleting it; the mod list's downloads in `BepInEx/plugins/TLDRevampMods` stay.
**Uninstall** removes exactly the files in `installed-files.txt`, restores everything from the backup, restores the
earlier Proton override and removes the `RevaMP-installer` folder. RevaMP's own settings (`BepInEx/config`), logs and
reports stay.

Each release's installer is pinned to that release. `tools/pin-installer.sh` rewrites the pinned block in both
scripts from a release zip, and checks that the BepInEx files inside the zip are byte-identical to the official
BepInEx release the scripts download. Update `BEPINEX_URL` and `BEPINEX_SHA256` in both scripts when BepInEx
changes.

### Manual installation

Unzip the release zip into the game folder so that `winhttp.dll` sits next to `TheLongDrive.exe`. On Linux and the
Steam Deck, also add the launch option `WINEDLLOVERRIDES="winhttp=n,b" %command%` unless the installer already set
the Proton override. `packaging/INSTALL.txt` ships in the zip with the same steps.

Remove any other mod loader (TLDLoader, ModLoader) from the game folder first. The installer is the recommended
route.

### Updating

Run the new release's installer and choose *Install or update*, or close the game and copy the new zip's files over
the old ones. Saves and settings stay. **Everyone in a session must run the same version.**

## The multiplayer, in detail

### Starting a session

The game's own **Multiplayer** button (pause menu and main menu) opens RevaMP's multiplayer screen instead of the
Steam lobby, and **F11** opens it too (`Plugin.KeyMpScreen`, `src/TLDRevamp/Net/MpScreen.cs`). The host's card offers
**Host** (a password is optional, and the host must have a world loaded or started); a friend's card offers **Join**.
**Join by code** takes a host's join code (`src/TLDRevamp/Net/JoinCode.cs`): the host's Steam account number and a secret
that is new for every session, in 12 letters and digits. It works without being Steam friends and without the password;
the secret goes where the password goes in the Hello. The same field takes an address: it connects by IP and port for
LAN play and dedicated servers, with `27070` as the default port.

The transport is Steam Networking Sockets (`src/TLDRevamp/Net/SteamTransport.cs`): Steam P2P for friends, with NAT
traversal and relay, so no port forwarding is needed. The mod also listens on a UDP port (default `27070`) so a
join can be made by address.

A session holds at most 16 players, the host included (`Session.MaxPlayers`). The host refuses to start if the port
is already held by another program, because Steam would otherwise host on it anyway and joiners would reach the
other program (`JoinChecks.PortTaken`).

### Joining

Joining loads the host's world and never touches the joiner's own saves. The host's machine owns the save.

While the join loads, a muted loading screen covers the game and shows each stage and the object counts, until the
host's world and the nearby terrain, roads, ground and shared objects are really there
(`src/TLDRevamp/Net/JoinLoading.cs`). **Escape** cancels the join. After 60 seconds without progress the screen offers
*Continue anyway* as well as *Cancel*. The screen is always on.

### The join checks

A join is refused, with the reason shown in the multiplayer screen, when:

| Reason | Message |
| --- | --- |
| Different mod versions | "The host plays TLD Revamp X, you Y. Both need the same version." |
| Same version, different code | "… (network protocol N), you … (protocol M): different builds of the same version. Both need the same build." |
| Unreadable request | "The host couldn't read your join request. … both need the same build." |
| Different multiplayer-API mods | the required-mods screen opens instead: what to install from the catalog (the host's exact DLL), what to enable, what to remove |
| Different TLD Loader mods | "Your TLD Loader mods (BepInEx/TLDLoaderMods) differ from the host's: … Both need the same ones." (`src/TLDRevamp/Net/LoaderModCheck.cs`; nothing is downloaded) |
| Different game version | "You and the host have different versions of The Long Drive … Update the game in Steam on both (beta branch), then join again." |
| Same game version, other data files | "Your game files differ from the host's … Verify the game files in Steam on both, then join again." |
| Different mods patching the world generators | "Mods that change how the world is generated differ between you and the host (the host has …; you have …)." |
| Wrong password | "This game has a password." / "Wrong password." |
| Kicked before | "You were kicked from this game." |
| Full | "The game is full (16 players)." |

The wire protocol and its history: [PROTOCOL.md](PROTOCOL.md). Every message and what heals it: [MESSAGES.md](MESSAGES.md); a new message needs a row there.

### The same world on every machine

Nothing of the world is sent: every machine generates the terrain, roads, buildings and scenery itself from the host's
seed, map and terrain mode. That gives everyone the same world only when the same code and data generate it, so the
host checks what each joiner generates from (`src/TLDRevamp/Net/WorldCheck.cs`, rules in `WorldCheckRules.cs`):

- **The game's code and data files.** `Plugin.GameBuild` (the game's `Assembly-CSharp.dll`) and the world's data files
  (the scenes, managers and asset files in `TheLongDrive_Data`), hashed on a worker thread at start and cached in
  `BepInEx/cache/tldrevamp-gamedata.txt` by name, size and time. A different game build used to be announced only;
  it gave players different buildings (the missing diner, playtests 2026-10-09/10).
- **Other mods' patches on the world generators.** Harmony patches on `roadGenScript`, `poiGenScript`, `objGenScript`,
  `terrainGenScript`, `terrainGenSettings`, `mapSettingScript` and the noise types, by any owner but RevaMP (its own
  are the same by the build check). Compared once the multiplayer-API mods match, so a missing mod is listed first.
- **RevaMP's order fixes are on for everyone in a session.** Scenery and ground used to depend on the order an area
  was reached in (`SceneryTileSync`, `TerrainSync`, both on `ObjGenFast`); so did crossroads buildings, which were
  placed while a neighbouring road chunk had no roads yet (`PoiRoadsSettled`: a building waits until all nine road
  chunks around it are finished; for a building near enough to be seen, the chunks it waits for are generated at
  once), the roads between two road
  chunks, which depended on which of the two the game handled first (`ChunkLinks`), and main road only buildings
  (`MainRoadOnlyRoads`). In every terrain, a building whose nearest point is a junction picked whichever of the
  equally near roads came first in a list ordered by arrival (`RoadTieOrder`), and of two buildings landing on one
  spot the first placed stayed (`PoiSpotOrder`: the candidate with the smaller x, then z, wins). The order fixes are always on.
  In a session scenery, terrain and scenery generation are also forced on; their settings rows say so, and the
  player's own choice counts again after the session. A host whose world was generated with them off has
  every generated tile and scenery chunk checked again against the roads and buildings there
  (`SceneryTileSync.RefreshAll`).
- **Buildings find their road from the seed** (`PureRoads`, crossroads and main road only). The roads are already a
  function of the seed (a road chunk's dots from its own `Random`, its roads and links from those dots, a road's shape
  from its two dots, noise and terrain height). Each road generator gets a shadow: a second `roadGenScript` with the
  same settings, never drawn or placed, driven through the game's own `UpdChunks` / `ConnectChunks` /
  `roadClass.Generate` for exactly the road chunks a building looks at, until they are finished. A building's road
  (`AlignPosToRoad`) and the road its height blends to are looked up there, so they are the same whatever the player
  loaded before, and buildings no longer wait for the live roads (`PoiRoadsSettled` and main road only's wait remain the
  fallback where the shadow is unavailable). Measured equal to the waiting rule: 4,778 placements compared on two
  copies (`PureRoadsTools.Compare`), 0 different. A building from a candidate is spawned only once no candidate within
  two building chunks of it is still waiting for its lookup, so the shared-spot rule never
  meets a spawned loser. Lookups get `PureRoads.BudgetMs` (2 ms) per frame, shadow roads included (a lookup not
  finished goes on next frame: when a building appears changes, never where); shadow chunks more than
  `EvictChunks` road chunks from every player are dropped and made again from the seed when needed. Bridge
  `call TLDRevamp.Fixes.PureRoads.Stats`.
- **Distant ground from the seed's roads** (`TerrainHorizon.PureFar`, every terrain mode). The coarse distant terrain
  is pulled onto the roads so a road isn't buried in a hill. That used the live generator's roads near the tile's
  centre at the moment the tile was placed, skipped a tile when the frame's budget ran out, and went through Unity's
  float coordinates (whose origin moves with the player): two copies arriving from opposite sides had different distant
  tiles at 7 of 12 spots. Now each placed tile waits in a queue until the shadow (`PureRoads.RoadsAround`, every road
  that can reach the tile; the old road too in old terrain) has its roads, and is corrected in global doubles from its
  original heights, `TerrainHorizon.FarBudgetMs` (2 ms) of tiles and shadow roads per frame. Measured with scenery:
  10,046 scenery chunks and ground tiles at 48 spots, 0 different; about +0.07 ms per frame for the terrain
  generator at ~1,800 km/h.

Bridge `worldcheck` shows the game build, the data hash, the generator patches, whether the
fixes are forced and the counters.

### What is shared

Players (on foot, seated, driving, as passengers, footsteps and other player sounds), cars (driving, crashes,
damage, parts coming off, fuel and fluids), loose items (carry, throw, drop), doors and gates of buildings, creatures
(hunting, attacks, shots, deaths, bodies), guns, bullet holes and explosions, sandstorms, tumbleweeds and the radio.
Players can stand in a driving bus or on a car.

Players can be anywhere on the map: each machine simulates the cars, items and creatures near its own player. The
protocol, the interest rules and the byte projections are in [MULTIPLAYER-ARCHITECTURE.md](MULTIPLAYER-ARCHITECTURE.md),
[SYNC-CONTROLS.md](SYNC-CONTROLS.md) and [INTEREST.md](INTEREST.md).

### Chat, voice and the host's tools

- **Text chat**: Enter (or the game's own multiplayer chat key).
- **Proximity voice**: hold the game's *Voice chat* key (K if it was never bound; the microphone is the one chosen in
  Steam). Players hear you within 60 m. The mode and volume are under **Settings → Revamp → Multiplayer**.
- The host can **mute** and **kick** players.
- **Teleport requests** (`/tpa <name>`, answered with `/y` or `/n`) are on by default with a 5-minute wait per
  player, and are set under **Settings → Revamp → Multiplayer → Teleport requests (when you host)**.
- **Session settings** (join placement, teleport requests, the developer policy, whether voice chat reaches
  everyone, and Hardcore) are set by the host and shown to joiners as read-only.
- **Hardcore** (`src/TLDRevamp/Net/Hardcore.cs`, off by default): each world's own, ticked on the new-game screen
  (`WorldGen/WorldOptions.cs`, `NewGameOptions.cs`) and kept beside its save (`<save>.world`; a save without that file
  follows the switch for every world there was in Settings before, `hardcore` in the settings file). Settings → Revamp →
  World → *Hardcore in this world* changes it while playing. It counts in single player and is what a hosted session
  starts with; the host's Session settings → *Hardcore* row changes the session and the world together, and a joiner
  plays by the host's. While it is on, the
  game's F1 developer menu closes as it opens and its last-spawn key spawns nothing (the host included; the bridge's
  own spawns are not the menu); a building's tanks (`poiScript.tanks`: faucets, water towers) hold no water, which is
  kept aside in the building's record and put back when Hardcore goes off; a crash treats every part as fully rusty
  (`attachablescript.WouldFallOff` at the rusty fifth of the force, with or without a condition, and
  `carscript.DamageStuff`'s body condition read as rusty), so cleaning changes looks only; a part a crash knocks off
  (`attachablescript.FallOFf`, on the machine that simulates the car) can't be mounted and is deleted for everyone 5 s
  later, whoever holds it then; and cleaning tools work on bodywork only: `partconditionscript.Repair` works on a
  car's body and on parts whose `attachablescript.fallOffCategory` is bodywork (doors, hood and trunk, bumpers, rims,
  hubcaps, mirrors, sun visors, glovebox, seats), and a tool's `washtriggerscript.Wash` works anywhere but on other
  parts and tires (`Hardcore.SurfaceOf`). Bridge: `mp hardcore [on|off]` (single player: the switch, not saved),
  `mp hardcore vanish <s>`.
- **Starting fuel** (`src/TLDRevamp/Fixes/Features/StartingFuel.cs`, on by default): the new-game screen's *Starting fuel*
  box off removes a new world's start-house barrels of petrol and diesel (three on the beta: 40 L petrol, 40 L and 23 L
  diesel) right after the house's fixed contents are made (`fixedSpawnScript.FStart` with `useStartCar`, once per world
  on the host or in single player: the building record's `spawnedFixed`). The other barrels, the jerry cans, the bottle
  and the start car's tank stay. Bridge: `get TLDRevamp.Fixes.StartingFuel.Last` lists the house's fuel and what went.
- **Voice to everyone**: holding the *Talk to everyone key* (Settings → Revamp → Multiplayer, **O** by default) sends
  that voice to every player, played without distance like a radio. Session settings → *Voice chat: Everyone hears
  everyone* does the same for every voice in the session.

## The mod catalog browser

**Mods**, a full-size row between Settings and Exit on the game's main menu and pause menu, opens the mod list
(`src/TLDRevamp/MainMenuButtons.cs` adds the row; the list is `src/TLDRevamp/Net/ModsScreen.List.cs`, its search, sort
and download numbers `src/TLDRevamp/Net/ModList.cs`). It has the tabs **All mods** and **Installed**, a search (name,
author, description, id, tags), a sort (*Most downloaded*, *Recently updated*, *Name*) and one row per mod with its
author, state, description, tags, downloads, last update, size and version. The download counts and dates come from
the GitHub release lists of the mods' repositories, kept for an hour in `BepInEx/cache/tldrevamp-modstats`.
**Install** or **Update** on a row downloads one mod at a time; **Cancel** on that row (or **Close**) stops the
download. **Disable / Enable** keeps a managed mod installed and changes whether it loads at the next start. **Remove**
asks first, also works while disabled and preserves the DLL as `.removed`. Changes take effect at the next start.
Updates keep disabled mods disabled and preserve the old file as `.replaced`.

**Updates at start** (like MSCLoader): when the main menu first shows, RevaMP fetches the catalog once in the
background. If a mod installed from the browser has a newer version in the catalog, the Mods screen opens and
asks *Update now?*; Yes downloads every listed update one after another, with the same checks as **Update**, and they load
at the next start. A mod kept on an older version from its **Versions** card is left out. Mods installed by hand are
updated the same way (their own DLL is set aside as `.replaced`); only one whose DLL also holds another plugin is named,
to update by hand. No goes back to
the main menu; the question comes again at the next start. Offline, nothing shows. Turn it off with *Check for mod updates at
start* (Settings → Revamp, Mods section). Test machines (bridge on) never check by themselves; `tools/modupdatecheck.py`
runs the check with the bridge command `mods check`.

Otherwise the catalog is fetched when the Mods screen is opened or **Refresh** is pressed. Offline, the screen says the
catalog is unavailable and installed mods keep working. The default catalog is this repository's `packaging/mods.json`
on the `dev` branch (`ModCatalog.DefaultUrl`); override it with `[Mods] CatalogUrl` in
`BepInEx/config/tldrevamp.core.cfg`, or in game in Settings → Revamp → Mods → Mod catalog address (Reset there goes back to the default).

**The catalog is the only approval.** A downloaded DLL must match its catalog SHA-256. Only GitHub release assets are
accepted (`ModCatalog.ReleaseUrl`), with bounded downloads and single-DLL ZIP validation. The newest valid catalog
version is offered. New releases become available when the catalog changes, without a RevaMP release.

**Unverified versions** are the one way past that, and only by the player's choice: the **Unverified** switch on a
mod's Versions card (`[Mods] ShowUnverified`, off by default, remembered) also lists that mod's newer GitHub releases the
catalog doesn't have yet (`ModUnverified`). They come only from the repository the catalog already takes the mod from,
and only releases named like its catalog ones (the newest catalog version's tag and asset name with the version swapped,
so one mod of a shared repository such as TLD-Mods is never offered as another); drafts never. They are marked
*unverified* (and *pre-release*), installing one asks first, and its zip must be a safe archive with only the mod's DLL
at the catalog's path; there is no hash to match. Its row then says *Unverified version x*. The start-up check offers
nothing older than what is installed, so an unverified version stays until a newer one is installed.
When API mods differ at join, `ModsNeeded` lists the host's required files and every problem before Reject. The
required-mods screen (`src/TLDRevamp/Net/ModsScreen.Needed.cs`: **Install**, **Install all**, **Enable**, **Copy list**)
installs identical hashes from the catalog; the host never sends mod files.

Only single-file mods are supported. The mod list and the required-mods screen both install into
`BepInEx/plugins/TLDRevampMods`. Mods installed by hand (state *On · installed by hand*) can be updated, or moved to another
version, from the list, which sets their own DLL aside as `.replaced`; they must be removed, enabled or disabled by hand. RevaMP's own DLLs and BepInEx core are protected.

Disabled files live in `BepInEx/disabled-mods/<id>/`, entirely outside the recursively scanned plugins tree. The
persistent intent lives separately in `BepInEx/disabled-mods/<id>.state`; a missing disabled DLL folder is reported
in the browser. Keep this folder when updating RevaMP, together with `BepInEx/patchers/TLDRevamp` (the preloader that
applies the queued moves before the plugins load).

The catalog format is described in [CONTRIBUTING.md](CONTRIBUTING.md).

## Reports, marks and the debug tools

**Page Down** writes one zip to `BepInEx/tldrevamp-feedback/`, named
`TLDRevamp-report-<date>-<time>.zip`. It contains `stats.json`, `blackbox.json`, `breakdown.json`, `errors.json`,
`fixes.json`, the numeric settings and the play log. Screenshots, raw logs and configs, player identities, paths and
local clock details are excluded, and the report note is privacy-cleaned (`src/TLDRevamp/TelemetryPrivacy.cs`).

**Scroll Lock** opens marks: Enter saves an optional note (up to 500 cleaned characters), Escape cancels. Notes can be
browsed and your own notes renamed in the panel. Each dated session folder under `marks/` contains local and received
captures and a compact automatic comparison page; `marks/index.json` and `index.txt` keep the full notes.

*Settings → Revamp → Debugging → Share my marks and reports with the players in this session* (off by default) exchanges
new captures with the other sharing players through the host. Received files identify senders by session player index
only. **Do not attach report zips, marks or play logs to a GitHub issue** (issues are public) or upload them anywhere.
Describe the bug and when it happened; the developers will ask for the files privately if needed.

Keys: **F11** multiplayer menu, **Page Up** overlay, **Page Down** report, **Insert** item traffic, **Scroll Lock**
marks, **Ctrl+Insert** bug report (either Ctrl; or `/bug note` in chat; see docs/BUG-REPORTS.md). Change them in Settings → Revamp → Keys or in
`BepInEx/config/tldrevamp.core.cfg`, section `[Keys]`. The ownership, ghost, link, comparison and event-feed shortcuts
are unbound by default. The game's Dev Mode keys have a page of their own, Settings → Revamp → Dev Mode keys (`src/TLDRevamp/DevModeKeys.cs`), and the developer menu's key list shows the keys set there: F1 opens its developer
menu as before, and its other hotkeys (fly, delete and bury spawned items, spawn the last item again, save, revive, time
of day, radio, test ragdoll, depth screenshot, debug spawner; the game had Caps Lock, X, U, 0/`, Home, F2–F4, F8–F10 and
End) are unbound until you choose a key.

**Debug tools** (Settings → Revamp → Debugging) include ownership/sync labels, last-received owner ghost boxes and
attachment/lock/rider link lines, all off by default. The same section has live partner comparison and a focused object
event feed, both off by default, plus local network-condition presets and latency/jitter/loss/duplication/reorder
controls with a persistent on-screen warning. The repro recorder saves numeric multiplayer actions and poses locally
for two-copy bridge replay. See [TELEMETRY.md](TELEMETRY.md) for the limits, the interpretation, the measured costs and
the bridge controls (`net ownership|ghost|ghostall|links on|off|state`), and [REPRO-FORMAT.md](REPRO-FORMAT.md) for the
recording format and the runner.

**Runtime switches** are listed in one place, `src/TLDRevamp/Switches.cs`: each with its kind (a test flips it, opt-in or
a value to tune, a player setting) and what its other value does. The bridge's `switches [text]` shows them with their
values now, `set <path> <value>` changes one. Bridge paths name the real member owner
shown by `switches`. When an experiment is finished its switch goes, with the old behaviour;
`tools/unit/SwitchesListTest` fails when a listed switch no longer exists.

## Building from source

Requirements: .NET SDK 10 (every `tools/unit` project and `tools/modscan` target .NET 10), the game (beta) with
BepInEx 5.4.23 installed.

```sh
tools/libs.sh          # copies the game's and BepInEx's reference assemblies into lib/ (never committed)
tools/package.sh       # builds and writes dist/TLD-RevaMP-<version>.zip
```

`tools/libs.sh` takes the game from `$TLD_DIR`, or Steam's default path. `tools/package.sh` builds the mod, checks
that the DLL's version string matches `src/TLDRevamp/Plugin.cs`, copies BepInEx and the mod's plugin folder into the
zip, writes `INSTALL.txt` with the version, ships the third-party licence texts, and refuses to build a zip that
contains configs, logs, third-party mods, or personal strings in the DLLs.

Releases for players are the **player edition** (`-p:RevampEdition=player`, `src/TLDRevamp/PlayerEdition.cs`): the same
code with the developer things off. Settings → Revamp has no Debugging section, the developer keys are
hidden and ignored (their bindings stay in the cfg; the game's own F1 developer menu stays), every debug overlay is
off (the performance overlay starts hidden; Page Up shows it), marks and reports are never shared
with other players, the background health, item and part watches don't run, and the config's debug bridge is ignored
(only an explicit `-tldbridge` on the command line starts it, for the test tools). `tools/package.sh` and
`tools/previewrelease.py` build it. The "TLD RevaMP <version> · WIP" mark stays on in it, as in a dev build, so shared
footage shows the game runs RevaMP (Settings → Revamp → Filmmaking turns it off); `tools/build.sh` and `tools/devrelease.py` build the full dev edition.

Other build and release steps:

| Command | What it does |
| --- | --- |
| `tools/build.sh` | builds and copies the DLLs into the game's `BepInEx/plugins/TLDRevamp/`, turning the debug bridge on |
| `tools/unit/run-all.sh [Name ...]` | runs every unit project (or the named ones) the way CI does; all green on any checkout, LF or CRLF |
| `tools/pin-installer.sh [zip]` | pins both installer scripts to a release zip and checks the BepInEx bytes |
| `tools/devrelease.py --dry-run` | builds the checked-out commit and zips it into `dist/`, nothing uploaded |
| `tools/devrelease.py` | the same, uploaded as a draft GitHub release |
| `tools/devrelease.py --public` | the same, uploaded as a public pre-release |
| `tools/previewrelease.py --version 0.69.2-preview.1 --title ... --notes notes.md [--dry-run]` | a preview for players: the player edition, player-written notes, a draft pre-release (`--public` publishes it) |

A dev build is a **draft** release by default: only people with write access see and download it, and its tag
`v<version>-dev.<commit>` only appears if someone publishes it. The installers stay pinned to their release; a dev
build is installed from its zip. In game it shows as e.g. `0.69.1-dev.c8d9c55`, and multiplayer only lets that exact
build join.

### Unit test golden rows

The unit extractors compile the current production sources with isolated game and transport fakes. They do not
need repository history. The `tools/unit/Entity*Rows.txt` output fixtures record bytes, decisions, counters and call
order for fixed inputs; `ReproRecorderRows.json` records the recorder's output. They are expected outputs, so an
intentional behaviour change should update them only after the new behaviour has been checked.

Run `UPDATE_GOLDEN_ROWS=1 bash tools/unit/run-all.sh` to regenerate all golden outputs from the current code, then
run `bash tools/unit/run-all.sh` normally. In PowerShell, set `$env:UPDATE_GOLDEN_ROWS='1'` before the first run and
remove it with `Remove-Item Env:UPDATE_GOLDEN_ROWS` before the second. Writers use UTF-8 without a BOM and CRLF.
Review the rows file diff: it shows the changed outputs and decision order, and is what a reviewer reads alongside
the behaviour change. Do not update rows just to silence an unexplained failure.

`LiveUsablesTest` produces the complete usable rows; `EntitySplitTest` also checks and updates its two codec rows.
`EntityKernelOutsideRows.txt` is a source-structure inventory of allowed outside table/writer references, not a
golden output. Its architecture check stays active during regeneration and changes require explicit review.
Inline expected byte vectors remain ordinary assertions.

### Developer plugin

Source builds deploy two BepInEx plugins: `TLDRevamp.dll` runs the game features, and `TLDRevamp.Dev.dll` holds labs, probes, diagnostic loggers, test bots, network simulation, debug panels and overlays. Build `src/TLDRevamp.Dev/TLDRevamp.Dev.csproj` to build both; `tools/build.sh` deploys both. Player releases ship without Dev. To add a lab, register its bridge commands, settings, keys and optional observations through the core hooks, and tick or draw it from the Dev runner. Core must never reference Dev.


### Shared test machines: the quiet window

Several people (or sessions) can run test games on one machine at once, except while someone measures performance:
then the machine must be quiet. The measuring side writes one line to `~/QUIET-WINDOW` on that machine:

```
<owner> until <ISO time>
```

for example `biomes-perf until 2026-12-15T14:28:52+01:00 (far water A/B)` (a time without a zone is that machine's
local time; anything after the time, and further lines, are notes, shown to whoever is refused). Keep it short
(30 minutes at most) and delete the file when done.

Every guarded test launch (`tools/game.py launch` and the scripts on top of it, on either machine) refuses while the
window holds, and says who holds it, until when, and to use the other machine or wait. It checks when the launch is
asked for and again inside the admitted unit just before the game starts, because a launch can wait in the admission
broker's queue for minutes. The owner's own launches pass with `TLD_QUIET_OWNER=<owner>` in the environment. A window
whose time is past is ignored with a warning; a file that can't be read as that line holds for 30 minutes from when it
was written, and the refusal shows the line it found and the form it expected. A target that can't be reached is a refusal too, not "no window".

## Release model

- **Releases** are published from `main` as a GitHub release with the version tag `v<version>`. The assets are the
  mod zip (`TLD-RevaMP-<version>.zip`, the player edition) and a `SHA256SUMS` file. The two installer scripts are left
  out of the releases for now (from 0.69.4, until they are tested again); they are still pinned to each release, and
  CI still runs them against it. The
  add-ons are not attached: they are released in [TLD-Mods](https://github.com/TLD-RevaMP/TLD-Mods) (World Map in its
  own repository) and installed from the mod list. The installers pinned to that release are committed in the same
  change.
- **Pre-releases** come from `dev`. The release title says so (e.g. *TLD RevaMP 0.69.1 (dev build)*, tag `v0.69.1`),
  and a pre-release is never marked as the latest release.
- **Dev builds** are drafts or public pre-releases from `tools/devrelease.py`, tagged `v<version>-dev.<commit>`.
- The wire protocol number changes when the protocol changes, and it is part of the join check: two builds of the
  same version with different protocol numbers do not join.
- Everyone in a session must run the same version and the same build.

## Credits and licensing

See [LICENSING.md](LICENSING.md).

## After a game update

Refresh `lib/` with `tools/libs.sh`, then run `bash tools/unit/run-all.sh GameLookupsTest`; it builds the core and
Dev plugins (Release) itself first when their DLLs are missing or older than the source, so the patch check never
reads a stale build. The test lists unresolved lookups and patch targets,
plus dynamic targets it cannot check. Known optional input probes and preloader-injected aliases
are printed separately; other missing members fail the test. Optional rendering types need
`Unity.Postprocessing.Runtime.dll` in `lib/` to be checked offline.

The startup block appears in BepInEx's `LogOutput.log`. A later missing lookup logs once at its
first use. Current totals and missing names are in Dev bridge `ping` (`gameLookups`) and in
bug/feedback reports (`stats.json`, also `gameLookups`). Caller locations contain source paths
only, without the build machine's parent directories. `GameLookupsAllowlist.tsv` names each
source-guard exception and its reason; unbounded bridge/mod requests are recorded at runtime.
