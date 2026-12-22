using MSysROMSharp;
using MSysROMSharp.Byml;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Param;

// Nested $parent (struct members, array elements) and '?' sub-paths with array indices.
static class ParentTests
{
    static ByamlNode D(params (string k, ByamlNode v)[] kv)
    {
        var n = ByamlNode.Dictionary();
        foreach (var (k, v) in kv) n.AsDictionary[k] = v;
        return n;
    }
    static ByamlNode A(params ByamlNode[] e)
    {
        var n = ByamlNode.Array();
        n.AsArray.AddRange(e);
        return n;
    }
    static ByamlNode I(int v) => new(ByamlNodeType.Int, v);
    static ByamlNode S(string v) => new(ByamlNodeType.String, v);

    // What the engine's getters return for a struct with its own $parent: the target's fields,
    // with the struct's own fields on top (dictionaries per key, everything else whole).
    static ByamlNode Overlay(ByamlNode baseNode, ByamlNode own)
    {
        if (baseNode.Value is not ByamlDictionary bd || own.Value is not ByamlDictionary od) return own.Clone();
        var r = new ByamlNode(ByamlNodeType.Dictionary, bd.Clone());
        foreach (var (k, v) in od)
        {
            if (k == "$parent") continue;
            r.AsDictionary[k] = r[k] is { } b && b.IsDictionary && v.IsDictionary && !v.AsDictionary.ContainsKey("$parent") ? Overlay(b, v) : v.Clone();
        }
        return r;
    }

    public static void Run(ResourceSystem sys, Action<string> fail)
    {
        // ---- SelectSubPath: pp::TypedParamBuffer::findComposite (index "%d") + backtracking
        var e0 = D(("A", D(("x", I(1)))));
        var e1 = D(("A", D(("x", I(2)))), ("B", D()));
        var tree = D(("List", A(e0, e1)), ("A", D(("X", D()))), ("A.B", D(("C", D(("y", I(3)))))));
        var noList = D(("A", D(("X", D()))));
        (string path, ByamlNode? own, Func<ByamlNode?, bool> ok)[] cases =
        {
            ("List[1].A", tree, r => r?["x"]?.Value is 2),
            ("List[0].A", tree, r => r?["x"]?.Value is 1),
            ("List[0].B", tree, r => r == null),          // element 0 has no B; "1" does not match "0]"
            ("List[01].A", tree, r => r == null),         // "%d" never writes a leading zero
            ("List", tree, r => r == null),               // ends on an array: loadParent refuses it
            ("List[1].A.x", tree, r => r == null),        // scalars never match
            ("A.B.C", tree, r => r?["y"]?.Value is 3),    // "A" matches first, fails beneath, then "A.B"
            ("List[1].A", noList, r => r == null),        // array only inherited: the target's buffer is empty
        };
        int subOk = 0;
        foreach (var (path, own, ok) in cases)
            if (ok(GeneralFormatDocument.SelectSubPath(tree, own, path))) subOk++; else fail($"SelectSubPath('{path}')");
        Console.WriteLine($"  SelectSubPath unit cases: {subOk}/{cases.Length}");

        // ---- Array sub-path in real data: DragonParam -> DragonMgrParam?DragonInfoList[N].RailMoveSetting
        const string mgrPath = "Scene/Component/DragonMgrParam/Default.game__scene__DragonMgrParam.bgyml";
        const string firePath = "Component/DragonParam/Enemy_Dragon_Fire.game__component__DragonParam.bgyml";
        var pack = sys.OpenArchive("Pack/Actor/Enemy_Dragon_Fire.pack");
        try { sys.LoadGeneralFormat(firePath, pack); fail("DragonParam resolved a loose-romfs parent through the actor pack"); }
        catch (ResourceNotFoundException nf) when (nf.ResourcePath == mgrPath) { }

        var cache = new GeneralFormatCache();
        var mgr = sys.LoadGeneralFormat(mgrPath, null, cache);           // as the scene would have loaded it
        var fire = sys.LoadGeneralFormat(firePath, pack, cache);
        var fireOwn = fire.Own;
        int checkedRefs = 0;
        foreach (var key in new[] { "RailMoveSetting" })
        {
            var own = fireOwn[key]!;
            string pv = (string)own["$parent"]!.Value!;
            var r = GeneralFormatPath.ResolveParent(pv, firePath)!.Value;
            var target = GeneralFormatDocument.SelectSubPath(mgr, r.SubPath!)!;
            var expect = Overlay(target, own);
            if (fire.Merged[key]!.ToDebugString() != expect.ToDebugString()) fail($"{key}: merged != DragonMgrParam?{r.SubPath} + own");
            else checkedRefs++;
        }
        var basic = fireOwn["MoveParamVariation"]?["Basic"];
        if (basic != null)
        {
            var r = GeneralFormatPath.ResolveParent((string)basic["$parent"]!.Value!, firePath)!.Value;
            var expect = Overlay(GeneralFormatDocument.SelectSubPath(mgr, r.SubPath!)!, basic);
            if (fire.Merged["MoveParamVariation"]!["Basic"]!.ToDebugString() != expect.ToDebugString()) fail("MoveParamVariation.Basic: merged != target + own");
            else checkedRefs++;
        }
        Console.WriteLine($"  Enemy_Dragon_Fire: {checkedRefs} array sub-path parents match DragonMgrParam (loose parent needs the shared cache, as in-game)");

        // ---- Array element with its own $parent (no inheritance by index)
        var aiPack = sys.OpenArchive("Pack/AIScheduleParam.pack");
        var aiName = aiPack.Entries.Select(e => e.Name).First(n => n != null && n.EndsWith(".bgyml") &&
                                                                  new ByamlDocument(aiPack.GetFile(n).ToArray()).ToNode()["DefaultSchedule"]?["EventEntry"]?[0]?["$parent"] != null)!;
        var ai = sys.LoadGeneralFormat(aiName, aiPack, cache.Count > 0 ? PreloadLoose(sys, cache, aiName, aiPack) : cache);
        var ownList = ai.Own["DefaultSchedule"]!["EventEntry"]!.AsArray;
        var mergedList = ai.Merged["DefaultSchedule"]!["EventEntry"]!.AsArray;
        if (ownList.Count != mergedList.Count) fail("EventEntry: element count changed");
        int elems = 0;
        for (int i = 0; i < ownList.Count; i++)
        {
            if (ownList[i]["$parent"]?.Value is not string epv) continue;
            var er = GeneralFormatPath.ResolveParent(epv, aiName)!.Value;
            cache.TryGet(er.ResourcePath, out var baseDoc);
            var expect = Overlay(baseDoc!.Merged, ownList[i]);
            if (mergedList[i].ToDebugString() != expect.ToDebugString()) fail($"{aiName} EventEntry[{i}]: merged != own $parent + own");
            else elems++;
        }
        Console.WriteLine($"  {aiName}: {elems} array elements resolved through their own $parent");
    }

    // Loads the loose-romfs parents a pack document needs into the shared cache (engine: already loaded elsewhere).
    static GeneralFormatCache PreloadLoose(ResourceSystem sys, GeneralFormatCache cache, string name, MSysROMSharp.Archive.SarcArchive pack)
    {
        for (int i = 0; i < 8; i++)
        {
            try { sys.LoadGeneralFormat(name, pack, cache); return cache; }
            catch (ResourceNotFoundException nf) when (sys.Device.Exists(nf.ResourcePath)) { sys.LoadGeneralFormat(nf.ResourcePath, null, cache); }
        }
        return cache;
    }
}
