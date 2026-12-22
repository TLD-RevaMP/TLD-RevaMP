# RevaMP and The Long Drive's Godot version

The Long Drive is being remade in the Godot engine, expected on December 25. The developer has said
in a YouTube comment that the Godot version **won't replace the main version of the game**: it comes on a separate
Steam branch.

**So you don't have to do anything to keep playing with RevaMP:**

- Stay on the Steam **beta** branch (right-click *The Long Drive* → **Properties** → **Betas**). RevaMP runs on that
  branch's Unity build, 16539689 ("V2024.11.26b_test").
- Don't switch to the Godot branch in the copy you play RevaMP with. RevaMP can't run in the Godot version.

What we don't know yet is what the Godot branch will be called, and whether today's beta branch stays exactly as it is.
If you want to be safe whatever happens, back up your saves and keep a copy of the game, as below. It takes a few
minutes, and with a copy you can also have both versions side by side.

## To be safe: back up your saves

Your worlds are in **Documents\TheLongDrive** (on Linux and Steam Deck, inside the game's Proton prefix:
`steamapps/compatdata/1017180/pfx/drive_c/users/steamuser/Documents/TheLongDrive`). Copy that folder somewhere safe.
Nobody has said yet whether the Godot version will read them.

## To be safe: keep a copy of the game

1. Steam → right-click *The Long Drive* → **Manage** → **Browse local files**.
2. Copy the whole folder somewhere outside Steam's folders, for example `Documents\TLD-Unity`. With RevaMP installed,
   the copy has it too (`BepInEx`, `winhttp.dll`).
3. In the copy, make a text file named **`steam_appid.txt`** next to `TheLongDrive.exe`, containing just `1017180`.

To play the copy, start Steam, then start `TheLongDrive.exe` from the copy. The `steam_appid.txt` file tells Steam
which game it is, so multiplayer and your Steam name still work. RevaMP's own test tools run copies of
the game this way.

On Linux and Steam Deck, add the copy's `TheLongDrive.exe` to Steam as a non-Steam game, set it to run with Proton
(Properties → Compatibility), and give it the same launch option RevaMP needs:
`WINEDLLOVERRIDES="winhttp=n,b" %command%`.

## If your game is no longer the Unity build

First check **Properties** → **Betas**: on the beta branch, Steam should give you the Unity build back. If the beta branch
itself has changed, Steam can still download the Unity beta's files by their depot manifest, with your own account, the way
[OLD2023-FROM-STEAM.md](OLD2023-FROM-STEAM.md) downloads the 2023 build. Open Steam's console (start Steam with
`steam -console`, or open `steam://open/console`) and run:

```
download_depot 1017180 1017181 2955431061162845146
```

Steam downloads the files into `<Steam>/steamapps/content/app_1017180/depot_1017181/` (on Linux:
`<Steam>/ubuntu12_32/steamapps/content/…`). Treat that folder like the copy above: copy it somewhere outside
Steam, add `steam_appid.txt`, and put RevaMP back in from its zip. This works only as long as Steam keeps serving
that manifest; the manifest number is from Steam's own data for the beta branch (read 2026-12-19).

## What RevaMP will and won't do

- **RevaMP's Unity releases stay** on the [Releases page](https://github.com/TLD-RevaMP/TLD-RevaMP/releases) and
  keep working on build 16539689. The mod list in RevaMP's browser keeps working for them.
- **RevaMP for the Unity version stays and still gets fixes**, next to the one for Godot. New work will mostly go into
  the Godot version.
- **A RevaMP for the Godot version is planned**, not ready. Our plan, and what we know about the Godot version, are
  public: <https://github.com/TLD-RevaMP/godot-plan>.
- **Multiplayer needs the same game on every machine.** Everyone in a session must run the Unity build 16539689 and
  the same RevaMP version.
- **We never host or send game files**, not the Unity build and not old ones. Everything on this page uses your own
  Steam copy of the game.
