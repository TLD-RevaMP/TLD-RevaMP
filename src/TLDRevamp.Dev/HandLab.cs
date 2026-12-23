using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp
{
    /// Test tooling for issue #58 (items held from the inventory can't be used): `handlab kinds` one item of each use,
    /// `give <id>` into the selected slot as a player picks it up, `key <1-4>` an inventory key's tap, `click <seconds>` the
    /// use button held, `state` the hand, the item and everything that can swallow a click.
    [HarmonyPatch]
    public static class HandLab
    {
        private static int _key; private static float _until; private static bool _down, _held;

        public static string Run(string arg)
        {
            var a = (arg ?? "").Trim().Split(' '); var pl = mainscript.s != null ? mainscript.s.player : null;
            // the exit hanging after everything of ours is done (issue #59), for the exit guard's test
            if (a[0] == "hangexit") { Application.quitting += () => { while (true) System.Threading.Thread.Sleep(50); }; Application.Quit(); return "{}"; }
            if (pl == null) return "{\"error\":\"not in game\"}";
            switch (a[0])
            {
                case "kinds": return Kinds();
                case "give":
                {
                    var g = mainscript.s.Spawn(itemdatabase.s.Item(int.Parse(a[1]))); var p = g != null ? g.GetComponent<pickupable>() : null;
                    if (p == null && g != null) foreach (var c in g.GetComponentsInChildren<pickupable>(true)) if (c.canInventory && (p == null || c.GetComponent<tosaveitemscript>() != null)) p = c;   // a hose: a chain of bodies
                    if (p == null) return "{\"error\":\"no item\"}";
                    g.transform.position = pl.TpickedUpPos.position; if (p.RB != null) { p.RB.position = g.transform.position; p.RB.velocity = Vector3.zero; }
                    pl.Pickup(p, g.transform.position); return State(pl);
                }
                case "grip": pl.RightHandGrip(); return State(pl);
                case "key": _key = int.Parse(a[1]); return "{}";
                case "bodies": return "{\"slots\":[" + string.Join(",", pl.inventory.ConvertAll(q => q == null ? "null" : "{\"item\":" + Json.Str(q.name) + ",\"body\":" + (q.RB != null ? "true" : "false") + ",\"locked\":" + (q.physlock != null ? "true" : "false") + "}").ToArray()) + "],\"looks\":" + Fixes.SpreadContainers.Looks + ",\"stored\":" + Fixes.SpreadContainers.Stored + ",\"kept\":" + Fixes.TakenAsStored.Bodies + "}";
                case "where": return Where();
                case "cabin":   // into the nearest car that has a cabin which takes things in
                {
                    tosaveitemscript car = null; float best = float.MaxValue;
                    foreach (var it in savedatascript.s.items.Values)
                    {
                        if (it == null || it.car == null || it.transform.parent != null) continue;
                        bool room = false; foreach (var m in it.GetComponentsInChildren<mountStuff>(true)) if (m.sType == mountStuff.storageType.passengerRoom) room = true;
                        float d = (it.transform.position - pl.transform.position).sqrMagnitude; if (room && d < best) { best = d; car = it; }
                    }
                    if (car == null) return "{\"error\":\"no car with a cabin\"}";
                    foreach (var st in Net.EntitySeats.VehicleSeats(car)) if (st.sitPos != null && st.FreeCanSit()) { pl.GetIn(st); return "{\"sat\":" + Json.Str(car.name) + "}"; }
                    return "{\"error\":\"no free seat\"}";
                }
                case "storetake":   // slot n's item into a container and out again within one frame, the load's order
                {
                    var q = pl.inventory[int.Parse(a[1]) - 1]; mountStuff box = null; foreach (var m in UnityEngine.Object.FindObjectsOfType<mountStuff>()) if (m.CanStore()) { box = m; break; }
                    if (q == null || box == null) return "{\"error\":\"no item or no container\"}";
                    q.pickedUp = false; q.DroppedTime = Time.time - 10f; if (q.tosave.ragdollPos != null) foreach (var l in q.tosave.ragdollPos.ps) l.pickedUp = false;
                    box.Store(q, false); bool taken = q.physlock != null; int slot = pl.selectedInv; q.transform.parent = null; q.disableThisWhenStored.gameObject.SetActive(true); pl.inventory[int.Parse(a[1]) - 1] = null;
                    pl.InvSwitchTo(int.Parse(a[1]) - 1, true); pl.Pickup(q); pl.InvSwitchTo(slot, true);
                    return "{\"taken\":" + (taken ? "true" : "false") + ",\"by\":" + Json.Str(box.sType + " of " + box.transform.root.name) + "}";
                }
                case "links": { var q = pl.inventory[int.Parse(a[1]) - 1]; int n = 0, have = 0, tied = 0; if (q != null && q.tosave.ragdollPos != null) foreach (var l in q.tosave.ragdollPos.ps) { n++; if (l.GetComponent<Rigidbody>() != null) have++; if (l.GetComponent<Joint>() != null) tied++; } return "{\"links\":" + n + ",\"bodies\":" + have + ",\"joints\":" + tied + "}"; }
                case "strip": { var q = pl.inventory[int.Parse(a[1]) - 1]; UnityEngine.Object.DestroyImmediate(q.GetComponent<Rigidbody>()); q.RB = null; return "{\"stripped\":" + Json.Str(q.name) + "}"; }
                case "find": for (int n = 0; n < 1200; n++) { GameObject o; try { o = itemdatabase.s.Item(n); } catch { continue; } var k = o != null ? o.GetComponent<pickupable>() : null; if (k != null && k.canInventory && a[1] == "tube" && k.tube != null) return "{\"id\":" + n + ",\"name\":" + Json.Str(o.name) + "}"; } return "{}";
                case "melee": return "{\"items\":" + Melee() + "}";
                case "empty": for (int n = 0; n < pl.inventory.Count; n++) { var q = pl.inventory[n]; if (q == null) continue; if (q == pl.inHandP) { q.inRightHand = false; pl.inHandP = null; } pl.inventory[n] = null; UnityEngine.Object.Destroy(q.gameObject); } return "{}";
                case "track": _at = pl.CamParent.InverseTransformPoint(pl.RH.position); _rot = Quaternion.Inverse(pl.CamParent.rotation) * pl.RH.rotation; _far = _turn = 0; _frames = 0; _clip = null; _attacked = _started = false; _speedMin = 99; _track = true; return "{}";
                case "swing": return Swing(pl);
                case "click": _until = Time.unscaledTime + float.Parse(a[1], CultureInfo.InvariantCulture); _down = true; return "{}";
                default: return State(pl);
            }
        }

        static string Kinds()
        {
            var seen = new HashSet<string>(); var b = new StringBuilder("{");
            for (int i = 0; i < 2000; i++)
            {
                GameObject g; try { g = itemdatabase.s.Item(i); } catch { break; }
                var p = g != null ? g.GetComponent<pickupable>() : null;
                if (p == null || !p.canInventory || !p.canHoldRightHand) continue;
                var k = p.weapon != null ? "weapon" : p.drotkefe != null ? "brush" : p.edible != null ? "food" : p.tank != null ? "tank" : p.spray != null ? "spray" : p.tapeMeasure != null ? "tape" : p.tavcso != null ? "binoculars" : p.spricni != null ? "squirt" : p.usable != null ? "usable" : "other";
                if (seen.Add(k)) b.Append(b.Length > 1 ? "," : "").Append('"').Append(k).Append("\":[").Append(i).Append(",").Append(Json.Str(g.name)).Append("]");
            }
            return b.Append("}").ToString();
        }

        static string F(Vector3 v) => Json.Str(v.ToString("F3", CultureInfo.InvariantCulture));
        static string State(fpscontroller pl)
        {
            var s = mainscript.s; var p = pl.inHandP; var i = inputscript.i; var b = new StringBuilder("{");
            void Add(string k, object v) => b.Append(b.Length > 1 ? "," : "").Append('"').Append(k).Append("\":").Append(v is bool x ? (x ? "true" : "false") : v is float f ? f.ToString("F3", CultureInfo.InvariantCulture) : v is int n ? n.ToString() : v is string t && t.StartsWith("\"") ? t : Json.Str(v?.ToString() ?? ""));
            Add("hand", p != null ? p.name : ""); Add("carried", pl.pickedUp != null ? pl.pickedUp.name : ""); Add("slot", pl.selectedInv);
            Add("slots", string.Join("|", pl.inventory.ConvertAll(q => q != null ? q.name : "-").ToArray()));
            Add("crsrLocked", s.crsrLocked); Add("inputSelected", s.SomeInputSelected()); Add("menuOpen", s.SomeMenuOpen()); Add("settingsOpen", kaposztaleves.s.isOpen); Add("pause", s.pauseMenuOpen);
            Add("saveField", savedatascript.s.saveScreen.InputFieldSaveName.isFocused); Add("computer", i.usingComputer); Add("mpFocus", syncScript.InputFocused()); Add("timeScale", Time.timeScale); Add("focused", Application.isFocused);
            Add("noLMBUse", pl.noLMBUse); Add("canClick", pl.BLMB); Add("clickText", pl.LMB); Add("lmb", i.lmb); Add("sitting", pl.Bsitting); Add("loadedmove", pl.loadedmove);
            Add("handTarget", F(pl.transform.InverseTransformPoint(pl.anim.RHTarget.position)));
            if (p != null)
            {
                Add("itemAt", F(p.transform.localPosition)); Add("parentIsHand", p.transform.parent == pl.RH); Add("kinematic", p.RB != null && p.RB.isKinematic); Add("shown", p.disableThisWhenStored.gameObject.activeInHierarchy);
                Add("gap", (p.transform.position - pl.RH.TransformPoint(p.disableRHFix ? Vector3.zero : p.RHP)).magnitude);
                if (p.edible != null) { Add("foodHp", p.edible.hp); Add("foodPart", p.edible.index); }
                if (p.tank != null) Add("tank", p.tank.F.GetAmount());
                if (p.weapon != null) { Add("canShoot", p.weapon.CanShoot()); Add("ammo", p.weapon.HasAmmo()); }
            }
            return b.Append("}").ToString();
        }

        // a swing: how far the hand went from where it was, and what the game's melee code said meanwhile
        private static float _far, _speedMin, _turn; private static bool _attacked, _started, _track; private static Vector3 _at; private static Quaternion _rot; private static int _frames; private static string _clip;
        private static void Track(fpscontroller pl)
        {
            var h = pl.meleeWeaponHandle; if (h == null) return;
            _frames++; _far = Mathf.Max(_far, (pl.CamParent.InverseTransformPoint(pl.RH.position) - _at).magnitude); _turn = Mathf.Max(_turn, Quaternion.Angle(Quaternion.Inverse(pl.CamParent.rotation) * pl.RH.rotation, _rot));
            _attacked |= h.isAttacking; _started |= h.startedAttack; _speedMin = Mathf.Min(_speedMin, h.speed);
            if (h.anim != null && h.anim.enabled && h.anim.isInitialized) { var c = h.anim.GetCurrentAnimatorClipInfo(0); if (c.Length > 0 && c[0].clip != null) _clip = c[0].clip.name; }
        }
        static string Swing(fpscontroller pl)
        {
            var h = pl.meleeWeaponHandle; var p = pl.inHandP; var a = h != null ? h.anim : null; string F2(float f) => f.ToString("F3", CultureInfo.InvariantCulture);
            return "{\"item\":" + Json.Str(p != null ? p.name : "") + ",\"melee\":" + (p != null && p.melee != null ? "true" : "false") + ",\"far\":" + F2(_far) + ",\"turn\":" + F2(_turn) + ",\"attacked\":" + (_attacked ? "true" : "false") + ",\"started\":" + (_started ? "true" : "false") + ",\"frames\":" + _frames +
                   ",\"clip\":" + Json.Str(_clip ?? "") + ",\"speed\":" + F2(h != null ? h.speed : -1) + ",\"speedMin\":" + F2(_speedMin) + ",\"anim\":" + (a != null && a.enabled ? "true" : "false") + ",\"active\":" + (a != null && a.isActiveAndEnabled ? "true" : "false") + ",\"cull\":" + Json.Str(a != null ? a.cullingMode.ToString() : "") + ",\"controller\":" + Json.Str(a != null && a.runtimeAnimatorController != null ? a.runtimeAnimatorController.name : "") +
                   ",\"wIsMine\":" + (weaponhandlingscript.w == h ? "true" : "false") + ",\"handling\":" + (p != null && p.melee != null && p.melee.handling == h ? "true" : "false") + ",\"inIsMine\":" + (h != null && h.In == inputscript.i ? "true" : "false") + ",\"onAnim\":" + Json.Str(a != null ? string.Join(",", Array.ConvertAll(a.GetComponents<MonoBehaviour>(), m => m != null ? m.GetType().Name + (m.enabled ? "" : "(off)") : "null")) : "") + "}";
        }
        internal static string Melee()
        {
            var b = new StringBuilder("[");
            for (int i = 0; i < 2000; i++) { GameObject g; try { g = itemdatabase.s.Item(i); } catch { break; } var p = g != null ? g.GetComponent<pickupable>() : null; if (p != null && p.melee != null && p.canHoldRightHand) b.Append(b.Length > 1 ? "," : "").Append("[").Append(i).Append(",").Append(Json.Str(g.name)).Append("]"); }
            return b.Append("]").ToString();
        }

        [HarmonyPatch(typeof(weaponhandlingscript), "Update"), HarmonyPostfix]
        private static void AfterMelee(weaponhandlingscript __instance) { var pl = mainscript.s != null ? mainscript.s.player : null; if (_track && pl != null && pl.meleeWeaponHandle == __instance) Track(pl); }

        [HarmonyPatch(typeof(inputscript), "Update"), HarmonyPostfix]
        private static void Press(inputscript __instance)
        {
            // only where the game's own reading got as far as these keys (inputscript.Update returns before them otherwise)
            if (_key == 0 && !_held && Time.unscaledTime >= _until) return;
            if (mainscript.s == null || mainscript.s.SomeInputSelected() || mainscript.s.SomeMenuOpen() || __instance.usingComputer) return;
            if (_key == 1) __instance.i1Up = true; if (_key == 2) __instance.i2Up = true; if (_key == 3) __instance.i3Up = true; if (_key == 4) __instance.i4Up = true;
            _key = 0;
            if (_held && Time.unscaledTime >= _until) { _held = false; __instance.lmbUp = true; }
            if (Time.unscaledTime < _until) { _held = true; __instance.lmb = true; __instance.lmbDown = _down; _down = false; }
        }

        /// Where the player's saved items lie as the load is about to hand them over: placed already, taken by a container,
        /// and the containers whose box they are in.
        internal static string LoadTrace = "";
        [HarmonyPatch(typeof(save_player), nameof(save_player.LoadInventory)), HarmonyPrefix]
        private static void BeforeInventory(save_player __instance)
        {
            var ids = new List<uint>(); if (__instance.inventory != null) ids.AddRange(__instance.inventory); if (__instance.heldItem) ids.Add(__instance.heldItemID);
            var sb = new System.Text.StringBuilder("frame " + Time.frameCount + ":");
            foreach (var id in ids)
            {
                if (id == 0) continue;
                if (!savedatascript.s.items.TryGetValue(id, out var it) || it == null) { sb.Append(" [" + id + " not placed]"); continue; }
                sb.Append(" [" + it.name + Near(it.transform.position) + " locked " + (it.P != null && it.P.physlock != null) + " body " + (it.P != null && it.P.GetComponent<Rigidbody>() != null) + "]");
            }
            LoadTrace = sb.ToString(); Plugin.Log.LogInfo("handlab load: " + LoadTrace);
        }

        private static string Near(Vector3 at)
        {
            var sb = new System.Text.StringBuilder(" at " + at.ToString("F1")); float best = float.MaxValue; string close = "";
            foreach (var m in UnityEngine.Object.FindObjectsOfType<mountStuff>())
            {
                if (m.col == null || m.col.transform.parent == null) continue;
                Fixes.SpreadContainers.Box(m, out var c, out var h, out var r); var d = Quaternion.Inverse(r) * (at - c);
                float far = Mathf.Max(Mathf.Abs(d.x) - h.x, Mathf.Max(Mathf.Abs(d.y) - h.y, Mathf.Abs(d.z) - h.z));
                if (far <= 0) sb.Append(" IN " + m.sType + " of " + m.transform.root.name + (m.CanStore() ? "" : " (off)")); else if (far < best) { best = far; close = m.sType + " of " + m.transform.root.name; }
            }
            return sb.Append(" next " + close + " " + best.ToString("F1") + " m").ToString();
        }

        private static string Where()
        {
            var pl = mainscript.s.player;
            return "{\"load\":" + Json.Str(LoadTrace) + ",\"store\":" + Json.Str(Near(pl.TInv.position)) + ",\"player\":" + Json.Str(Near(pl.transform.position)) + "}";
        }
    }
}
