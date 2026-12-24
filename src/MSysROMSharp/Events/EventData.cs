using System.Buffers.Binary;
using System.Text;

namespace MSysROMSharp.Events;

/// <summary>
/// The memory of an event flow file, after ore::RelocationTable::Relocate (0x710000065c) has made pointers of the offsets that the table in
/// the file names. An offset that it does not name stays a small number, at which there is nothing, as in the game.
/// </summary>
internal sealed class EventData
{
    /// <summary>Where the file is taken to be. In the lower half, too, it is not 0: a pointer that the table names twice then leads outside of the file, as in the game.</summary>
    public const long Start = 0x7612345000;
    private readonly byte[] _b;

    /// <summary>evfl::ResEventFlowFile::ResCast (0x7100cd12b4). It looks neither at the magic nor at the version.</summary>
    public EventData(ReadOnlySpan<byte> file)
    {
        _b = file.ToArray();
        if ((U16(Start + 0x14) & 1) != 0) return;
        int at = I32(Start + 0x18); if (at == 0) throw new ResourceLoadException("Broken event flow file: no relocation table, which the game takes for granted");
        long table = Start + at, all = table - I32(table + 4); int sections = I32(table + 8);
        for (int i = 0; i < sections; i++)
        {
            long s = table + i * 0x18L, own = I64(s + 0x10), from = own != 0 ? own - I32(s + 0x18) : all; int first = I32(s + 0x20), count = I32(s + 0x24);
            if (count <= 0) continue;
            for (long k = first; k < unchecked(first + count); k++)
            {
                long e = table + sections * 0x18L + 0x10 + k * 8, slot = all + I32(e); int mask = I32(e + 4);
                for (int n = 0; n < 32; n++) if ((mask >> n & 1) != 0) { long p = slot + n * 8; int v = I32(p); BinaryPrimitives.WriteInt64LittleEndian(_b.AsSpan(At(p, 8)), v == 0 ? 0 : from + v); }
            }
        }
    }

    private int At(long address, int size)
    {
        long o = address - Start; return o >= 0 && o <= _b.Length - size ? (int)o : throw new ResourceLoadException("Broken event flow file: something in it lies outside of it");
    }

    public byte U8(long a) => _b[At(a, 1)];
    public ushort U16(long a) => BinaryPrimitives.ReadUInt16LittleEndian(_b.AsSpan(At(a, 2)));
    public int I32(long a) => BinaryPrimitives.ReadInt32LittleEndian(_b.AsSpan(At(a, 4)));
    public float F32(long a) => BitConverter.Int32BitsToSingle(I32(a));
    public long I64(long a) => BinaryPrimitives.ReadInt64LittleEndian(_b.AsSpan(At(a, 8)));
    public ReadOnlyMemory<byte> Bytes(long a, int size) => _b.AsMemory(At(a, size), size);

    /// <summary>A text: its length in two bytes, then the text.</summary>
    public ReadOnlyMemory<byte> Text(long a) => Bytes(a + 2, U16(a));
    /// <summary>The text that a pointer leads to.</summary>
    public string TextAt(long pointer) => Decode(Text(I64(pointer)).Span);

    public static string Decode(ReadOnlySpan<byte> s) => Encoding.UTF8.GetString(s);
    /// <summary>Up to the first 0, as sead takes a text.</summary>
    public string Terminated(long a) => Decode(TerminatedBytes(a).Span);
    public ReadOnlyMemory<byte> TerminatedBytes(long a) { int o = At(a, 1), n = _b.AsSpan(o).IndexOf((byte)0); return n < 0 ? throw new ResourceLoadException("Broken event flow file: a text without an end") : _b.AsMemory(o, n); }

    /// <summary>As evfl compares: the lengths, then the texts up to a 0 in both.</summary>
    public static bool Same(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) { if (a[i] != b[i]) return false; if (a[i] == 0) break; }
        return true;
    }
}

/// <summary>Names and their numbers ("DIC "): a tree in which the bits of a name lead to the only entry it can be.</summary>
public sealed class EventDictionary
{
    private readonly EventData _d;
    private readonly long _at;
    internal EventDictionary(EventData d, long at) { _d = d; _at = at; }

    public int Count => _d.I32(_at + 4);
    /// <summary>The name with a number from 0 on.</summary>
    public string this[int index] => EventData.Decode(NameBytes(index).Span);
    internal ReadOnlyMemory<byte> NameBytes(int index) => _d.Text(NameAddress(index));
    internal long NameAddress(int index) => _d.I64(_at + 0x20 + index * 0x10L);

    /// <summary>The number of a name, or -1.</summary>
    public int IndexOf(string name) => Find(Encoding.UTF8.GetBytes(name));

    internal int Find(ReadOnlySpan<byte> name) { int i = Leaf(name); return EventData.Same(name, NameBytes(i).Span) ? i : -1; }

    /// <summary>The entry that the bits of a name lead to, whatever it is called.</summary>
    internal int Leaf(ReadOnlySpan<byte> name)
    {
        long node = _at + 8; int bit = _d.I32(node), i = _d.U16(node + 4);
        while (true)
        {
            node = _at + 8 + i * 0x10L; int next = _d.I32(node); if (next <= bit) return i - 1;
            int side = (uint)(next >> 3) < (uint)name.Length ? name[name.Length + ~(next >> 3)] >> (next & 7) & 1 : 0;
            bit = next; i = _d.U16(node + 4 + side * 2);
        }
    }
}
