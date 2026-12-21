using MSysROMSharp.FileSystem;
static class Dump
{
    // usage: Verify --dump <romfs> <resourcePath> [--merged]
    public static int Run(string[] a)
    {
        var sys = ResourceSystem.OpenRomfs(a[1]);
        if (a.Length > 3 && a[3] == "--merged") { System.Console.Write(sys.LoadGeneralFormat(a[2]).Merged.ToDebugString()); return 0; }
        System.Console.Write(sys.LoadByml(a[2]).ToNode().ToDebugString());
        return 0;
    }
}
