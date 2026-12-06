# TLD RevaMP

TLD RevaMP makes **The Long Drive** run better and lets you play it **with your friends, in the same world**.

It is a mod for the PC (Steam) version of the game.

> **This is a work in progress.** Expect bugs. Back up your saves before you play.

## Before you start: what you need

| | |
| --- | --- |
| **The game** | You need your own copy of **The Long Drive** on Steam. RevaMP is only the mod — it never contains game files, so it cannot work without the game installed. |
| **The beta branch** | RevaMP only works on the game's **beta** branch. In Steam: right-click *The Long Drive* → **Properties** → **Betas** → choose **beta**. Let Steam finish updating. |
| **Your own saves** | Your saves are yours. RevaMP never touches them during install, update or uninstall. Still, back them up before playing a test build. |
| **No other mod loader** | There must be **no other mod loader** in the game folder. If an old TLDLoader or ModLoader is installed there, remove it first: two loaders fight over the same plugins and the game will not start. |

You also need the **same RevaMP version** as everyone else in a session. If two of you run different versions, the
game will say so and refuse the join. That is on purpose: two different builds would each see a slightly different
world.

## Installing it

The **Releases** page has the zip: <https://github.com/TLD-RevaMP/TLD-RevaMP/releases>

Download the **`TLD-RevaMP-<version>.zip`** and unpack it into your game folder (Steam → right-click
*The Long Drive* → **Manage** → **Browse local files** shows you where that is). `winhttp.dll` has to end up next to
`TheLongDrive.exe`. On Linux and the Steam Deck you also need this launch option:

```
WINEDLLOVERRIDES="winhttp=n,b" %command%
```

Steam → *The Long Drive* → **Properties** → **General** → **Launch options**. The zip also contains `INSTALL.txt`
with the same steps.

### Is it installed?

Start the game. Its main menu has a **Mods** button between Settings and Exit: that is your proof it loaded.
**Page Up** shows a small overlay in the top-left corner with the RevaMP version and the frame rate.

### Updating later

Close the game and copy the new release zip's files over the old ones. Your saves and settings stay where they
are. **Tell everyone in your session to update too** — you cannot join each other across versions.

### Removing it

Close the game and delete `BepInEx/plugins/TLDRevamp`, `BepInEx/patchers/TLDRevamp` and `BepInEx/plugins/TLDRevampMods`
from the game folder. If no other mod uses BepInEx, delete `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version`,
`changelog.txt` and the `BepInEx` folder too, and on Linux remove the launch option.

## Your first multiplayer session

Multiplayer uses Steam's own networking, so there is **no port forwarding** to set up and no server to rent. If you
are friends on Steam, you can play.

### Hosting

1. Start or load your world, then press **F11** (or use the game's own **Multiplayer** button in the pause menu or
   the main menu).
2. Press **Host**. A password is optional — if you set one, your friends have to type it.
3. Your friends now see your game in their multiplayer menu.

### Joining

1. Press **F11** (or the game's **Multiplayer** button).
2. Pick the friend who is hosting and press **Join**. If they set a password, type it.
3. Your game loads **their** world. Your own saves are not touched. The host's machine owns the world and the save.

While the join loads, the screen is covered by a muted loading panel that shows each stage and how many objects have
arrived. It waits until the ground under you and the objects around you are really there, so you do not fall through
the world or land next to a car that is not there yet. **Escape** cancels the join. If it has not moved for 60
seconds, you get a **Continue anyway** button as well.

You do **not** have to be near each other. Every machine simulates the cars, items and animals near *its own* player,
so you can drive off in opposite directions and still both be in the same world.

### While you play

| | |
| --- | --- |
| **Text chat** | Press **Enter**. |
| **Voice** | Hold the game's **Voice chat** key (**K** if you never set one). Only players within about 60 m hear you. Hold **O** (Settings → Revamp → *Talk to everyone key*) to talk to every player, wherever they are. A host can make every voice reach everyone: Session settings → *Voice chat: Everyone hears everyone*. The microphone is the one Steam has chosen. |
| **The player list** | Shows who is in the game and their ping. The host can **mute** and **kick**. |
| **Teleport** | Type `/tpa <name>` in the chat to ask another player to teleport to you; they answer `/y` or `/n`. The host can turn this off. |
| **Hardcore** | Settings → Revamp → World → *Hardcore*: a harder game (no F1 developer menu, empty faucets, crashes break parts for good). The setting lists every rule. In multiplayer the host's setting counts. |
| **Starting fuel** | Settings → Revamp → World → *Starting fuel* off: a new world's start house has no barrels of petrol or diesel (its jerry cans and bottle stay). It counts only when a world is made; in multiplayer the host makes the world. |
| **Performance overlay** | **Page Up** shows and hides the overlay with the frame graph. It starts hidden. |
| **Bug report** | **Ctrl+Insert**, or `/bug` and a short note in the chat: see *Reporting a problem* below. |

## The world's shape

A new game can be **Crossroads** (the shape the game ships with), **Main road only**, or the **Old terrain (2023)**.
Pick it in the new-game screen's **Terrain** dropdown. See [docs/TERRAIN-MODES.md](docs/TERRAIN-MODES.md).

## When something goes wrong

These are the ones people hit most often.

**"The host plays TLD RevaMP X, you Y. Both need the same version."**
You are on different versions. Update to the newest release on both machines: download the newest one from the
Releases page.

**"… different builds of the same version. Both need the same build."**
Same version number, different code — usually one of you has a test build and the other has a normal release. Get the
same release on both machines.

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
option is set.

**Everything looks wrong — cars in the wrong place, doors on the wrong car, an item where it should not be.**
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

- **Cinematic camera:** a free and an orbit camera for filming, unbound by default (Settings → Revamp → Keys). See
  [docs/CINEMATIC-CAMERA.md](docs/CINEMATIC-CAMERA.md).
- **Replays:** **Ctrl+F9** starts and stops recording, **Ctrl+F10** plays the latest recording. See
  [docs/REPLAY.md](docs/REPLAY.md).

## Add-ons

RevaMP has optional mods. They are not in the RevaMP zip: the **Mods** button on the game's main menu, between
Settings and Exit (also in the pause menu), lists them and installs them. Changes take effect at the next start, so
restart the game. What each one does, with its source and releases: [TLD-Mods](https://github.com/TLD-RevaMP/TLD-Mods).

When joining with missing or different mods, a screen lists what you need and what to remove. Install individual
mods or **Install all** from the catalog, then restart the game and join again.

## Other things you may want

- **The mod's own settings**: **Settings → Revamp**, a tab in the game's own settings menu. Everything is explained
  where you change it, and there is a **Reset** button.
- **For developers**: how it works, the debug tools and how to build it: [docs/DEVELOPERS.md](docs/DEVELOPERS.md).
- **Modding**: the multiplayer API other mods are built on: [docs/MODDING-MULTIPLAYER.md](docs/MODDING-MULTIPLAYER.md).
- **Contributing**: how to help: [docs/CONTRIBUTING.md](docs/CONTRIBUTING.md).

## Credits and licence

TLD RevaMP is free software under the **GNU General Public License, version 3**: see [COPYING](COPYING). It is an
unofficial fan project, not made or endorsed by Gab and Genesz, the makers of The Long Drive. Credits and the
licences of the bundled code: [docs/LICENSING.md](docs/LICENSING.md).
