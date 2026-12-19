using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace TLDRevamp
{
    /// Dev bridge `part take|mount|state`: the player's own way of taking a part off a car and putting it back, for a test
    /// that must reach the game's real route and not a script's Detach() (RevaMP ignores a script's detach on a copy: the
    /// attach counters stay 0, autoDetachesIgnored counts it).
    ///   part take <name> [r]   : the nearest part that is attached to a slot, its root name containing <name>, within r m
    ///                            (default 30): what fpscontroller does on mountDown: partslotscript.UnCraft(), then
    ///                            fpscontroller.Pickup(part, point). The player ends up holding it.
    ///   part mount <slot> [r]  : what fpscontroller.MountFunc does on mountUp for the held part: Drop(), then Craft() on the
    ///                            nearest free slot (name containing <slot>) that CanCraft it.
    ///   part state <name> [r]  : every part named so near the player: attached, its slot, held.
    internal static class PartGrab
    {
        internal static void Install() => DebugBridge.Register("part", Run);

        private static string Err(string s) => "{\"error\":" + Json.Str(s) + "}";

        private static string Run(string arg)
        {
            var a = (arg ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var ci = CultureInfo.InvariantCulture;
            var pl = mainscript.s != null ? mainscript.s.player : null;
            if (pl == null || a.Length < 2) return Err("part take|hold|put|mount|state <name> [r]");
            float r = a.Length > 2 && a[0] != "put" ? float.Parse(a[2], ci) : 30f;
            switch (a[0])
            {
                case "take":
                {
                    if (pl.pickedUp != null) return Err("already holding " + pl.pickedUp.name);
                    var part = NearestPart(pl, a[1], r, true);
                    if (part == null) return Err("no attached part named " + a[1] + " within " + r + " m");
                    var slot = part.slot;
                    var p = part.tosave != null ? part.tosave.P : null;
                    if (slot == null || p == null) return Err("part has no slot or pickupable");
                    bool ok;
                    bool was = TLDRevamp.Net.EntityProxyTools.TestAsPlayer;
                    TLDRevamp.Net.EntityProxyTools.TestAsPlayer = true;   // a player's own dismount: on a copy it goes out as a request to the owner
                    try { ok = slot.UnCraft(); } finally { TLDRevamp.Net.EntityProxyTools.TestAsPlayer = was; }
                    if (!ok)
                        return "{\"took\":false,\"requested\":true,\"part\":" + Json.Str(part.name) + ",\"note\":\"UnCraft said no: covered, or this is a copy and the owner takes it off (the part then comes to the hand)\"}";
                    pl.Pickup(p, part.transform.position);
                    return "{\"took\":" + Json.Str(part.name) + ",\"fromSlot\":" + Json.Str(slot.name) + ",\"held\":" + (pl.pickedUp == p ? "true" : "false") + "}";
                }
                case "hold":
                {
                    // a part lying loose: what the player's grab does (fpscontroller.Pickup at the part)
                    if (pl.pickedUp != null) return Err("already holding " + pl.pickedUp.name);
                    var loose = NearestPart(pl, a[1], r, false, true);
                    if (loose == null || loose.tosave == null || loose.tosave.P == null) return Err("no loose part named " + a[1] + " within " + r + " m");
                    pl.Pickup(loose.tosave.P, loose.transform.position);
                    return "{\"held\":" + Json.Str(loose.name) + "}";
                }
                case "put":
                {
                    // part put <name> <slot> [r] : hold a loose part and mount it on the slot in ONE call (the hand drops a part
                    // that is not carried on a frame of its own; held between two bridge calls it was gone)
                    if (a.Length < 3) return Err("part put <name> <slot> [r]");
                    float rr = a.Length > 3 ? float.Parse(a[3], ci) : 30f;
                    var loose = pl.pickedUp != null ? null : NearestPart(pl, a[1], rr, false, true);
                    if (loose != null && loose.tosave != null && loose.tosave.P != null) pl.Pickup(loose.tosave.P, loose.transform.position);
                    return Run("mount " + a[2] + " " + rr.ToString(ci));
                }
                case "mount":
                {
                    var held = pl.pickedUp;
                    if (held == null || held.tosave == null || held.tosave.attachable == null) return Err("not holding a part");
                    partslotscript best = null; float bd = r * r;
                    foreach (var s in UnityEngine.Object.FindObjectsOfType<partslotscript>())
                    {
                        if (s.name.IndexOf(a[1], StringComparison.OrdinalIgnoreCase) < 0 || s.hasPart() || !s.CanCraft(held.tosave.attachable)) continue;
                        float d = (s.transform.position - pl.transform.position).sqrMagnitude;
                        if (d <= bd) { bd = d; best = s; }
                    }
                    if (best == null) return Err("no free slot named " + a[1] + " that takes " + held.name + " within " + r + " m");
                    pl.nowMounted = true;
                    pl.Drop();
                    bool was2 = TLDRevamp.Net.EntityProxyTools.TestAsPlayer;
                    TLDRevamp.Net.EntityProxyTools.TestAsPlayer = true;
                    try { best.Craft(held.tosave.attachable); } finally { TLDRevamp.Net.EntityProxyTools.TestAsPlayer = was2; }
                    return "{\"mounted\":" + Json.Str(held.name) + ",\"onSlot\":" + Json.Str(best.name) + ",\"attached\":" + (held.tosave.attachable.attached ? "true" : "false") + "}";
                }
                case "state":
                {
                    var rows = new List<string>();
                    foreach (var at in UnityEngine.Object.FindObjectsOfType<attachablescript>())
                    {
                        if (at.name.IndexOf(a[1], StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if ((at.transform.position - pl.transform.position).sqrMagnitude > r * r) continue;
                        var p = at.tosave != null ? at.tosave.P : null;
                        rows.Add("{\"name\":" + Json.Str(at.name) + ",\"attached\":" + (at.attached ? "true" : "false") + ",\"slot\":" + Json.Str(at.slot != null ? at.slot.name : "")
                            + ",\"cover\":" + Json.Str(at.slot != null && at.cover_CantCraftIfCovered != null ? at.cover_CantCraftIfCovered.name + (at.cover_CantCraftIfCovered.hasPart() ? " (has a part)" : " (empty)") : "")
                            + ",\"held\":" + (p != null && pl.pickedUp == p ? "true" : "false") + ",\"idInSave\":" + (at.tosave != null ? at.tosave.idInSave : 0) + "}");
                    }
                    return "{\"parts\":[" + string.Join(",", rows) + "]}";
                }
            }
            return Err("part take|hold|put|mount|state <name> [r]");
        }

        private static attachablescript NearestPart(fpscontroller pl, string name, float r, bool attachedOnly, bool looseOnly = false)
        {
            attachablescript best = null; float bd = r * r;
            foreach (var at in UnityEngine.Object.FindObjectsOfType<attachablescript>())
            {
                if (at.name.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (attachedOnly && (!at.attached || at.slot == null)) continue;
                if (looseOnly && at.attached) continue;
                float d = (at.transform.position - pl.transform.position).sqrMagnitude;
                if (d <= bd) { bd = d; best = at; }
            }
            return best;
        }
    }
}
