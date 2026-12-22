using System.Collections.Generic;
using System.Text;
using TLDRevamp.Multiplayer;
using UnityEngine;

namespace TLDRevamp.Diagnostics
{
    /// Bench probe for a mod's own shared objects at join (Net/ModSessionGate.cs): a test mod ("devshare") that shares
    /// one object right away (kept local until the session starts) and one in MpApi.SessionStarted, as a mod that
    /// publishes something when the player joins. Every game in the test registers it before hosting or joining (the
    /// host's mod check compares the lists). Bridge `modshare`:
    ///   modshare arm <name>   register the test mod and its type, share "<name>-early" now, "<name>-start" at SessionStarted
    ///   modshare status       this game's probe objects (made here or copies), each with its id and owner, and when the
    ///                         session started (seconds since arming) and whether this joiner's Ready had gone by then
    public static class ModShareLab
    {
        private static ModInfo _mod;
        private static ProbeType _type;
        private static string _name;
        private static float _armedAt = -1f, _startedAt = -1f;
        private static int _readyAtStart = -1;   // -1 not started, 0 no, 1 yes, 2 host
        private static readonly List<SharedObject> Mine = new List<SharedObject>();
        private static readonly List<GameObject> Copies = new List<GameObject>();

        private sealed class ProbeType : SharedType
        {
            public override string Name => "probe";
            public override GameObject Create(RecordReader record, Vector3 position, Quaternion rotation)
            {
                var go = new GameObject("devshare copy");
                go.transform.SetPositionAndRotation(position, rotation);
                Read(go, record);
                Copies.Add(go);
                return go;
            }
            public override void Write(GameObject obj, RecordWriter record) { record.String(obj.name); }
            public override void Read(GameObject obj, RecordReader record) { var s = record.String(); if (record.IsValid) obj.name = s; }
        }

        public static string Command(string arg)
        {
            var a = (arg ?? "").Trim().Split(' ');
            if (a[0] == "arm" && a.Length > 1)
            {
                if (_mod == null)
                {
                    _mod = MpApi.RegisterMod("devshare", "Dev share probe", "1.0", typeof(ModShareLab).Assembly);
                    _type = MpApi.RegisterType(_mod, new ProbeType());
                    MpApi.SessionStarted += OnStarted;
                }
                _name = a[1]; _armedAt = Time.realtimeSinceStartup; _startedAt = -1f; _readyAtStart = -1;
                Mine.Add(MpApi.Share(_type, Make(_name + "-early")));
                return Status();
            }
            if (a[0] == "status" || a[0].Length == 0) return Status();
            return "{\"error\":\"modshare arm <name> | modshare status\"}";
        }

        private static GameObject Make(string name)
        {
            var go = new GameObject(name);
            var p = mainscript.s != null && mainscript.s.player != null ? mainscript.s.player.transform.position : Vector3.zero;
            go.transform.position = p + Vector3.up * 3f;
            go.AddComponent<visszarako>();   // moves with this machine's floating origin
            Object.DontDestroyOnLoad(go);    // armed in the menu, it survives the load of the host's world
            return go;
        }

        private static void OnStarted()
        {
            if (_name == null) return;
            _startedAt = Time.realtimeSinceStartup - _armedAt;
            var c = Net.Mp.Client;
            _readyAtStart = c == null ? 2 : c.Ready ? 1 : 0;
            Mine.Add(MpApi.Share(_type, Make(_name + "-start")));
        }

        private static string Status()
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new StringBuilder("{\"me\":" + MpApi.MyPlayerId + ",\"startedAfterS\":" + _startedAt.ToString("F2", ci) +
                ",\"readyAtStart\":" + (_readyAtStart == 2 ? "\"host\"" : _readyAtStart == 1 ? "true" : _readyAtStart == 0 ? "false" : "null") + ",\"mine\":[");
            bool first = true;
            foreach (var so in Mine)
            {
                if (so == null) continue;
                sb.Append(first ? "" : ",").Append("{\"name\":").Append(Json.Str(so.GameObject != null ? so.GameObject.name : "")).Append(",\"id\":").Append(so.Id)
                  .Append(",\"owner\":").Append(so.Owner).Append(",\"removed\":").Append(so.Removed ? "true" : "false").Append('}');
                first = false;
            }
            sb.Append("],\"copies\":[");
            first = true;
            foreach (var go in Copies)
            {
                if (go == null) continue;
                var so = MpApi.Find(go);
                sb.Append(first ? "" : ",").Append("{\"name\":").Append(Json.Str(go.name)).Append(",\"id\":").Append(so != null ? so.Id : 0)
                  .Append(",\"owner\":").Append(so != null ? so.Owner : -1).Append('}');
                first = false;
            }
            return sb.Append("]}").ToString();
        }
    }
}
