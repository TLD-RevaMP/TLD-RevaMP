#!/usr/bin/env python3
"""Join errors with two players (docs/JOIN-ERRORS.md): what one game can't show alone. Ready for when two-player tests
are back; written in sessiontest.py's way (mplib: the desktop hosts, the second game joins as "the joiner").
  1 no password            -> the joiner: MP-PASSWORD on the panel, still in its own game; the host's chat: "(MP-PASSWORD)"
  2 a wrong password       -> MP-PASSWORD-WRONG on the joiner, a line on the host
  3 the right password     -> joins (the panel stays closed)
  4 kick in the game       -> the joiner back on the main menu, the panel open: "Session ended", MP-KICKED
  5 rejoin after the kick  -> MP-KICKED, a host line
  6 the host stops while the joiner loads its world -> MP-HOST-LEFT or MP-LOST on the joiner's main menu (not a hang)
  7 the host stops while the joiner plays           -> "Session ended", MP-LOST-GAME, back on the main menu
Optional, with a second build on the joiner (--old-joiner): a 0.69.5 release joining this build is refused with the
whole message as text (its own orange line), and the host's chat names the version.
  tools/joinerrors_mp.py [--no-build] [--relay iad|off] [--old-joiner]"""
import sys, time, pathlib
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import game
from mplib import Agent, ensure_both, seeded_both

RELAY = sys.argv[sys.argv.index("--relay") + 1] if "--relay" in sys.argv else "off"
PW = "tumble42"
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


def lines(s): return [x[2] for x in s("mp session")["lines"]]
def host_said(h, code): return until(lambda: any("(" + code + ")" in l for l in lines(h)), 10)
def in_menu(s): return s("get DataFromMenuScript.s.mainmenu").get("value") is True


def joiner_error(J, timeout=60):
    """The joiner's panel once its join ended: {code, title, ...} or None."""
    return until(lambda: (lambda p: p if p["open"] else None)(J("mp error")), timeout)


def ok_panel(J):
    J("mp error ok")


J = Agent()
ensure_both("--no-build" not in sys.argv)
with game.ProtectedSession():
    h = seeded_both(J)
    for s_ in (h, J): s_("set TLDRevamp.TestSafetyTools.BlockAutoSave True")
    if RELAY != "off": h(f"net relay {RELAY}"); J(f"net relay {RELAY}")
    h(f"mp host 27070 {PW}")
    hid = h("net me")["steamId"]
    try:
        # in the joiner's own world: the pause menu first, then the Multiplayer screen (opened straight from the world,
        # the screen closes again before the game marks the pause menu open, and the error waits in the chat for it)
        J("call mainscript.s.OpenMenuWithEscape"); time.sleep(1)
        J("mp screen open"); time.sleep(1)
        print("  joiner's Multiplayer screen open:", J("mp screen").get("open") if isinstance(J("mp screen"), dict) else J("mp screen"), flush=True)
        # 1, 2 passwords
        J(f"mp joinid {hid}")
        p = joiner_error(J)
        verdict("1 NO PASSWORD: MP-PASSWORD, still in its own game", p and p["code"] == "MP-PASSWORD" and not in_menu(J), p and p["title"])
        verdict("1 NO PASSWORD: the host is told", host_said(h, "MP-PASSWORD"))
        ok_panel(J); time.sleep(3)
        J(f"mp joinid {hid} wrong")
        p = joiner_error(J)
        verdict("2 WRONG PASSWORD: MP-PASSWORD-WRONG", p and p["code"] == "MP-PASSWORD-WRONG", p and p["title"])
        verdict("2 WRONG PASSWORD: the host is told", host_said(h, "MP-PASSWORD-WRONG"))
        ok_panel(J); time.sleep(3)
        # 3 joins
        J(f"mp joinid {hid} {PW}")
        verdict("3 RIGHT PASSWORD: joins, no panel", until(lambda: J("mp status")["client"]["ready"], 150) and not J("mp error")["open"])
        J("set TLDRevamp.TestSafetyTools.BlockAutoSave True")
        jid = J("mp status")["client"].get("id")
        # 4 kicked while playing
        h(f"mp kick {jid}")
        p = joiner_error(J, 60)
        verdict("4 KICKED: main menu, the panel says the session ended", p and p["code"] == "MP-KICKED" and until(lambda: in_menu(J), 30), p and p["title"])
        ok_panel(J); time.sleep(3)
        # 5 rejoin after the kick
        J(f"mp joinid {hid} {PW}")
        p = joiner_error(J)
        verdict("5 REJOIN AFTER KICK: MP-KICKED", p and p["code"] == "MP-KICKED", p and p["what"])
        verdict("5 REJOIN AFTER KICK: the host is told", host_said(h, "MP-KICKED"))
        ok_panel(J)
        # 6 the host stops while the joiner loads: a new session, so the kick is forgotten
        h("mp stop"); time.sleep(2); h(f"mp host 27070 {PW}"); time.sleep(2)
        J(f"mp joinid {hid} {PW}")
        until(lambda: J("mp status")["client"].get("id", 0) > 0, 60)
        h("mp stop")
        p = joiner_error(J, 90)
        verdict("6 HOST STOPS MID-JOIN: a message, not a hang", p and p["code"] in ("MP-HOST-LEFT", "MP-LOST"), p and p["code"])
        ok_panel(J)
        # 7 the host stops while the joiner plays
        h(f"mp host 27070 {PW}"); time.sleep(2)
        J(f"mp joinid {hid} {PW}")
        until(lambda: J("mp status")["client"]["ready"], 150)
        J("set TLDRevamp.TestSafetyTools.BlockAutoSave True")
        h("mp stop")
        p = joiner_error(J, 60)
        verdict("7 HOST STOPS IN GAME: session ended, MP-LOST-GAME", p and p["code"] in ("MP-LOST-GAME", "MP-HOST-LEFT") and until(lambda: in_menu(J), 30), p and p["code"])
        ok_panel(J)
        if "--old-joiner" in sys.argv:
            # the joiner runs a build from before the catalog: it reads the host's whole message as text
            h(f"mp host 27070 {PW}"); time.sleep(2)
            J(f"mp joinid {hid} {PW}")
            s = until(lambda: (lambda x: x if x.get("endReason") else None)(J("mp session")), 60)
            verdict("8 OLD JOINER: the whole message as text, with its code", s and "(MP-" in s["endReason"], s and s["endReason"])
            verdict("8 OLD JOINER: the host is told", host_said(h, "MP-BUILD") or host_said(h, "MP-VERSION"))
    finally:
        try: h("mp stop")
        except Exception: pass
bad = [n for n, ok in VERDICTS if not ok]
print(f"\n{len(VERDICTS) - len(bad)}/{len(VERDICTS)} passed" + (": FAILED " + "; ".join(bad) if bad else ""))
sys.exit(1 if bad else 0)
