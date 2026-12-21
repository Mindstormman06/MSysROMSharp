using MSysROMSharp.FileSystem;
using MSysROMSharp.Resource;
static class Members
{
    // usage: Verify --members <romfs>  (how pack members are named vs the codec table)
    public static int Run(string[] a)
    {
        var sys = ResourceSystem.OpenRomfs(a[1]);
        var tally = new Dictionary<string, int>();
        foreach (var f in sys.Device.Enumerate("Pack", "*.pack.zs", recursive: true).Append("Pack/Bootup.Nin_NX_NVN.pack.zs").Append("Pack/ResidentCommon.pack.zs"))
        {
            var s = sys.OpenArchive(f[..^3]);
            foreach (var e in s.Entries)
            {
                if (e.Name == null) continue;
                string ext = ResourceTypeTable.GetExtension(e.Name);
                var codec = sys.Types.GetCodecForExtension(ext);
                string res = sys.Types.ToResourcePath(e.Name);
                string key = res != e.Name ? $"suffixed:{ResourceTypeTable.GetExtension(res)}" : codec != CompressionCodec.None ? $"BARE-but-{codec}:{ext}" : $"bare-none:{ext}";
                tally[key] = tally.GetValueOrDefault(key) + 1; if (key.StartsWith("BARE")) System.Console.WriteLine($"  {f}: {e.Name}");
            }
        }
        foreach (var kv in tally.OrderBy(k => k.Key)) System.Console.WriteLine($"{kv.Key} {kv.Value}");
        return 0;
    }
}
