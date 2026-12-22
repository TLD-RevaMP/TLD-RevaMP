#!/usr/bin/env python3
"""Every control of RevaMP's screens clicked once, as the mouse would (bridge `uisweep`, src/TLDRevamp.Dev/UiSweep.cs), in a
running test copy: each screen reached by real clicks from the menu, what changed printed, and what looks wrong listed at the
end: a click that changes nothing, an error, a control under something else or outside the screen. Web pages and quitting are
caught, not run. Texts that are cut off, tiny or over the edge are listed too, on every screen reached. Changes settings and installs or removes listed mods: only on a copy of your own.
  tools/uisweep.py mp revamp newgame mods     from the main menu
  tools/uisweep.py world:<save>               loads the save, then the pause menu's screens
"nothing happened" is a lead, not a verdict: a key row clicked while another waits only moves "Press a key", and a Refresh
shows nothing when nothing is new."""
import sys, re, json, time, collections, pathlib
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from bench import Bridge

b = Bridge()


def items(b): return b("uisweep list")["items"]
def state(b): return b("uisweep state")
def until(fn, seconds, step):
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        if fn(): return True
        time.sleep(step)
    return False
def inworld(b): return b("get DataFromMenuScript.s.mainmenu")["value"] is False and b("get mainscript.s.player")["value"] is not None


FIND = []; DONE = collections.Counter(); WAIT = 0.35
clean = lambda s: re.sub(r"<[^>]+>", "", s or "").strip()
def noise(t): return re.match(r"\d\d:\d\d( ?\d\d)?(#\w+)?$", clean(t)) or "fps" in t.lower() or "Overlay" in t
def snap():
    s = state(b); return collections.Counter(x for x in s["texts"] if not noise(x)), s["caught"]
def errors(): e = b("errors"); return e["errors"] + e["exceptions"]
def ours(x): p = x["path"]; return any(k in p for k in ("TLDRevamp", "TabRevamp", "Revamp"))
def name(x):
    p = re.sub(r"\(Clone\)", "", x["path"]); return "/".join(p.split("/")[-2:]) + " '" + clean(x["label"])[:40].replace("\n", " ") + "'"
def find(pred):
    for x in items(b):
        if pred(x): return x
def click(x, v=None):
    try: r = b(f"uisweep click {x['id']}" + (f" {v}" if v is not None else ""))
    except RuntimeError as e: r = {"error": str(e)[:120]}
    time.sleep(WAIT); return r
def goto(steps):
    for st in steps:
        x = find(st)
        if not x: return False
        click(x); time.sleep(0.4)
    return True
def home():
    b("call TLDRevamp.Net.ModsScreen.AnswerChoice -1"); b("call TLDRevamp.Net.ModsScreen.Close"); b("call TLDRevamp.Net.MpScreen.Close"); time.sleep(0.2)
    for _ in range(4):
        x = find(lambda x: re.search(r"/(ButtonBack|BackButton|ButtonClose|ButtonExitSettings)$", x["path"]) and x["can"] and "TLDRevamp" not in x["path"])
        if not x: break
        click(x)
CUT = {}
def cut(where):
    """every text on this screen that can't be read in full, once"""
    for t in b("uisweep cut")["cut"]:
        key = (norm(re.sub(r"\(Clone\)", "", t["path"])).split("/")[-1], clean(t["text"])[:60], t["why"].split(" by ")[0])
        if key in CUT or not (ours(t) or "Revamp" in where) or noise(t["text"]): continue
        CUT[key] = (where, t); print("  ##", where, "|", "/".join(t["path"].split("/")[-3:]), "|", t["why"], "|", t["px"], "px |", clean(t["text"])[:110].replace("\n", " / "), flush=True)
def note(where, x, what): FIND.append((where, name(x), what)); print("  !!", where, "|", name(x), "|", what, flush=True)
SEEN = set()
norm = lambda p: re.sub(r'(Mod|Setting|Version) [\w.\-]+', r'\1 *', p)
def sweep(where, steps, want, skip=(), limit=400, per=3, depth=2):
    """each control `want` picks, clicked from a fresh copy of the screen when the last click left it"""
    def enter(): home(); return goto(steps)
    if not enter(): print("(not opened again:", where + ")"); return
    time.sleep(0.6); seen = collections.Counter(); todo = []; subs = []; base_paths = {norm(x['path']) for x in items(b)}
    for x in items(b):
        if not want(x): continue
        kind = re.sub(r"Mod [\w.\-]+", "Mod *", x["path"]); seen[kind] += 1
        if seen[kind] > per or any(s.lower() == clean(x["label"]).lower().strip("~") for s in skip): continue
        todo.append((x["path"], sum(1 for p, *_ in todo if p == x["path"])))
        if x["on"] and not x["clipped"] and x["cover"] and x["can"] and not re.search("Backdrop|/Card|Detail|Dialog", x["cover"]): note(where, x, "covered by " + x["cover"][-70:])
        if not x["on"] and not x["clipped"]: note(where, x, "outside the screen")
    print("==", where, len(todo), "controls", flush=True); base = snap()[0]; cut(where)
    for path, nth in todo[:limit]:
        same = [x for x in items(b) if x["path"] == path]
        if len(same) <= nth:
            enter(); time.sleep(0.3); same = [x for x in items(b) if x["path"] == path]
            if len(same) <= nth: continue
        x = same[nth]
        if not x["can"]: DONE["greyed out"] += 1; continue
        e0 = errors(); before, _ = snap(); v = None
        if "Dropdown" in x["kind"] and "/" in x["value"]: cur, n = map(int, x["value"].split("/")); v = (cur + 1) % max(n, 1)
        if x["kind"] == "Slider": v = 0.35
        r = click(x, v); after, caught = snap()
        if after == before and not caught: time.sleep(1.2); after, caught = snap()
        e1 = errors(); DONE["clicked"] += 1; cut(where + " > " + clean(x["label"])[:30])
        gone = list((before - after).elements()); new = list((after - before).elements())
        brief = [clean(t.split("#")[0])[:46].replace("\n", " ") for t in new if not t.startswith(("Canvas", "scroll", "picture"))][:4]
        res = f"{r.get('was')}->{r.get('now')}" if r.get("was") != r.get("now") else ""
        print(f"   {name(x)[:92]} => {res} {caught or ''} {brief if len(new) else ''} (+{len(new)}/-{len(gone)})", flush=True)
        if "gone" in str(r.get("error")): print("   (gone before the click)", name(x)); continue
        if "error" in r: note(where, x, str(r))
        if e1 > e0: note(where, x, f"{e1-e0} error(s): {json.dumps(b('errors')['kinds'])[:300]}")
        if after == before and not caught and x["kind"] not in ("TMP_InputField", "InputField"): note(where, x, "nothing happened")
        # back as it was
        if depth > 0:
            fresh = [y for y in items(b) if ours(y) and not re.search("ButtonRevamp(Mods)?$", y["path"]) and norm(y["path"]) not in base_paths and "Template" not in y["path"]]
            key = frozenset(norm(y["path"]) for y in fresh)
            if fresh and key not in SEEN: SEEN.add(key); subs.append((name(x).split("'")[1] or path.split("/")[-1], path, nth, {norm(y["path"]) for y in fresh}))
        if v is not None and "Dropdown" in x["kind"] and [y for y in items(b) if y["id"] == x["id"]]: click(x, cur)
        if x["kind"] == "Toggle" and [y for y in items(b) if y["id"] == x["id"]]: click(x)
        now = {y["path"] for y in items(b)}
        if path not in now or len(new) + len(gone) > 14 or b("get TLDRevamp.Net.ModsScreen.Question")["value"]: enter(); time.sleep(0.3)
    for lab, path, nth, fresh in subs:
        step = (lambda path: (lambda x: x["path"] == path and x["can"]))(path)
        sweep(where + " > " + lab, steps + [step], (lambda fresh: (lambda x: norm(x["path"]) in fresh))(fresh), skip, limit, per, depth - 1)
L = lambda t, sub="": (lambda x: clean(x["label"]).strip("~").lower() == t.lower() and sub in x["path"] and x["can"])
P = lambda end: (lambda x: x["path"].endswith(end) and x["can"])
MODS = [P("/ButtonRevampMods")]
ROOTS = {}
def root(f): ROOTS[f.__name__] = f; return f
@root
def mods(): sweep("Mods list", MODS, lambda x: "TLDRevampModList" in x["path"], per=2)
@root
def revamp(): sweep("Settings > Revamp", [P("/ButtonSettings"), P("/ButtonRevamp")], lambda x: "Revamp" in x["path"] and not x["path"].endswith("/ButtonRevamp"), per=200)
@root
def mp(): sweep("Multiplayer", [P("/ButtonMultiplayer")], lambda x: "TLDRevampMultiplayer" in x["path"] and "GameLobby" not in x["path"], per=3)
@root
def newgame(): sweep("New game", [P("/ButtonGameModeSettings")], lambda x: "Terrain" in x["path"] or "Revamp" in x["path"] or "TLD" in x["path"])
@root
def world(save):
    home(); b("set TLDRevamp.TestSafetyTools.BlockAutoSave True"); b("loadsave " + save); time.sleep(10)
    if not until(lambda: inworld(b), 200, 2): sys.exit("no world")
    time.sleep(8); b("call mainscript.s.PressedEscape False False"); time.sleep(1.5)
    print("paused:", [clean(x["label"]) for x in items(b)], flush=True)
    global SEEN; SEEN = set()
    for f in (mp, mods, revamp): f()
if __name__ == "__main__":
    assert "held" in b("uisweep guard")["guard"]
    for r in sys.argv[1:]:
        n, _, arg = r.partition(":"); ROOTS[n](*([arg] if arg else []))
    home(); print("DONE", dict(DONE)); print("CUT TEXTS", len(CUT)); print("FINDINGS", len(FIND)); [print("  *", *f, sep=" | ") for f in FIND]
