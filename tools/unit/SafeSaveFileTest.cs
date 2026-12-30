using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TLDRevamp.Fixes;

/// The REAL src/TLDRevamp/Fixes/GameBugs/SafeSaveFile.cs: whatever happens while a save is written, the file before it is
/// still whole.
static class SafeSaveFileTest
{
    static int failures;
    static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) failures++; }

    static int Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "revamp-safesave-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "TLDsaveData_a.tlds");
            void Put(params byte[] b) => SafeSaveFile.Write(path, s => s.Write(b, 0, b.Length));
            Put(1, 2, 3);
            Check("a new save is written", File.ReadAllBytes(path).SequenceEqual(new byte[] { 1, 2, 3 }));
            Put(4, 5);
            Check("a later save replaces it", File.ReadAllBytes(path).SequenceEqual(new byte[] { 4, 5 }));
            Check("nothing else is left behind", Directory.GetFiles(dir).Length == 1);

            bool threw = false;
            try { SafeSaveFile.Write(path, s => { s.Write(new byte[70000], 0, 70000); throw new IOException("the disk is full"); }); }
            catch (IOException) { threw = true; }
            Check("a failed save tells its caller", threw);
            Check("a failed save leaves the old one whole", File.ReadAllBytes(path).SequenceEqual(new byte[] { 4, 5 }));
            Check("a failed save leaves nothing behind", Directory.GetFiles(dir).Length == 1);

            string[] during = null; byte[] old = null;
            SafeSaveFile.Write(path, s => { s.WriteByte(6); s.Flush(); during = Directory.GetFiles(dir).Select(Path.GetFileName).ToArray(); old = File.ReadAllBytes(path); });
            Check("the old save is whole while the new one is written", old.SequenceEqual(new byte[] { 4, 5 }));
            Check("the half-written file doesn't look like a save", during.Length == 2 && during.Count(f => f.Contains("TLDsaveData_") || f.Contains(".tlds")) == 1);

            File.WriteAllBytes(Path.Combine(dir, SafeSaveFile.TempName), new byte[9]);   // the game was killed while saving
            Put(7);
            Check("a file left by a killed game is no trouble", File.ReadAllBytes(path).SequenceEqual(new byte[] { 7 }) && Directory.GetFiles(dir).Length == 1);

            Parallel.For(0, 40, i => Put(Enumerable.Repeat((byte)i, 5000).ToArray()));
            var last = File.ReadAllBytes(path);
            Check("saves at the same time don't mix", last.Length == 5000 && last.All(b => b == last[0]));
        }
        finally { Directory.Delete(dir, true); }
        Console.WriteLine(failures == 0 ? "ALL PASS" : failures + " FAILED");
        return failures == 0 ? 0 : 1;
    }
}
