using System.Text;

namespace MSysROMSharp.Byml;

/// <summary>
/// A materialized, mutable BYML tree for tools that want plain objects instead of iterators. It is
/// built entirely through <see cref="ByamlIter"/>, so it sees the data the way the engine does.
/// Dictionaries keep the order the engine iterates them in (remap order for 0xC4); hash
/// dictionaries are keyed by their hash bytes in hex.
/// </summary>
public sealed class ByamlNode
{
    public ByamlNodeType Type { get; set; }
    public object? Value { get; set; }

    public bool IsDictionary => Value is ByamlDictionary;
    public bool IsArray => Value is List<ByamlNode>;

    public ByamlDictionary AsDictionary => (ByamlDictionary)Value!;
    public List<ByamlNode> AsArray => (List<ByamlNode>)Value!;

    public ByamlNode(ByamlNodeType type, object? value) { Type = type; Value = value; }

    public static ByamlNode Null() => new(ByamlNodeType.Null, null);
    public static ByamlNode Dictionary() => new(ByamlNodeType.Dictionary, new ByamlDictionary());
    public static ByamlNode Array() => new(ByamlNodeType.Array, new List<ByamlNode>());

    public ByamlNode? this[string key] => Value is ByamlDictionary d && d.TryGetValue(key, out var n) ? n : null;
    public ByamlNode? this[int index] => Value is List<ByamlNode> a && index >= 0 && index < a.Count ? a[index] : null;

    public static ByamlNode FromIter(ByamlIter it)
    {
        byte t = it.Type;
        if (!it.IsValid) return Null();
        if (ByamlNodeTypeInfo.IsArray(t))
        {
            var list = new List<ByamlNode>(it.Size);
            foreach (var child in it.Elements()) list.Add(FromIter(child));
            return new ByamlNode(ByamlNodeType.Array, list);
        }
        if (ByamlNodeTypeInfo.IsKeyedDictionary(t) || ByamlNodeTypeInfo.IsHashDictionary(t))
        {
            var dict = new ByamlDictionary();
            foreach (var (k, v) in it.Pairs()) dict[k] = FromIter(v);
            return new ByamlNode(ByamlNodeTypeInfo.IsHashDictionary(t) ? (ByamlNodeType)(t & 0xF0) : ByamlNodeType.Dictionary, dict);
        }
        var d = it.AsData;
        switch (t)
        {
            case 0xA0: return new ByamlNode(ByamlNodeType.String, it.TryGetString(out var s) ? s : "");
            case 0xA1:
            case 0xA2:
                it.TryGetBinary(d, out var bin, out var align);
                return new ByamlNode((ByamlNodeType)t, t == 0xA2 ? new ByamlAlignedBinary(bin.ToArray(), align) : bin.ToArray());
            case 0xD0: return new ByamlNode(ByamlNodeType.Bool, d.Value != 0);
            case 0xD1: return new ByamlNode(ByamlNodeType.Int, unchecked((int)d.Value));
            case 0xD2: return new ByamlNode(ByamlNodeType.Float, BitConverter.UInt32BitsToSingle(d.Value));
            case 0xD3: return new ByamlNode(ByamlNodeType.UInt, d.Value);
            // The game only reads 64-bit numbers as unsigned. The tree keeps what the file says.
            case 0xD4: return new ByamlNode(ByamlNodeType.Int64, unchecked((long)it.Document!.U64((int)d.Value)));
            case 0xD5: return new ByamlNode(ByamlNodeType.UInt64, it.Document!.U64((int)d.Value));
            case 0xD6: return new ByamlNode(ByamlNodeType.Double, BitConverter.UInt64BitsToDouble(it.Document!.U64((int)d.Value)));
            case 0xFF: return Null();
            default: return new ByamlNode((ByamlNodeType)t, d.Value);
        }
    }

    /// <summary>Deep copy.</summary>
    public ByamlNode Clone() => Value switch
    {
        ByamlDictionary d => new ByamlNode(Type, d.Clone()),
        List<ByamlNode> a => new ByamlNode(Type, a.Select(n => n.Clone()).ToList()),
        byte[] b => new ByamlNode(Type, (byte[])b.Clone()),
        _ => new ByamlNode(Type, Value),
    };

    /// <summary>Readable YAML-like dump (for debugging; not a round-trippable text format).</summary>
    public string ToDebugString()
    {
        var sb = new StringBuilder();
        Write(sb, 0);
        return sb.ToString();
    }

    private void Write(StringBuilder sb, int indent)
    {
        string pad = new(' ', indent * 2);
        switch (Value)
        {
            case ByamlDictionary d:
                if (d.Count == 0) { sb.Append("{}\n"); return; }
                sb.Append('\n');
                foreach (var (k, v) in d)
                {
                    sb.Append(pad).Append(k).Append(':');
                    if (v.Value is ByamlDictionary or List<ByamlNode>) v.Write(sb, indent + 1);
                    else { sb.Append(' '); v.Write(sb, indent + 1); }
                }
                return;
            case List<ByamlNode> a:
                if (a.Count == 0) { sb.Append("[]\n"); return; }
                sb.Append('\n');
                foreach (var v in a)
                {
                    sb.Append(pad).Append('-');
                    if (v.Value is ByamlDictionary or List<ByamlNode>) v.Write(sb, indent + 1);
                    else { sb.Append(' '); v.Write(sb, indent + 1); }
                }
                return;
            case string s: sb.Append('"').Append(s).Append("\"\n"); return;
            case byte[] b: sb.Append("!binary ").Append(b.Length).Append(" bytes\n"); return;
            case ByamlAlignedBinary ab: sb.Append("!binary ").Append(ab.Data.Length).Append(" bytes align ").Append(ab.Alignment).Append('\n'); return;
            case float f: sb.Append(f.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('\n'); return;
            case double dd: sb.Append(dd.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(" !f64\n"); return;
            case uint u: sb.Append(u).Append(" !u\n"); return;
            case long l: sb.Append(l).Append(" !l\n"); return;
            case ulong ul: sb.Append(ul).Append(" !ul\n"); return;
            case bool bo: sb.Append(bo ? "true" : "false").Append('\n'); return;
            case null: sb.Append("null\n"); return;
            default: sb.Append(Value).Append('\n'); return;
        }
    }

    public override string ToString() => Value switch
    {
        ByamlDictionary d => $"{{dict x{d.Count}}}",
        List<ByamlNode> a => $"[array x{a.Count}]",
        null => "null",
        _ => Value.ToString() ?? "",
    };
}

public sealed record ByamlAlignedBinary(byte[] Data, uint Alignment);

/// <summary>Insertion-ordered string → node map.</summary>
public sealed class ByamlDictionary : IEnumerable<KeyValuePair<string, ByamlNode>>
{
    private readonly List<string> _order = new();
    private readonly Dictionary<string, ByamlNode> _map = new(StringComparer.Ordinal);

    public int Count => _order.Count;
    public IEnumerable<string> Keys => _order;

    public ByamlNode this[string key]
    {
        get => _map[key];
        set
        {
            if (!_map.ContainsKey(key)) _order.Add(key);
            _map[key] = value;
        }
    }

    public bool TryGetValue(string key, out ByamlNode node) => _map.TryGetValue(key, out node!);
    public bool ContainsKey(string key) => _map.ContainsKey(key);

    public bool Remove(string key)
    {
        if (!_map.Remove(key)) return false;
        _order.Remove(key);
        return true;
    }

    public ByamlDictionary Clone()
    {
        var c = new ByamlDictionary();
        foreach (var k in _order) c[k] = _map[k].Clone();
        return c;
    }

    public IEnumerator<KeyValuePair<string, ByamlNode>> GetEnumerator()
    {
        foreach (var k in _order) yield return new(k, _map[k]);
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
