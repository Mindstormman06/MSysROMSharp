using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp.Actor;
using MSysROMSharp.Banc;
using MSysROMSharp.FileSystem;

static partial class BancCheck
{
    /// <summary>--banc-scenes romfs [scene]: which files each scene loads, against sceneexe.py. With a scene: its text.</summary>
    public static int Scenes(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(args[1]); if (args.Length > 2) { Console.OutputEncoding = Encoding.UTF8; Console.Out.Write(SceneText(sys.LoadBancScene(args[2])) + "\n"); return 0; }
        string dir = Path.Combine(args[1], "Banc", "GameBancParam"); var paths = Directory.GetFiles(dir, "*.game__banc__GameBancParam.bgyml").Select(p => "Banc/GameBancParam/" + Path.GetFileName(p)).Order(StringComparer.Ordinal).ToList();
        var want = File.ReadAllBytes(Here("BancSceneReference-1.2.1.bin")); int bad = 0, files = 0, missing = 0;
        for (int i = 0; i < paths.Count; i++)
        {
            var s = sys.LoadBancScene(paths[i]);
            if ((i + 1) * 8 > want.Length || !SHA256.HashData(Encoding.UTF8.GetBytes(SceneText(s))).AsSpan(0, 8).SequenceEqual(want.AsSpan(i * 8, 8))) { bad++; Console.WriteLine($"{paths[i]} differs"); }
            foreach (var f in All(s)) { files++; if (!sys.Exists(f.ResourcePath)) { missing++; if (missing <= 5) Console.WriteLine($"not in the romfs: {f.ResourcePath}"); } }
        }
        Console.WriteLine($"{paths.Count - bad:N0} of {paths.Count:N0} scenes load the files the exe loads: {files:N0} files, {missing} of them not in the romfs");
        return bad == 0 && want.Length == paths.Count * 8 ? 0 : 1;
    }

    static IEnumerable<BancSceneFile> All(BancScene s)
    {
        foreach (var f in s.StartFiles().Concat(s.HasMinusField ? s.StartFiles(true, false) : [])) yield return f;
        if (s.MainDynamicFile is { } m) yield return m;
        for (int k = 0; k < 2; k++) for (int x = 0; x < s.Columns; x++) for (int z = 0; z < s.Rows; z++) if (s.MainPath.Length == 0 && s.UsesDynamic && s.DynamicFile(x, z, k == 1) is { } f) yield return f;
        foreach (var p in s.Skies.Concat(s.Caves).Concat(s.LargeDungeons)) yield return s.DynamicFile(p);
        foreach (var p in s.LargeDungeons) yield return s.StaticFile(p);
    }

    static string SceneText(BancScene s)
    {
        var o = new StringBuilder(); var list = new[] { s.Skies, s.Caves, s.DeepHoles, s.LargeDungeons };
        o.Append(CultureInfo.InvariantCulture, $"main {s.MainPath} | {s.WorldMinX} {s.WorldMinZ} {s.UnitX} {s.UnitZ} {s.Columns} {s.Rows} | minus {(s.HasMinusField ? 1 : 0)} below {Bits(s.MinusLoadHeight)} | small {s.SmallDungeonParam?.ResourcePath ?? "-"}");
        for (int k = 0; k < 4; k++)
            foreach (var p in list[k])
            {
                float[] v = [p.Min.X, p.Min.Y, p.Min.Z, p.Max.X, p.Max.Y, p.Max.Z, p.LoadMin.X, p.LoadMin.Z, p.LoadMax.X, p.LoadMax.Z, p.Position.X, p.Position.Y, p.Position.Z, p.LoadMin.Y, p.LoadMax.Y, p.Radius];
                o.Append(CultureInfo.InvariantCulture, $"\nplace {k} {p.BaseName} {string.Join(' ', v.Select(Bits))} {p.FlagHash:x8} {(byte)p.Priority} {(int)p.Flags:x2}");
            }
        foreach (var p in s.Skies) if (p.FarActorPath.Length > 0) o.Append("\nfar ").Append(RuntimePath.BaseName(p.FarActorPath));
        foreach (bool minus in new[] { false, true }) { o.Append(minus ? "\nstatic 0" : "\nstatic 1"); foreach (var f in s.StartFiles(minus)) File(f); }
        if (s.Skies.Count > 0) o.Append(CultureInfo.InvariantCulture, $"\nsky {s.StaticFile(s.Skies[^1]).Entity} {s.DynamicFile(s.Skies[^1]).Entity}");
        if (s.Caves.Count > 0) o.Append(CultureInfo.InvariantCulture, $"\ncave {s.StaticFile(s.Caves[^1]).Entity} {s.DynamicFile(s.Caves[^1]).Entity}");
        if (s.MainPath.Length > 0 || s.Columns < 2 || s.Rows < 2) return o.ToString();
        BancCellWindow w = default;
        for (int k = 0; k < 90; k++)
        {
            double x = s.WorldMinX + s.UnitX * ((k * 0.13 + k % 7 * 0.05) % (s.Columns + 1) - 0.5), z = s.WorldMinZ + s.UnitZ * ((k * 0.11 + k % 5 * 0.07) % (s.Rows + 1) - 0.5); bool main = k % 3 != 2;
            var at = new Vector3((float)x, 0, (float)z); w = s.Around(at, w); o.Append(CultureInfo.InvariantCulture, $"\nat {Bits(at.X)} {Bits(0)} {Bits(at.Z)} {(main ? 1 : 0)}"); Near(!main); o.Append(CultureInfo.InvariantCulture, $"\n {w.HalfX} {w.HalfZ}");
        }
        foreach (var d in s.LargeDungeons) if (d.FlagHash != 0) { o.Append(CultureInfo.InvariantCulture, $"\ndungeon {d.Index}"); Near(false); File(s.StaticFile(d)); File(s.DynamicFile(d)); }
        return o.ToString();

        void Near(bool minus) { for (int x = 0; x < s.Columns; x++) for (int z = 0; z < s.Rows; z++) if (w.Contains(x, z) && s.DynamicFile(x, z, minus) is { } f) File(f); }
        void File(BancSceneFile f) => o.Append(CultureInfo.InvariantCulture, $"\n {f.Entity} {f.Path}");
        static string Bits(float v) => BitConverter.SingleToUInt32Bits(v).ToString("x8");
    }
}
