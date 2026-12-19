#!/usr/bin/env python3
"""Freeze the Unity game: copy its files out of Steam (or a depot download) into a folder laid out like a Steam
library, so the copies of tools/installs and the test copy keep the Unity game after Steam updates its own install
(tools/README.md, "Keeping the Unity game").

    python3 tools/freezegame.py --to DIR [--from GAME_FOLDER --buildid N --branch NAME]

--from defaults to Steam's install (found under TLD_STEAM), whose appmanifest gives the build id and branch. For any
other folder, such as a depot download of the 2023 default branch, give them: --buildid 11140890 --branch public.

It writes DIR/steamapps/appmanifest_1017180.acf, DIR/steamapps/common/The Long Drive/ (the game's own files only:
no BepInEx, no mods) and DIR/FROZEN.txt (build, branch, SHA-256 of Assembly-CSharp.dll, date). On btrfs or XFS the
files are reflinks: they share disk blocks with the source, so the copy costs almost nothing until Steam changes
the source. Then set TLD_GAME_SOURCE=DIR in tools/local.env or ~/.config/tld-revamp/tools.env.
Steam's folder is only read. DIR must not exist yet.
"""
import argparse
import datetime
import hashlib
import os
import pathlib
import re
import shutil
import subprocess
import sys

import tldenv

GAME_ENTRIES = ["TheLongDrive.exe", "TheLongDrive_Data", "MonoBleedingEdge", "UnityPlayer.dll", "UnityCrashHandler64.exe"]  # tools/installs Files.GameEntries
DLL = "TheLongDrive_Data/Managed/Assembly-CSharp.dll"


def steam_game():
    """Steam's install of the game: (folder, build id, branch) from the appmanifest in Steam's libraries."""
    libs = [tldenv.STEAM]
    vdf = tldenv.STEAM / "steamapps/libraryfolders.vdf"
    if vdf.exists():
        libs += [pathlib.Path(p) for p in re.findall(r'"path"\s+"([^"]+)"', vdf.read_text(errors="replace"))]
    for lib in libs:
        acf = lib / f"steamapps/appmanifest_{tldenv.APP_ID}.acf"
        if not acf.exists():
            continue
        text = acf.read_text(errors="replace")
        d = re.search(r'"installdir"\s+"([^"]+)"', text)
        b = re.search(r'"buildid"\s+"(\d+)"', text)
        k = re.search(r'"BetaKey"\s+"([^"]*)"', text)
        game = lib / "steamapps/common" / (d.group(1) if d else "The Long Drive")
        if (game / "TheLongDrive.exe").exists():
            return game, b.group(1) if b else None, (k.group(1) if k and k.group(1) else "public")
    raise SystemExit(f"no install of the game found in Steam's libraries under {tldenv.STEAM} (set TLD_STEAM)")


def copy(src, dst):
    if sys.platform.startswith("linux"):
        subprocess.run(["cp", "-a", "--reflink=auto", str(src), str(dst)], check=True)
    elif src.is_dir():
        shutil.copytree(src, dst)
    else:
        shutil.copy2(src, dst)


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--to", required=True)
    p.add_argument("--from", dest="src")
    p.add_argument("--buildid")
    p.add_argument("--branch")
    args = p.parse_args()
    if args.src:
        src = pathlib.Path(os.path.expanduser(args.src)).resolve()
        if not (args.buildid and args.branch):
            raise SystemExit("--from needs --buildid and --branch (Steam's appmanifest only describes Steam's own install)")
        build, branch = args.buildid, args.branch
    else:
        src, build, branch = steam_game()
        build, branch = args.buildid or build, args.branch or branch
    dst = pathlib.Path(os.path.expanduser(args.to)).resolve()
    if not (src / DLL).exists() or not (src / "TheLongDrive.exe").exists():
        raise SystemExit(f"{src} isn't the Unity game (no {DLL}): has Steam already replaced it?")
    if dst.exists():
        raise SystemExit(f"{dst} already exists: freeze into a new folder")
    if str(dst).startswith(str(tldenv.STEAM.resolve()) + os.sep):
        raise SystemExit("not inside Steam's folder: Steam would treat it as its own")

    game = dst / "steamapps/common/The Long Drive"
    game.mkdir(parents=True)
    for entry in GAME_ENTRIES:
        if (src / entry).exists():
            copy(src / entry, game / entry)
    for shot in (game / "TheLongDrive_Data").glob("*.png"):   # the test bridge's screenshots (tools/installs skips them too)
        shot.unlink()
    beta = "" if branch == "public" else f'\t"UserConfig"\n\t{{\n\t\t"BetaKey"\t\t"{branch}"\n\t}}\n'
    (dst / f"steamapps/appmanifest_{tldenv.APP_ID}.acf").write_text(
        f'"AppState"\n{{\n\t"appid"\t\t"{tldenv.APP_ID}"\n\t"installdir"\t\t"The Long Drive"\n\t"buildid"\t\t"{build}"\n{beta}}}\n')
    sha = hashlib.sha256((game / DLL).read_bytes()).hexdigest()
    files = sum(len(f) for _, _, f in os.walk(game))
    (dst / "FROZEN.txt").write_text(
        f"The Long Drive (Unity), frozen for tools/installs and the test tools (TLD_GAME_SOURCE={dst})\n"
        f"branch {branch}, Steam build {build}, {files} files\nAssembly-CSharp.dll SHA-256 {sha}\n"
        f"copied from {src} on {datetime.date.today().isoformat()}\n")
    print(f"frozen: {branch} branch, build {build}, {files} files, Assembly-CSharp.dll {sha[:12]}, in {dst}")
    print(f"next: TLD_GAME_SOURCE={dst} in tools/local.env or ~/.config/tld-revamp/tools.env")
    return 0


if __name__ == "__main__":
    sys.exit(main())
