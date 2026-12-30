using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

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

        /// Written to a temporary file, flushed to the disk, then renamed over the old one in one step. If anything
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
                        // Mono drops what this returns: ask again, so a file that didn't reach the disk isn't swapped in
                        if (Windows && !FlushFileBuffers(stream.SafeFileHandle)) throw Error("the new save didn't reach the disk");
                    }
                    Retry(() => Swap(temp, path));
                }
                catch
                {
                    try { File.Delete(temp); } catch (Exception) { /* best effort: the next save overwrites it */ }
                    throw;
                }
            }
        }

        /// Not File.Replace: without a backup file it isn't one step. Proton's deletes the old file and only then moves
        /// the new one in, and Windows can fail half-way with the old one already gone. A rename over the old file
        /// leaves one of the two under the save's name at every moment.
        private static void Swap(string temp, string path)
        {
            if (Windows)
            {
                if (!MoveFileExW(temp, path, ReplaceExisting | WriteThrough)) throw Error("the new save couldn't take the old one's place");
            }
            // only the unit test comes here (the game is a Windows program, under Proton too); .NET renames over the old one
            else if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }

        private static readonly bool Windows = Path.DirectorySeparatorChar == '\\';
        private const uint ReplaceExisting = 0x1, WriteThrough = 0x8;
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool MoveFileExW(string from, string to, uint flags);
        [DllImport("kernel32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FlushFileBuffers(SafeFileHandle file);
        private static IOException Error(string what) => new IOException(what + " (Windows error " + Marshal.GetLastWin32Error() + ")");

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
