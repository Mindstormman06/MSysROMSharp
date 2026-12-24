using System.Buffers.Binary;
using System.Text;
using MSysROMSharp.Archive;
using MSysROMSharp.Param;

namespace MSysROMSharp.Shaders;

/// <summary>A name in a shader and its place. Size: the bytes of a block, 0 for all else (for the block "RegisterUBO" agl::ShaderProgram::activate 0x7100754a80 makes room for that many).</summary>
public sealed record AglShaderSymbol(string Name, int Location, int Size = 0);

/// <summary>A compiled shader of an <see cref="AglShaderArchive"/> (agl::ResShaderBinary, resolvePtr 0x7100aa2380).</summary>
public sealed class AglShader
{
    private readonly AglShaderArchive _file; private readonly int _at;
    internal AglShader(AglShaderArchive file, int at)
    {
        _file = file; _at = at + 0x10; int stage = file.I(at + 4);
        Stage = stage switch { 0 => ShaderStage.Vertex, 1 => ShaderStage.Pixel, 2 => ShaderStage.Geometry, 3 => ShaderStage.Compute, _ => throw new ResourceLoadException("Broken shader archive: a shader of an unknown kind") };
        UniformBlocks = Read(0x14, 0x10); StorageBlocks = Read(0x20, 0x10); Attributes = Read(0x2c, 0xc); Uniforms = Read(0x38, 0xc); Samplers = Read(0x44, 0xc); Images = Read(0x50, 0xc);
    }
    private List<AglShaderSymbol> Read(int field, int stride)
    {
        if (_file.I(_at + field + 4) is not (not 0 and var first)) return [];
        int n = _file.I(_at + field), names = _file.SharesNames ? _file.Names : _at; if (n < 0 || n > _file.Data.Length / stride) throw new ResourceLoadException("Broken shader archive: a count is larger than the file");
        var l = new List<AglShaderSymbol>(n); for (int i = 0, o = _at + first; i < n; i++, o += stride) l.Add(new(_file.Text(names + _file.I(o)), _file.I(o + 8), stride == 0x10 ? _file.I(o + 0xc) : 0)); return l;
    }
    public ShaderStage Stage { get; }
    /// <summary>The code for the graphics chip, up to the end of the archive: its size is only in <see cref="Control"/>. The game gives the driver the address.</summary>
    public ReadOnlyMemory<byte> Code => ShaderFile.Guard(() => _file.Data[checked(_file.CodeAt + (int)_file.U64(_at))..]);
    /// <summary>The part for the driver.</summary>
    public ReadOnlyMemory<byte> Control => ShaderFile.Guard(() => _file.Data.Slice(_at + _file.I(_at + 0xc), _file.I(_at + 8)));
    public IReadOnlyList<AglShaderSymbol> UniformBlocks { get; }
    public IReadOnlyList<AglShaderSymbol> StorageBlocks { get; }
    public IReadOnlyList<AglShaderSymbol> Attributes { get; }
    public IReadOnlyList<AglShaderSymbol> Uniforms { get; }
    public IReadOnlyList<AglShaderSymbol> Samplers { get; }
    public IReadOnlyList<AglShaderSymbol> Images { get; }

    /// <summary>The place of a name, or -1 (agl::SamplerLocation::search 0x7100e72a38 and the like: the first one of a name counts, and its place is kept in one byte).</summary>
    public int Find(ShaderInterface kind, string name)
    {
        var l = kind switch { ShaderInterface.Input => Attributes, ShaderInterface.Sampler => Samplers, ShaderInterface.ConstantBuffer => UniformBlocks, ShaderInterface.UnorderedAccessBuffer => StorageBlocks, ShaderInterface.Image => Images, _ => [] };
        foreach (var s in l) if (s.Name == name) return (sbyte)s.Location; return -1;
    }
    /// <summary>The place of a single value, or -1. The game asks a whole program: <see cref="AglShaderProgram.FindUniform"/>.</summary>
    public int FindUniform(string name) { foreach (var s in Uniforms) if (s.Name == name) return s.Location; return -1; }
}

/// <summary>A #define of a program, and the values there are shaders for.</summary>
public sealed record AglShaderMacro(string Name, IReadOnlyList<string> Values);

/// <summary>A program of an <see cref="AglShaderArchive"/> with its variations (agl::ShaderProgram, initialize_ 0x7100aa1bb4).</summary>
public sealed class AglShaderProgram
{
    private readonly AglShaderArchive _file; private readonly int _kinds, _first;
    internal AglShaderProgram(AglShaderArchive file, int at)
    {
        _file = file; Name = file.Text(at + 0x10); _kinds = file.I(at + 8); _first = file.I(at + 0xc); int a = at + 0x10 + file.I(at + 4), n = file.I(a + 4); var l = new List<AglShaderMacro>(); a += 8; long all = 1;
        for (int i = 0; i < n; i++, a = file.Next(a))
        {
            int count = file.I(a + 8), t = a + 0x10 + file.I(a + 4); if (count is <= 0 or > 0x10000) throw new ResourceLoadException("Broken shader archive: a define without values"); var values = new string[count];
            // the values stand one behind the other, with any number of zeros between them
            for (int k = 0; k < count; k++) { while (file.B(t) == 0) t++; values[k] = file.Text(t); while (file.B(t) != 0) t++; }
            l.Add(new(file.Text(a + 0x10), values)); all *= count; if (all > 0x10000) throw new ResourceLoadException("Broken shader archive: more variations than shaders");
        }
        Macros = l; VariationCount = (int)all;
    }
    public string Name { get; }
    public IReadOnlyList<AglShaderMacro> Macros { get; }
    public int VariationCount { get; }

    /// <summary>The variation for some values: those of the last define are next to each other.</summary>
    /// <exception cref="ArgumentException">A define is missing, or there are no shaders for a value.</exception>
    public int GetVariation(IReadOnlyDictionary<string, string> values)
    {
        int v = 0; foreach (var m in Macros) { int i = values.TryGetValue(m.Name, out var x) ? Enumerable.Range(0, m.Values.Count).FirstOrDefault(k => m.Values[k] == x, -1) : -1; v = i >= 0 ? v * m.Values.Count + i : throw new ArgumentException($"no value for {m.Name}, or one without a shader"); }
        return v;
    }
    /// <summary>The value of each define in a variation (VariationBuffer::getMacroAndValueArray 0x71021df3d0).</summary>
    public IReadOnlyList<KeyValuePair<string, string>> GetValues(int variation)
    {
        Check(variation); var l = new List<KeyValuePair<string, string>>(); int left = VariationCount; foreach (var m in Macros) { left /= m.Values.Count; l.Add(new(m.Name, m.Values[variation / left])); variation %= left; } return l;
    }
    /// <summary>The shader of a stage, null if the program does not have it (ShaderProgramArchive::createWithOption 0x7100aa1598).</summary>
    public AglShader? GetShader(int variation, ShaderStage stage)
    {
        Check(variation); int each = (_kinds & 4) != 0 ? 3 : 2;
        var (bit, index) = stage switch { ShaderStage.Vertex => (1, each * variation), ShaderStage.Pixel => (2, each * variation + 1), ShaderStage.Geometry => (4, each * variation + 2), ShaderStage.Compute => (8, variation), _ => (0, 0) };
        return (_kinds & bit) == 0 || _first + index == -1 ? null : _first + index is >= 0 and var i && i < _file.Shaders.Count ? _file.Shaders[i] : throw new ResourceLoadException("Broken shader archive: a program has a shader that is not there");
    }
    /// <summary>The place of a single value, or -1: that of the first stage that has it, which is taken for all of them (agl::UniformLocation::search 0x7100e7242c).</summary>
    public int FindUniform(int variation, string name)
    {
        foreach (var stage in new[] { ShaderStage.Vertex, ShaderStage.Pixel, ShaderStage.Geometry, ShaderStage.Compute }) if (GetShader(variation, stage) is { } s) foreach (var u in s.Uniforms) if (u.Name == name) return u.Location;
        return -1;
    }
    private void Check(int variation) { ArgumentOutOfRangeException.ThrowIfNegative(variation); ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(variation, VariationCount); }
    public override string ToString() => Name;
}

/// <summary>
/// Shaders of the engine itself, "….sharcb" (agl::ResBinaryShaderArchive, setUp 0x7100aa20c0). They are in <see cref="EnginePath"/>, <see cref="ModelScenePath"/>, <see cref="TerrainPath"/> and in the
/// <see cref="ApplicationPackage"/>.
/// </summary>
public sealed class AglShaderArchive
{
    /// <summary>agl::detail::PrivateResource::createArchive (0x7100a93d8c)</summary>
    public const string EnginePath = "Lib/agl/agl_resource.Nin_NX_NVN.release.sarc";
    public const string ModelScenePath = "Lib/gsys/gsys_resource.Nin_NX_NVN.release.sarc";
    public const string TerrainPath = "Lib/Terrain/tera_resource.Nin_NX_NVN.release.sarc";

    internal ReadOnlyMemory<byte> Data { get; }
    internal readonly int Names, CodeAt; internal readonly bool SharesNames;

    public AglShaderArchive(ReadOnlyMemory<byte> data)
    {
        Data = data; if (data.Length < 0x150 || !data.Span[..4].SequenceEqual("BAHS"u8)) throw new ResourceLoadException("not a shader archive (BAHS)");
        if ((I(0xc) & 1) == 0) throw new NotSupportedException("a big-endian shader archive; the game has none");
        SharesNames = (I(0xc) & 4) != 0; CodeAt = I(0x1c); Names = 0x150; Name = Text(Names);
        int a = Names + I(0x14), n = Count(a + 4), p = a + 8; var shaders = new AglShader[n]; for (int i = 0; i < n; i++, p = Next(p)) shaders[i] = new(this, p); Shaders = shaders;
        a += I(a); n = Count(a + 4); p = a + 8; var programs = new AglShaderProgram[n]; for (int i = 0; i < n; i++, p = Next(p)) programs[i] = new(this, p); Programs = programs;
    }
    private int Count(int at) => I(at) is >= 0 and var n && n <= Data.Length / 0x10 ? n : throw new ResourceLoadException("Broken shader archive: a count is larger than the file");
    internal int Next(int at) => I(at) is > 0 and var size && size < Data.Length ? at + size : throw new ResourceLoadException("Broken shader archive: an entry without a size");
    internal int I(int at) => (uint)at <= (uint)(Data.Length - 4) ? BinaryPrimitives.ReadInt32LittleEndian(Data.Span[at..]) : throw new ResourceLoadException("Broken shader archive: it ends early");
    internal ulong U64(int at) => (uint)I(at) | (ulong)(uint)I(at + 4) << 32;
    internal byte B(int at) => (uint)at < (uint)Data.Length ? Data.Span[at] : throw new ResourceLoadException("Broken shader archive: it ends early");
    internal string Text(int at) { B(at); var s = Data.Span[at..]; int n = s.IndexOf((byte)0); return n < 0 ? throw new ResourceLoadException("Broken shader archive: it ends early") : Encoding.UTF8.GetString(s[..n]); }

    internal int CodeLength => Data.Length - CodeAt;
    public string Name { get; }
    public IReadOnlyList<AglShader> Shaders { get; }
    public IReadOnlyList<AglShaderProgram> Programs { get; }
    /// <summary>The first program with a name (ShaderProgramArchive::searchShaderProgramIndex 0x7100f8d6f4).</summary>
    public AglShaderProgram? Find(string name) => Programs.FirstOrDefault(p => p.Name == name);
}

/// <summary>
/// "Shader/ApplicationPackage.….sarc" (gsys::ApplicationPackage::Package::initialize 0x71010b1ef0): the game's own shaders "AglShader", "AglLightShader" and "GrassShader", and the settings
/// for the scene of models and for particles.
/// </summary>
public sealed class ApplicationPackage
{
    public const string FilePath = "Shader/ApplicationPackage.Nin_NX_NVN.release.sarc";
    private readonly List<(string Archive, string Source)> _shaders = [];

    public ApplicationPackage(SarcArchive archive)
    {
        Archive = archive; Info = new(archive.GetFile("gsys.bgapkginfo")); List = new(archive.GetFile("gsys.bgapkglist"));
        SceneSettings = new(archive.GetFile("gsys.bgmsconf")); if (archive.TryGetFile("gsys.bptclconf", out var particles)) ParticleSettings = new(particles);
        // ApplicationPackageInfo::initializeFromArchive_ (0x71010b2448); the lists of other models and shaders it can have are empty
        int n = Info.Root.Object("gsys_app_package_info")?.Parameter("agl_sharc_num") is { } count ? BinaryPrimitives.ReadInt32LittleEndian(count.Data.Span) : 0;
        for (int i = 0; i < n; i++) { var o = List.Root.Object($"agl_sharc_{i:00}"); _shaders.Add((o?.Parameter("sharcb")?.Text ?? "", o?.Parameter("sharc")?.Text ?? "")); }
    }
    public SarcArchive Archive { get; }
    /// <summary>What the package has.</summary>
    public AglParameterArchive Info { get; }
    public AglParameterArchive List { get; }
    /// <summary>gsys::ModelSceneConfigList::applyResource</summary>
    public AglParameterArchive SceneSettings { get; }
    /// <summary>gsys::ParticleConfig::applyResouce. Null: there are none.</summary>
    public AglParameterArchive? ParticleSettings { get; }
    public IEnumerable<string> ShaderFileNames => _shaders.Select(s => s.Archive);
    /// <summary>The shaders with a name (Package::getShaderArchive 0x7100eb005c). Null: the list or the package does not have them.</summary>
    public AglShaderArchive? GetShaders(string name)
    {
        // it looks at the whole list: the last one counts
        ReadOnlyMemory<byte>? found = null; foreach (var (file, _) in _shaders) if (file == name + ".sharcb") found = file != "" && Archive.TryGetFile(file, out var data) ? data : null;
        return found is { } f ? new(f) : null;
    }
}
