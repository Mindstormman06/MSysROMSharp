namespace MSysROMSharp.Resource;

/// <summary>
/// One resource factory as the engine registers it. Only the fields that affect file loading are kept.
///
/// <c>ares::DirectResFactoryBase::DirectResFactoryBase(float factor, factory, int parseHeap)</c>
/// (0x7100ee4148) stores <c>factor</c> at +0x70 and <c>parseHeap</c> at +0x74. Each
/// <c>ares::DirectResFactory&lt;T&gt;</c> ctor then builds a temporary T and stores
/// <c>sizeof(T)</c> at +0x78 and its alignment at +0x7c.
/// </summary>
/// <param name="Name">Extension the factory is registered under, or a label for unregistered factories.</param>
/// <param name="ResourceType">C++ resource class, as the symbol names it.</param>
/// <param name="IsAresFactory">True for ares::DirectResFactoryBase subclasses. False for plain sead factories, which ares::CalculateFallbackSize sizes with its fixed default.</param>
/// <param name="SizeFactor">+0x70: multiplier on the aligned file size.</param>
/// <param name="ParseHeapSize">+0x74: extra bytes reserved for the parse.</param>
/// <param name="ResourceObjectSize">+0x78: sizeof the resource object.</param>
/// <param name="ResourceAlignment">+0x7c: alignment of the resource object.</param>
/// <param name="Constructor">Address of the factory ctor (TotK 1.2.1) that sets these values.</param>
public readonly record struct ResourceFactoryInfo(
    string Name, string ResourceType, bool IsAresFactory,
    float SizeFactor, int ParseHeapSize, int ResourceObjectSize, int ResourceAlignment, ulong Constructor)
{
    /// <summary>Base term ares::CalculateFallbackSize adds: sizeof(resource) + 0x720 for ares factories, 0x748 otherwise.</summary>
    public int FallbackBase => IsAresFactory ? ResourceObjectSize + 0x720 : 0x748;
}

/// <summary>
/// Name → factory registry with the engine's path matching
/// (<c>ares::ResourceFactoryMgr::findResourceFactoryByPath</c>, 0x7100e526b4).
///
/// The registrations in <see cref="CreateEngineDefault"/> are every call into
/// <c>sead::ResourceMgr::registerResourceFactory</c> (0x7100ee4248) and
/// <c>sead::DirectResourceFactoryBase::register</c> (0x71011912a8) in TotK 1.2.1:
/// AresApplicationImpl::initialize_, game::system::GameSystem::initialize (bstar),
/// eui::ArcResourceMgr::initialize (blarc), aal::ResourceMgr::initialize (bars, barslist,
/// casset.byml), the bake module (bkres), the camera-animation module (camera.bfres) and
/// engine::event::RegisterBfevflFactory (bfevfl).
/// </summary>
public sealed class ResourceFactoryTable
{
    /// <summary>
    /// ResourceFactoryMgr +0x78: the <c>ares::DirectResFactory&lt;ares::Resource&gt;</c> created at
    /// 0x7101129060 (ctor 0x7101129110), returned when no registered factory matches.
    /// Its fallback base is 0x28 + 0x720 = 0x748, the same value sead factories get.
    /// </summary>
    public static readonly ResourceFactoryInfo AresDefault =
        new("", "ares::Resource", true, 1.0f, 0, 0x28, 4, 0x7101129110);

    private readonly Dictionary<string, ResourceFactoryInfo> _byName = new(StringComparer.Ordinal);

    public IReadOnlyCollection<ResourceFactoryInfo> Factories => _byName.Values;
    public ResourceFactoryInfo DefaultFactory { get; }

    public ResourceFactoryTable(IEnumerable<ResourceFactoryInfo> factories, ResourceFactoryInfo? defaultFactory = null)
    {
        foreach (var f in factories) _byName[f.Name] = f;
        DefaultFactory = defaultFactory ?? AresDefault;
    }

    public bool TryGet(string name, out ResourceFactoryInfo info) => _byName.TryGetValue(name, out info);

    private static ResourceFactoryInfo Generic(string ext) =>
        // initialize_: ares::DirectResFactoryBase(1.0f, f, 0); f[0xf] = 0x8000000058; f[0x10] = 2
        new(ext, "ares::DirectResFactoryBase (generic)", true, 1.0f, 0, 0x58, 0x80, 0x7100ee4148);

    /// <summary>The factory set TotK 1.2.1 registers by name.</summary>
    public static ResourceFactoryTable CreateEngineDefault() => new(new[]
    {
        // engine::resource::AresApplicationImpl::initialize_ (0x7100ee38d4)
        Generic("pack"), Generic("sarc"), Generic("genvb"), Generic("bmodelsh"), Generic("ta"),
        new ResourceFactoryInfo("zsdic", "sead::ZstdResource (sead::sZstdResourceFactory)", false, 1.0f, 0, 0, 0, 0),
        new ResourceFactoryInfo("bfres", "engine::resource::ModelResource", true, 2.0f, 0, 0x630, 4, 0x7100ee55cc),
        new ResourceFactoryInfo("bfsha", "sead::DirectResource", true, 1.0f, 0, 0x20, 4, 0x7100ee4514),
        new ResourceFactoryInfo("bgyml", "engine::resource::ResourceGeneralFormat", true, 1.0f, 0x10000, 0x10B8, 4, 0x7100ee44ac),
        new ResourceFactoryInfo("bcett.byml", "engine::resource::BcettResource", true, 1.0f, 0, 0x28, 4, 0x7100ee4584),
        new ResourceFactoryInfo("asb", "engine::resource::ASResource", true, 1.0f, 0x8000, 0x58, 4, 0x7100ee4984),
        new ResourceFactoryInfo("ainb", "engine::resource::AIResource", true, 1.0f, 0x8000, 0x30, 4, 0x7100ee45fc),
        new ResourceFactoryInfo("bphsh", "phive::ShapeResource", true, 1.0f, 0x8000, 0x80, 4, 0x7100ee48e0),
        new ResourceFactoryInfo("bphcs", "phive::ControllerSetResource", true, 1.0f, 0x8000, 0xA8, 0x80, 0x7100ee4378),
        new ResourceFactoryInfo("bphnm", "phive::NavMeshResource", true, 1.0f, 0x8000, 0x48, 4, 0x7100ee4768),
        new ResourceFactoryInfo("bphsc", "phive::StaticCompoundResource", true, 1.0f, 0x8000, 0x910, 4, 0x7100ee444c),
        new ResourceFactoryInfo("baev", "engine::resource::AnimationEventResource", true, 1.0f, 0, 0x30, 4, 0x7100ee4674),
        // other modules
        new ResourceFactoryInfo("bkres", "engine::resource::BakeResource", true, 1.0f, 0, 0x30, 0x2000, 0x7101191400), // +0x7c = BakeResource alignment (FUN_7101191488 returns 0x2000)
        new ResourceFactoryInfo("camera.bfres", "engine::resource::CameraAnimationResource", true, 1.0f, 0x68, 0x68, 0x10, 0x7101269534),
        new ResourceFactoryInfo("bfevfl", "engine::resource::EventResource", true, 1.0f, 0x30, 0x30, 4, 0x71011ab0ac),
        new ResourceFactoryInfo("bstar", "game::system::GameSystem::sBstarResourceFactory", true, 1.0f, 0, 0x38, 4, 0x7101a2bad8),
        new ResourceFactoryInfo("blarc", "eui::LayoutResource", true, 1.5f, 0, 0x30, 0x1000, 0x71011c2fd4),
        new ResourceFactoryInfo("bars", "aal::Resource", true, 1.0f, 0, 0xA8, 4, 0x7101105470),
        new ResourceFactoryInfo("barslist", "sead::DirectResourceFactory (aal)", false, 1.0f, 0, 0, 0, 0),
        new ResourceFactoryInfo("casset.byml", "engine::resource::ChoiceAssetResource", true, 1.0f, 0, 0xE8, 4, 0x7101105598),
    });

    /// <summary>
    /// Factories the engine passes explicitly instead of registering by name (module members).
    /// Pass one as <c>LoadOptions.Factory</c> to size a load the way that module does.
    /// </summary>
    public static readonly IReadOnlyList<ResourceFactoryInfo> EngineExplicit = new[]
    {
        new ResourceFactoryInfo("(UIModule texture)", "engine::ui::TextureResource", true, 1.0f, 0, 0x50, 0x2000, 0x71011c31c4),
        new ResourceFactoryInfo("(GameUIModule icon)", "game::ui::IconResource", true, 1.0f, 0, 0x50, 0x2000, 0x7100f75574),
        new ResourceFactoryInfo("(bootup background)", "engine::resource::BootupBackgroundResource", true, 1.0f, 0, 0x30, 4, 0x7101058168),
    };

    /// <summary>
    /// FUN_7100e52780: the extension for factory lookup. Finds the first '.' whose remaining text
    /// has no ' ', '/' or '\\' and returns the text after it ("Foo.bcett.byml" → "bcett.byml").
    /// Returns null if there is none.
    /// </summary>
    public static string? FindExtension(string path)
    {
        int i = 0, guard = 0;
        while (i < path.Length)
        {
            if (++guard > 0x400000) return null;
            if (path[i] != '.') { i++; continue; }
            if (i + 1 >= path.Length) return null;
            bool bad = false;
            for (int j = i + 1; j < path.Length; j++)
                if (path[j] is ' ' or '/' or '\\') { bad = true; break; }
            if (!bad) return path[(i + 1)..];
            i += 2; // the engine steps past the '.' and the next character
        }
        return null;
    }

    /// <summary>
    /// ares::ResourceFactoryMgr::findResourceFactoryByPath: try the full extension, then each shorter
    /// suffix after a '.', and return the first registered factory, else <see cref="DefaultFactory"/>.
    /// </summary>
    public ResourceFactoryInfo FindFactoryByPath(string resourcePath)
    {
        string? ext = FindExtension(resourcePath);
        if (ext == null) return DefaultFactory;
        if (_byName.TryGetValue(ext, out var f)) return f;
        for (int i = 0; i < ext.Length; i++)
        {
            if (ext[i] != '.') continue;
            if (i + 1 >= ext.Length) break;
            if (_byName.TryGetValue(ext[(i + 1)..], out f)) return f;
        }
        return DefaultFactory;
    }

    /// <summary>
    /// <c>ares::CalculateFallbackSize</c> (0x71008801d4): the heap size ares reserves when the RSTB
    /// has no entry.
    /// <c>extra + base + align + (int)(factor × align32(size)) + (1 if the product has a fraction and is ≥ 0)</c>.
    /// <paramref name="fileSize"/> is the decompressed size for compressed loads, else the device file size.
    /// </summary>
    public static int CalculateFallbackSize(ResourceFactoryInfo factory, int alignTerm, int fileSize)
    {
        float factor = factory.IsAresFactory ? factory.SizeFactor : 1.0f;
        int extra = factory.IsAresFactory ? factory.ParseHeapSize : 0;
        float scaled = factor * (float)(uint)((fileSize + 0x1F) & ~0x1F);
        int truncated = (int)scaled;
        int round = scaled >= 0f && scaled != truncated ? 1 : 0;
        return extra + factory.FallbackBase + alignTerm + truncated + round;
    }
}
