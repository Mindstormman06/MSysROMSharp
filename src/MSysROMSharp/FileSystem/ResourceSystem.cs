using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using MSysROMSharp.Actor;
using MSysROMSharp.AI;
using MSysROMSharp.Archive;
using MSysROMSharp.Banc;
using MSysROMSharp.Byml;
using MSysROMSharp.Caves;
using MSysROMSharp.Compression;
using MSysROMSharp.Culling;
using MSysROMSharp.Ecosystem;
using MSysROMSharp.Forest;
using MSysROMSharp.Effects;
using MSysROMSharp.Events;
using MSysROMSharp.Fonts;
using MSysROMSharp.IO;
using MSysROMSharp.Layouts;
using MSysROMSharp.Links;
using MSysROMSharp.Messages;
using MSysROMSharp.Models;
using MSysROMSharp.Physics;
using MSysROMSharp.Param;
using MSysROMSharp.Resource;
using MSysROMSharp.Shaders;
using MSysROMSharp.Stats;
using MSysROMSharp.Terrain;
using MSysROMSharp.Textures;

namespace MSysROMSharp.FileSystem;

public sealed class LoadOptions
{
    /// <summary>
    /// Archive binder for the request (request +0x130), e.g. the thread's archive: the pack of the actor
    /// being made. ares::ResourceUnit::prepareResourceLoad (0x710087ec18) looks there first, for "path +
    /// codec extension" and then for the bare path, and goes to the romfs if the archive has neither.
    /// </summary>
    public SarcArchive? Archive { get; init; }
    public string? ArchiveName { get; init; }

    /// <summary>
    /// Request +0x103, which is set in a default request. When clear, ares::ResourceMgr::scheduleLoadFile
    /// (0x71007ca8d8) returns status 5 (not found) if the archive has neither name, so the romfs is not tried.
    /// </summary>
    public bool ArchiveFallback { get; init; } = true;

    /// <summary>
    /// Request +0x105. When true (the normal case), scheduleLoadFile takes the codec to try first from the
    /// type table. When false, it is None: the bare path. prepareResourceLoad may settle on the other one.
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
    /// <summary>
    /// The animation file the game loads at boot and never lets go of (engine::as::ASModule::preloadPrepare_ 0x7101162848, path from
    /// game::module::ModuleMgr::getModuleCreateArg). It is only in Bootup.pack, the default archive at that time.
    /// </summary>
    public const string DummyASPath = "AS/Dummy.root.asb";
    /// <summary>The schedules of quest steps (string 0x71037aa893).</summary>
    public const string AIScheduleArchivePath = "Pack/AIScheduleParam.pack";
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
        Types = types ?? ResourceTypeTable.CreateGameDefault();
        Factories = factories ?? ResourceFactoryTable.CreateEngineDefault();
    }

    /// <summary>
    /// Opens a romfs and does the engine's boot-time setup: register the ZsDic dictionaries, load the
    /// RSTB, then preload ResidentCommon (ResourceModule::prepare_ → CacheResidentCommon) and <see cref="DummyASPath"/>.
    /// </summary>
    public static ResourceSystem OpenRomfs(string romfsRoot, params string[] overlayRoots)
    {
        var dev = new RomfsDevice(romfsRoot);
        foreach (var o in overlayRoots) dev.AddOverlay(o);
        var sys = new ResourceSystem(dev);
        sys.LoadZsDic();
        sys.LoadResourceSizeTable();
        if (sys.Exists(ResidentCommonArchivePath)) sys.MountResidentArchive(ResidentCommonArchivePath);
        if (sys.Exists(BootupArchivePath)) sys.KeepLoaded(DummyASPath, BootupArchivePath);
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

    /// <summary>True if <see cref="Load"/> would find the file, apart from the resident cache.</summary>
    public bool Exists(string resourcePath, SarcArchive? archive = null)
    {
        var codec = Types.GetCodec(resourcePath);
        var factory = Factories.FindFactoryByPath(resourcePath);
        return Resolve(resourcePath, LoadOptions.Default, archive, null, factory, 8, ref codec, out var device, out _) == null && device.Exists(resourcePath + codec.FileExtension());
    }

    /// <summary>True if the resource is in the resident cache.</summary>
    public bool IsResident(string resourcePath) => _residentMembers.ContainsKey(resourcePath);

    /// <summary>
    /// Engine-style load of <paramref name="resourcePath"/> (the name with no compression extension,
    /// e.g. "Pack/Actor/Dm_TBox_Field_Iron.pack", "Model/Enemy_Bokoblin.Bokoblin_Red.bfres").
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
        var codec = options.UseCompression ? Types.GetCodecForExtension(ext) : CompressionCodec.None;
        var factory = options.Factory ?? Factories.FindFactoryByPath(resourcePath);
        int alignment = options.Alignment != 0 ? options.Alignment : factory.IsAresFactory ? factory.ResourceAlignment : 8;
        if (Resolve(resourcePath, options, archive, archiveName, factory, alignment, ref codec, out var device, out var size) is { } missingFrom)
            throw new ResourceNotFoundException(resourcePath, missingFrom);

        // ---- ares::ResourceUnit::loadFile reads exactly that file.
        string filePath = resourcePath + codec.FileExtension();
        string deviceName = device.Name;
        if (!device.TryRead(filePath, out var stored)) throw new ResourceNotFoundException(resourcePath, deviceName);

        ReadOnlyMemory<byte> data = stored;
        uint dictId = 0;
        bool decoded = false;
        ReadOnlyMemory<byte> meshBlock = default;

        switch (codec)
        {
            case CompressionCodec.Zstd:
            {
                data = ZstdResource.Decompress(stored.Span, Dictionaries, out var hdr, out _, options.MaxDecompressedSize, options.Alignment);
                dictId = hdr.DictionaryId;
                decoded = true;
                break;
            }
            case CompressionCodec.Szs:
                data = Yaz0.Decompress(stored.Span, out _, options.MaxDecompressedSize, options.Alignment);
                decoded = true;
                break;
            case CompressionCodec.MeshCodec:
            {
                var mc = new MeshCodecPackage(stored);
                data = mc.Data; // BFRES + decoded FMSH buffers, as ares::ParallelMcDecompressor leaves the buffer
                meshBlock = mc.MeshBlock;
                decoded = true;
                break;
            }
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
            AlignTerm = size.AlignTerm,
            ResourceSizeTableSize = size.TableSize,
            ReservedSize = size.Reserved,
            ReservedSizeFromTable = size.TableSize != 0,
        };
    }

    /// <summary>
    /// ares::ResourceUnit::prepareResourceLoad (0x710087ec18): which file a request reads, and the heap size for it.
    /// Returns null, or the name of the device where the file is missing.
    /// </summary>
    internal string? Resolve(string resourcePath, LoadOptions options, SarcArchive? archive, string? archiveName, ResourceFactoryInfo factory, int alignment,
        ref CompressionCodec codec, out IFileDevice device, out (int Reserved, int TableSize, int AlignTerm) size)
    {
        var archiveDevice = archive == null ? null : new ArchiveDevice(archive, archiveName ?? "archive");
        var tableCodec = Types.GetCodec(resourcePath);
        device = archiveDevice ?? Device;
        size = default;
        // scheduleLoadFile's check, for a request that must not leave its archive.
        if (archiveDevice != null && !options.ArchiveFallback && !archiveDevice.Exists(resourcePath + codec.FileExtension()) && !archiveDevice.Exists(resourcePath))
            return archiveDevice.Name;

        size = PrepareSize(resourcePath, codec, device, factory, alignment, options.ArchiveSizeTablePrefix);
        if (size.Reserved != 0)
        {
            // A size, usually from the RSTB, does not mean that the file is there.
            if (archiveDevice == null || archiveDevice.Exists(resourcePath + codec.FileExtension())) return null;
            if (codec != CompressionCodec.None && archiveDevice.Exists(resourcePath)) codec = CompressionCodec.None;
            else { device = Device; codec = tableCodec; }
            return null;
        }

        bool bareFirst = codec == CompressionCodec.None;
        if (archiveDevice == null && bareFirst) return device.Name;
        var order = new List<(CompressionCodec, IFileDevice)>(3);
        if (archiveDevice != null)
        {
            if (!bareFirst) order.Add((CompressionCodec.None, archiveDevice));
            else if (tableCodec != CompressionCodec.None) order.Add((tableCodec, archiveDevice));
            if (tableCodec != CompressionCodec.None) order.Add((tableCodec, Device));
        }
        order.Add((CompressionCodec.None, Device));
        foreach (var (c, d) in order)
        {
            size = PrepareSize(resourcePath, c, d, factory, alignment, d == archiveDevice ? options.ArchiveSizeTablePrefix : null);
            if (size.Reserved == 0) continue;
            codec = c;
            device = d;
            return null;
        }
        return archiveDevice?.Name ?? Device.Name;
    }

    /// <summary>ares::System::prepareSize (0x710087f938). Reserved is 0 when the game takes the file as missing.</summary>
    private (int Reserved, int TableSize, int AlignTerm) PrepareSize(string resourcePath, CompressionCodec codec, IFileDevice device, ResourceFactoryInfo factory, int alignment, string? tablePrefix)
    {
        string filePath = resourcePath + codec.FileExtension();
        int alignTerm = ResourceSizeTable.AlignTerm(alignment, codec != CompressionCodec.None);
        int rstb = FindResourceSize(string.IsNullOrEmpty(tablePrefix) ? resourcePath : tablePrefix + resourcePath);
        if (rstb != 0)
        {
            // Only for "byml"/"sarc" names does the file have to be there.
            bool check = filePath.EndsWith("byml", StringComparison.Ordinal) || filePath.EndsWith("sarc", StringComparison.Ordinal);
            return (check && !device.Exists(filePath) ? 0 : ResourceSizeTable.AllocationSizeFromEntry(rstb, alignTerm), rstb, alignTerm);
        }
        if (!device.TryRead(filePath, out var stored)) return (0, 0, alignTerm);
        int size = DecompressedSize(codec, stored);
        return (ResourceFactoryTable.CalculateFallbackSize(factory, alignTerm, size != 0 ? size : stored.Length), 0, alignTerm);
    }

    /// <summary>ares::System::readDecompressedSize (0x71008803a0): rounded up to 0x20, or 0 if the file does not tell.</summary>
    private static int DecompressedSize(CompressionCodec codec, ReadOnlyMemory<byte> stored)
    {
        int size;
        switch (codec)
        {
            case CompressionCodec.Zstd: size = ZstdResource.ReadSizeHint(stored.Span); if (size == -1) return 0; break;
            case CompressionCodec.Szs: size = Yaz0.GetDecompressedSize(stored.Span); break;
            case CompressionCodec.MeshCodec: size = MeshCodecPackage.GetDecompressedSize(stored.Span); if (size == -1) return 0; break;
            default: return 0;
        }
        return (size + 0x1F) & ~0x1F;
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

    /// <summary>One file of an archive that stays loaded because something in the game holds on to it.</summary>
    private void KeepLoaded(string resourcePath, string archivePath)
    {
        var a = OpenArchive(archivePath);
        if (a.Entries.Any(e => e.Name == resourcePath)) _residentMembers.TryAdd(resourcePath, (archivePath, a));
    }

    /// <summary>
    /// Opt-in: emulate ModuleSystem::initializeModules, which sets Bootup.pack as the default archive
    /// binder while modules initialize. Call <see cref="EndModuleInit"/> to clear it, as the engine does.
    /// </summary>
    public void BeginModuleInit() => DefaultArchive = (BootupArchivePath, OpenArchive(BootupArchivePath));
    public void EndModuleInit() => DefaultArchive = null;

    /// <summary>
    /// pp::AddressTable::lookupAddress (0x7101032a24): the file of this version for a path without one, e.g. "Pack/AI.Global.Product.pack".
    /// From "System/AddressTable/Product.(version).Nin_NX_NVN.atbl.byml" (engine::system::FormatAddressTablePath 0x7100e7b700).
    /// A path that is not in the table stays as it is.
    /// </summary>
    public string LookupAddress(string path) => Renamed(LazyInitializer.EnsureInitialized(ref _addressTable, () => Table($"System/AddressTable/Product.{ProductVersion}.Nin_NX_NVN.atbl.byml")), path) is { Length: > 0 } file ? file : path;
    private ByamlDocument?[]? _addressTable;

    private ByamlDocument?[] Table(string path) => [Exists(path) ? LoadByml(path) : null];
    private static string? Renamed(ByamlDocument?[] tables, string path)
    {
        foreach (var t in tables) if (t != null && t.Root.TryGetStringByKey(path, out var file)) return file;
        return null;
    }

    /// <summary>
    /// engine::ai::AIModule::getFileEntryPath (0x71007a5358): the file that the FileEntry tables of AI, Logic and Sequence have
    /// for a path of the AI system. The first table with the path counts. All are empty in 1.2.1.
    /// </summary>
    public string GetAIFilePath(string path) => RuntimePath.Cut(Renamed(LazyInitializer.EnsureInitialized(ref _aiFileEntries, () =>
        [.. new[] { "AI", "Logic", "Sequence" }.SelectMany(d => Table(LookupAddress($"{d}/FileEntry/FileEntry.Product.byml")))]), path) ?? path, 127);
    private ByamlDocument?[]? _aiFileEntries;

    /// <summary>
    /// Loads a map file by its path in the romfs, "Banc/….bcett.byml" (<see cref="BancPath.ToResource"/> makes it from the source path). See <see cref="BancFile"/>.
    /// <paramref name="cache"/>: parameter documents that are loaded already.
    /// </summary>
    public BancFile LoadBanc(string path, Matrix34? transform = null, GeneralFormatCache? cache = null) => ReadBanc(LoadByml(path), transform, cache);

    /// <summary>The same for a map that is not in the romfs.</summary>
    public BancFile ReadBanc(ByamlDocument map, Matrix34? transform = null, GeneralFormatCache? cache = null)
    {
        cache ??= new GeneralFormatCache(ChallengeDocuments);
        return new BancFile(map, ActorInfos, name => ActorInfoWithoutRow(name, cache), p => TryLoadDocument(p, null, cache), transform);
    }

    /// <summary>
    /// Loads the GameBancParam of a scene, "Banc/GameBancParam/MainField.game__banc__GameBancParam.bgyml" (or its source path "Work/….gyml"), and what
    /// it needs to say which map files the scene has. See <see cref="BancScene"/>.
    /// </summary>
    public BancScene LoadBancScene(string path, GeneralFormatCache? cache = null)
    {
        cache ??= new GeneralFormatCache(ChallengeDocuments); SarcArchive? lists = null;
        // the lists are in a pack, which the game holds while it reads them
        return new BancScene(LoadGeneralFormat(path, null, cache), p =>
        {
            if (p.Contains("OutputPlacemarkParamList") && lists == null && Exists("Pack/OutputPlacemarkParamList.pack")) lists = OpenArchive("Pack/OutputPlacemarkParamList.pack");
            return TryLoadDocument(p, lists, cache);
        });
    }

    /// <summary>ActorInfo::loadActorParam (0x7100abf20c): an actor that is not in the tables, by its pack. Null if it has none.</summary>
    private ActorInfo? ActorInfoWithoutRow(string name, GeneralFormatCache cache)
    {
        string pack = $"Pack/Actor/{RuntimePath.Cut(name, 63)}.pack";
        return Exists(pack) ? new ActorLoader(this, cache).Load(RuntimePath.Cut(name, 63)).Info : null;
    }

    private GeneralFormatDocument? TryLoadDocument(string path, SarcArchive? archive, GeneralFormatCache cache)
    {
        if (GeneralFormatPath.ToResourcePath(path) is not { } file || ParamSchema.Default.Find(GeneralFormatPath.GetTypeName(file)!) == null) return null;
        try { return LoadGeneralFormatResource(file, archive, cache); }
        catch (ResourceNotFoundException e) when (e.ResourcePath == file) { return null; }
    }

    /// <summary>The tables about actors (RSDB).</summary>
    public ActorInfoTable ActorInfos => LazyInitializer.EnsureInitialized(ref _actorInfos, ref _actorInfosLock, () => new ActorInfoTable(this));
    private ActorInfoTable? _actorInfos;
    private object? _actorInfosLock;

    /// <summary>
    /// The AI files that engine::ai::AIGlobalResource::initialize (0x710129b358) loads at boot, by path: every member of
    /// "Pack/AI.Global.Product.pack". They are used before any other file. With a path twice, the later one counts.
    /// </summary>
    public IReadOnlyDictionary<string, AIFile> GlobalAI => LazyInitializer.EnsureInitialized(ref _globalAI, ref _globalAILock, () =>
    {
        var all = new Dictionary<string, AIFile>(); string path = LookupAddress("Pack/AI.Global.Product.pack");
        if (Exists(path)) { var pack = OpenArchive(path); foreach (var e in pack.Entries) if (pack.TryGetFile(e.Index, out var file)) all[RuntimePath.Cut(e.Name ?? "", 128)] = new AIFile(file); }
        return all;
    });
    private Dictionary<string, AIFile>? _globalAI;
    private object? _globalAILock;

    /// <summary>
    /// A model file (.bfres), with the names that model files share (<see cref="ModelFile.ExternalStringPath"/>, which the game loads at boot).
    /// It does not load the further files the game takes along: <see cref="ModelFile.AnimationEventPath"/> and <see cref="ModelFile.AttachedAnimationPath"/>.
    /// </summary>
    public ModelFile LoadModel(string path, LoadOptions? options = null)
    {
        var data = Load(path, options).Data;
        return new ModelFile(data, ModelFile.NeedsExternalStrings(data.Span) ? LazyInitializer.EnsureInitialized(ref _externalStrings, () => Load(ModelFile.ExternalStringPath)).Data : default);
    }
    private LoadedResource? _externalStrings;

    /// <summary>
    /// The texture with a name, as models and effects ask for it (game::gfx::TexToGoMgr::loadTexture, 0x7100865d84): TexToGo/NAME.txtg, or TexToGo/NAME.bntx if
    /// there is none. For a .txtg that can't be used the game asks for Tex/NAME.bntx, a folder it does not have. Null: the game goes without.
    /// </summary>
    /// <remarks>The textures for a material's ground come with a table, a parameter file: System/GameGraphics/TextureUserData/NAME.game__gfx__TextureUserData.bgyml.</remarks>
    public Texture? LoadTexture(string name)
    {
        string path;
        if (Exists($"TexToGo/{name}.txtg"))
        {
            var data = Load($"TexToGo/{name}.txtg").Data;
            try { return TextureFile.Read(name, data); }
            catch (UnusableTextureException) { path = $"Tex/{name}.bntx"; }
        }
        else path = $"TexToGo/{name}.bntx";
        return Exists(path) && LoadTextures(path).Textures is [var first, ..] ? first : null;
    }
    /// <summary>The textures of a .bntx file: pictures of menus (UI/Tex, UI/Map), some of TexToGo, and timg/__Combined.bntx in the layout archives.</summary>
    public TextureArchive LoadTextures(string path, LoadOptions? options = null) => new(Load(path, options).Data);

    /// <summary>The ground of a place (.tscb): TerrainArc/MainField.tscb.</summary>
    public TerrainScene LoadTerrainScene(string path, LoadOptions? options = null) => new(path, Load(path, options).Data);
    /// <summary>
    /// An image of an area of the ground, with those that share its file (tera::ImageResourceMgr::loadResource, 0x7100c235a4): the game keeps them all. Empty if
    /// the area does not have the image, there are no files of the kind (<see cref="TerrainImageInfo.HasFiles"/>), or this one is missing; the game then fills
    /// the image with <see cref="TerrainImageInfo.ClearColor"/>.
    /// </summary>
    public IReadOnlyList<TerrainImage> LoadTerrainImages(TerrainScene scene, TerrainArea area, TerrainImageInfo info)
    {
        // the game's reader for these gives the file as it is; the terrain library unpacks it, without a dictionary
        if (TerrainImage.GetPath(scene, area, info) is not { } path || !Device.Exists(path)) return [];
        return TerrainImage.Read(area, info, Device.TryRead(path, out var file) ? file : throw new ResourceLoadException($"'{path}' can't be read"));
    }

    /// <summary>A cave (.crbin): Cave/cave017/Cave_Akkala_0010/C.crbin. <see cref="RuntimePath.Cave"/> has the path for that of an actor.</summary>
    public CaveFile LoadCave(string path, LoadOptions? options = null) => new(path, Load(path, options).Data);
    /// <summary>A page of <see cref="CaveFile.Chunks"/>.</summary>
    public CavePage LoadCaveChunk(CaveFile cave, CavePageInfo page) => LoadCavePage(cave, CavePage.GetChunkPath(cave, page));
    /// <summary>A page of <see cref="CaveFile.Quads"/>.</summary>
    public CavePage LoadCaveQuad(CaveFile cave, CavePageInfo page) => LoadCavePage(cave, CavePage.GetQuadPath(cave, page));
    // tera's reader of files gives them as they are
    private CavePage LoadCavePage(CaveFile cave, string path) =>
        CavePage.Read(cave.Packing, Device.TryRead(path, out var file) ? file.Span : throw new ResourceNotFoundException(path, Device.Name));
    /// <summary>The boxes that the inside of a cave is in: CaveBounding/MainField/006c1a8b9d0c2f11.vsts, named after the hash of the cave's actor.</summary>
    public CaveBounding LoadCaveBounding(string path, LoadOptions? options = null) => new(Load(path, options).Data);

    /// <summary>Where grass can grow in a scene: "MainField". <paramref name="worldSize"/>: how large the world is that cells are counted in.</summary>
    public GrassStatsScene LoadGrassStats(string name, float worldSize = 10000) =>
        new(name, GrassStatsScene.HasContext(name) ? Load(GrassStatsScene.GetContextPath(name)).Data : null, worldSize);
    /// <summary>A part of it; null if there is none there.</summary>
    public GrassStatsUnit? LoadGrassStatsUnit(GrassStatsScene scene, int x, int z) => scene.IsInGrid(x, z) && Exists(scene.GetUnitPath(x, z)) ? new(Load(scene.GetUnitPath(x, z)).Data) : null;

    /// <summary>What is known of the space of a scene, from the name of its folder (<see cref="VolumeStatsWorld.GetName"/>). The surface is <see cref="VolumeStatsWorld.MainField"/>.</summary>
    public VolumeStatsWorld LoadVolumeStats(string name) => new(name, Load(VolumeStatsWorld.GetContextPath(name)).Data);
    /// <summary>A part of it; null if there is none there. <paramref name="partials"/>: the changes to the surface that have happened, from <see cref="LoadVolumeStatsPartials"/>.</summary>
    public VolumeStatsUnit? LoadVolumeStatsUnit(VolumeStatsWorld world, int x, int z, IReadOnlyList<VolumeStatsPartial?>? partials = null) =>
        world.IsInGrid(x, 0, z) && world.GetUnitPath(x, z, partials) is var path && Exists(path) ? new(world, x, z, Load(path).Data) : null;
    /// <summary>The changes to the surface that there can be, by the story.</summary>
    public IReadOnlyList<VolumeStatsPartial> LoadVolumeStatsPartials(GeneralFormatCache? cache = null) =>
        [.. ((LoadGeneralFormat("VolumeStats/WorldParam/MainField.game__vstats__WorldParam.bgyml", null, cache ?? new(ChallengeDocuments)).Root.GetComposite("PartialList") as ParamList)?.Elements ?? []).Select(p =>
            new VolumeStatsPartial(p.Read("GameData").Value as string ?? "", p.Read("IsDefaultOnly").Value is true, Int(p.Read("AreaMin")), Int(p.Read("AreaMax"))))];
    private static Int3 Int(ByamlNode n) => new(Convert.ToInt32(n["X"]?.Value), Convert.ToInt32(n["Y"]?.Value), Convert.ToInt32(n["Z"]?.Value));

    /// <summary>The properties that effects and sounds go by.</summary>
    public LinkPropertyTables LinkProperties => LazyInitializer.EnsureInitialized(ref _linkProperties, ref _linkPropertiesLock, () => new LinkPropertyTables(Rsdb("RSDB/XLinkPropertyTable.Product.rstbl.byml"), Rsdb("RSDB/XLinkPropertyTableList.Product.rstbl.byml")));
    private LinkPropertyTables? _linkProperties;
    private object? _linkPropertiesLock;
    /// <summary>The vibrations of the controllers, and the names that the game uses for them.</summary>
    public Rumble.RumbleLibrary Rumble => LazyInitializer.EnsureInitialized(ref _rumble, ref _rumbleLock, () => new Rumble.RumbleLibrary(new SarcArchive(Load(MSysROMSharp.Rumble.VibrationFile.ArchivePath).Data), LoadByml(LookupAddress("RSDB/RumbleCall.Product.rstbl.byml"))));
    private Rumble.RumbleLibrary? _rumble; private object? _rumbleLock;

    /// <summary>The groups that all sounds are sorted into, for the sound settings that the game uses.</summary>
    public Audio.SoundGroupFile SoundGroups => LazyInitializer.EnsureInitialized(ref _soundGroups, ref _soundGroupsLock, () => new Audio.SoundGroupFile(Load(Audio.SoundGroupFile.PathOf(SoundConfig)).Data));
    private Audio.SoundGroupFile? _soundGroups; private object? _soundGroupsLock;

    /// <summary>How the sounds change with the distance, for the sound settings that the game uses.</summary>
    public Audio.AttenuationFile Attenuations => LazyInitializer.EnsureInitialized(ref _attenuations, ref _attenuationsLock, () => new Audio.AttenuationFile(Load(Audio.AttenuationFile.PathOf(SoundConfig)).Data));
    private Audio.AttenuationFile? _attenuations; private object? _attenuationsLock;
    private const string SoundConfig = "Product.110";       // the name of the game's alto__AltoConfig

    /// <summary>
    /// The settings of a filter over the picture of a menu (.baglmf; eui::InitializeMultiFilter 0x71007016c0), or null if there is none. The name is in the pane's extra data "MultiFilterFile".
    /// </summary>
    public AglParameterArchive? LoadMenuFilter(string name) =>
        LazyInitializer.EnsureInitialized(ref _menuFilters, ref _menuFiltersLock, () => new SarcArchive(OpenArchive("Pack/UIMultiFilter.pack").GetFile("UI/MultiFilter.sarc"))).TryGetFile(name + ".baglmf", out var d) ? new(d) : null;
    private SarcArchive? _menuFilters; private object? _menuFiltersLock;

    private ByamlIter Rsdb(string path) => LoadByml(LookupAddress(path)).Root;

    /// <summary>The links of all effects (EffectModule::prepare_ 0x7100df2cbc).</summary>
    public LinkFile LoadEffectLinks(LoadOptions? options = null) => new(Load(LookupAddress("ELink2/elink2.Product.belnk"), options).Data, LinkKind.Effect, LinkProperties.Global);
    /// <summary>The links of all sounds (SoundModule::preloadPrepare_ 0x71024b4ba8).</summary>
    public LinkFile LoadSoundLinks(LoadOptions? options = null) => new(Load(LookupAddress("SLink2/slink2.Product.bslnk"), options).Data, LinkKind.Sound, LinkProperties.Global);

    /// <summary>The settings of all events, and the names of their files.</summary>
    public EventTable Events => LazyInitializer.EnsureInitialized(ref _events, ref _eventsLock, () => new EventTable(this));
    private EventTable? _events;
    private object? _eventsLock;

    /// <summary>Loads a ".bfevfl" by its path. <see cref="EventTable.GetFilePath"/> makes it from the name of a flowchart or a timeline.</summary>
    public EventFlowFile LoadEventFlow(string path, LoadOptions? options = null) => new(Load(path, options).Data);

    /// <summary>
    /// The flowcharts of an event of the type <see cref="EventFileType.Flowchart"/>. The game plays no event of which a file is missing; this throws a <see cref="ResourceNotFoundException"/> then.
    /// </summary>
    public FlowchartSet LoadEventFlowcharts(EventSetting setting) => new([.. setting.FlowchartNames.Select(n => LoadEventFlow(Events.GetFilePath(n)).Flowchart ?? throw new ResourceLoadException($"'{n}' has no flowchart"))]);

    /// <summary>The timelines of an event of the type <see cref="EventFileType.Timeline"/>: its own, then those that go along with it. For a missing file see <see cref="LoadEventFlowcharts"/>.</summary>
    public IReadOnlyList<Timeline> LoadEventTimelines(EventSetting setting) => [.. setting.TimelineNames.Select(n => LoadEventFlow(Events.GetFilePath(n)).Timeline ?? throw new ResourceLoadException($"'{n}' has no timeline"))];

    /// <summary>Where the baked light of a scene or a model is: <see cref="Models.BakeFile.GetScenePath(string)"/>, <see cref="Models.BakeFile.GetModelPath"/>.</summary>
    public Models.BakeFile LoadBake(string path, LoadOptions? options = null) => new(new SarcArchive(Load(path, options).Data));

    /// <summary>
    /// The light of the scenes, usually "Env/GameScene.Nin_NX_NVN.genvb" (engine::graphics::GraphicsModule::loadModelSceneBinary 0x7100e0813c).
    /// <paramref name="config"/> is the configuration of the scene: "Main" for the world, "UI" for the menus.
    /// </summary>
    public Scenes.SceneEnvironmentFile LoadSceneEnvironment(string path, string config = "Main", LoadOptions? options = null) =>
        new(new SarcArchive(Load(path, options).Data), LoadSceneConfig(config).Parameter("cube_map_max_tex_num") is { } n ? System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(n.Data.Span) : 0, config == "Main");

    /// <summary>The configuration of a scene, "Main" or "UI", from the package of the application (gsys::ModelSceneConfigList::setup 0x7100e08cdc). An unknown name gives the first one, as in the game.</summary>
    public Param.AglParameterObject LoadSceneConfig(string name)
    {
        var root = new Param.AglParameterArchive(new SarcArchive(Load("Shader/ApplicationPackage.Nin_NX_NVN.release.sarc").Data).GetFile("gsys.bgmsconf")).Root;
        var names = root.Object("name_array")?.Parameters.Select(p => p.Text).ToList() ?? []; string found = names.Contains(name) ? name : names.FirstOrDefault() ?? "";
        return root.Object(found) ?? throw new ResourceLoadException($"There is no configuration of a scene '{found}'");
    }

    /// <summary>The heights of a square kilometre for the map screen: <see cref="MapHeightFile.GetPath"/>.</summary>
    public MapHeightFile LoadMapHeights(string path, LoadOptions? options = null) => new(Load(path, options).Data);
    /// <summary>What is loaded ahead of time, Preload/NAME.bstar.</summary>
    public PreloadList LoadPreloadList(string path, LoadOptions? options = null) => new(Load(path, options).Data);
    /// <summary>How the pieces of something hold together, Game/DestructiblePiece/NAME.dpi.</summary>
    public DestructiblePieceFile LoadDestructiblePieces(string path, LoadOptions? options = null) => new(Load(path, options).Data);
    /// <summary>A blueprint for Autobuild, Game/BluePrint/CombinedActorInfo/NAME.cai.</summary>
    public CombinedActorInfo LoadCombinedActorInfo(string path, LoadOptions? options = null) => new(Load(path, options).Data);

    /// <summary>The kinds of trees of a map.</summary>
    public TreeInfoFile LoadTreeInfo(ForestMap map) => new(Load(ForestFile.GetPath(map, "TreeInfo")).Data);
    /// <summary>Where the trees are: one of <see cref="ForestFile.GetPlacementNames"/>.</summary>
    public TreePlacementFile LoadTrees(ForestMap map, string name) => new(Load(ForestFile.GetPath(map, name)).Data);
    /// <summary>How they look from far away: one of <see cref="ForestFile.GetModelNames"/>.</summary>
    public TreeModelFile LoadTreeModels(ForestMap map, string name) => new(Load(ForestFile.GetPath(map, name)).Data);

    /// <summary>Which area each place is in.</summary>
    public FieldMapAreaFile LoadFieldMapAreas(FieldMapAreaLayer layer) => new(Load(FieldMapAreaFile.GetPath(layer)).Data);
    /// <summary>From which height on one is up in the sky. It is in the boot pack.</summary>
    public AreaHeightFile LoadAreaHeights() => new(Load(AreaHeightFile.Path, new() { Archive = OpenArchive(BootupArchivePath) }).Data);

    /// <summary>Which visibility file is for which place. It is in the boot pack.</summary>
    public CullAreas LoadCullAreas() => new(LoadGeneralFormat(CullAreas.ParameterPath, OpenArchive(BootupArchivePath)).MergedWithDefaults);
    /// <summary>What can be seen in an area. Null if there is no file: then nothing is known, and the game shows everything.</summary>
    public CullFile? LoadCull(CullArea area) => Exists(area.Path) ? new(Load(area.Path).Data, area.LayerCount) : null;

    /// <summary>Loads a ".cutinfo" (<see cref="EventSetting.CutInfoPath"/>).</summary>
    public CutInfoFile LoadCutInfo(string path, LoadOptions? options = null) => new(Load(path, options).Data);

    /// <summary>A collision mesh (.bphsh).</summary>
    public ShapeFile LoadShape(string path, LoadOptions? options = null) => new(Load(path, options).Data);
    /// <summary>Where characters can walk (.bphnm).</summary>
    public NavMeshFile LoadNavMesh(string path, LoadOptions? options = null) => new(Load(path, options).Data);
    /// <summary>The baked ground of a part of a map (.bphsc).</summary>
    public StaticCompoundFile LoadStaticCompound(string path, LoadOptions? options = null) => new(Load(path, options).Data);
    /// <summary>Clothes, hair and the like (.bphcl).</summary>
    public ClothFile LoadCloth(string path, LoadOptions? options = null) => new(Load(path, options).Data);
    /// <summary>The bones of a model that follow others (.bphhb).</summary>
    public HelperBoneFile LoadHelperBones(string path, LoadOptions? options = null) => new(Load(path, options).Data);

    /// <summary>
    /// The documents that game::challenge::ChallengeModule::loadChallenges (0x71007d6b74) loads at boot and holds: the schedule of
    /// every participant of every quest step, from their own pack, and the documents those refer to. Some characters
    /// have a schedule that is in no other place.
    /// </summary>
    public GeneralFormatCache ChallengeDocuments => LazyInitializer.EnsureInitialized(ref _challengeDocuments, ref _challengeLock, LoadChallengeDocuments);
    private GeneralFormatCache? _challengeDocuments;
    private object? _challengeLock;

    private GeneralFormatCache LoadChallengeDocuments()
    {
        var docs = new GeneralFormatCache();
        string table = LookupAddress("RSDB/Challenge.Product.rstbl.byml");
        if (!Exists(table) || !Exists(AIScheduleArchivePath)) return docs;
        var pack = OpenArchive(AIScheduleArchivePath);
        foreach (var row in LoadByml(table).Root.Elements())
        {
            // FUN_71007d9290, FUN_71007da0c0, FUN_71007dadb8
            if (row.TryGetStringByKey("__RowId", out var id) && RuntimePath.BaseName(id) == "ChallengeBase" || !row.TryGetIterByKey("Steps", out var steps)) continue;
            foreach (var step in steps.Elements())
                if (step.TryGetIterByKey("Participants", out var participants))
                    foreach (var p in participants.Elements())
                    {
                        if (!p.TryGetStringByKey("Schedule", out var schedule)) continue;
                        string name = RuntimePath.BaseName(schedule);
                        if (name.Length is 0 or > 0x78) continue;
                        try { LoadGeneralFormat($"Component/AIScheduleParam/{name}.game__component__AIScheduleParam.bgyml", pack, docs); }
                        catch (ResourceNotFoundException) { }
                    }
        }
        return docs;
    }

    /// <summary>
    /// The texts of a language, as the game starts with them (engine::ui::UIModule::preloadPrepare_ 0x71024bc5d8): "Mals/USen.Product.sarc", which the address table
    /// gives the version. Fonts: <see cref="LoadFonts"/>. More archives go into the <see cref="MessageLibrary"/> with <see cref="MessageLibrary.Load"/>.
    /// </summary>
    public MessageLibrary LoadMessages(RegionLanguage language)
    {
        string path = $"Mals/{language}.Product.sarc", versioned = LookupAddress(path);
        var all = new MessageLibrary(); all.Load(OpenArchive(versioned != path ? versioned : $"Mals/{language}.Product.{RegionLanguages.Version}.sarc")); return all;
    }

    /// <summary>The fonts of a language.</summary>
    public FontArchive LoadFonts(RegionLanguage language) => new(OpenArchive(language.GetFontPath()));

    /// <summary>
    /// The menus of an archive by its short name: "Common", "Title" or "Boot" (eui::ArcResourceMgr::loadArchive 0x71011e03a8). The game asks for "UI/LayoutArchive/Common.Product.Nin_NX_NVN.blarc",
    /// which the address table gives the version. What to do with them: <see cref="Layouts.LayoutBuilder"/>.
    /// </summary>
    public LayoutArchive LoadLayoutArchive(string name) => new(OpenArchive(LookupAddress($"UI/LayoutArchive/{name}.Product.Nin_NX_NVN.blarc")));

    /// <summary>The list of the effect files, and those of them that the game always has.</summary>
    public EffectFileList EffectFiles => LazyInitializer.EnsureInitialized(ref _effectFiles, () => new(LoadByml(LookupAddress("Effect/EffectFileInfo.Product.Nin_NX_NVN.byml"))));
    private EffectFileList? _effectFiles;
    /// <summary>The effects with a name of the list, "BombFruit" (shaft::effect::EsetbResource::initialize 0x7100eab678).</summary>
    public EffectFile LoadEffects(string name) => LoadEffectFile(EffectFiles.GetPath(name) ?? throw new ResourceNotFoundException(name, "Effect/EffectFileInfo"));
    /// <summary>An effect file by its path, Effect/NAME.Nin_NX_NVN.esetb.byml.</summary>
    public EffectFile LoadEffectFile(string path, LoadOptions? options = null) => new(LoadByml(path, options));
    /// <summary>The ways of an actor's weapons, Effect/Blur/NAME.wbr (game::component::EffectBlur::initialize 0x71015cb814: the path is in the parameters of the actor).</summary>
    public SwordBlurFile LoadSwordBlur(string path, LoadOptions? options = null) => new(Load(path, options).Data);
    /// <summary>The file whose shaders others use, the last one of <see cref="EffectFileList.ResidentFileNames"/>.</summary>
    public EffectFile ResidentEffects => LazyInitializer.EnsureInitialized(ref _residentEffects, () => LoadEffectFile(EffectFileList.GetFilePath(EffectFiles.ResidentFileNames[^1])));
    private EffectFile? _residentEffects;

    /// <summary>
    /// The shaders that materials name by <see cref="Material.ShaderArchive"/>: "material" is "Shader/material.Product.product.Nin_NX_NVN.bfsha", which the address table gives the version
    /// (engine::graphics::GraphicsModule::loadShaders 0x710110c094).
    /// </summary>
    public ShaderArchive LoadShaders(string name, LoadOptions? options = null) => new(Load(LookupAddress($"Shader/{name}.Product.product.Nin_NX_NVN.bfsha"), options).Data);
    /// <summary>The game's shaders for everything that is not a model, and settings that go with them.</summary>
    public ApplicationPackage LoadApplicationPackage() => new(OpenArchive(ApplicationPackage.FilePath));
    /// <summary>Shaders of the engine, by their archive (<see cref="AglShaderArchive.EnginePath"/> and the like) and file name ("agl_common.sharcb").</summary>
    public AglShaderArchive LoadEngineShaders(string archivePath, string fileName) => new(OpenArchive(archivePath).GetFile(fileName));

    /// <summary>The languages that this copy of the game allows ("System/RegionLangMask.txt"), and which of them it uses on a console.</summary>
    public RegionLanguageMask RegionLanguages => LazyInitializer.EnsureInitialized(ref _regionLanguages, () => Device.TryRead("System/RegionLangMask.txt", out var file) ? new(file.Span) : new());
    private RegionLanguageMask? _regionLanguages;

    /// <summary>Loads and parses a BYML (".byml", ".bgyml", "*.bcett.byml", ...).</summary>
    public ByamlDocument LoadByml(string resourcePath, LoadOptions? options = null) => new(Load(resourcePath, options).Data);

    /// <summary>
    /// Loads a general-format document and resolves every <c>$parent</c> in it (root, nested structs,
    /// array elements) as pp::GeneralFormatMgr::loadDocumentImpl_ / pp::TypedParam::resolveParent do.
    /// Accepts a resource path ("Foo/Bar.game__x__Y.bgyml") or a Work path
    /// ("Work/Foo/Bar.game__x__Y.gyml"). Each referenced document is looked up
    /// first in <paramref name="cache"/> (pp::GeneralFormatMgr's document map; see
    /// <see cref="GeneralFormatCache"/>), then the resident cache, then <paramref name="archive"/> if
    /// given (like a thread-local archive), then the romfs. Every document loaded is
    /// added to the cache. Without a cache, a fresh one is used for this call only.
    /// A parent that does not exist is left out, with a note in <see cref="GeneralFormatDocument.Warnings"/>.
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

    /// <summary>The same for a path that <see cref="GeneralFormatPath.ToResourcePath"/> has made already. "Work/" in front is a folder here.</summary>
    internal GeneralFormatDocument LoadGeneralFormatResource(string resourcePath, SarcArchive? archive, GeneralFormatCache cache) =>
        LoadGeneralFormatCore(resourcePath, archive, 32, new HashSet<string>(StringComparer.Ordinal), cache);

    private GeneralFormatDocument LoadGeneralFormatCore(string resourcePath, SarcArchive? archive, int depth, HashSet<string> visiting, GeneralFormatCache loaded)
    {
        if (loaded.TryGet(resourcePath, out var cached)) return cached;
        if (depth <= 0) throw new ResourceLoadException($"$parent chain too deep at '{resourcePath}'");
        if (!visiting.Add(resourcePath)) throw new ResourceLoadException($"$parent cycle at '{resourcePath}'");

        var res = Load(resourcePath, new LoadOptions { Archive = archive });
        var doc = new ByamlDocument(res.Data);
        var gf = new GeneralFormatDocument(resourcePath, doc, p =>
        {
            try { return LoadGeneralFormatCore(p, archive, depth - 1, visiting, loaded); }
            catch (ResourceNotFoundException e) when (e.ResourcePath == p) { visiting.Remove(p); return null; }
        });
        visiting.Remove(resourcePath);
        loaded.Add(gf);
        return gf;
    }
}
