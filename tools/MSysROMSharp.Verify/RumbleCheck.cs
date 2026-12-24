using System.IO.Compression;
using System.Runtime.CompilerServices;
using MSysROMSharp;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Rumble;

/// <summary>Compares the vibrations with what the console's own library makes of them (tools/RumbleFiles/rumbleexe.py).</summary>
static class RumbleCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);

    /// <summary>--rumble romfs</summary>
    public static int Run(string[] args)
    {
        using var z = new GZipStream(File.OpenRead(Here("RumbleReference-1.2.1.gz")), CompressionMode.Decompress); var m = new MemoryStream(); z.CopyTo(m); m.Position = 0; var r = new BinaryReader(m);
        int read = 0, refused = 0, bad = 0, i = 0; var files = new HashSet<string>();
        for (; m.Position < m.Length; i++)
        {
            var d = r.ReadBytes(r.ReadInt32()); var w = new BinaryReader(new MemoryStream(r.ReadBytes(r.ReadInt32()))); bool ok = w.ReadInt32() == 0; VibrationFile f; files.Add(Convert.ToHexString(d));
            try { f = new(d); } catch (ResourceLoadException e) { if (ok) { if (bad++ < 9) Console.WriteLine($"{i}: {e.Message}"); } else refused++; continue; }
            if (!ok) { if (bad++ < 9) Console.WriteLine($"{i}: the library refuses it"); continue; }
            w.ReadInt64(); w.ReadInt32(); bool same = w.ReadInt32() == f.Count && w.ReadInt32() != 0 == f.IsLoop && w.ReadInt32() == f.LoopStart && w.ReadInt32() == f.LoopEnd && w.ReadInt32() == f.LoopInterval;
            using var play = f.Play().GetEnumerator(); bool on = true;
            for (int n = w.ReadInt32(); n > 0; n--)
            {
                on = on && play.MoveNext(); var v = on ? play.Current : VibrationValue.None; var x = new VibrationValue(w.ReadSingle(), w.ReadSingle(), w.ReadSingle(), w.ReadSingle()); bool playing = w.ReadByte() != 0; same &= v == x && on == playing;
            }
            if (same) read++; else if (bad++ < 9) Console.WriteLine($"{i}: differs");
        }
        var all = ResourceSystem.OpenRomfs(Path.GetFullPath(args[1])).Rumble; int missing = all.Calls.Count(c => !all.Vibrations.ContainsKey(c.FileName));
        Console.WriteLine($"{read} read and played as in the console's library, {refused} refused by both, {bad} differ; the game has {all.Vibrations.Count} vibrations and {all.Calls.Count} rumbles, {missing} without a file"); return bad == 0 && missing == 0 ? 0 : 1;
    }
}
