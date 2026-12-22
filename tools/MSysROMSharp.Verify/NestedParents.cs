using MSysROMSharp.Archive;
using MSysROMSharp.Byml;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Param;
static class NestedParents
{
    // usage: Verify --nested-parents <romfs>
    // Finds "$parent" keys below the root of every .bgyml (romfs and packs), then loads each such
    // document with LoadGeneralFormat and checks that every nested $parent resolved.
    public static int Run(string[] a)
    {
        var sys = ResourceSystem.OpenRomfs(a[1]);
        int docs = 0, inArray = 0, sub = 0, nestedSub = 0, resolvedDocs = 0, failed = 0;
        var cache = new GeneralFormatCache();
        GeneralFormatDocument? dragon = null;
        var subExamples = new SortedSet<string>(System.StringComparer.Ordinal);
        int CountNested(ByamlNode n, int depth)
        {
            int c = 0;
            if (n.Value is ByamlDictionary d)
            {
                if (depth > 0 && d.TryGetValue("$parent", out var pv) && pv.Value is string ps && ps.Length > 0)
                {
                    c++;
                    if (ps.Contains('?')) { nestedSub++; subExamples.Add(ps); }
                }
                foreach (var (_, v) in d) c += CountNested(v, depth + 1);
            }
            else if (n.Value is List<ByamlNode> l)
                foreach (var e in l)
                {
                    int before = c;
                    c += CountNested(e, depth + 1);
                    if (e.Value is ByamlDictionary ed && ed.TryGetValue("$parent", out var p2) && p2.Value is string s2 && s2.Length > 0) inArray++;
                }
            return c;
        }
        static bool HasParentKey(ByamlNode n) => n.Value switch
        {
            ByamlDictionary d => d.ContainsKey("$parent") || d.Any(kv => HasParentKey(kv.Value)),
            List<ByamlNode> l => l.Any(HasParentKey),
            _ => false,
        };
        void Check(string name, ByamlNode root, SarcArchive? archive, string where)
        {
            docs++;
            if (root["$parent"]?.Value is string ps && ps.Contains('?')) sub++;
            int n = CountNested(root, 0);
            if (n == 0) return;
            try
            {
                var gf = sys.LoadGeneralFormat(name, archive, cache);
                if (HasParentKey(gf.Merged)) throw new System.Exception("a $parent key is left in Merged");
                resolvedDocs++;
                if (where.Contains("Enemy_Dragon_Fire.game__component__DragonParam")) dragon = gf;
            }
            catch (System.Exception ex) { if (failed++ < 15) System.Console.WriteLine($"  FAIL {where}: {ex.Message}"); }
        }
        foreach (var f in sys.Device.Enumerate("Pack", "*.pack.zs", recursive: true).Append("Pack/Bootup.Nin_NX_NVN.pack.zs").Append("Pack/ResidentCommon.pack.zs"))
        {
            var s = sys.OpenArchive(f[..^3]);
            foreach (var e in s.Entries)
            {
                if (e.Name == null || !e.Name.EndsWith(".bgyml")) continue;
                if (!s.TryGetFile(e.Index, out var fd)) throw new System.Exception(e.Name);
                Check(e.Name, new ByamlDocument(fd.ToArray()).ToNode(), s, $"{f}:{e.Name}");
            }
        }
        foreach (var f in sys.Device.Enumerate("", "*.bgyml", recursive: true))
        {
            if (!sys.Device.TryRead(f, out var bd)) throw new System.Exception(f);
            Check(f, new ByamlDocument(bd.ToArray()).ToNode(), null, f);
        }
        foreach (var ex in subExamples) System.Console.WriteLine($"  nested sub-path: {ex}");
        System.Console.WriteLine($"{docs} docs; {inArray} array elements with their own $parent; {nestedSub} nested $parent values with a '?' sub-path; root sub-paths: {sub}");
        System.Console.WriteLine($"documents with nested $parent: {resolvedDocs} resolved, {failed} failed");
        if (dragon != null)
        {
            var rms = dragon.Merged["RailMoveSetting"];
            var mgr = sys.LoadGeneralFormat("Scene/Component/DragonMgrParam/Default.game__scene__DragonMgrParam.bgyml", null, cache);
            var src = mgr.Merged["DragonInfoList"]?[3]?["RailMoveSetting"];
            System.Console.WriteLine($"  Enemy_Dragon_Fire RailMoveSetting keys: {string.Join(",", rms?.AsDictionary.Keys ?? [])}");
            System.Console.WriteLine($"  DragonMgrParam DragonInfoList[3].RailMoveSetting keys: {string.Join(",", src?.AsDictionary.Keys ?? [])}");
        }
        return failed == 0 ? 0 : 1;
    }
}
