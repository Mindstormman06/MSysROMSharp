using System.IO.Compression;
using System.Runtime.CompilerServices;
using MSysROMSharp;
using MSysROMSharp.Audio;
using MSysROMSharp.FileSystem;

/// <summary>Compares the sound groups and the attenuation with what the exe makes of them (tools/SoundFiles/soundexe.py).</summary>
static class SoundCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);
    static readonly string[] Buses = ["BgmEndReverb", "BgmForMeasure", "Direct", "FieldDepth", "Room", "Slow_LowGravity", "SpatialDoubler", "WetMix"];       // as in soundexe.py
    static string H(params float[] v) => string.Join(' ', v.Select(x => BitConverter.SingleToUInt32Bits(x).ToString("x8")));

    static IEnumerable<string> Targets(SoundDucking d) => d.Targets.Select(t => $"  {t.Group} {H(t.Volume, t.DuckInTime, t.DuckOutTime)} {(uint)t.FadeType} {(t.IsImmediatelyFadeInIfEmpty ? 1 : 0)}");
    static string Text(SoundGroup g)
    {
        var to = Enumerable.Repeat(-1f, 1 + Buses.Length).ToArray();
        foreach (var s in g.BusSends) if (s.Bus == "FinalMix") to[0] = s.Volume; else if (Array.IndexOf(Buses, s.Bus) is >= 0 and var i) to[1 + i] = s.Volume;
        int bus = g.Bus is { } b ? Array.IndexOf(Buses, b.Name) : -1; var d = g.Ducking;
        var l = new List<string> { $"{g.Name} of {g.Parent?.Name ?? "-"}, sound {(g.IsFolder ? 0 : 1)}: {H(g.Volume, g.Pitch, g.LfeBalance)} {(uint)g.FilterType:x8} {(uint)g.Filter2Type:x8} {H(g.FilterValue, g.Filter2Value)} {(uint)g.Angle:x8} {H(g.Spread, g.SideVolume)}, "
            + $"to {H(to)}, bus {(bus >= 0 ? g.Bus!.Value.Switch0 | g.Bus.Value.Switch1 << 8 : 0):x4} {Math.Max(bus, 0)}, {H(g.DuckingFloor)} {(g.DuckingTakesLowest ? 1 : 0)} {g.Flags:x} {(g.ManualDucking is { } m ? SoundGroupFile.HashOf(m) : 0):x8}, {H(d.StartDelayTime, d.EndDelayTime, d.ForceEndTime)} {(d.EnableStartInForceEndRecover ? 1 : 0)}" };
        l.AddRange(Targets(d)); l.Add($"  active {g.ActiveLimitKind}" + (g.ActiveLimit is { } a ? $" {a.Count} {(a.Stops ? 1 : 0)} {(a.SortsQuietLast ? 1 : 0)}" : ""));
        if (g.RequestLimit is { } r) l.Add($"  request {r.Count} {(uint)r.DelayedCount:x8} {H(r.DelayTime, r.VolumeRate, r.PriorityRate)}"); if (g.RequestInterval is { } v) l.Add($"  interval {H(v)}"); if (!g.IsFolder) l.Add($"  last {H(g.Value1B0)}");
        return string.Join('\n', l);
    }
    static string Text(SoundGroupFile f) => string.Join('\n', [.. f.Groups.Select(Text).Order(StringComparer.Ordinal), "default " + f.DefaultGroup.Name,
        .. f.ManualDuckings.SelectMany(p => (string[])[$"ducking {p.Key} {H(p.Value.StartDelayTime, p.Value.EndDelayTime, p.Value.ForceEndTime)} {(p.Value.EnableStartInForceEndRecover ? 1 : 0)}", .. Targets(p.Value)]),
        .. f.Pauses.SelectMany(p => (string[])[$"pause {p.Name} {SoundGroupFile.HashOf(p.Name):x8}", .. p.Targets.Select(t => "  " + t)])]);

    /// <summary>--sound romfs</summary>
    public static int Run(string[] args)
    {
        using var z = new GZipStream(File.OpenRead(Here("SoundReference-1.2.1.gz")), CompressionMode.Decompress); var m = new MemoryStream(); z.CopyTo(m); m.Position = 0; var r = new BinaryReader(m);
        var res = ResourceSystem.OpenRomfs(Path.GetFullPath(args[1])); var file = res.Load(SoundGroupFile.PathOf("Product.110")).Data.ToArray(); int same = 0, refused = 0, bad = 0, n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var d = (byte[])file.Clone(); for (int k = r.ReadInt32(); k > 0; k--) { int at = r.ReadInt32(); r.ReadBytes(4).CopyTo(d, at); }
            string exe = System.Text.Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32())), mine; try { mine = Text(new SoundGroupFile(d)); } catch (ResourceLoadException) { mine = "refused"; }
            if (mine == exe) { if (mine == "refused") refused++; else same++; continue; }
            if (bad++ > 5) continue; var (a, b) = (exe.Split('\n'), mine.Split('\n')); int j = 0; while (j < a.Length && j < b.Length && a[j] == b[j]) j++; Console.WriteLine($"{i}, line {j}:\n  exe  {(j < a.Length ? a[j] : "-")}\n  here {(j < b.Length ? b[j] : "-")}");
        }
        Console.WriteLine($"{same} files with sound groups as in the exe, {refused} refused by both, {bad} differ");
        var f = res.Attenuations; int values = 0, missing = 0, wrong = 0;
        for (n = r.ReadInt32(); n > 0; n--)
        {
            uint hash = r.ReadUInt32(); var a = f.Find(hash); if (r.ReadByte() == 0 != (a is null)) { if (wrong++ < 5) Console.WriteLine($"{hash:x8} is only in one"); if (a is null) break; continue; }
            if (a is null) { missing++; continue; }
            for (int k = r.ReadByte(); k > 0; k--)
            {
                float d = r.ReadSingle(); if (r.ReadByte() != 0 != a.Value.IsSilentAt(d)) wrong++;
                for (int c = 0; c < 8; c++, values++) if (r.ReadUInt32() is var x && BitConverter.SingleToUInt32Bits(a.Value.ValueAt((AttenuationCurve)c, d)) is var y && x != y && wrong++ < 9) Console.WriteLine($"{hash:x8} at {d}, curve {c}: {x:x8} in the exe, {y:x8} here");
            }
        }
        Console.WriteLine($"{values} values of the attenuation, {missing} sounds in neither, {wrong} differ; {f.NameHashes.Count()} sounds have one"); 
        var list = new SoundNameList(res.OpenArchive("Pack/Bootup.Nin_NX_NVN.pack").GetFile("Sound/Debug/SendPlayReportAssetList.blal")); int names = r.ReadInt32(), found = 0;
        for (n = 0; n < names; n++) { int l = r.ReadByte(); bool there = r.ReadByte() != 0; string s = new(r.ReadChars(l)); if (there) found++; if (list.Contains(s) != there) { wrong++; Console.WriteLine($"{s} is {(there ? "" : "not ")}in the list"); } }
        Console.WriteLine($"{names} names looked up in the list of sounds, {found} are in it"); return bad + wrong == 0 && m.Position == m.Length ? 0 : 1;
    }
}
