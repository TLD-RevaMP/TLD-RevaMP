using System;
using System.IO;
using System.Threading;

namespace TLDRevamp.Fixes
{
    /// Writes a file so that a complete copy exists at every moment (for SafeSave). No Unity or game types, so
    /// tools/unit/SafeSaveFileTest runs it as it is.
    public static class SafeSaveFile
    {
        /// In the save's own folder, so on the same drive. The game's save list looks for "TLDsaveData_" and ".tlds" in a
        /// file's path, so a half-written one never shows up there.
        internal const string TempName = "revamp-saving.tmp";
        private static readonly object Gate = new object();

        /// Written to a temporary file, flushed to the disk, then put in the old one's place in one step. If anything
        /// throws, the old file is untouched. One at a time: they share the temporary file.
        public static void Write(string path, Action<Stream> write)
        {
            string temp = Path.Combine(Path.GetDirectoryName(path), TempName);
            lock (Gate)
            {
                try
                {
                    using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                    {
                        write(stream);
                        stream.Flush(true);
                    }
                    Retry(() => { if (File.Exists(path)) File.Replace(temp, path, null, true); else File.Move(temp, path); });
                }
                catch
                {
                    try { File.Delete(temp); } catch (Exception) { /* best effort: the next save overwrites it */ }
                    throw;
                }
            }
        }

        /// Virus scanners and cloud sync hold a new file open for a moment.
        private static void Retry(Action action)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { action(); return; }
                catch (IOException) when (attempt < 4) { Thread.Sleep(50 << attempt); }
                catch (UnauthorizedAccessException) when (attempt < 4) { Thread.Sleep(50 << attempt); }
            }
        }
    }
}
