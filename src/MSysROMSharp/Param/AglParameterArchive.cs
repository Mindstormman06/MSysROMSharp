using System.Buffers.Binary;
using System.Text;
using MSysROMSharp.Hashing;
using MSysROMSharp.IO;

namespace MSysROMSharp.Param;

/// <summary>The type of a parameter in an <see cref="AglParameterArchive"/> (agl::utl::ParameterBase::ParameterType).</summary>
public enum AglParameterType
{
    Bool, Float, Int, Vector2, Vector3, Vector4, Color, String32, String64, Curve1, Curve2, Curve3, Curve4, IntBuffer, FloatBuffer, String256, Quaternion, UInt, UIntBuffer, Binary, StringReference,
}

/// <summary>
/// A parameter archive (AAMP), as agl::utl::ResParameterArchive (0x7100ef61c8) of the exe reads it: lists of objects of parameters, all named by a CRC32.
/// The game looks at neither the magic nor the version.
/// </summary>
public sealed class AglParameterArchive
{
    internal ReadOnlyMemory<byte> Data { get; }
    public AglParameterList Root { get; }

    /// <exception cref="NotSupportedException">The archive is big-endian, or its text is Shift JIS. The game converts those; it has none.</exception>
    public AglParameterArchive(ReadOnlyMemory<byte> data)
    {
        Data = data; if (data.Length < 0x30) throw new ResourceLoadException("A parameter archive ends early");
        if ((U32(8) & 3) != 3) throw new NotSupportedException("A big-endian parameter archive, or one with text in Shift JIS");
        Root = new AglParameterList(this, checked((int)U32(0x14) + 0x30));
    }

    internal uint U32(int at) => (uint)at <= (uint)(Data.Length - 4) ? BinaryPrimitives.ReadUInt32LittleEndian(Data.Span[at..]) : throw new ResourceLoadException("A parameter archive ends early");

    /// <summary>A reference to entries: how far from the owner, and how many.</summary>
    internal (int At, int Count) Entries(int owner, int field) => U32(field) is var v ? (owner + (int)(v << 2 & 0x3fffc), (int)(v >> 16)) : default;
}

/// <summary>A list of an <see cref="AglParameterArchive"/>: other lists, and objects.</summary>
public readonly struct AglParameterList
{
    private readonly AglParameterArchive _file; private readonly int _at;
    internal AglParameterList(AglParameterArchive file, int at) { _file = file; _at = at; }

    public uint NameHash => _file.U32(_at);
    /// <summary>Its name, null if the game doesn't know it (<see cref="AglNames"/>).</summary>
    public string? Name => AglNames.Find(NameHash);
    public IEnumerable<AglParameterList> Lists { get { var f = _file; var (at, n) = f.Entries(_at, _at + 4); return Enumerable.Range(0, n).Select(i => new AglParameterList(f, at + i * 12)); } }
    public IEnumerable<AglParameterObject> Objects { get { var f = _file; var (at, n) = f.Entries(_at, _at + 8); return Enumerable.Range(0, n).Select(i => new AglParameterObject(f, at + i * 8)); } }

    /// <summary>The first list of a name, null if there is none.</summary>
    public AglParameterList? List(string name) { uint h = Crc32.Compute(name); foreach (var l in Lists) if (l.NameHash == h) return l; return null; }
    /// <summary>The first object of a name, null if there is none.</summary>
    public AglParameterObject? Object(string name) { uint h = Crc32.Compute(name); foreach (var o in Objects) if (o.NameHash == h) return o; return null; }
}

/// <summary>An object of an <see cref="AglParameterArchive"/>: a number of parameters.</summary>
public readonly struct AglParameterObject
{
    private readonly AglParameterArchive _file; private readonly int _at;
    internal AglParameterObject(AglParameterArchive file, int at) { _file = file; _at = at; }

    public uint NameHash => _file.U32(_at);
    /// <summary>Its name, null if the game doesn't know it (<see cref="AglNames"/>).</summary>
    public string? Name => AglNames.Find(NameHash);
    public IEnumerable<AglParameter> Parameters { get { var f = _file; var (at, n) = f.Entries(_at, _at + 4); return Enumerable.Range(0, n).Select(i => new AglParameter(f, at + i * 8)); } }
    /// <summary>The first parameter of a name, null if there is none (ResParameterObj::searchIndex).</summary>
    public AglParameter? Parameter(string name) => Find(Crc32.Compute(name));
    internal AglParameter? Find(uint hash) { foreach (var p in Parameters) if (p.NameHash == hash) return p; return null; }
}

/// <summary>A parameter of an <see cref="AglParameterArchive"/>.</summary>
public readonly struct AglParameter
{
    private readonly AglParameterArchive _file; private readonly int _at;
    internal AglParameter(AglParameterArchive file, int at) { _file = file; _at = at; }

    public uint NameHash => _file.U32(_at);
    /// <summary>Its name, null if the game doesn't know it (<see cref="AglNames"/>).</summary>
    public string? Name => AglNames.Find(NameHash);
    public AglParameterType Type => (AglParameterType)(_file.U32(_at + 4) >> 24);
    private int DataAt => checked(_at + (int)((_file.U32(_at + 4) & 0xffffff) << 2));

    /// <summary>The bytes of the value (the size is by agl::utl::ResParameter::getDataSize), text with its end.</summary>
    public ReadOnlyMemory<byte> Data
    {
        get
        {
            int at = DataAt, size = Type switch
            {
                AglParameterType.Bool or AglParameterType.Float or AglParameterType.Int or AglParameterType.UInt => 4, AglParameterType.Vector2 => 8, AglParameterType.Vector3 => 12,
                AglParameterType.Vector4 or AglParameterType.Color or AglParameterType.Quaternion => 16,
                AglParameterType.String32 or AglParameterType.String64 or AglParameterType.String256 or AglParameterType.StringReference => CString.Length(_file.Data.Span, at) + 1,
                AglParameterType.Curve1 => 0x80, AglParameterType.Curve2 => 0x100, AglParameterType.Curve3 => 0x180, AglParameterType.Curve4 => 0x200,
                AglParameterType.IntBuffer or AglParameterType.FloatBuffer or AglParameterType.UIntBuffer => checked((int)_file.U32(at - 4) * 4), AglParameterType.Binary => checked((int)_file.U32(at - 4)), _ => 0,
            };
            return (uint)at <= (uint)_file.Data.Length && size <= _file.Data.Length - at ? _file.Data.Slice(at, size) : throw new ResourceLoadException("A parameter archive ends early");
        }
    }

    /// <summary>The bytes at the value up to the first 0, for text.</summary>
    internal ReadOnlySpan<byte> TextBytes => CString.Bytes(_file.Data.Span, DataAt);
    internal bool Flag => _file.U32(DataAt) != 0;
    public string Text => Encoding.UTF8.GetString(TextBytes);
}

/// <summary>The parameters that the game has for an object, and takes from an archive (agl::utl::IParameterObj).</summary>
internal sealed class AglObject
{
    public sealed record Field(string Name, AglParameterType Type, byte[] Default) { public uint Hash { get; } = Crc32.Compute(Name); }

    public uint NameHash { get; }
    public List<Field> Fields { get; }
    public List<byte[]> Values { get; }
    /// <summary>What the object does after it took over values (postRead_).</summary>
    public Action? Applied { get; init; }

    public AglObject(string name, IEnumerable<Field> fields) { NameHash = Crc32.Compute(name); Fields = [.. fields]; Values = [.. Fields.Select(f => (byte[])f.Default.Clone())]; }
    public void Add(Field f) { Fields.Add(f); Values.Add((byte[])f.Default.Clone()); }

    /// <summary>applyResParameterObj_: a parameter that is missing keeps its value. The types do not have to match.</summary>
    public void Apply(AglParameterObject o)
    {
        for (int i = 0; i < Fields.Count; i++)
        {
            if (o.Find(Fields[i].Hash) is not { } p) continue;
            if (Fields[i].Type == AglParameterType.Bool) Values[i][0] = p.Flag ? (byte)1 : (byte)0;
            else if (Fields[i].Type == AglParameterType.StringReference) Values[i] = p.TextBytes.ToArray();
            else { var d = p.Data.Span; d[..Math.Min(d.Length, Values[i].Length)].CopyTo(Values[i]); }
        }
        Applied?.Invoke();
    }

    public byte[] this[string name] => Values[Fields.FindIndex(f => f.Name == name)];
    public int Int(string name) => BinaryPrimitives.ReadInt32LittleEndian(this[name]);
    public float Float(string name) => BinaryPrimitives.ReadSingleLittleEndian(this[name]);
    public bool Bool(string name) => this[name][0] != 0;
    public string Text(string name) => Encoding.UTF8.GetString(this[name]);
    public T Read<T>(string name) where T : unmanaged => System.Runtime.InteropServices.MemoryMarshal.Read<T>(this[name]);
    public void Write<T>(string name, in T value) where T : unmanaged => System.Runtime.InteropServices.MemoryMarshal.Write(this[name], value);

    public static Field I(string name, int value) => new(name, AglParameterType.Int, BitConverter.GetBytes(value));
    public static Field F(string name, float value) => new(name, AglParameterType.Float, BitConverter.GetBytes(value));
    public static Field B(string name, bool value) => new(name, AglParameterType.Bool, [value ? (byte)1 : (byte)0]);
    public static Field S(string name, string value) => new(name, AglParameterType.StringReference, Encoding.UTF8.GetBytes(value));
    public static Field V(string name, AglParameterType type, params float[] value) => new(name, type, [.. value.SelectMany(BitConverter.GetBytes)]);
}
