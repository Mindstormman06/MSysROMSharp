using MSysROMSharp.Models;

namespace MSysROMSharp.Shaders;

/// <summary>Something a program is picked by (nn::g3d2::ResShaderOption): "gsys_alpha_test_enable" with the choices "false" and "true".</summary>
public sealed class ShaderOption
{
    internal ShaderOption(ModelBinary f, int o)
    {
        Name = f.Text(o); Choices = f.Names(o + 8); if (f.At(o + 0x10) is > 0 and var values) ChoiceValues = f.List(values, f.U16(o + 0x18), 4, f.U);
        DefaultChoice = f.U16(o + 0x1a); BlockOffset = f.U16(o + 0x1c) - 1; IsBranch = (f.B(o + 0x1e) & 1) != 0; FirstWord = f.B(o + 0x1f); Mask = f.U(o + 0x20); Word = f.B(o + 0x24); Shift = f.B(o + 0x25);
    }
    public string Name { get; }
    public NameTable Choices { get; }
    /// <summary>The numbers that the shader gets for its choices, if it is asked at run time. Empty: none of the game's options is.</summary>
    public IReadOnlyList<uint> ChoiceValues { get; } = [];
    public int DefaultChoice { get; }
    /// <summary>Where the number goes in the block of options, or -1.</summary>
    public int BlockOffset { get; }
    /// <summary>The shader asks for it at run time: it does not change which program is taken.</summary>
    public bool IsBranch { get; }
    /// <summary>Where the option is in a key.</summary>
    public int Word { get; }
    public int Shift { get; }
    public uint Mask { get; }
    /// <summary>The first word of the dynamic key.</summary>
    internal int FirstWord { get; }

    /// <summary>WriteStaticKey (0x71000782a4) and WriteDynamicKey (0x71000782e8)</summary>
    internal void Write(uint[] key, int choice, bool isDynamic) { ref uint k = ref key[isDynamic ? Word - FirstWord : Word]; k = (uint)choice << Shift | k & ~Mask; }
    /// <summary>ReadStaticKey (0x71000782cc)</summary>
    internal int Read(uint[] key, bool isDynamic) => (int)((key[isDynamic ? Word - FirstWord : Word] & Mask) >> Shift);
}

/// <summary>A value in a <see cref="ShaderBlock"/>. Offset: in bytes, -1 if it has none.</summary>
public sealed record ShaderUniform(string Name, int Offset);

public enum ShaderBlockType { None, Material, Shape, Skeleton, Option }

/// <summary>A block of values that shaders get (nn::g3d2::ResUniformBlockVar).</summary>
public sealed record ShaderBlock(string Name, ShaderBlockType Type, int Size, IReadOnlyList<ShaderUniform> Uniforms, ReadOnlyMemory<byte> Defaults);

/// <summary>A vertex attribute of a <see cref="ShadingModel"/>. Location: its input slot.</summary>
public sealed record ShaderAttribute(string Name, int Location);

/// <summary>One of the programs of a <see cref="ShadingModel"/>, with the places of what the shaders need (nn::g3d2::ResShaderProgram).</summary>
public sealed class ModelShaderProgram
{
    private static readonly ShaderStage[] Order = [ShaderStage.Vertex, ShaderStage.Geometry, ShaderStage.Pixel, ShaderStage.Compute, ShaderStage.Hull, ShaderStage.Domain];
    private readonly int[][] _slots = new int[4][]; private readonly ShadingModel _model;

    internal ModelShaderProgram(ShadingModel model, ModelBinary f, int o, int index)
    {
        _model = model; Index = index; Program = model.Shaders[model.Shaders.IndexOf(f.At(o + 0x20) - model.ShadersAt)]; UsedAttributes = f.U(o + 0x30);
        for (int k = 0; k < 4; k++) _slots[k] = f.At(o + 8 * k) is > 0 and var at ? [.. f.List(at, model.Resources[k].Count * model.StageCount, 4, f.I)] : [];
        // FUN_71000786b0 has the places written anew for shaders of one kind, which the game has not
        if (model.Shaders.TargetApiType == 1) _slots = FindSlots();
    }
    /// <summary>The places by the names in the shaders (ResShaderProgram::UpdateTable 0x7100077b74).</summary>
    internal int[][] FindSlots()
    {
        var model = _model; int[][] slots = [.. _slots.Select(s => (int[])s.Clone())];
        ShaderInterface[] kinds = [ShaderInterface.Sampler, ShaderInterface.Image, ShaderInterface.ConstantBuffer, ShaderInterface.UnorderedAccessBuffer];
        for (int k = 0; k < 4; k++) for (int i = 0; i < model.Resources[k].Count; i++) foreach (var s in Order)
            if (model.StagePlace(s) is >= 0 and var p && model.Symbol(k, i, p) is { } name && i * model.StageCount + p is var at && at < slots[k].Length) slots[k][at] = Program.GetSlot(s, kinds[k], name);
        return slots;
    }
    internal IReadOnlyList<int[]> Slots => _slots;
    public int Index { get; }
    public ShaderProgram Program { get; }
    /// <summary>A bit for each of <see cref="ShadingModel.Attributes"/>.</summary>
    public uint UsedAttributes { get; }

    private int Slot(int kind, int index, ShaderStage stage) => _model.StagePlace(stage) is >= 0 and var p && index >= 0 && index * _model.StageCount + p is var at && at < _slots[kind].Length ? _slots[kind][at] : -1;
    /// <summary>Where a stage has a resource of the model, or -1. The index is the place in the model's list.</summary>
    public int GetSamplerSlot(int index, ShaderStage stage) => Slot(0, index, stage);
    public int GetImageSlot(int index, ShaderStage stage) => Slot(1, index, stage);
    public int GetUniformBlockSlot(int index, ShaderStage stage) => Slot(2, index, stage);
    public int GetStorageBlockSlot(int index, ShaderStage stage) => Slot(3, index, stage);
}

/// <summary>Shaders for one use, and the options that pick one of them (nn::g3d2::ResShadingModel). A material names its shading model: <see cref="Material.ShadingModel"/>.</summary>
public sealed class ShadingModel
{
    private readonly ModelBinary _file; private readonly int _at, _programs, _keys, _symbols; private readonly ModelShaderProgram?[] _all; private readonly object _lock = new();
    internal readonly NameTable StaticNames, DynamicNames; internal readonly NameTable[] Resources; internal readonly int ShadersAt;
    internal readonly int StaticWords, DynamicWords, StageCount;

    internal ShadingModel(ModelBinary f, int o)
    {
        _file = f; _at = o; Name = f.Text(o); int U8(int at) => f.B(o + at);
        StaticNames = f.Names(o + 0x10); DynamicNames = f.Names(o + 0x20); StaticOptions = f.List(f.At(o + 8), f.U16(o + 0xe4), 0x28, p => new ShaderOption(f, p)); DynamicOptions = f.List(f.At(o + 0x18), f.U16(o + 0xe6), 0x28, p => new ShaderOption(f, p));
        var attributes = f.Names(o + 0x30); Attributes = f.List(f.At(o + 0x28), U8(0xec), 2, p => new ShaderAttribute(NameAt(attributes, f.B(p)), f.B(p + 1)));
        Resources = [f.Names(o + 0x40), f.Names(o + 0x50), f.Names(o + 0x60), f.Names(o + 0x78)];
        if (Resources[0].Count != U8(0xed) || Resources[1].Count != U8(0xee) || Resources[2].Count != U8(0xef) || Resources[3].Count != U8(0xf4)) throw new ResourceLoadException("Broken shader file: a list has another length than its names");
        UniformBlocks = f.List(f.At(o + 0x58), U8(0xef), 0x20, p => p).Select((p, i) => Block(p, Resources[2][i], true)).ToList(); StorageBlocks = f.List(f.At(o + 0x70), U8(0xf4), 0x20, p => p).Select((p, i) => Block(p, Resources[3][i], false)).ToList();
        ShadersAt = f.At(o + 0xa8); Shaders = new(f.Data[ShadersAt..]); _programs = f.At(o + 0x88); _keys = f.At(o + 0x90); _symbols = f.At(o + 0xa0);
        DefaultProgram = f.I(o + 0xe0); StaticWords = U8(0xea); DynamicWords = U8(0xeb); StageCount = (sbyte)U8(0xff); _all = new ModelShaderProgram?[f.U16(o + 0xe8)];
        Keys = [.. f.List(_keys, _all.Length * (StaticWords + DynamicWords), 4, f.U)];
        if (StaticOptions.Any(x => x.Word >= StaticWords) || DynamicOptions.Any(x => x.Word - x.FirstWord is var w && (w < 0 || w >= DynamicWords)) || DefaultProgram < -1 || DefaultProgram >= _all.Length) throw new ResourceLoadException("Broken shader file: an option is outside of the keys");

        ShaderBlock Block(int p, string name, bool uniform)
        {
            var names = f.Names(p + 8); int size = f.U16(p + 0x1a); if (!uniform) return new(name, (ShaderBlockType)f.B(p + 0x19), size, [], default);
            var list = f.List(f.At(p), names.Count, 0x10, q => f.U16(q + 0xc) - 1).Select((at, i) => new ShaderUniform(names[i], at)).ToList();
            return new(name, (ShaderBlockType)f.B(p + 0x19), size, list, f.At(p + 0x10) is > 0 and var d ? f.Data.Slice(d, size) : default);
        }
        static string NameAt(NameTable t, int i) => i < t.Count ? t[i] : throw new ResourceLoadException("Broken shader file: an attribute without a name");
    }
    public string Name { get; }
    /// <summary>What a material and its shape decide.</summary>
    public IReadOnlyList<ShaderOption> StaticOptions { get; }
    /// <summary>What the game decides when it draws: the pass ("gsys_assign_type") and the number of bones of a vertex ("gsys_weight").</summary>
    public IReadOnlyList<ShaderOption> DynamicOptions { get; }
    public IReadOnlyList<ShaderAttribute> Attributes { get; }
    public IReadOnlyList<string> Samplers => Resources[0];
    public IReadOnlyList<string> Images => Resources[1];
    public IReadOnlyList<ShaderBlock> UniformBlocks { get; }
    public IReadOnlyList<ShaderBlock> StorageBlocks { get; }
    /// <summary>The compiled programs. Several of <see cref="GetProgram"/> can share one.</summary>
    public ShaderFile Shaders { get; }
    public int ProgramCount => _all.Length;
    /// <summary>The program whose key is the start for others, or -1: then it is made of the defaults of the options.</summary>
    public int DefaultProgram { get; }
    internal uint[] Keys { get; }

    public ModelShaderProgram GetProgram(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index); ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, ProgramCount);
        lock (_lock) return _all[index] ??= ShaderFile.Guard(() => new ModelShaderProgram(this, _file, _programs + 0x40 * index, index));
    }
    /// <summary>What a program was made for: the choice of every option.</summary>
    public IEnumerable<KeyValuePair<string, string>> GetOptions(int program)
    {
        int words = StaticWords + DynamicWords; ArgumentOutOfRangeException.ThrowIfNegative(program); ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(program, ProgramCount); var row = Keys.AsSpan(program * words, words).ToArray();
        uint[] key = row[..StaticWords], dynamic = row[StaticWords..];
        return StaticOptions.Select(x => Choice(x, x.Read(key, false))).Concat(DynamicOptions.Select(x => Choice(x, x.Read(dynamic, true))));
        static KeyValuePair<string, string> Choice(ShaderOption x, int i) => new(x.Name, i < x.Choices.Count ? x.Choices[i] : i.ToString());
    }

    internal int StagePlace(ShaderStage s) => (sbyte)_file.B(_at + s switch { ShaderStage.Vertex => 0xf9, ShaderStage.Geometry => 0xfa, ShaderStage.Pixel => 0xfb, ShaderStage.Compute => 0xfc, ShaderStage.Hull => 0xfd, _ => 0xfe });
    /// <summary>The name that a resource has in the shaders of a stage. Kinds: samplers, images, uniform blocks, storage blocks.</summary>
    internal string? Symbol(int kind, int index, int place) => _symbols > 0 && _file.At(_symbols + 8 * kind) is > 0 and var t && _file.At(t + 8 * (index * StageCount + place)) != 0 ? _file.Text(t + 8 * (index * StageCount + place)) : null;
    /// <summary>The name that a sampler has in the shaders, null if the stage does not have it.</summary>
    public string? GetSamplerSymbol(int index, ShaderStage stage) => GetSymbol(0, index, stage);
    public string? GetImageSymbol(int index, ShaderStage stage) => GetSymbol(1, index, stage);
    public string? GetUniformBlockSymbol(int index, ShaderStage stage) => GetSymbol(2, index, stage);
    public string? GetStorageBlockSymbol(int index, ShaderStage stage) => GetSymbol(3, index, stage);
    private string? GetSymbol(int kind, int index, ShaderStage stage) => StagePlace(stage) is >= 0 and var p ? index >= 0 && index < Resources[kind].Count ? ShaderFile.Guard(() => Symbol(kind, index, p)) : throw new ArgumentOutOfRangeException(nameof(index)) : null;

    /// <summary>WriteDefaultStaticKey (0x7100078404) and WriteDefaultDynamicKey (0x71000784cc)</summary>
    internal uint[] DefaultKey(bool isDynamic)
    {
        int n = isDynamic ? DynamicWords : StaticWords; if (DefaultProgram >= 0) return Keys.AsSpan(DefaultProgram * (StaticWords + DynamicWords) + (isDynamic ? StaticWords : 0), n).ToArray();
        var key = new uint[n]; foreach (var x in isDynamic ? DynamicOptions : StaticOptions) x.Write(key, x.DefaultChoice, isDynamic); return key;
    }
    private static int Compare(ReadOnlySpan<uint> a, ReadOnlySpan<uint> b) => a.SequenceCompareTo(b);

    /// <summary>The programs with a static key: FindProgramRange (0x71007651dc), like std::equal_range, over rows that are in order.</summary>
    internal (int First, int End) FindRange(ReadOnlySpan<uint> key)
    {
        int words = StaticWords + DynamicWords; int first = 0, count = ProgramCount; ReadOnlySpan<uint> Row(int i) => Keys.AsSpan(i * words, StaticWords);
        while (count > 0)
        {
            int half = count >> 1, middle = first + half, c = Compare(Row(middle), key);
            if (c < 0) { first = middle + 1; count -= half + 1; continue; }
            if (c > 0) { count = half; continue; }
            int low = first; for (int n = half; n > 0;) { int h = n >> 1; if (Compare(Row(low + h), key) < 0) { low += h + 1; n -= h + 1; } else n = h; }
            int high = middle + 1; for (int n = first + count - high; n > 0;) { int h = n >> 1; if (Compare(key, Row(high + h)) < 0) n = h; else { high += h + 1; n -= h + 1; } }
            return (low, high);
        }
        return (first, first);
    }
    /// <summary>The program with a dynamic key among some, or -1: FindProgramIndex (0x71000785c8).</summary>
    internal int FindIndex((int First, int End) range, ReadOnlySpan<uint> key)
    {
        int words = StaticWords + DynamicWords, first = range.First; ReadOnlySpan<uint> Row(int i) => Keys.AsSpan(i * words + StaticWords, DynamicWords);
        if (DynamicWords > 0) for (int n = range.End - first; n > 0;) { int h = n >> 1; if (Compare(Row(first + h), key) < 0) { first += h + 1; n -= h + 1; } else n = h; }
        // the exe then tells only a larger key apart, which is enough when the first of those that are not smaller has been found
        return first < range.End && Compare(Row(first), key) <= 0 ? first : -1;
    }

    public override string ToString() => Name;
}

/// <summary>Choices for the options of a <see cref="ShadingModel"/>, and the program they lead to (nn::g3d2::ShadingModelObj and ShaderSelector).</summary>
public sealed class ShaderSelection
{
    private readonly uint[] _key, _dynamic, _branches, _dynamicBranches;
    public ShadingModel Model { get; }

    /// <summary>All options have their defaults (ShadingModelObj::Initialize 0x71007646b4, ShaderSelector::Initialize 0x7100764570).</summary>
    public ShaderSelection(ShadingModel model)
    {
        Model = model; _key = model.DefaultKey(false); _branches = [.. _key]; _dynamic = model.DefaultKey(true); _dynamicBranches = [.. _dynamic];
    }
    /// <summary>The choices that a program was made for, wherever it is in the list.</summary>
    internal ShaderSelection(ShadingModel model, int program) : this(model)
    {
        int words = model.StaticWords + model.DynamicWords; var row = model.Keys.AsSpan(program * words, words); row[..model.StaticWords].CopyTo(_key); row[model.StaticWords..].CopyTo(_dynamic); _key.CopyTo(_branches, 0);
    }
    /// <summary>With some options, which are set one after the other.</summary>
    public ShaderSelection(ShadingModel model, IEnumerable<KeyValuePair<string, string>> options) : this(model) { foreach (var (name, choice) in options) SetStatic(name, choice); }
    /// <summary>With all options that a material decides, which are its own and those of its <see cref="Material.RenderState"/> (gsys::ModelShader::calcShaderOption 0x7100764814).</summary>
    public ShaderSelection(ShadingModel model, Material material) : this(model, material.ShaderOptions.Concat(material.RenderState.ShaderOptions)) { }

    /// <summary>ShadingModelObj::UpdateKey (0x7100764d70): an option that the model does not have changes nothing. With a choice it does not have, no program fits any more.</summary>
    public void SetStatic(string option, string choice)
    {
        if (Model.StaticNames.IndexOf(option) is not (>= 0 and var i) || Model.StaticOptions[i] is not { Choices.HasTree: true } o) return;
        o.Write(o.IsBranch ? _branches : _key, o.Choices.IndexOf(choice), false);
    }
    /// <summary>By name. False: the model does not have the option or the choice, which leaves things as they are.</summary>
    public bool SetDynamic(string option, string choice)
    {
        if (Model.DynamicNames.IndexOf(option) is not (>= 0 and var i) || Model.DynamicOptions[i] is var o && o.Choices.IndexOf(choice) is not (>= 0 and var c)) return false;
        SetDynamic(i, c); return true;
    }
    /// <summary>By the places in <see cref="ShadingModel.DynamicOptions"/> and <see cref="ShaderOption.Choices"/> (ShaderSelector::WriteDynamicKey 0x7100769760).</summary>
    public void SetDynamic(int option, int choice) { var o = Model.DynamicOptions[option]; o.Write(o.IsBranch ? _dynamicBranches : _dynamic, choice, true); }
    public string GetStatic(string option) => Get(Model.StaticOptions, Model.StaticNames, option, _key, _branches, false);
    public string GetDynamic(string option) => Get(Model.DynamicOptions, Model.DynamicNames, option, _dynamic, _dynamicBranches, true);
    private static string Get(IReadOnlyList<ShaderOption> all, NameTable names, string option, uint[] key, uint[] branches, bool isDynamic)
    {
        if (names.IndexOf(option) is not (>= 0 and var i)) throw new KeyNotFoundException($"the shading model has no option {option}");
        int c = all[i].Read(all[i].IsBranch ? branches : key, isDynamic); return c < all[i].Choices.Count ? all[i].Choices[c] : "";
    }

    /// <summary>The program that the game takes, null if there is none for these choices (ShaderSelector::UpdateVariation 0x7100769830).</summary>
    public ModelShaderProgram? FindProgram() => Model.FindIndex(Model.FindRange(_key), _dynamic) is >= 0 and var i ? Model.GetProgram(i) : null;
    /// <summary>All programs for the static choices.</summary>
    public IEnumerable<ModelShaderProgram> FindPrograms() { var (first, end) = Model.FindRange(_key); return Enumerable.Range(first, end - first).Select(Model.GetProgram); }

    internal ReadOnlySpan<uint> StaticKey => _key; internal ReadOnlySpan<uint> DynamicKey => _dynamic; internal ReadOnlySpan<uint> StaticBranches => _branches;
}

/// <summary>A file with the shaders of models, "Shader/material.….bfsha" (nn::g3d2::ResShaderFile). A material names the file: <see cref="Material.ShaderArchive"/>.</summary>
public sealed class ShaderArchive
{
    private readonly NameTable _names;

    /// <summary>nn::g3d2::ResShaderFile::ResCast (0x7100769e78); the game does not look at the version.</summary>
    public ShaderArchive(ReadOnlyMemory<byte> data)
    {
        if (data.Length < 0x40 || !data.Span[..8].SequenceEqual("FSHA    "u8)) throw new ResourceLoadException("not a shader archive (FSHA)");
        (Name, Path, _names, Models) = ShaderFile.Guard(() =>
        {
            var f = new ModelBinary(data, null); int a = f.At(0x20);
            return (f.Text(a), f.Text(a + 8), f.Names(a + 0x18), (IReadOnlyList<ShadingModel>)f.List(f.At(a + 0x10), f.U16(a + 0x40), 0x100, o => new ShadingModel(f, o)));
        });
    }
    public string Name { get; }
    /// <summary>The folder it was built in. Empty in the game's files.</summary>
    public string Path { get; }
    public IReadOnlyList<ShadingModel> Models { get; }
    /// <summary>gsys::ModelShaderArchive::searchModelShader (0x7100769f94)</summary>
    public ShadingModel? Find(string name) => _names.IndexOf(name) is >= 0 and var i && i < Models.Count ? Models[i] : null;
    /// <summary>The shading model of a material (gsys::ModelResource::searchModelShader 0x7100763c64).</summary>
    public ShadingModel? Find(Material material) => ((material.RenderState.Flags & MaterialFlags.OverrideShader) != 0 ? Find(material.ShadingModel + "_override") : null) ?? Find(material.ShadingModel);
    public override string ToString() => Name;
}
