using MSysROMSharp;
using System.Diagnostics;
using MSysROMSharp.Archive;
using MSysROMSharp.Byml;
using MSysROMSharp.Compression;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Param;
using MSysROMSharp.Resource;

// MSysROMSharp verification against a real TotK romfs.
// usage: MSysROMSharp.Verify <romfs root> [sampleCount]

if (args.Length > 0 && args[0] == "--find") return Find.Run(args);
if (args.Length > 0 && args[0] == "--dump") return Dump.Run(args);
if (args.Length > 0 && args[0] == "--members") return Members.Run(args);
if (args.Length > 0 && args[0] == "--nested-parents") return NestedParents.Run(args);
if (args.Length > 0 && args[0] == "--params") return ParamCheck.Run(args);
if (args.Length > 0 && args[0] == "--param-cases") return ParamCheck.Cases(args);
if (args.Length > 0 && args[0] == "--szs-cases") return SzsCases.Run(args);
if (args.Length > 0 && args[0] == "--params-text") return ParamCheck.Print(args);
if (args.Length > 0 && args[0] == "--meshcodec") return MeshCodecCheck.Run(args);
if (args.Length > 0 && args[0] == "--meshcodec-cases") return MeshCodecCases.Run(args);
if (args.Length > 0 && args[0] == "--meshcodec-poison") return MeshCodecCases.Poison(args);
if (args.Length > 0 && args[0] == "--package-cases") return PackageCases.Run(args);
if (args.Length > 0 && args[0] == "--zs") return ZsCheck.Run(args);
if (args.Length > 0 && args[0] == "--zs-cases") return ZsCheck.Cases(args);
if (args.Length > 0 && args[0] == "--load-cases") return LoadCases.Run(args);
if (args.Length > 0 && args[0] == "--actors") return ActorCheck.Run(args);
if (args.Length > 0 && args[0] == "--actor-cases") return ActorCheck.Cases(args);
if (args.Length > 0 && args[0] == "--actor-text") return ActorCheck.Print(args);
if (args.Length > 0 && args[0] == "--actor-files") return ActorCheck.RunFiles(args);
if (args.Length > 0 && args[0] == "--actor-file-cases") return ActorCheck.FileCases(args);
if (args.Length > 0 && args[0] == "--actor-files-text") return ActorCheck.PrintFiles(args);
if (args.Length > 0 && args[0] == "--ai") return AICheck.Run(args);
if (args.Length > 0 && args[0] == "--ai-text") return AICheck.Print(args);
if (args.Length > 0 && args[0] == "--as") return ASCheck.Run(args);
if (args.Length > 0 && args[0] == "--as-text") return ASCheck.Print(args);
if (args.Length > 0 && args[0] == "--aev") return AnimationEventCheck.Run(args);
if (args.Length > 0 && args[0] == "--aev-text") return AnimationEventCheck.Print(args);
if (args.Length > 0 && args[0] == "--audio") return AudioCheck.Run(args);
if (args.Length > 0 && args[0] == "--model") return ModelCheck.Run(args);
if (args.Length > 0 && args[0] == "--actor-info") return BancCheck.Infos(args);
if (args.Length > 0 && args[0] == "--banc") return BancCheck.Run(args);
if (args.Length > 0 && args[0] == "--banc-scenes") return BancCheck.Scenes(args);
if (args.Length > 0 && args[0] == "--banc-cases") return BancCheck.Cases(args);
if (args.Length > 0 && args[0] == "--banc-functions") return BancCheck.Functions();
if (args.Length > 0 && args[0] == "--banc-text") return BancCheck.Print(args);
if (args.Length > 0 && args[0] == "--physics") return PhysicsCheck.Run(args);
if (args.Length > 0 && args[0] == "--physics-cases") return PhysicsCheck.Cases(args);
if (args.Length > 0 && args[0] == "--physics-text") return PhysicsCheck.Print(args);
if (args.Length > 0 && args[0] == "--physics-dump") return PhysicsCheck.Dump(args);
if (args.Length > 0 && args[0] == "--textures") return TextureCheck.Run(args);
if (args.Length > 0 && args[0] == "--texture-cases") return TextureCheck.Cases(args);
if (args.Length > 0 && args[0] == "--caves") return CaveCheck.Run(args);
if (args.Length > 0 && args[0] == "--cave-cases") return CaveCheck.Cases(args);
if (args.Length > 0 && args[0] == "--events") return EventCheck.Run(args);
if (args.Length > 0 && args[0] == "--event-cases") return EventCheck.Cases(args);
if (args.Length > 0 && args[0] == "--links") return LinkCheck.Run(args);
if (args.Length > 0 && args[0] == "--link-cases") return LinkCheck.Cases(args);
if (args.Length > 0 && args[0] == "--layouts") return LayoutCheck.Run(args);
if (args.Length > 0 && args[0] == "--layout-cases") return LayoutCheck.Cases(args);
if (args.Length > 0 && args[0] == "--shaders") return ShaderCheck.Run(args);
if (args.Length > 0 && args[0] == "--materials") return ShaderCheck.Materials(args);
if (args.Length > 0 && args[0] == "--shader-cases") return ShaderCheck.Cases(args);
if (args.Length > 0 && args[0] == "--bake") return BakeCheck.Run(args);
if (args.Length > 0 && args[0] == "--bake-cases") return BakeCheck.Cases(args);
if (args.Length > 0 && args[0] == "--rumble") return RumbleCheck.Run(args);
if (args.Length > 0 && args[0] == "--sound") return SoundCheck.Run(args);
if (args.Length > 0 && args[0] == "--waves") return WaveCheck.Run(args);
if (args.Length > 0 && args[0] == "--scenes") return SceneCheck.Run(args);
if (args.Length > 0 && args[0] == "--small") return SmallCheck.Run(args);
if (args.Length > 0 && args[0] == "--effects") return EffectCheck.Run(args);
if (args.Length > 0 && args[0] == "--effect-cases") return EffectCheck.Cases(args);
if (args.Length > 0 && args[0] == "--blur") return EffectCheck.Blur(args);
if (args.Length > 0 && args[0] == "--text") return TextCheck.Run(args);
if (args.Length > 0 && args[0] == "--text-cases") return TextCheck.Cases(args);
if (args.Length > 0 && args[0] == "--terrain") return TerrainCheck.Run(args);
if (args.Length > 0 && args[0] == "--terrain-cases") return TerrainCheck.Cases(args);
if (args.Length > 0 && args[0] == "--model-cases") return ModelCheck.Cases(args);
if (args.Length > 0 && args[0] == "--model-text") return ModelCheck.Print(args);
if (args.Length > 0 && args[0] == "--model-dump") return ModelCheck.Dump(args);
if (args.Length > 0 && args[0] == "--audio-text") return AudioCheck.Print(args);
string romfs = args.Length > 0 ? args[0] : @"E:\Nintendo Stuff\ROMS\Switch\Tears Dump\romfs";
int sample = args.Length > 1 ? int.Parse(args[1]) : 400;
var rng = new Random(12345);
int failures = 0;

void Fail(string msg) { failures++; Console.WriteLine("  FAIL " + msg); }
void Section(string s) => Console.WriteLine($"\n== {s}");

var sw = Stopwatch.StartNew();
var sys = ResourceSystem.OpenRomfs(romfs);
Section("Boot");
Console.WriteLine($"  dictionaries: {string.Join(", ", sys.Dictionaries.Ids.Select(i => $"0x{i:X}={sys.Dictionaries.GetName(i)}"))}");
var rstb = sys.SizeTables[0];
Console.WriteLine($"  RSTB {sys.ResourceSizeTablePath} format={rstb.Format} crc={rstb.CrcEntries.Count} names={rstb.NameEntries.Count} ({sw.ElapsedMilliseconds} ms)");

var dev = (RomfsDevice)sys.Device;
var all = dev.Enumerate("", "*", recursive: true).ToList();
Console.WriteLine($"  romfs files: {all.Count}");

List<T> Pick<T>(List<T> src, int n) => src.Count <= n ? src : src.OrderBy(_ => rng.Next()).Take(n).ToList();

// ------------------------------------------------------------------ type table
Section("Type table vs romfs");
var unregisteredZs = all.Where(f => f.EndsWith(".zs") && sys.Types.ToResourcePath(f) == f)
    .GroupBy(f => ResourceTypeTable.GetExtension(f[..^3])).Select(g => $"{g.Key}({g.Count()})").ToList();
Console.WriteLine($"  .zs files whose extension is not Zstd in the engine table: {string.Join(" ", unregisteredZs)}");
Console.WriteLine($"  any *.esetbtbl*: {all.Any(f => f.Contains(".esetbtbl"))}");
foreach (var (path, expect) in new[] { ("Model/X.bfres", CompressionCodec.MeshCodec), ("Anim/X.anim.bfres", CompressionCodec.Zstd), ("X.camera.bfres", CompressionCodec.Zstd),
             ("Pack/X.pack", CompressionCodec.Zstd), ("X.bgyml", CompressionCodec.None), ("X.bcett.byml", CompressionCodec.Zstd), ("X.ainb", CompressionCodec.None), ("X.mate.ta.zs", CompressionCodec.None) })
    if (sys.Types.GetCodec(path) != expect) Fail($"codec {path} = {sys.Types.GetCodec(path)}, expected {expect}");

// ------------------------------------------------------------------ loads + RSTB
Section($"Load + zstd + RSTB ({sample} random registered files)");
var registered = all.Select(f => sys.Types.ToResourcePath(f)).Where(r => sys.Exists(r)).Distinct().ToList();
int loaded = 0, rstbHits = 0, rstbSmall = 0, zstdDict = 0;
var dictUse = new Dictionary<uint, int>();
foreach (var r in Pick(registered, sample))
{
    try
    {
        var res = sys.Load(r);
        loaded++;
        dictUse[res.ZstdDictionaryId] = dictUse.GetValueOrDefault(res.ZstdDictionaryId) + 1;
        if (res.ZstdDictionaryId != 0) zstdDict++;
        if (res.ResourceSizeTableSize != 0) rstbHits++;
        if (res.ResourceSizeTableSize != 0 && res.ResourceSizeTableSize < res.Data.Length) { rstbSmall++; Console.WriteLine($"  note: rstb < size  {res}"); }
    }
    catch (Exception e) { Fail($"{r}: {e.Message}"); }
}
Console.WriteLine($"  loaded {loaded}, rstb hits {rstbHits}, rstb<size {rstbSmall}, dict use: {string.Join(", ", dictUse.Select(kv => $"0x{kv.Key:X}:{kv.Value}"))}");

// ------------------------------------------------------------------ SARC
Section("SARC lookup (engine bisection must find every named entry)");
var packs = Pick(all.Where(f => f.EndsWith(".pack.zs")).Select(f => f[..^3]).ToList(), 150);
packs.Add("Pack/Bootup.Nin_NX_NVN.pack");
packs.Add("Pack/ZsDic.pack");
int sarcEntries = 0, sarcFiles = 0;
var archiveMembers = new List<(SarcArchive, string, string)>();
foreach (var p in packs)
{
    try
    {
        var s = sys.OpenArchive(p);
        sarcFiles++;
        foreach (var e in s.Entries)
        {
            sarcEntries++;
            if (e.Name == null) continue;
            int id = s.ConvertPathToEntryId(e.Name);
            if (id != e.Index) Fail($"{p}: '{e.Name}' -> {id}, expected {e.Index}");
            if (s.Hash(e.Name) != e.Hash) Fail($"{p}: hash mismatch for '{e.Name}'");
            archiveMembers.Add((s, p, e.Name));
        }
        if (s.ConvertPathToEntryId("does/not/exist.bin") is var miss && miss >= 0 && miss < s.Count) Fail($"{p}: bogus name resolved");
    }
    catch (Exception e) { Fail($"{p}: {e.Message}"); }
}
Console.WriteLine($"  {sarcFiles} archives, {sarcEntries} entries checked");

// Archive loads: path + codec extension, then the bare path (ResourceUnit::prepareResourceLoad).
int archLoads = 0, bareCodec = 0;
foreach (var (s, p, name) in Pick(archiveMembers, sample))
{
    string resPath = sys.Types.ToResourcePath(name);
    try { sys.LoadFromArchive(s, resPath, p, useCompression: resPath != name || sys.Types.GetCodec(resPath) == CompressionCodec.None); archLoads++; }
    catch (Exception e) { Fail($"archive load {p}:{name}: {e.Message}"); }
}
foreach (var (s, p, name) in archiveMembers.Where(m => sys.Types.ToResourcePath(m.Item3) == m.Item3 && sys.Types.GetCodec(m.Item3) != CompressionCodec.None))
{
    bareCodec++;
    if (sys.IsResident(name)) continue;
    foreach (bool on in new[] { true, false })
        try { var r = sys.LoadFromArchive(s, name, p, useCompression: on); if (r.Codec != CompressionCodec.None || r.DeviceName != p) Fail($"{p}:{name}: read {r.FilePath} from {r.DeviceName}"); }
        catch (Exception e) { Fail($"{p}:{name} (compression {on}): {e.Message}"); }
}
Console.WriteLine($"  {archLoads} archive member loads ok; {bareCodec} bare members with a codec load as they are, compression on or off");

// ------------------------------------------------------------------ factories + prepareSize
Section("Factories + prepareSize");
foreach (var (path, expect) in new[] { ("Model/X.bfres", "bfres"), ("Anim/X.camera.bfres", "camera.bfres"), ("Banc/X.bcett.byml", "bcett.byml"),
             ("Pack/Actor/X.pack", "pack"), ("Component/X.game__a__B.bgyml", "bgyml"), ("Work/a.b/c.bgyml", "bgyml"), ("X.byml", ""), ("UI/X.casset.byml", "casset.byml"), ("NoExt", "") })
    if (sys.Factories.FindFactoryByPath(path).Name != expect) Fail($"factory {path} = '{sys.Factories.FindFactoryByPath(path).Name}', expected '{expect}'");
if (ResourceFactoryTable.FindExtension("Work/a.b/c.bgyml") != "bgyml") Fail("FindExtension skip rule");
if (ResourceSizeTable.AlignTerm(4, false) != 0x20 || ResourceSizeTable.AlignTerm(-0x40, false) != -0x40 || ResourceSizeTable.AlignTerm(0x1000, true) != 0x1000 || ResourceSizeTable.AlignTerm(-0x40, true) != 0x20) Fail("AlignTerm");
sys.Factories.TryGet("bgyml", out var gfFactory);
if (ResourceFactoryTable.CalculateFallbackSize(gfFactory, 0x20, 0x101) != 0x10000 + 0x10B8 + 0x720 + 0x20 + 0x120) Fail("fallback bgyml");
sys.Factories.TryGet("blarc", out var lyFactory);
if (ResourceFactoryTable.CalculateFallbackSize(lyFactory, 0x1000, 0x21) != 0x30 + 0x720 + 0x1000 + 0x60) Fail("fallback blarc (1.5x)");
if (ResourceFactoryTable.CalculateFallbackSize(ResourceFactoryTable.AresDefault, 0x20, 1) != 0x748 + 0x20 + 0x20) Fail("fallback default");
int fromTable = 0, fromFallback = 0;
foreach (var r in Pick(registered, sample))
{
    var res = sys.Load(r);
    if (res.ReservedSizeFromTable) { fromTable++; if (res.ReservedSize != res.AlignTerm + res.ResourceSizeTableSize + 8) Fail($"{r}: reserve"); }
    else fromFallback++;
    if (res.ReservedSize <= 0) Fail($"{r}: reserve {res.ReservedSize}");
}
Console.WriteLine($"  reserve from RSTB {fromTable}, from CalculateFallbackSize {fromFallback}");

// ------------------------------------------------------------------ resident cache
Section("Resident cache (CacheResidentCommon)");
var residentArc = sys.ResidentArchives[0].Archive;
var someResident = residentArc.Entries.First(e => e.Name != null).Name!;
var anyPack = archiveMembers[0].Item1;
var viaPack = sys.Load(someResident, new LoadOptions { Archive = anyPack });
if (!viaPack.FromResidentCache) Fail("resident member not served from cache when an archive is set");
Console.WriteLine($"  {residentArc.Count} resident members; e.g. {someResident} -> {viaPack.DeviceName}");

// ------------------------------------------------------------------ BYML
Section("BYML (iterate everything; every key must be findable by getItemByKey)");
var bymlPaths = Pick(registered.Where(r => r.EndsWith(".byml") || r.EndsWith(".bgyml")).ToList(), sample);
foreach (var (s, p, name) in archiveMembers.Where(m => m.Item3.EndsWith(".bgyml") || m.Item3.EndsWith(".byml")).Take(sample))
    bymlPaths.Add($"{p}|{name}");
int bymlDocs = 0, bymlNodes = 0, keyChecks = 0;
var typesSeen = new Dictionary<byte, int>();
void Walk(ByamlIter it, string where)
{
    bymlNodes++;
    typesSeen[it.Type] = typesSeen.GetValueOrDefault(it.Type) + 1;
    if (it.Type is 0xC1 or 0xC4)
    {
        foreach (var (k, v) in it.Pairs())
        {
            keyChecks++;
            if (!it.TryGetDataByKey(k, out var d) || d != v.AsData) Fail($"{where}: key '{k}' lookup mismatch");
            Walk(v, where);
        }
    }
    else if (it.IsContainerNode)
    {
        foreach (var c in it.Elements()) Walk(c, where);
    }
}
foreach (var bp in bymlPaths)
{
    try
    {
        ByamlDocument doc;
        if (bp.Contains('|'))
        {
            var parts = bp.Split('|');
            string rp = sys.Types.ToResourcePath(parts[1]);
            doc = new ByamlDocument(sys.LoadFromArchive(sys.OpenArchive(parts[0]), rp, parts[0], useCompression: rp != parts[1] || sys.Types.GetCodec(rp) == CompressionCodec.None).Data);
        }
        else doc = sys.LoadByml(bp);
        Walk(doc.Root, bp);
        doc.ToNode();
        bymlDocs++;
    }
    catch (Exception e) { Fail($"{bp}: {e.Message}"); }
}
Console.WriteLine($"  {bymlDocs} docs, {bymlNodes} nodes, {keyChecks} key lookups; types: {string.Join(" ", typesSeen.OrderBy(k => k.Key).Select(kv => $"{kv.Key:X2}:{kv.Value}"))}");

// ------------------------------------------------------------------ bgyml $parent
Section("General format $parent chains");
int withParent = 0, resolved = 0, maxChain = 0, subPathCount = 0;
var parentExamples = new List<string>();
foreach (var (s, p, name) in archiveMembers.Where(m => m.Item3.EndsWith(".bgyml")))
{
    try
    {
        var raw = new ByamlDocument(sys.Load(name, new LoadOptions { Archive = s, ArchiveName = p }).Data);
        var pv = GeneralFormatDocument.ReadParentValue(raw);
        if (pv == null) continue;
        withParent++;
        if (parentExamples.Count < 4) parentExamples.Add($"{name} -> {pv}");
        if (pv.Contains('?')) subPathCount++;
        var gf = sys.LoadGeneralFormat(name, s);
        resolved++;
        maxChain = Math.Max(maxChain, gf.Chain().Count());
    }
    catch (Exception e) { Fail($"{p}:{name}: {e.Message}"); }
}
foreach (var ex in parentExamples) Console.WriteLine($"  e.g. {ex}");
Console.WriteLine($"  {withParent} with $parent, {resolved} resolved, longest chain {maxChain}");
foreach (var (path, key, ok, rest) in new[] { ("Foo", "Foo", true, ""), ("Foo.Bar", "Foo", true, "Bar"), ("Foo[0]", "Foo", true, "0]"), ("Foo}{.Bar", "Foo", true, "Bar"),
             ("FooBar", "Foo", false, ""), ("Fo", "Foo", false, ""), ("F%6Fo.x", "Foo", true, "x"), ("Foo..", "Foo", true, "") })
    if (GeneralFormatDocument.CompareKeys(path, key, out var r2) != ok || (ok && r2 != rest)) Fail($"CompareKeys('{path}','{key}') = {r2}");
Console.WriteLine($"  $parent values with a '?' sub-path: {subPathCount}");
foreach (var w in new[] { "Work/Scene/FormalScene.engine__scene__SceneParam.gyml", "/A/B.c__d.gyml", "Foo.gyml" })
    Console.WriteLine($"  {w} -> {GeneralFormatPath.ToResourcePath(w) ?? "(refused)"}");
try { ParentTests.Run(sys, Fail); } catch (Exception e) { Fail($"nested $parent tests: {e.Message}"); }

// ------------------------------------------------------------------ MeshCodec
Section("MeshCodec (.bfres.mc)");
int mcOk = 0, mcNoMesh = 0;
foreach (var f in Pick(all.Where(f => f.EndsWith(".bfres.mc")).ToList(), 400))
{
    try
    {
        var res = sys.Load(f[..^3]);
        var raw = dev.TryRead(f, out var bytes) ? bytes : default;
        int expect = MeshCodecPackage.GetDecompressedSize(raw.Span);
        // Data is the engine buffer: BFRES + decoded FMSH buffers, exactly header-size bytes.
        uint bfresSize = BitConverter.ToUInt32(res.Span[0x1C..]);
        if (!res.Span[..4].SequenceEqual("FRES"u8)) Fail($"{f}: not FRES");
        else if (res.Data.Length != expect) Fail($"{f}: output {res.Data.Length} != header {expect}");
        else if (bfresSize < expect && (res.MeshCodecBlock.Length < 4 || !res.MeshCodecBlock.Span[..4].SequenceEqual("FMSH"u8))) Fail($"{f}: header size {expect} > bfres {bfresSize} but no FMSH block");
        else { mcOk++; if (bfresSize == expect) mcNoMesh++; }
    }
    catch (Exception e) { Fail($"{f}: {e.Message}"); }
}
Console.WriteLine($"  {mcOk} ok ({mcNoMesh} with no FMSH block: header size == BFRES size)");

Console.WriteLine($"\n{(failures == 0 ? "ALL PASSED" : failures + " FAILURES")} in {sw.Elapsed.TotalSeconds:F1}s");
return failures == 0 ? 0 : 1;
