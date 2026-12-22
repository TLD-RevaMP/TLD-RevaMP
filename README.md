# TLD RevaMP

TLD RevaMP is a BepInEx mod for The Long Drive that features performance optimizations, a multiplayer rewrite and a modding API.

> **This mod is Work In Progress.** Please expect bugs under gameplay and give feedback to further development.

## Before you start: what you need

- The Long Drive on Steam and on the Beta Branch
- Zip file from the releases page.
- No other mod loader installed in the game.

If you are playing multiplayer be mindful that your game and RevaMP versions have to match to be able to play together.

## Installing it

The **Releases** page has the zip: <https://github.com/TLD-RevaMP/TLD-RevaMP/releases>

Download the **`TLD-RevaMP-<version>.zip`** and unpack it into your game folder (Steam → right-click
*The Long Drive* → **Manage** → **Browse local files** shows you where that is).

To verify you have extracted correctly the winhttp.dll file should be in the game folder next to the exe.
 
On Linux and by extension SteamOS you also need this launch option:

```
WINEDLLOVERRIDES="winhttp=n,b" %command%
```

### Is it installed?

If the game is installed you will notice immediately the mods menu entry and the RevaMP watermark on the bottom-right (It is disableable.)

### Updating later

Follow the same steps as in the install but replace all files when asked to.

### Removing it

Close the game and delete `BepInEx/plugins/TLDRevamp`, `BepInEx/patchers/TLDRevamp` and `BepInEx/plugins/TLDRevampMods`
from the game folder. If no other mod uses BepInEx, delete `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version`,
`changelog.txt` and the `BepInEx` folder too, and on Linux remove the launch option.

## How to Join/Host
**Host**:
Load a save first then press the Host button in the multiplayer menu your friends can join following the instruction below.

**Client**:
Join your friends through the multiplayer menu their name should be there and you click on them then click on "Join".

**Join codes**: you don't have to be Steam friends. The host's card in the multiplayer menu shows a code like
`K7QF-2M9X-4TRD`, with a button to copy it. Whoever has the code presses **Join by code**, enters it and presses **Join**.
- Whoever has the code gets in, even if you set a password. You get a new code every time you host.
- The code contains your Steam account number, so it can lead to your Steam profile. It doesn't contain your IP address.

### While you play some things that may be handy.

- **Text chat** can be opened using **Enter**
- **Voice** By default you can hold the **K** key for proximity voice chat and **O** for global voice chat. More settings are available under RevaMP Settings.
- **Teleport** You can do **/tpa name** (Replace name with a players name.). This can be disabled by the host or configured to have a cooldown.
- **Hardcore** Is a harder game mode that brings features that give more difficulty to the game. 
- **Starting Fuel** The gas and diesel barrels in the start house, added in the beta by Genesz, have a toggle now, so that the game has a little bit more difficulty starting out.
- **Performance Overlay** Can be enabled by pressing **Page Up** and shows avg fps and other metrics.


## Terrain Generation
Alongside optimizations we have also added legacy terrain generation from before the beta.
We also added the ability to remove the crossroads and only have one main road.

The legacy terrain needs the 2023 version of the game, downloaded once through Steam: see
[docs/OLD2023-FROM-STEAM.md](docs/OLD2023-FROM-STEAM.md). Without it that option is greyed out.

## Troubleshooting

These are the ones people hit most often.

**"The host plays TLD RevaMP X, you Y. Both need the same version."**
You are on different versions. Update to the newest release on both machines: download the newest one from the
Releases page.

**"This game has a password." / "Wrong password."**
Type the host's password. If you did not know there was one, ask the host.

**"The game is full (16 players)."**
The session is full. Ask one of the players to leave, or start another game.

**The join hangs on the loading screen.**
It is waiting for the world. Give it a moment. After 60 seconds without progress you can press **Continue anyway**.
If the ground never arrives, ask the host to save and reload, or leave and rejoin.

**The game starts but RevaMP does not load (no Mods button on the main menu).**
Most often the game is on the wrong branch, or another mod loader is installed. Check that Steam is on the **beta**
branch, and remove any old TLDLoader or ModLoader install from the game folder. On Linux, check that the launch
option is set. A reinstall could help also.

**Desync during multiplayer gameplay.**
That is a bug. Press **Ctrl+Insert** right away (see below) and report it.

## Reporting a problem

**Do not open a public issue for a crash you cannot reproduce without a file.** The right route is:

1. **Press Ctrl+Insert** (either Ctrl) in the game right after the problem. Write what went wrong in the box that
   opens, if you like, and press **Enter**. Or type `/bug` and a short note in the chat (it is never sent as chat).
   That saves a report zip in `BepInEx/tldrevamp-feedback/` in your game folder. What is in it:
   [docs/BUG-REPORTS.md](docs/BUG-REPORTS.md).
2. **Describe the bug** in a GitHub issue: what you did, what you expected, what you saw instead, whether you
   hosted or joined, and your RevaMP version. That is all we need to start.
3. **Keep the report zips on your own computer.** Do not attach them to the issue, and do not upload them anywhere else.
   GitHub issues are public. If we need the file, we will ask you for it privately.

Report bugs here: <https://github.com/TLD-RevaMP/TLD-RevaMP/issues>

If you are not sure whether something is a bug or just a work in progress, ask on the issue tracker before writing a
long report. There is no shame in asking.

## Filming

This is heavily work in progress however is available to use for content creation.

- **Cinematic camera:** a free and an orbit camera for filming, unbound by default (Settings → Revamp → Keys). See
  [docs/CINEMATIC-CAMERA.md](docs/CINEMATIC-CAMERA.md).
- **Replays:** **Ctrl+F9** starts and stops recording, **Ctrl+F10** plays the latest recording. See
  [docs/REPLAY.md](docs/REPLAY.md).

## Add-ons

RevaMP has many mods that can be downloaded and installed separately, these mods can be installed in the mods menu.
They only take effect after a restart of the game.

### Joining a friend who uses mods

Everyone in a game needs the same mods. When yours differ from the host's, the join stops and one card explains it:

- **Official RevaMP** mods come from RevaMP's checked mod list. **Third party** mods come from a site your friend
  chose, shown by name: that is someone else's code running on your PC, so download those only if you trust them.
- **Download & quit** fetches them. Every file must match your friend's exactly, or nothing is installed.
- Start the game again: it runs your friend's mods for that one start and joins them by itself (the main menu says
  so in its lower left). The start after that, your own mods are back, untouched. Your own saves are never played
  with someone else's mods unless you choose to.
- A mod your friend installed by hand can't be downloaded: the card names the file, its folder and a short
  fingerprint. Ask your friend for the file, put it in that folder and join again. **Copy list** copies the details.
- If Steam is still starting when the game rejoins, it waits up to a minute; if the join can't start, join your
  friend from Multiplayer in that same start (restarting brings your own mods back).

When you host, Settings → Revamp → **Mod mirror** can point at your own list of mods for mods RevaMP's list doesn't have.

## Other things you may want

- **RevaMP's own settings**: **Settings → Revamp**, a tab in the game's own settings menu. Everything is explained
  where you change it, and there is a **Reset** button.
- **The Godot version** comes on its own Steam branch; RevaMP stays on the Unity beta. What to know, and what we will support:
  [docs/KEEP-UNITY.md](docs/KEEP-UNITY.md).
- **For developers**: how it works, the debug tools and how to build it: [docs/DEVELOPERS.md](docs/DEVELOPERS.md).
- **Modding**: the multiplayer API other mods are built on: [docs/MODDING-MULTIPLAYER.md](docs/MODDING-MULTIPLAYER.md).
- **Contributing**: how to help: [docs/CONTRIBUTING.md](docs/CONTRIBUTING.md).

## Credits and licence

TLD RevaMP is free software under the **GNU General Public License, version 3**: see [COPYING](COPYING). It is an
unofficial fan project, not made or endorsed by Gab and Genesz, the makers of The Long Drive. Credits and the
licences of the bundled code: [docs/LICENSING.md](docs/LICENSING.md).
