using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.Archive;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Scenes;

/// <summary>Compares the light of the scenes with what the exe makes of it (tools/SceneFiles/sceneexe.py).</summary>
static class SceneCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);
    static ulong Key(string s) => BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    /// <summary>--scenes romfs [a number, to print the text]</summary>
    public static int Run(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(Path.GetFullPath(args[1])); const string path = "Env/GameScene.Nin_NX_NVN.genvb"; var file = sys.Load(path).Data.ToArray(); int bad = 0, same = 0, stop = 0;
        var want = File.ReadAllBytes(Here("SceneReference-1.2.1.bin")); using var z = new GZipStream(File.OpenRead(Here("SceneCases-1.2.1.gz")), CompressionMode.Decompress); var r = new BinaryReader(z);
        for (int i = 0; i < want.Length / 8; i++)
        {
            int cubes = r.ReadByte(); bool sky = r.ReadByte() != 0; var d = (byte[])file.Clone(); for (int n = r.ReadInt32(); n > 0; n--) { int at = r.ReadInt32(); d[at] = r.ReadByte(); }
            string text; try { text = string.Join('\n', Lines(new SceneEnvironmentFile(new SarcArchive(d), cubes, sky))); } catch (ResourceLoadException e) { text = "refused: " + e.Message; }
            if (args.Length > 2) { if (args[2] == (i - 1).ToString()) { Console.OutputEncoding = new UTF8Encoding(false); Console.WriteLine(text); } continue; }
            ulong w = BitConverter.ToUInt64(want, 8 * i); if (w == 0) stop++; else if (w == Key(text)) same++; else if (bad++ < 12) Console.WriteLine($"case {i - 1} differs");
        }
        if (args.Length > 2) return 0; Console.WriteLine($"{same} as in the exe, {stop} stop the exe, {bad} differ");
        // every file can be read as what its kind says
        var f = sys.LoadSceneEnvironment(path); int read = 0, named = 0, nameless = 0;
        foreach (var k in SceneEnvironmentFile.Kinds) foreach (var e in f.GetFiles(k).Where(e => e.Index == 0)) { read++; if (k.Type == SceneFileType.Parameters) Count(e.ReadParameters().Root); else if (k.Type == SceneFileType.User) { var t = e.ReadSkyTextures(); t.Volume.ReadTexels(); t.First.ReadTexels(); t.Last.ReadTexels(); } else e.ReadModelFile(); }
        void Count(MSysROMSharp.Param.AglParameterList l) { foreach (var o in l.Objects) foreach (var p in o.Parameters) if (p.Name == null) nameless++; else named++; foreach (var x in l.Lists) Count(x); }
        Console.WriteLine($"{read} files read, {named} parameters with a name, {nameless} that the exe doesn't know"); return bad == 0 ? 0 : 1;
    }

    static IEnumerable<string> Lines(SceneEnvironmentFile f)
    {
        string Entry(SceneFileEntry e) => $"{e.FileName}|{e.ObjectName}|{e.Index}";
        foreach (var k in SceneEnvironmentFile.Kinds) { var l = f.GetFiles(k); if (k.Type == SceneFileType.User && l.Count == 0) continue; yield return $"kind {k.Id}"; foreach (var e in l) yield return Entry(e); }
        foreach (var s in f.Sets) { yield return $"set 1 {s.Name}"; foreach (var (k, e) in s.Files) yield return $"{k} {Entry(e)}"; }
        foreach (var m in f.Missing) yield return $"missing {m.FileName}|{m.ObjectName}";
    }
}
