using System.Linq;
using UnityEngine;

namespace TLDRevamp.Net
{
    /// Siphon hose checks for test runs (`call TLDRevamp.Net.HoseLab.<Method>`): the hose on the nearest car's tank.
    public static class HoseLab
    {
        private static tosaveitemscript _it; private static tubescript _main; private static tankcapscript _cap;

        private static string F(float v) => v.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);

        /// The nearest hose and the nearest car's largest tank with a cap a hose goes on; the cap open, 20 L in it if it had less.
        public static string Find(string fill)
        {
            var me = mainscript.s.player.transform.position;
            _cap = Object.FindObjectsOfType<tankcapscript>().Where(c => !c.canttube && !c.tube && c.Tank != null && c.transform.root.GetComponent<carscript>() != null && c.transform.root.GetComponent<Rigidbody>() != null)
                .OrderBy(c => Mathf.Round((c.transform.root.position - me).magnitude)).ThenByDescending(c => c.Tank.F.maxC).FirstOrDefault();
            _main = Object.FindObjectsOfType<tubescript>().Where(t => t.isMain).OrderBy(t => (t.transform.position - (_cap != null ? _cap.transform.position : me)).sqrMagnitude).FirstOrDefault();
            _it = _main != null && _main.p != null ? _main.p.tosave : null;
            if (_main == null || _cap == null) return "hose " + (_main != null) + ", cap " + (_cap != null);
            if (_cap.usable != null) { _cap.usable.currentTurnState = 1; _cap.usable.tunedFloat = 1f; }
            _cap.valve = 1f;
            if (fill == "fill" && _cap.Tank.F.GetAmount() < 20f) { _cap.Tank.F.ChangeOne(20f, mainscript.fluidenum.gas); _cap.Tank.Upd(); }
            var side = Vector3.ProjectOnPlane(_cap.transform.position - _cap.transform.root.position, Vector3.up).normalized;
            mainscript.s.player.Teleport(_cap.transform.position + side * 1.3f + Vector3.up * 0.4f);
            return "ok " + _cap.transform.root.name + "/" + _cap.name + " " + F(_cap.Tank.F.GetAmount()) + " of " + F(_cap.Tank.F.maxC) + " L, hose " + F((_main.transform.position - me).magnitude) + " m away, main " + _main.name + ", item " + (_it != null ? _it.name : "none") + ", segments " + (_it != null && _it.ragdollPos != null && _it.ragdollPos.ps != null ? _it.ragdollPos.ps.Length : -1);
        }

        /// The hose in the hand by its loose end: beside the cap, or ("in") inside the car behind it.
        public static string Take(string where)
        {
            if (_main == null) return "no hose";
            var car = _cap.transform.root; var side = Vector3.ProjectOnPlane(_cap.transform.position - car.position, Vector3.up).normalized;
            var at = where == "in" ? _cap.transform.position - side * 0.5f + Vector3.up * 0.1f : _cap.transform.position + _cap.transform.forward * 0.3f;
            var by = at - _main.transform.position;
            foreach (var q in _main.tubes.Append(_main).Append(_main.T1).Append(_main.T2).Distinct()) { q.transform.position += by; var rb = q.GetComponent<Rigidbody>(); if (rb != null) { rb.position = q.transform.position; if (!rb.isKinematic) rb.velocity = Vector3.zero; } }
            mainscript.s.player.Pickup(_main.T1.p);
            return "held " + (mainscript.s.player.pickedUp == _main.T1.p);
        }

        /// The mount key: let go, then onto the cap (fpscontroller).
        public static string Mount() { mainscript.s.player.Drop(); _main.TryAttach(_cap); return State(); }

        /// Draining, then let go with the valve open.
        public static string DrainAndDrop()
        {
            var loose = _main.T1.isAttached ? _main.T2 : _main.T1;
            mainscript.s.player.Pickup(loose.p);
            loose.owncap.valve = 1f;
            mainscript.s.player.Drop();
            return State();
        }

        public static string Free() { _main.T1.Detach(); _main.T2.Detach(); return State(); }

        public static string State()
        {
            if (_main == null) return "no hose";
            var loose = _main.T1.isAttached ? _main.T2 : _main.T1; var e = Entities.OwnEntity(_it);
            return "on " + (_main.T1.isAttached || _main.T2.isAttached) + " valve " + F(loose.owncap.valve) + " liters " + F(_cap.Tank.F.GetAmount()) + " proxy " + (e != null && e.Proxy) + " owner " + (e != null ? e.OwnerId : -1) +
                   " capdist " + F(Mathf.Min((_main.T1.transform.position - _cap.transform.position).magnitude, (_main.T2.transform.position - _cap.transform.position).magnitude));
        }
    }
}
