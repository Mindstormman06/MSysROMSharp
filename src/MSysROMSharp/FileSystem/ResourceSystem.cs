using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using MSysROMSharp.Archive;
using MSysROMSharp.Byml;
using MSysROMSharp.Compression;
using MSysROMSharp.IO;
using MSysROMSharp.Param;
using MSysROMSharp.Resource;

namespace MSysROMSharp.FileSystem;

public sealed class LoadOptions
{
    /// <summary>
    /// Archive binder for the request (request +0x130). When set, ares::ResourceMgr::scheduleLoadFile
    /// (0x71007ca8d8) pre-checks the archive for "path + codec extension", then for the bare path,
    /// and returns status 5 (not found) if neither exists. There is no fallback to romfs.
    /// </summary>
    public SarcArchive? Archive { get; init; }
    public string? ArchiveName { get; init; }

    /// <summary>
    /// Request +0x105. When true (the normal case), scheduleLoadFile takes the codec from the type
    /// table, and ares::ResourceUnit::loadFile reads "path + codec extension". When false, the codec
    /// is None and the bare path is read. TotK stores 19 Bootup.pack / UIMultiFilter.pack members
    /// bare although their extension is Zstd in the type table. Those only load with this off.
    /// </summary>
    public bool UseCompression { get; init; } = true;

    /// <summary>
    /// Skip the resident cache. By default a resource that ResidentCommon preloaded
    /// (engine::resource::CacheResidentCommon) is served from the cache, because scheduleLoadFile
    /// looks up the ResourceUnit tree by the path's CRC32 before any archive or device.
    /// </summary>
    public bool IgnoreResidentCache { get; init; }

    /// <summary>Explicit factory (request +0x118). Null: resolve by path as the engine does.</summary>
    public ResourceFactoryInfo? Factory { get; init; }

    /// <summary>Request alignment (+0x10c). 0: the factory's +0x7c (8 for sead factories), as scheduleLoadFile defaults it.</summary>
    public int Alignment { get; init; }

    /// <summary>
    /// RSTB key prefix the archive was registered with (ares::System +0x640 list). When non-empty,
    /// prepareSize looks up "prefix + path" (main table, then extra tables) and on a miss goes straight
    /// to CalculateFallbackSize.
    /// </summary>
    public string? ArchiveSizeTablePrefix { get; init; }

    /// <summary>Decompression buffer limit. 0 = unlimited.</summary>
    public uint MaxDecompressedSize { get; init; }

    /// <summary>
    /// NOT engine behaviour. Romfs only: if "path + codec extension" is missing, read the bare path
    /// instead. Useful for unpacked mod folders. Default false.
    /// </summary>
    public bool AllowUncompressedFallback { get; init; }

    /// <summary>
    /// NOT engine behaviour. Decode zstd data the type table does not register as Zstd (e.g.
    /// TerrainArc "*.ta.zs", which ares reads raw and the terrain code decodes itself). Default false.
    /// </summary>
    public bool DecodeUnregisteredZstd { get; init; }

    public static readonly LoadOptions Default = new();
}

/// <summary>
/// An ares-like resource system over a romfs: the type table, factories, ZsDic dictionaries, the RSTB,
/// the resident cache and the engine's path → file → codec → bytes pipeline.
/// </summary>
public sealed class ResourceSystem
{
    public const string ZsDicArchivePath = "Pack/ZsDic.pack";
    /// <summary>ResourceModule config +0x1a0 (string 0x710379ae24), preloaded by CacheResidentCommon.</summary>
    public const string ResidentCommonArchivePath = "Pack/ResidentCommon.pack";
    /// <summary>Default archive during module init (ModuleSystem::initializeModules, string 0x710371b81e).</summary>
    public const string BootupArchivePath = "Pack/Bootup.Nin_NX_NVN.pack";
    public const string ResourceSizeTableDirectory = "System/Resource";

    private static readonly Regex RstbName = new(@"^ResourceSizeTable\.Product\.(\d+)\.rsizetable(\.zs)?$", RegexOptions.CultureInvariant);

    private readonly ConcurrentDictionary<string, SarcArchive> _archiveCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string ArchiveName, SarcArchive Archive)> _residentMembers = new(StringComparer.Ordinal);

    public IFileDevice Device { get; }
    public ResourceTypeTable Types { get; }
    public ResourceFactoryTable Factories { get; }
    public ZstdDictionaryTable Dictionaries { get; } = new();
    /// <summary>Main RSTB plus extra tables (ares::System +0x5f0 / +0x5f8), searched in order.</summary>
    public List<ResourceSizeTable> SizeTables { get; } = new();
    public string? ResourceSizeTablePath { get; private set; }
    /// <summary>Version number in the RSTB name (121 for 1.2.1), or 0.</summary>
    public int ProductVersion { get; private set; }
    /// <summary>Archives preloaded into the resident cache, in order.</summary>
    public List<(string Name, SarcArchive Archive)> ResidentArchives { get; } = new();

    /// <summary>
    /// Default archive binder (ares::System +0x428). The engine sets it to Bootup.pack only inside
    /// ModuleSystem::initializeModules and clears it afterwards. Loads with no explicit archive use it.
    /// </summary>
    public (string Name, SarcArchive Archive)? DefaultArchive { get; set; }

    public ResourceSystem(IFileDevice device, ResourceTypeTable? types = null, ResourceFactoryTable? factories = null)
    {
        Device = device;
        Types = types ?? ResourceTypeTable.CreateEngineDefault();
        Factories = factories ?? ResourceFactoryTable.CreateEngineDefault();
    }

    /// <summary>
    /// Opens a romfs and does the engine's boot-time setup: register the ZsDic dictionaries, load the
    /// RSTB, then preload ResidentCommon (ResourceModule::prepare_ → CacheResidentCommon).
    /// </summary>
    public static ResourceSystem OpenRomfs(string romfsRoot, params string[] overlayRoots)
    {
        var dev = new RomfsDevice(romfsRoot);
        foreach (var o in overlayRoots) dev.AddOverlay(o);
        var sys = new ResourceSystem(dev);
        sys.LoadZsDic();
        sys.LoadResourceSizeTable();
        if (sys.Exists(ResidentCommonArchivePath)) sys.MountResidentArchive(ResidentCommonArchivePath);
        return sys;
    }

    /// <summary>ares::System::loadZsDicFromArchive: register every member of the ZsDic archive as a zstd dictionary.</summary>
    public int LoadZsDic(string archivePath = ZsDicArchivePath)
    {
        var sarc = OpenArchive(archivePath);
        int n = 0;
        foreach (var e in sarc.Entries)
        {
            if (!sarc.TryGetFile(e.Index, out var bytes)) continue;
            Dictionaries.Add(bytes.ToArray(), e.Name ?? $"#{e.Index}");
            n++;
        }
        return n;
    }

    /// <summary>
    /// Loads the RSTB (ares::System::initialize → ares::ResourceSizeTable::initialize at 0x7101128914).
    /// The engine fills "System/Resource/ResourceSizeTable.%s.%s.rsizetable" (string 0x710370f220) with
    /// the build type and version. With no path, this picks the Product file on the device (a retail
    /// romfs has exactly one).
    /// </summary>
    public ResourceSizeTable? LoadResourceSizeTable(string? resourcePath = null)
    {
        if (resourcePath == null)
        {
            int best = -1;
            foreach (var f in Device.Enumerate(ResourceSizeTableDirectory, "ResourceSizeTable.Product.*"))
            {
                var m = RstbName.Match(f[(f.LastIndexOf('/') + 1)..]);
                if (!m.Success) continue;
                int v = int.Parse(m.Groups[1].Value);
                if (v > best) { best = v; resourcePath = $"{ResourceSizeTableDirectory}/ResourceSizeTable.Product.{v}.rsizetable"; }
            }
            if (resourcePath == null) return null;
            ProductVersion = best;
        }
        var res = Load(resourcePath, new LoadOptions { IgnoreResidentCache = true });
        var table = new ResourceSizeTable(res.Span);
        SizeTables.Clear();
        SizeTables.Add(table);
        ResourceSizeTablePath = resourcePath;
        return table;
    }

    /// <summary>ares::System::lookupResourceSize (0x71008811f8): main table, then each extra table; 0 if none has it.</summary>
    public int FindResourceSize(string key)
    {
        foreach (var t in SizeTables)
        {
            int s = t.FindResourceSize(key);
            if (s != 0) return s;
        }
        return 0;
    }

    /// <summary>The on-device file name for a resource path (ares::System::appendCompressionExtension).</summary>
    public string GetFilePath(string resourcePath) => Types.AppendCompressionExtension(resourcePath);

    /// <summary>The scheduleLoadFile pre-check: compressed name or bare name present.</summary>
    public bool Exists(string resourcePath, SarcArchive? archive = null)
    {
        string file = GetFilePath(resourcePath);
        if (archive != null) return archive.Contains(file) || archive.Contains(resourcePath);
        return Device.Exists(file);
    }

    /// <summary>True if the resource is in the resident cache.</summary>
    public bool IsResident(string resourcePath) => _residentMembers.ContainsKey(resourcePath);

    /// <summary>
    /// Engine-style load of <paramref name="resourcePath"/> (the name with no compression extension,
    /// e.g. "Pack/Actor/DgnObj_Small_TBox_A_01.pack", "Model/Npc_Zelda.Group00.bfres").
    /// </summary>
    public LoadedResource Load(string resourcePath, LoadOptions? options = null)
    {
        options ??= LoadOptions.Default;

        // 1. ResourceUnit tree (CRC32 of the path) comes before any archive or device.
        if (!options.IgnoreResidentCache && _residentMembers.TryGetValue(resourcePath, out var resident))
            return LoadCore(resourcePath, options, resident.Archive, resident.ArchiveName, fromResident: true);

        // 2. Explicit archive, else the default archive binder (convertOrderArg, 0x71007708b4).
        var archive = options.Archive;
        string? archiveName = options.ArchiveName;
        if (archive == null && DefaultArchive is { } def) { archive = def.Archive; archiveName = def.Name; }
        return LoadCore(resourcePath, options, archive, archiveName, fromResident: false);
    }

    private LoadedResource LoadCore(string resourcePath, LoadOptions options, SarcArchive? archive, string? archiveName, bool fromResident)
    {
        string ext = ResourceTypeTable.GetExtension(resourcePath);
        CompressionCodec codec = options.UseCompression ? Types.GetCodecForExtension(ext) : CompressionCodec.None;
        string filePath = resourcePath + codec.FileExtension();

        ReadOnlyMemory<byte> stored;
        string deviceName;
        IFileDevice sizeDevice;

        if (archive != null)
        {
            deviceName = archiveName ?? "archive";
            // Pre-check (scheduleLoadFile): compressed name, then bare name.
            string precheck = options.UseCompression ? GetFilePath(resourcePath) : resourcePath;
            if (!archive.Contains(precheck) && !archive.Contains(resourcePath))
                throw new ResourceNotFoundException(resourcePath, deviceName);
            // Read (ResourceUnit::loadFile): exactly path + codec extension.
            if (!archive.TryGetFile(filePath, out stored))
                throw new ResourceLoadException(
                    $"'{resourcePath}' passes the archive pre-check but '{filePath}' is not in {deviceName}; " +
                    "ResourceUnit::loadFile fails (file-not-found flag 0x100, status 9). Load it with UseCompression = false.");
            sizeDevice = new ArchiveDevice(archive, deviceName);
        }
        else
        {
            deviceName = Device.Name;
            if (!Device.TryRead(filePath, out stored))
            {
                if (options.AllowUncompressedFallback && codec != CompressionCodec.None && Device.TryRead(resourcePath, out stored))
                { filePath = resourcePath; codec = CompressionCodec.None; }
                else throw new ResourceNotFoundException(resourcePath, deviceName);
            }
            sizeDevice = Device;
        }

        ReadOnlyMemory<byte> data = stored;
        uint dictId = 0;
        bool decoded = false;
        ReadOnlyMemory<byte> meshBlock = default;
        int decompressedSizeHint = 0; // ares::System::readDecompressedSize

        switch (codec)
        {
            case CompressionCodec.Zstd:
            {
                int hint = ZstdResource.ReadSizeHint(stored.Span);
                if (hint != -1) decompressedSizeHint = (hint + 0x1F) & ~0x1F;
                data = ZstdResource.Decompress(stored.Span, Dictionaries, out var hdr, out _, options.MaxDecompressedSize, options.Alignment);
                dictId = hdr.DictionaryId;
                decoded = true;
                break;
            }
            case CompressionCodec.Szs:
                decompressedSizeHint = (Yaz0.GetDecompressedSize(stored.Span) + 0x1F) & ~0x1F;
                data = Yaz0.Decompress(stored.Span);
                decoded = true;
                break;
            case CompressionCodec.MeshCodec:
            {
                int s = MeshCodecPackage.GetDecompressedSize(stored.Span);
                if (s != -1) decompressedSizeHint = (s + 0x1F) & ~0x1F;
                var mc = new MeshCodecPackage(stored);
                data = mc.Data; // BFRES + decoded FMSH buffers, as ares::ParallelMcDecompressor leaves the buffer
                meshBlock = mc.MeshBlock;
                decoded = true;
                break;
            }
            default:
                if (options.DecodeUnregisteredZstd && ZstdResource.IsZstd(stored.Span))
                {
                    data = ZstdResource.Decompress(stored.Span, Dictionaries, out var hdr2, out _, options.MaxDecompressedSize, options.Alignment);
                    dictId = hdr2.DictionaryId;
                    decoded = true;
                }
                break;
        }

        // ---- ares::System::prepareSize (0x710087f938)
        var factory = options.Factory ?? Factories.FindFactoryByPath(resourcePath);
        int alignment = options.Alignment != 0 ? options.Alignment : factory.IsAresFactory ? factory.ResourceAlignment : 8;
        bool compressed = codec != CompressionCodec.None;
        int alignTerm = ResourceSizeTable.AlignTerm(alignment, compressed);

        int rstb;
        bool prefixed = !string.IsNullOrEmpty(options.ArchiveSizeTablePrefix);
        rstb = prefixed ? FindResourceSize(options.ArchiveSizeTablePrefix + resourcePath) : FindResourceSize(resourcePath);

        int reserved;
        bool fromTable;
        if (rstb != 0)
        {
            fromTable = true;
            // "byml"/"sarc" names must also have a readable file size on the device.
            bool sizeCheck = filePath.EndsWith("byml", StringComparison.Ordinal) || filePath.EndsWith("sarc", StringComparison.Ordinal);
            reserved = sizeCheck && !sizeDevice.Exists(filePath) ? 0 : ResourceSizeTable.AllocationSizeFromEntry(rstb, alignTerm);
        }
        else
        {
            fromTable = false;
            int size = compressed ? decompressedSizeHint : 0;
            if (size == 0) size = stored.Length; // device tryGetFileSize
            reserved = ResourceFactoryTable.CalculateFallbackSize(factory, alignTerm, size);
        }

        return new LoadedResource
        {
            ResourcePath = resourcePath,
            FilePath = filePath,
            DeviceName = deviceName,
            FromResidentCache = fromResident,
            Extension = ext,
            Codec = codec,
            WasDecompressed = decoded,
            Data = data,
            StoredSize = stored.Length,
            ZstdDictionaryId = dictId,
            MeshCodecBlock = meshBlock,
            Factory = factory,
            Alignment = alignment,
            AlignTerm = alignTerm,
            ResourceSizeTableSize = rstb,
            ReservedSize = reserved,
            ReservedSizeFromTable = fromTable,
        };
    }

    /// <summary>Loads from a SARC (e.g. an actor pack) with the engine's archive rules.</summary>
    public LoadedResource LoadFromArchive(SarcArchive archive, string resourcePath, string? archiveName = null, bool useCompression = true) =>
        Load(resourcePath, new LoadOptions { Archive = archive, ArchiveName = archiveName, UseCompression = useCompression });

    public bool TryLoad(string resourcePath, out LoadedResource? resource, LoadOptions? options = null)
    {
        try { resource = Load(resourcePath, options); return true; }
        catch (ResourceNotFoundException) { resource = null; return false; }
    }

    /// <summary>Loads and parses a SARC-family archive (".pack", ".sarc", ".blarc", ...). Cached by path.</summary>
    public SarcArchive OpenArchive(string resourcePath) =>
        _archiveCache.GetOrAdd(resourcePath, p => new SarcArchive(Load(p, new LoadOptions { IgnoreResidentCache = true }).Data));

    public void ClearArchiveCache() => _archiveCache.Clear();

    /// <summary>
    /// engine::resource::CacheResidentCommon (0x71011279a8): load the archive and preload every member,
    /// so later loads of those paths hit the cache (".bgyml" members go to the pp document cache,
    /// the rest to the ares ResourceUnit tree). A path already resident keeps its first owner.
    /// </summary>
    public SarcArchive MountResidentArchive(string resourcePath)
    {
        var a = OpenArchive(resourcePath);
        ResidentArchives.Add((resourcePath, a));
        foreach (var e in a.Entries)
            if (e.Name != null) _residentMembers.TryAdd(e.Name, (resourcePath, a));
        return a;
    }

    /// <summary>
    /// Opt-in: emulate ModuleSystem::initializeModules, which sets Bootup.pack as the default archive
    /// binder while modules initialize. Call <see cref="EndModuleInit"/> to clear it, as the engine does.
    /// </summary>
    public void BeginModuleInit() => DefaultArchive = (BootupArchivePath, OpenArchive(BootupArchivePath));
    public void EndModuleInit() => DefaultArchive = null;

    /// <summary>Loads and parses a BYML (".byml", ".bgyml", "*.bcett.byml", ...).</summary>
    public ByamlDocument LoadByml(string resourcePath, LoadOptions? options = null) => new(Load(resourcePath, options).Data);

    /// <summary>
    /// Loads a general-format document and resolves every <c>$parent</c> in it (root, nested structs,
    /// array elements) as pp::GeneralFormatMgr::loadDocumentImpl_ / pp::TypedParam::resolveParent do.
    /// Accepts a resource path ("Foo/Bar.game__x__Y.bgyml") or a Work path
    /// ("Work/Foo/Bar.game__x__Y.gyml"). Each referenced document is looked up in the resident cache,
    /// first in <paramref name="cache"/> (pp::GeneralFormatMgr's document map; see
    /// <see cref="GeneralFormatCache"/>), then the resident cache, then <paramref name="archive"/> if
    /// given (no romfs fallback, like a thread-local archive), else romfs. Every document loaded is
    /// added to the cache. Without a cache, a fresh one is used for this call only.
    /// <paramref name="maxDepth"/> bounds the reference depth, and a reference cycle throws. The
    /// engine has neither check; they are library guards.
    /// </summary>
    public GeneralFormatDocument LoadGeneralFormat(string path, SarcArchive? archive = null, GeneralFormatCache? cache = null, int maxDepth = 32)
    {
        string resourcePath = path.EndsWith(".bgyml", StringComparison.Ordinal)
            ? GeneralFormatPath.StripPrefix(path)
            : GeneralFormatPath.ToResourcePath(path) ?? throw new ResourceLoadException($"'{path}' is not a general-format name (Name.type.gyml)");
        return LoadGeneralFormatCore(resourcePath, archive, maxDepth, new HashSet<string>(StringComparer.Ordinal), cache ?? new GeneralFormatCache());
    }

    private GeneralFormatDocument LoadGeneralFormatCore(string resourcePath, SarcArchive? archive, int depth, HashSet<string> visiting, GeneralFormatCache loaded)
    {
        if (loaded.TryGet(resourcePath, out var cached)) return cached;
        if (depth <= 0) throw new ResourceLoadException($"$parent chain too deep at '{resourcePath}'");
        if (!visiting.Add(resourcePath)) throw new ResourceLoadException($"$parent cycle at '{resourcePath}'");

        var res = Load(resourcePath, new LoadOptions { Archive = archive });
        var doc = new ByamlDocument(res.Data);
        string? parentValue = GeneralFormatDocument.ReadParentValue(doc);
        ParentReference? parent = parentValue != null ? GeneralFormatPath.ResolveParent(parentValue, resourcePath) : null;
        GeneralFormatDocument? parentDoc = parent is { } pr ? LoadGeneralFormatCore(pr.ResourcePath, archive, depth - 1, visiting, loaded) : null;
        var gf = new GeneralFormatDocument(resourcePath, doc, parentDoc, parentValue, parent,
                                           p => LoadGeneralFormatCore(p, archive, depth - 1, visiting, loaded));
        visiting.Remove(resourcePath);
        loaded.Add(gf);
        return gf;
    }
}
