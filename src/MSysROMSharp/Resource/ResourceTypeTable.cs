namespace MSysROMSharp.Resource;

/// <summary>
/// The ares resource type table: which extensions the Module System knows about and which codec
/// each one is stored with on disk.
///
/// Source (TotK 1.2.1 main): <c>engine::resource::AresApplicationImpl::initialize_</c> (0x7100ee38d4)
/// installs arrays of its own if the game passes none:
/// <list type="bullet">
///   <item><c>sExtensionArrayMain</c> @0x710460a248, 32 entries (codec None)</item>
///   <item><c>sExtensionArraySzs</c> @0x710460a348, 1 entry (codec Szs)</item>
///   <item><c>sExtensionArrayZstd</c> @0x710460a350, 27 entries (codec Zstd)</item>
///   <item><c>sExtensionArrayMc</c> @0x710460a428, 1 entry (codec MeshCodec)</item>
/// </list>
/// TotK passes some (<c>game::module::ModuleMgr::getModuleCreateArg</c>, 0x71012b80d0, handed on by
/// <c>engine::resource::ResourceModule::prepare_</c>, 0x7101125b6c): 38 at 0x7104385008, "dummy", 37 at 0x7104385140
/// and "bfres". They have what the engine's have, and the game's own types, such as "vsts" and "bcul".
/// <c>ares::ResourceTypeMgr::initialize</c> (0x710112ab38) copies the Main list into the sorted type
/// list (getTypeIndex) and builds the codec groups from the Szs/Zstd/Mc lists (codec 1/2/3) plus the
/// application's user list (IApplicationImpl::getExtensionArrayUser, empty .bss in TotK). With no
/// user entries there is one group, "", which becomes the global table, so
/// <c>ResourceTypeMgr::lookupExtension(archiveExt, ext)</c> (0x71007cbbf0) gives the same codec
/// inside any archive. An extension with no codec entry (every Main-only one, and anything
/// unregistered) loads with codec None. ares::ResourceMgr::scheduleLoadFile asks for the codec only
/// when the request's "use compression" flag (+0x105) is set.
/// </summary>
public sealed class ResourceTypeTable
{
    public static readonly IReadOnlyList<string> EngineMain = new[]
    {
        "ainb", "asb", "baev", "bars", "bas", "baslist", "bfarc", "bfevfl", "bfres", "bfsha",
        "bgyml", "bkres", "blarc", "bmodelsh", "bnsh", "bntx", "bphcl", "bphcs", "bphhb", "bphnm",
        "bphsc", "bphsh", "byml", "genvb", "hght", "lua", "mate", "norm", "pack", "rsizetable",
        "sarc", "txtg",
    };

    public static readonly IReadOnlyList<string> EngineSzs = new[] { "dummy" };

    public static readonly IReadOnlyList<string> EngineZstd = new[]
    {
        "camera.bfres", "anim.bfres", "asb", "baev", "baatarc", "bagst", "bars", "belnk", "bfarc",
        "bfevfl", "bfsha", "bkres", "blarc", "bntx", "bphcs", "bphnm", "bphsc", "bphsh", "bslnk",
        "byml", "genvb", "pack", "ptcl", "esetb", "esetbtbl", "rsizetable", "sarc",
    };

    public static readonly IReadOnlyList<string> EngineMc = new[] { "bfres" };

    /// <summary>What TotK passes in place of <see cref="EngineMain"/>.</summary>
    public static readonly IReadOnlyList<string> GameMain = new[]
    {
        "beco", "crbin", "vsts", "wbr", "dpi", "bstar", "ainb", "asb", "baev", "bars",
        "bas", "baslist", "bfarc", "bfevfl", "bfres", "bfsha", "bgyml", "bkres", "blarc", "bmodelsh",
        "bnsh", "bntx", "bphcl", "bphcs", "bphhb", "bphnm", "bphsc", "bphsh", "byml", "genvb",
        "hght", "lua", "mate", "norm", "pack", "rsizetable", "sarc", "txtg",
    };

    /// <summary>What TotK passes in place of <see cref="EngineZstd"/>.</summary>
    public static readonly IReadOnlyList<string> GameZstd = new[]
    {
        "bcul", "beco", "bhtmp", "blwp", "jpg", "vsts", "wbr", "dpi", "bstar", "cutinfo",
        "camera.bfres", "anim.bfres", "asb", "baev", "baatarc", "bagst", "bars", "belnk", "bfarc", "bfevfl",
        "bfsha", "bkres", "blarc", "bntx", "bphcs", "bphnm", "bphsc", "bphsh", "bslnk", "byml",
        "genvb", "pack", "ptcl", "esetb", "esetbtbl", "rsizetable", "sarc",
    };

    private readonly Dictionary<string, CompressionCodec> _codecs = new(StringComparer.Ordinal);

    /// <summary>The table of TotK 1.2.1.</summary>
    public static ResourceTypeTable CreateGameDefault() =>
        new(GameMain, EngineSzs, GameZstd, EngineMc);

    /// <summary>The table that the engine builds for a game that passes none.</summary>
    public static ResourceTypeTable CreateEngineDefault() =>
        new(EngineMain, EngineSzs, EngineZstd, EngineMc);

    public ResourceTypeTable(IEnumerable<string> main, IEnumerable<string> szs, IEnumerable<string> zstd, IEnumerable<string> mc)
    {
        // Same precedence as the ResourceTypeMgr entry array: Szs, Zstd, Mc entries, then Main.
        foreach (var e in szs) _codecs.TryAdd(e, CompressionCodec.Szs);
        foreach (var e in zstd) _codecs.TryAdd(e, CompressionCodec.Zstd);
        foreach (var e in mc) _codecs.TryAdd(e, CompressionCodec.MeshCodec);
        foreach (var e in main) _codecs.TryAdd(e, CompressionCodec.None);
    }

    /// <summary>True if the extension is in the Main list or a codec list.</summary>
    public bool IsKnownExtension(string extension) => _codecs.ContainsKey(extension);

    /// <summary>Codec for an extension as returned by <see cref="GetExtension"/>; unknown extensions load uncompressed.</summary>
    public CompressionCodec GetCodecForExtension(string extension) =>
        _codecs.TryGetValue(extension, out var c) ? c : CompressionCodec.None;

    /// <summary>Codec for a resource path (no compression extension on it).</summary>
    public CompressionCodec GetCodec(string resourcePath) => GetCodecForExtension(GetExtension(resourcePath));

    /// <summary>
    /// <c>resourcePath</c> plus the codec's extension, as <c>ares::System::appendCompressionExtension</c>
    /// (0x71007cde20) produces it.
    /// </summary>
    public string AppendCompressionExtension(string resourcePath) => resourcePath + GetCodec(resourcePath).FileExtension();

    /// <summary>
    /// <c>ares::GetExtension</c> (0x710087f6e8): the text after the last '.', with one exception:
    /// for "bfres", if the previous component is "camera" or "anim", returns "camera.bfres" /
    /// "anim.bfres", so animation archives resolve to Zstd and models to MeshCodec.
    /// </summary>
    public static string GetExtension(string path)
    {
        int dot = path.LastIndexOf('.');
        if (dot < 0) return "";
        string ext = path[(dot + 1)..];
        if (ext != "bfres" || dot <= 0) return ext;
        int prev = path.LastIndexOf('.', dot - 1);
        if (prev < 0) return ext;
        string two = path[(prev + 1)..];
        return two is "camera.bfres" or "anim.bfres" ? two : ext;
    }

    /// <summary>
    /// Strips a trailing compression extension (".zs", ".mc", ".szs") from an on-disk name, giving the
    /// resource path the engine uses for type lookup and the RSTB key. Only strips when the codec the
    /// table assigns to the remaining path matches, so files that carry ".zs" in their resource name
    /// (e.g. TerrainArc "*.ta.zs", which "ta" does not register as Zstd) are left unchanged.
    /// </summary>
    public string ToResourcePath(string fileName)
    {
        foreach (var codec in new[] { CompressionCodec.Zstd, CompressionCodec.MeshCodec, CompressionCodec.Szs })
        {
            string ext = codec.FileExtension();
            if (fileName.EndsWith(ext, StringComparison.Ordinal))
            {
                string stripped = fileName[..^ext.Length];
                if (GetCodec(stripped) == codec) return stripped;
            }
        }
        return fileName;
    }
}
