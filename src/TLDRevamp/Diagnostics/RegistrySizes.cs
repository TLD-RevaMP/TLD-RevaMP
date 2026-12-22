namespace TLDRevamp.Diagnostics
{
    /// The sizes of the game's global lists that every destroyed object is searched in. visszarako.OnDestroy looks for
    /// itself in three of them (Contains, then Remove: two walks and a tail shift each), lodisablescript in `lods`,
    /// kozlampa in `lights`, grassscript in `Grasss`: the cost of unloading scenery, tiles or items grows with these
    /// lengths. For the session log's tick (SessionLog.Registries): six field reads every 5 s, no scan.
    internal static class RegistrySizes
    {
        internal static string Json()
        {
            var m = mainscript.s;
            if (m == null) return null;
            return "{\"rebase\":" + Count(m.visszarakni) + ",\"underMap\":" + Count(m.lookUnderMap) + ",\"underMapImportant\":" + Count(m.importantLookUnderMap) +
                   ",\"lods\":" + Count(m.lods) + ",\"lights\":" + Count(m.lights) + ",\"grass\":" + Count(m.Grasss) + "}";
        }

        private static int Count(System.Collections.ICollection list) => list != null ? list.Count : -1;
    }
}
