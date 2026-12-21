using MSysROMSharp.FileSystem;
static class Find
{
    // usage: Verify --find <romfs> <memberName>...  (searches every Pack/*.pack top-level archive)
    public static int Run(string[] a)
    {
        var sys = ResourceSystem.OpenRomfs(a[1]);
        foreach (var f in sys.Device.Enumerate("Pack", "*.pack.zs"))
        {
            var s = sys.OpenArchive(f[..^3]);
            foreach (var name in a.Skip(2))
                System.Console.WriteLine($"{f}: {name} -> {s.Contains(name)}  (entries {s.Count})");
        }
        return 0;
    }
}
