using MSysROMSharp.Models;

namespace MSysROMSharp.Shaders;

/// <summary>The stages of a shader, in the order of nn::gfx::ShaderStage.</summary>
public enum ShaderStage { Vertex, Hull, Domain, Geometry, Pixel, Compute }

/// <summary>What a shader can be asked the place of (nn::gfx::ShaderInterfaceType).</summary>
public enum ShaderInterface { Input, Output, Sampler, ConstantBuffer, UnorderedAccessBuffer, Image }

/// <summary>What a program is made of: the exe has one of them for each variation, and takes the binary if there is one.</summary>
public enum ShaderCodeType { Binary, Intermediate, Source }

/// <summary>One stage of a program: what the graphics driver gets (nvn::ShaderData).</summary>
public sealed class ShaderStageCode
{
    internal ShaderStageCode(ModelBinary f, int o)
    {
        int control = f.At(o + 8), code = f.At(o + 0x10); Code = f.Data.Slice(code, checked((int)f.U(o + 0x18))); Control = f.Data.Slice(control, checked((int)f.U(o + 0x1c)));
        ScratchMemorySize = f.U(o + 0x28); ScratchMemorySizePerWarp = f.U(o + 0x2c);
        // a control part that is stored in pieces: ShaderImpl::Initialize puts it together
        if (f.At(o + 0x20) is > 0 and var pieces && f.At(pieces) is > 0 and var head)
        {
            var all = Control.ToArray(); void Put(int piece, int at, int size) { if (f.At(pieces + 8 * piece) is > 0 and var from) f.Span.Slice(from, size).CopyTo(all.AsSpan(at)); }
            f.Span.Slice(head, f.I(head + 0x14)).CopyTo(all); Put(1, f.I(head + 0x14), f.I(head + 0x18)); Put(4, f.I(head + 0x20), f.I(head + 0x1c));
            Put(2, f.I(head + 0x6f0), f.I(head + 0x6f4)); Put(3, f.I(head + 0x7c8), f.I(head + 0x7cc)); Put(5, f.I(head + 0x7e8), f.I(head + 0x7ec)); Control = all;
        }
    }
    /// <summary>The code for the graphics chip, with the constants behind it.</summary>
    public ReadOnlyMemory<byte> Code { get; }
    /// <summary>The part for the driver.</summary>
    public ReadOnlyMemory<byte> Control { get; }
    /// <summary>The memory that the stage needs for its variables and calls, on the whole chip and in one group of 32 threads. The exe does not look at them.</summary>
    public uint ScratchMemorySize { get; }
    public uint ScratchMemorySizePerWarp { get; }
}

/// <summary>A program (nn::gfx::ShaderInfo and what belongs to it).</summary>
public sealed class ShaderProgram
{
    // the tables 0x7103802510 and 0x7103802540 of the exe
    private static readonly int[] Tables = [0, 8, 0x10, 0x18, 0x20, 0x50], First = [-1, 0x28, 0x2c, 0x30, 0x34, 0x4c];
    private readonly ShaderStageCode?[] _stages = new ShaderStageCode?[6];
    private readonly (NameTable[] Names, int[][] Slots)?[] _tables = new (NameTable[], int[][])?[6];

    internal ShaderProgram(ModelBinary f, int o)
    {
        // 0x710247c0e0 (nn::gfx::detail::ShaderImpl::Initialize): the game's files have binaries only, for sources it would need a compiler
        if (f.B(o + 1) != 0) throw new NotSupportedException("a shader as source text; the game has none");
        IsSeparable = (f.B(o) & 2) != 0;
        for (int i = 0; i < 6; i++) if (f.At(o + 8 + 8 * i) is > 0 and var stage) _stages[i] = new(f, stage);
        if (!IsSeparable || f.At(o + 0x78) is not (> 0 and var tables)) return;
        for (int i = 0; i < 6; i++) if (f.At(tables + 8 * i) is > 0 and var t)
        {
            var names = Tables.Select(k => f.Names(t + k)).ToArray(); int slots = f.At(t + 0x38);
            _tables[i] = (names, names.Select((n, k) => n.Count == 0 ? [] : f.List(slots + 4 * (k == 0 ? 0 : f.I(t + First[k])), k != 0 && f.I(t + First[k]) < 0 ? 0 : n.Count, 4, f.I).ToArray()).ToArray());
        }
    }
    /// <summary>The stages can be put together with those of other programs. Only then the exe looks into the tables of names.</summary>
    public bool IsSeparable { get; }
    /// <summary>nn::gfx::ShaderInfo::GetShaderCodePtr (0x7100a98424). Null: the program does not have the stage.</summary>
    public ShaderStageCode? this[ShaderStage stage] => _stages[(int)stage];
    public IEnumerable<ShaderStage> Stages => Enum.GetValues<ShaderStage>().Where(s => this[s] != null);

    /// <summary>The names of one kind that a stage has, with their places.</summary>
    public IEnumerable<KeyValuePair<string, int>> GetSlots(ShaderStage stage, ShaderInterface kind) => _tables[(int)stage] is { } t ? t.Names[(int)kind].Select((n, i) => new KeyValuePair<string, int>(n, i < t.Slots[(int)kind].Length ? t.Slots[(int)kind][i] : -1)) : [];
    /// <summary>The place of a name, or -1 (nn::gfx::detail::ShaderImpl::GetInterfaceSlot 0x7100031014).</summary>
    public int GetSlot(ShaderStage stage, ShaderInterface kind, string name) => _tables[(int)stage] is { } t && t.Names[(int)kind].IndexOf(name) is >= 0 and var i && i < t.Slots[(int)kind].Length ? t.Slots[(int)kind][i] : -1;
}

/// <summary>
/// A file of compiled shaders ("BNSH", nn::gfx::ResShaderFile): in every <see cref="ShadingModel"/>, in the menus ("bgsh/__ArchiveShader.bnsh") and in the particle files.
/// </summary>
public sealed class ShaderFile
{
    private readonly ModelBinary _file; private readonly int _variations; private readonly ShaderProgram?[] _programs; private readonly object _lock = new();

    /// <summary>nn::gfx::ResShaderFile::ResCast (0x71022b080c); the game does not look at the version.</summary>
    public ShaderFile(ReadOnlyMemory<byte> data)
    {
        if (data.Length < 0x20 || !data.Span[..8].SequenceEqual("BNSH\0\0\0\0"u8)) throw new ResourceLoadException("not a file of compiled shaders (BNSH)");
        var f = _file = new(data, null); int c = Guard(() => f.U16(0x16)); int n;
        (TargetApiType, n, _variations) = Guard(() => (f.U16(c + 0x10), f.I(c + 0x1c), f.I(c + 0x1c) > 0 ? f.At(c + 0x20) : 0));
        if (n > 0 && n > data.Length / 0x40) throw new ResourceLoadException("Broken shader file: a count is larger than the file");
        _programs = new ShaderProgram?[Math.Max(n, 0)];
    }
    internal int IndexOfProgram(ShaderProgram p) { lock (_lock) return Array.IndexOf(_programs, p); }
    internal static T Guard<T>(Func<T> read)
    {
        try { return read(); }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException) { throw new ResourceLoadException("Broken shader file: something lies outside of it", e); }
    }
    /// <summary>What the shaders are for: 4 is the console's NVN.</summary>
    public int TargetApiType { get; }
    /// <summary>How many programs there are.</summary>
    public int Count => _programs.Length;
    /// <summary>A program.</summary>
    public ShaderProgram this[int index] => Get(index, ShaderCodeType.Binary) ?? throw new ResourceLoadException("the shader has no binary");
    /// <summary>A program of a type, null if there is none (the exe's table at 0x71041aa0f0). The game's files have binaries only.</summary>
    public ShaderProgram? Get(int index, ShaderCodeType type)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index); ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        int o = Guard(() => _file.At(_variations + 0x40 * index + type switch { ShaderCodeType.Binary => 0x10, ShaderCodeType.Intermediate => 8, _ => 0 })); if (o == 0) return null;
        if (type != ShaderCodeType.Binary) return Guard(() => new ShaderProgram(_file, o));
        lock (_lock) return _programs[index] ??= Guard(() => new ShaderProgram(_file, o));
    }
    /// <summary>The program at a pointer into this file.</summary>
    internal int IndexOf(int variation) => (variation - _variations) % 0x40 == 0 && (variation - _variations) / 0x40 is >= 0 and var i && i < Count ? i : throw new ResourceLoadException("Broken shader file: a program is not one of the file");
}
