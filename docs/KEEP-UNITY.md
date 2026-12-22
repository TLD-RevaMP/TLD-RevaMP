# Keeping RevaMP's Unity version after the Godot release

The Long Drive is being remade in the Godot engine, and the game's official YouTube channel has posted
"December 25". RevaMP runs on today's Unity game: the Steam **beta** branch, build 16539689 ("V2024.11.26b_test").
RevaMP can't run in the Godot version. If you want to keep playing with RevaMP after the update, keep the Unity
game. This page shows how.

We don't know yet what Steam will do on the day: whether the beta branch stays on the Unity build, or whether every
branch moves to Godot. So the safest time to act is **before** Steam updates your game.

## 1. Back up your saves

Your worlds are in **Documents\TheLongDrive** (on Linux and Steam Deck, inside the game's Proton prefix:
`steamapps/compatdata/1017180/pfx/drive_c/users/steamuser/Documents/TheLongDrive`). Copy that folder somewhere safe.
Nobody has said yet whether the Godot version will read them.

## 2. Keep a copy of the game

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

## 3. Slow Steam down

Steam → right-click *The Long Drive* → **Properties** → **Updates** → **Only update this game when I launch it**.
Steam then doesn't update the game in the background, but it still does when you press Play. So this only buys
time: the copy from step 2 is what keeps the Unity game.

If the beta branch stays on the Unity build, staying on it (Properties → **Betas**) is enough. Check the branch's
build before you play: RevaMP needs build 16539689.

## If Steam already updated your game

Steam can still download the Unity beta's files by their depot manifest, with your own account, the way
[OLD2023-FROM-STEAM.md](OLD2023-FROM-STEAM.md) downloads the 2023 build. Open Steam's console (start Steam with
`steam -console`, or open `steam://open/console`) and run:

```
download_depot 1017180 1017181 2955431061162845146
```

Steam downloads the files into `<Steam>/steamapps/content/app_1017180/depot_1017181/` (on Linux:
`<Steam>/ubuntu12_32/steamapps/content/…`). Treat that folder like the copy in step 2: copy it somewhere outside
Steam, add `steam_appid.txt`, and put RevaMP back in from its zip. This works only as long as Steam keeps serving
that manifest; the manifest number is from Steam's own data for the beta branch (read 2026-12-19).

## What RevaMP will and won't do

- **RevaMP's Unity releases stay** on the [Releases page](https://github.com/TLD-RevaMP/TLD-RevaMP/releases) and
  keep working on build 16539689. The mod list in RevaMP's browser keeps working for them.
- **After the Godot release, the Unity version gets fixes only when something is badly broken.** Our work moves to
  the Godot version.
- **A RevaMP for the Godot version is planned**, not ready. Our plan, and what we know about the Godot version, are
  public: <https://github.com/TLD-RevaMP/godot-plan>.
- **Multiplayer needs the same game on every machine.** Everyone in a session must run the Unity build 16539689 and
  the same RevaMP version.
- **We never host or send game files**, not the Unity build and not old ones. Everything on this page uses your own
  Steam copy of the game.
