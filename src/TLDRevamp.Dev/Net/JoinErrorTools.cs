using System.Collections.Generic;

namespace TLDRevamp.Net
{
    /// Test hooks for the join-error screen (bridge `mp error ...`), one machine:
    ///   show CODE           the screen shows CODE with example facts (the host plays 0.69.6, the joiner this version)
    ///   inject CODE [old]   a join to a closed port, then its client receives a host's Reject for CODE as the network delivers it
    ///                       (old: an older host's Reject, its text only): the joiner's whole path, message to screen
    ///   bots                each loopback bot's refusal (the host's Reject as a joiner read it)
    internal static class JoinErrorTools
    {
        public static string Run(string[] a)
        {
            string cmd = a.Length > 1 ? a[1] : "";
            if (cmd == "show" && a.Length > 2)
            {
                var ex = Example();
                if (a.Length > 3) ex["host"] = a[3];   // mp error show MP-VERSION 0.69.9: the host's version (tests of "Update to join")
                Session.Failed(JoinErrors.Make(a[2], ex, "A reason from a newer host."));
                return MpScreen.JoinErrorProbe("");
            }
            if (cmd == "inject" && a.Length > 2)
            {
                // a join to a closed port keeps a client connecting for ~10 s: started here, in this one command (the bridge
                // refuses commands from a joiner while a session is on, the host's developer policy)
                if (Mp.Client == null) Mp.Join("127.0.0.1:9");
                var c = Mp.Client;
                if (c == null || c.Ready) return "{\"error\":\"no connecting client\"}";
                var e = JoinErrors.Make(a[2], Example());
                byte code = a[2] == JoinErrors.PasswordNeeded || a[2] == JoinErrors.PasswordWrong ? Protocol.RejectPassword
                    : a[2] == JoinErrors.Kicked || a[2] == JoinErrors.Banned ? Protocol.RejectKicked : a[2] == JoinErrors.Full ? Protocol.RejectFull : Protocol.RejectOther;
                var w = new NetWriter();
                w.U8(Protocol.Reject); w.Str(e.Text); w.U8(code);
                bool old = a.Length > 3 && a[3] == "old";
                if (old) { w.Reset(); w.U8(Protocol.Reject); w.Str(OldText(a[2])); w.U8(code); }
                else JoinErrors.Write(w, e);
                var r = new NetReader();
                r.Load(w.Len); System.Buffer.BlockCopy(w.Buf, 0, r.Buf, 0, w.Len);
                c.DeliverObservedMessage(r);
                return "{\"delivered\":" + w.Len + ",\"old\":" + (old ? "true" : "false") + ",\"clientError\":" + Json.Str(c.Error?.Code) + "}";
            }
            if (cmd == "bots")
            {
                var rows = new List<string>();
                foreach (var b in LegacyBots.Bots) rows.Add("{\"id\":" + b.MyId + ",\"reject\":" + Json.Str(b.RejectReason) + ",\"code\":" + Json.Str(b.Error?.Code) + ",\"lost\":" + (b.Lost ? "true" : "false") + "}");
                return "{\"bots\":[" + string.Join(",", rows) + "],\"hostLines\":" + MpServer.RefusalLines + "}";
            }
            return MpScreen.JoinErrorProbe(cmd);
        }

        private static Dictionary<string, string> Example() => new Dictionary<string, string>
        {
            ["host"] = "0.69.6", ["you"] = Plugin.Version, ["hostName"] = "client 1", ["name"] = "client 2", ["max"] = "16",
            ["address"] = "203.0.113.5:27070", ["mod"] = "Example Landscape", ["command"] = "download_depot 1017180 1017181 0",
            ["why"] = "Your Steam ID changed.",
            ["details"] = "Example details: Steam end reason 5003: Timed out attempting to connect.\nA second line of details.",
        };

        /// What a host before the catalog sent for the code (the texts JoinErrors.FromLegacy reads back).
        private static string OldText(string code)
        {
            switch (code)
            {
                case JoinErrors.Version: return "The host plays TLD Revamp 0.69.6, you " + Plugin.Version + ". Both need the same version.";
                case JoinErrors.PasswordNeeded: return "This game has a password.";
                case JoinErrors.PasswordWrong: return "Wrong password.";
                case JoinErrors.Full: return "The game is full (16 players).";
                case JoinErrors.Banned: return "You are banned from this server.";
                case JoinErrors.Kicked: return "You were kicked from this game.";
                default: return "A refusal an older host worded its own way.";
            }
        }
    }
}
