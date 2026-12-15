#!/usr/bin/env python3
"""Join errors on ONE machine, one game (docs/JOIN-ERRORS.md): the failures a game can meet alone, end to end.

  1 the main menu: a join to "not an address" -> MP-BAD-ADDRESS at once, the Multiplayer screen's error panel open
  2 a join to a closed port -> Steam gives up -> MP-NO-ANSWER, naming the address and its port; Details shows Steam's reason
  3 a host's Reject as the network delivers it to a client still connecting (mp error inject): MP-VERSION from a host with
    the catalog, MP-PASSWORD-WRONG from an older host (its text only, read back into the code)
  4 every code in the catalog on the panel (mp error show): it opens, and no text is cut off ("…")
  5 the host side, with loopback bots as joiners: a password the bot doesn't send -> the bot is refused MP-PASSWORD and the
    host's chat says so; a full game (maxplayers 2, two bots) -> MP-FULL and a line
  6 in the player's own world (pause menu): a failed join shows the panel there, and the player stays in the world
Shots (a few, JPEG, small) in SHOTS. Two-player cases (a real second game: other version, password, kick, the host
leaving mid-join) are in tools/joinerrors_mp.py, for when two-player tests are back.

  env TLD_DIR=<copy>/game TLD_TEST_COMPAT=<copy>/compat TLD_BRIDGE_PORT=<port> tools/joinerrors.py [--keep] [--port N]"""
import sys, time, pathlib, os, json, shutil, subprocess
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import game, tldenv
from bench import Bridge

HOST_PORT = int(sys.argv[sys.argv.index("--port") + 1]) if "--port" in sys.argv else 27471
SHOTS = pathlib.Path(os.environ.get("TLD_JOINERR_SHOTS", str(tldenv.GAME_DIR / "BepInEx/tldrevamp-evidence")))
VERDICTS = []


def until(fn, timeout=30, step=0.5):
    t = time.time()
    while time.time() - t < timeout:
        try:
            v = fn()
            if v: return v
        except Exception:
            pass
        time.sleep(step)
    return None


def verdict(name, ok, detail=""):
    VERDICTS.append((name, bool(ok)))
    print(f"{'PASS' if ok else 'FAIL'}  {name}  {detail}", flush=True)


def shot(b, tag):
    """A screenshot as a small JPEG (the disk is nearly full): SHOTS/joinerr-<tag>.jpg"""
    time.sleep(1.5)
    p = b("screenshot")["path"].split("\\")[-1]
    time.sleep(1.5)
    src = tldenv.GAME_DIR / "BepInEx/tldrevamp-evidence" / p
    SHOTS.mkdir(parents=True, exist_ok=True)
    dst = SHOTS / f"joinerr-{tag}.jpg"
    try:
        subprocess.run(["magick", str(src), "-quality", "82", str(dst)], check=True, capture_output=True)
        src.unlink()
    except Exception:
        dst = SHOTS / f"joinerr-{tag}.png"; shutil.move(str(src), dst)
    print(f"  shot {tag}: {dst}", flush=True)


def panel(b):
    return b("mp error")


def wait_panel(b, code=None, timeout=30):
    return until(lambda: (lambda p: p if p["open"] and (code is None or p["code"] == code) else None)(panel(b)), timeout)


def main():
    keep = "--keep" in sys.argv
    game.launch()
    b = Bridge()
    try:
        b("mp screen open")
        time.sleep(1)
        # 1 a bad address
        r = b("mp join not-an-address")
        p = wait_panel(b, timeout=5)
        verdict("1 BAD ADDRESS: refused at once", r.get("joinError") == "MP-BAD-ADDRESS" and p and p["code"] == "MP-BAD-ADDRESS",
                f"{r} panel {p and p['title']}")
        verdict("1 BAD ADDRESS: the address is quoted", p and '"not-an-address"' in p["what"], p and p["what"])
        shot(b, "1-bad-address")
        b("mp error ok")

        # 2 a closed port: nothing answers
        t0 = time.time()
        b("mp join 127.0.0.1:9")
        p = wait_panel(b, timeout=40)
        took = time.time() - t0
        s = b("mp session")
        verdict("2 CLOSED PORT: the panel says nobody answered", p and p["code"] == "MP-NO-ANSWER", f"{p and p['code']} after {took:.0f} s: {p and p['what']}")
        verdict("2 CLOSED PORT: names the address and port", p and "127.0.0.1:9" in p["what"] and "UDP port 9 " in p["fix"], p and p["fix"])
        verdict("2 CLOSED PORT: no text cut off", p and p["overflow"] == "", p and p["overflow"])
        verdict("2 CLOSED PORT: session reports it", s.get("joinError") == "MP-NO-ANSWER" and s.get("joinErrorShown") is True, f"{s.get('joinError')} shown {s.get('joinErrorShown')}")
        shot(b, "2-no-answer")
        d = b("mp error details")
        verdict("2 DETAILS: toggles", d["details"] is True and d["overflow"] == "", d["overflow"])
        shot(b, "2-no-answer-details")
        b("mp error ok")

        # 3 a host's Reject, delivered to a connecting client
        inj = b("mp error inject MP-VERSION")
        p = wait_panel(b, "MP-VERSION", timeout=10)
        verdict("3 REJECT (catalog host): MP-VERSION on the panel", p is not None and inj.get("clientError") == "MP-VERSION", f"{inj} {p and p['fix']}")
        verdict("3 REJECT: versions filled in", p and "0.69.6" in p["what"] and "0.69.6" in p["fix"], p and p["what"])
        shot(b, "3-version")
        b("mp error ok")
        inj = b("mp error inject MP-PASSWORD-WRONG old")
        p = wait_panel(b, "MP-PASSWORD-WRONG", timeout=10)
        verdict("3 REJECT (older host, text only): read back as MP-PASSWORD-WRONG", p is not None, f"{inj} {p and p['title']}")
        b("mp error details")
        p = panel(b)
        b("mp error ok")

        # 4 every code shows, nothing cut off
        codes = json.loads(subprocess.run(["dotnet", "run", "--project", str(pathlib.Path(__file__).resolve().parent / "unit/JoinErrorsTest.csproj"), "-c", "Release", "--", "--codes"],
                                          capture_output=True, text=True).stdout or "[]")
        cut = []
        for code in codes:
            b(f"mp error show {code}")
            p = wait_panel(b, code, timeout=5)
            if not p or p["overflow"]: cut.append(f"{code}:{p and p['overflow'] or 'not shown'}")
            d = b("mp error details")
            if d["overflow"]: cut.append(f"{code} details:{d['overflow']}")
            b("mp error ok")
        verdict(f"4 ALL {len(codes)} CODES: shown, nothing cut off", len(codes) >= 30 and not cut, ", ".join(cut))
        for code in ("MP-MODS", "MP-GAME-VERSION", "MP-KICKED"):
            b(f"mp error show {code}"); wait_panel(b, code, 5); shot(b, "4-" + code.lower()); b("mp error ok")
        b("mp screen close")

        # 5 the host side, loopback bots as joiners
        game.newgame()
        b(f"mp host {HOST_PORT} tumble42")
        time.sleep(2)
        b("mp bots 1 30 5")
        bots = until(lambda: (lambda x: x if x["bots"] and x["bots"][0]["code"] else None)(b("mp error bots")), 30)
        lines = [x[2] for x in b("mp session")["lines"]]
        verdict("5 PASSWORD: the bot is refused MP-PASSWORD", bots and bots["bots"][0]["code"] == "MP-PASSWORD", json.dumps(bots))
        verdict("5 PASSWORD: the host's chat says so", any("(MP-PASSWORD)" in l for l in lines), lines[-3:])
        b("mp dropbots 9")
        b("admin password off"); b("admin maxplayers 2")
        b("mp bots 2 30 5")
        bots = until(lambda: (lambda x: x if len(x["bots"]) == 2 and any(y["code"] == "MP-FULL" for y in x["bots"]) else None)(b("mp error bots")), 40)
        lines = [x[2] for x in b("mp session")["lines"]]
        verdict("5 FULL: the second bot is refused MP-FULL", bots is not None, json.dumps(b("mp error bots")))
        verdict("5 FULL: the host's chat says so", any("(MP-FULL)" in l for l in lines), lines[-3:])
        shot(b, "5-host-chat")
        b("mp dropbots 9")
        b("mp stop")
        time.sleep(1)

        # 6 in the player's own world: the panel in the pause menu, still in the world. The pause menu first, as a player
        # opens the screen from it: `mp screen open` in a world presses Escape and opens the screen in one frame, and the
        # screen's own check closes it again before the game marks the pause menu open
        b("call mainscript.s.OpenMenuWithEscape")
        until(lambda: b("get mainscript.s.pauseMenuOpen")["value"] is True, 10)
        b("mp screen open")
        time.sleep(1)
        verdict("6 OWN WORLD: the screen is open in the pause menu", b("mp screen")["open"])
        b("mp join 127.0.0.1:9")
        p = wait_panel(b, "MP-NO-ANSWER", timeout=40)
        in_world = b("get DataFromMenuScript.s.mainmenu")["value"] is False
        verdict("6 OWN WORLD: the panel shows in the pause menu, the player stays in the world", p is not None and in_world, f"{p and p['code']} in world {in_world}")
        shot(b, "6-own-world")
        b("mp error ok"); b("mp screen close")
    finally:
        if not keep:
            # while a join is still connecting, the bridge refuses commands (the host's developer policy): it ends in ~10 s
            for _ in range(3):
                try:
                    game.quit_game(); break
                except RuntimeError as e:
                    print("  quit:", e, flush=True); time.sleep(15)
            else:
                game.kill_prefix()
    bad = [n for n, ok in VERDICTS if not ok]
    print(f"\n{len(VERDICTS) - len(bad)}/{len(VERDICTS)} passed" + (": FAILED " + "; ".join(bad) if bad else ""))
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
