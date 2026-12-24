using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace MSysROMSharp.Models;

/// <summary>The bytes of a model file, with the strings it takes from <see cref="ModelFile.ExternalStringPath"/>.</summary>
internal sealed class ModelBinary(ReadOnlyMemory<byte> data, ModelBinary? strings)
{
    private readonly Dictionary<int, string> _texts = new();
    /// <summary>For "Shader/ExternalBinaryString.bfres": hash to text, and what the game takes if a hash is not there (+0xd0).</summary>
    private Dictionary<ulong, string>? _hashes;
    private string _noText = "";

    public ReadOnlyMemory<byte> Data => data;
    public ReadOnlySpan<byte> Span => data.Span;
    public byte B(int o) => data.Span[o];
    public short S16(int o) => BinaryPrimitives.ReadInt16LittleEndian(data.Span[o..]);
    public ushort U16(int o) => BinaryPrimitives.ReadUInt16LittleEndian(data.Span[o..]);
    public int I(int o) => BinaryPrimitives.ReadInt32LittleEndian(data.Span[o..]);
    public uint U(int o) => BinaryPrimitives.ReadUInt32LittleEndian(data.Span[o..]);
    public ulong U64(int o) => BinaryPrimitives.ReadUInt64LittleEndian(data.Span[o..]);
    public float F(int o) => BinaryPrimitives.ReadSingleLittleEndian(data.Span[o..]);
    public Vector3 V3(int o) => new(F(o), F(o + 4), F(o + 8));
    /// <summary>What a pointer points to. 0: nothing.</summary>
    public int At(int o) => U64(o) is var p && p < (ulong)data.Length ? (int)p : throw new ResourceLoadException("Broken model file: a pointer goes outside of it");
    /// <summary>The string a pointer points to: its length, then its text.</summary>
    public string Text(int o) => At(o) is 0 ? "" : TextAt(At(o));
    private string TextAt(int p)
    {
        lock (_texts) return _texts.TryGetValue(p, out var s) ? s : _texts[p] = Encoding.UTF8.GetString(data.Span.Slice(p + 2, U16(p)));
    }

    public List<T> List<T>(int first, int count, int stride, Func<int, T> read)
    {
        if (count < 0 || (long)count * stride > data.Length) throw new ResourceLoadException("Broken model file: a count is larger than the file");
        var l = new List<T>(count); for (int i = 0; i < count; i++) l.Add(read(first + stride * i)); return l;
    }

    /// <summary>A name that nn::g3d2::ResFile::RelocateExternalStrings (0x710075c474) puts in: the file has its hash.</summary>
    public string External(int o)
    {
        if (strings == null) return Text(o);
        strings.ReadHashes();
        return strings._hashes!.GetValueOrDefault(U64(o), strings._noText);
    }

    /// <summary>A table with names. If its first entry has none, the names are external ones; <paramref name="names"/>: they come from there.</summary>
    public NameTable Names(int o, IReadOnlyList<string>? names = null)
    {
        int d = At(o); if (d == 0) return NameTable.Empty;
        bool external = strings != null && U64(d + 0x10) == 0; int count = I(d + 4);
        return new(List(d + 8, count + 1, 0x10, e => (I(e), U16(e + 4), U16(e + 6))),
            List(d + 0x20, count, 0x10, e => 0).Select((_, i) => !external ? Text(d + 0x20 + i * 0x10) : names?[i] ?? External(d + 0x20 + i * 0x10)).ToList());
    }

    private void ReadHashes()
    {
        lock (_texts) { if (_hashes != null) return; }
        int hashes = At(0xb8), d = At(0xc0), count = I(d + 4); var all = new Dictionary<ulong, string>();
        // the search takes the first of equal ones
        for (int i = 0; i < count; i++) all.TryAdd(U64(hashes + 8 * i), Text(d + 0x20 + 0x10 * i));
        lock (_texts) { _noText = Text(0xd0); _hashes = all; }
    }
}

/// <summary>Names with a search tree (nn::util::ResDic).</summary>
public sealed class NameTable : IReadOnlyList<string>
{
    internal static readonly NameTable Empty = new([], []);
    private readonly List<(int Bit, ushort Left, ushort Right)> _nodes;
    private readonly List<string> _names;

    internal NameTable(List<(int, ushort, ushort)> nodes, List<string> names) { _nodes = nodes; _names = names; }

    public int Count => _names.Count;
    /// <summary>The file has the table, even if it is empty.</summary>
    internal bool HasTree => _nodes.Count != 0;
    public string this[int index] => _names[index];
    public IEnumerator<string> GetEnumerator() => _names.GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _names.GetEnumerator();

    /// <summary>The place of a name, or -1, found as nn::util::ResDic::FindIndex finds it.</summary>
    /// <exception cref="ResourceLoadException">The search goes on outside of the table.</exception>
    public int IndexOf(string name)
    {
        if (_nodes.Count == 0) return -1;
        var key = Encoding.UTF8.GetBytes(name);
        int bit = _nodes[0].Bit, at = _nodes[0].Left;
        for (int steps = 0; ; steps++)
        {
            if (at >= _nodes.Count || steps > _nodes.Count) throw new ResourceLoadException("Broken model file: the search for a name leaves its table");
            var n = _nodes[at]; if (bit >= n.Bit) break;
            int from = n.Bit >> 3;
            at = from >= 0 && from < key.Length && (key[key.Length - 1 - from] >> (n.Bit & 7) & 1) != 0 ? n.Right : n.Left; bit = n.Bit;
        }
        return at > 0 && _names[at - 1] == name ? at - 1 : -1;
    }
}
