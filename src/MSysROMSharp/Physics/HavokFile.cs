using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace MSysROMSharp.Physics;

/// <summary>
/// A Havok tagfile, as hkSerialize::TagfileReadFormat::inplace (0x710039ce90) of the exe loads it. The game uses the bytes of the file itself as the
/// objects: it looks up the types by name and hash among its own, and turns the numbers of items into addresses. This does the same,
/// but leaves the data as it is; <see cref="HavokValue"/> follows the links.
/// </summary>
public sealed class HavokFile
{
    /// <summary>What a link of the file points to: a number of objects of a type, one after the other.</summary>
    public readonly record struct Item(HavokType? Type, int Kind, int Offset, int Count);

    /// <summary>The objects, as the game has them after loading but for addresses. Offsets of values are offsets into this.</summary>
    public ReadOnlyMemory<byte> Data { get; private set; }
    /// <summary>All objects of the file, item 0 is none.</summary>
    public IReadOnlyList<Item> Items => _items;
    /// <summary>The first object, from which all others are reached. Null if the file has none.</summary>
    public HavokValue? Root { get; private set; }

    private Item[] _items = [];
    // where the file has links, in order, and to which item
    private int[] _linkOffsets = [], _linkItems = [];
    private Dictionary<int, int[]>? _itemsByOffset;

    private HavokFile() { }

    /// <summary>
    /// hkSerialize::Load::toVarInplace (0x7100d74510): loads a file. Null if the game refuses it, with the reason it logs.
    /// Bytes behind the file do not matter.
    /// </summary>
    /// <exception cref="NotSupportedException">The file has an object that the game treats further in a way this library does not know. No file of the game does.</exception>
    public static HavokFile? TryLoad(ReadOnlyMemory<byte> data, out string? error)
    {
        var f = new HavokFile();
        try { new Reader(f, data).Read(); error = null; return f; }
        catch (Refused e) { error = e.Message; return null; }
    }

    /// <summary>The first object, if it is of the type or one derived from it.</summary>
    public HavokValue? RootAs(HavokType wanted) => Root is { } r && r.Type.Extends(wanted) && (r.Type.Flags & 8) == 0 ? r : null;
    public HavokValue? RootAs(string wanted) => RootAs(HavokTypeTable.Default.Find(wanted) ?? throw new ArgumentException($"No type {wanted}"));

    /// <summary>
    /// hkRootLevelContainer::getRefVariant (0x7100731c30): the first object of the container at the root whose type has the name; for a place without an object,
    /// the name of the type in the container counts. Null if there is none.
    /// </summary>
    public HavokValue? Variant(string typeName)
    {
        if (RootAs("hkRootLevelContainer") is not { } root) return null;
        foreach (var v in root["namedVariants"].Elements) { var o = v["variant"].Target; if ((o is { } x ? x.Type.Name : v["className"].ToText()) == typeName) return o; }
        return null;
    }

    /// <summary>The item that the link at an offset points to: 0 for none, -1 if there is no link there.</summary>
    internal int LinkAt(int offset) => Array.BinarySearch(_linkOffsets, offset) is >= 0 and var i ? _linkItems[i] : -1;

    /// <summary>The object at an offset that is of a type or one derived from it. For pointers in files without links.</summary>
    internal HavokType ExactType(int offset, HavokType declared)
    {
        _itemsByOffset ??= _items.Select((x, i) => (x.Offset, i)).Skip(1).GroupBy(x => x.Offset).ToDictionary(g => g.Key, g => g.Select(x => x.i).ToArray());
        foreach (int i in _itemsByOffset.GetValueOrDefault(offset) ?? []) if (_items[i].Type is { } t && t.Extends(declared)) return t;
        return declared;
    }

    /// <summary>A part of the <see cref="Data"/>. The game does not check that a link stays inside of it.</summary>
    internal ReadOnlySpan<byte> Part(long at, long size) => at >= 0 && size <= Data.Length && at <= Data.Length - size ? Data.Span.Slice((int)at, (int)size) : throw Outside();
    internal int Place(long at) => at >= 0 && at <= Data.Length ? (int)at : throw Outside();
    private static ResourceLoadException Outside() => new("A Havok file has a link that leads out of it");

    /// <summary>The memory of the game after loading, if the data were at an address. For checks.</summary>
    internal byte[] Image(ulong address)
    {
        var d = Data.ToArray(); 
        foreach (var (o, type, item) in _links)
        {
            var x = _items[item]; var s = d.AsSpan(o); bool none = x.Kind == 0 || x is { Kind: 2, Count: 0 }; ulong at = none ? 0 : address + (uint)x.Offset;
            long distance = none ? 0 : (long)(at - address) - o; int count = none ? 0 : x.Count;
            switch (type.Link)
            {
                case HavokLink.Pointer or HavokLink.Text: BinaryPrimitives.WriteUInt64LittleEndian(s, at); break;
                case HavokLink.RelativePointer: BinaryPrimitives.WriteInt64LittleEndian(s, distance); break;
                case HavokLink.Array:
                    BinaryPrimitives.WriteUInt64LittleEndian(s, at); BinaryPrimitives.WriteInt32LittleEndian(s[8..], count); BinaryPrimitives.WriteInt32LittleEndian(s[12..], count | int.MinValue); break;
                case HavokLink.RelativeArray: BinaryPrimitives.WriteInt64LittleEndian(s, distance); BinaryPrimitives.WriteInt32LittleEndian(s[8..], count); break;
                case HavokLink.RelativeView: BinaryPrimitives.WriteInt32LittleEndian(s, (int)distance); BinaryPrimitives.WriteInt32LittleEndian(s[4..], count); break;
                case HavokLink.Nothing: BinaryPrimitives.WriteInt32LittleEndian(s, 0); break;
            }
        }
        return d;
    }
    private readonly List<(int Offset, HavokType Type, int Item)> _links = [];

    private sealed class Refused(string message) : Exception(message);

    /// <summary>hkSerialize::TagfileReadFormat::Impl.</summary>
    private sealed class Reader(HavokFile f, ReadOnlyMemory<byte> file)
    {
        private enum Section { None, Skip, Data, Type, Index, NativePointers, TypeStrings, FieldStrings, TypeIdentity, TypeHashes, RollingHash, Items, Patches, Unread }
        private readonly List<byte[]> _strings = [];
        private FileType?[] _types = []; private HavokType?[] _native = [];
        private byte[]? _copy;

        /// <summary>A type as the file names it.</summary>
        private sealed class FileType { public byte[] Name = []; public (byte Kind, FileType? Type, ulong Value)[] Arguments = []; }

        private static Refused Refuse(string why) => new(why);

        public void Read()
        {
            var s = file.Span; if (s.Length < 8) throw Refuse("Input does not appear to be a tagfile");
            uint head = BinaryPrimitives.ReadUInt32BigEndian(s); if (!s.Slice(4, 4).SequenceEqual("TAG0"u8)) throw Refuse("Input does not appear to be a tagfile");
            int end = (int)(head & 0x3fffffff); if (end > s.Length) throw Refuse("Error in input stream.");
            Sections(8, end, false, name => name switch
            {
                "SDKV" => Section.Skip, "DATA" => Section.Data, "TYPE" => Section.Type, "INDX" => Section.Index, "TCRF" or "TCID" => Section.Unread, _ => Section.None,
            });
            if (_copy != null) f.Data = _copy;
            if (f._items.Length < 2) return;
            var root = f._items[1];
            if (root is { Kind: 0 } || root.Type == null || root is { Kind: 2, Count: 0 }) return;
            f.Root = new HavokValue(f, root.Type, root.Offset);
        }

        private void Sections(int at, int end, bool inner, Func<string, Section> table)
        {
            var seen = new HashSet<string>(); var s = file.Span;
            while (at < end)
            {
                if (end - at < 8) throw Refuse("IO error");
                int size = (int)(BinaryPrimitives.ReadUInt32BigEndian(s[at..]) & 0x3fffffff); string name = Encoding.Latin1.GetString(s.Slice(at + 4, 4)); var kind = table(name);
                if (kind == Section.None) throw Refuse($"Unexpected section {name}");
                if (!seen.Add(name)) throw Refuse("Duplicate section");
                if (size < 8 || at + size > end) throw Refuse("Error in input stream.");
                Handle(kind, name, at + 8, at + size); at += size;
            }
        }

        private void Handle(Section kind, string name, int at, int end)
        {
            var s = file.Span[at..end];
            switch (kind)
            {
                case Section.Skip: break;
                case Section.Data: f.Data = file[at..end]; break;
                case Section.Type:
                    Sections(at, end, true, n => n switch
                    {
                        "TPTR" => Section.NativePointers, "TST1" or "TSTR" => Section.TypeStrings, "FST1" or "FSTR" => Section.FieldStrings, "TNA1" or "TNAM" => Section.TypeIdentity,
                        "THSH" => Section.TypeHashes, "TSHA" => Section.RollingHash, "TBDY" or "TBOD" or "TPAD" => Section.Skip, "AST1" or "ASTR" or "TPRO" or "TPHS" or "TSEQ" => Section.Unread, _ => Section.None,
                    });
                    break;
                case Section.Index: Sections(at, end, true, n => n switch { "ITEM" => Section.Items, "PTCH" => Section.Patches, _ => Section.None }); break;
                case Section.NativePointers:
                    if (s.Length % 8 != 0) throw Refuse("NATIVE_POINTERS section has the wrong size");
                    if (s.IndexOfAnyExcept((byte)0) >= 0) throw Refuse("Buffer already inplace loaded");
                    if (_native.Length < s.Length / 8) Array.Resize(ref _native, s.Length / 8);
                    break;
                case Section.TypeStrings: for (int i; (i = s.IndexOf((byte)0)) >= 0; s = s[(i + 1)..]) _strings.Add(s[..i].ToArray()); break;
                case Section.FieldStrings: break;   // only for the layout of types, which the game does not take from a file that it loads in place
                case Section.TypeIdentity: Identity(s); break;
                case Section.TypeHashes: Hashes(s); break;
                case Section.RollingHash:       // 0x71003911f4: the number before, and the new one, which nothing uses
                    if (s.Length < 8) throw Refuse("Error in input stream.");
                    if (BinaryPrimitives.ReadUInt32LittleEndian(s) != 0) throw Refuse("Read format has lost sync: invalid previous type rolling hash");
                    if (s.Length > 8) throw Refuse("Oversized type rolling hash section (TSHA)."); break;
                case Section.Items: Items(s); break;
                case Section.Patches: Patches(s); break;
                case Section.Unread: throw new NotSupportedException($"A Havok file with a section {name}");
            }
        }

        /// <summary>hkSerialize::readUintVle64 (0x710010e884).</summary>
        private static ulong Number(ref ReadOnlySpan<byte> s)
        {
            if (s.IsEmpty) throw Refuse("Error in input stream.");
            int b = s[0], n = b < 0x80 ? 1 : b < 0xc0 ? 2 : b < 0xe0 ? 3 : b < 0xe8 ? 4 : b < 0xf0 ? 5 : b < 0xf8 ? 8 : b == 0xf8 ? 6 : b == 0xf9 ? 9 : throw Refuse("Error in input stream.");
            if (s.Length < n) throw Refuse("Error in input stream.");
            ulong v = (ulong)(b & n switch { 1 => 0x7f, 2 => 0x3f, 3 => 0x1f, 4 or 5 or 8 => 7, _ => 0 }); for (int i = 1; i < n; i++) v = v << 8 | s[i];
            s = s[n..]; return v;
        }

        private static int Integer(ref ReadOnlySpan<byte> s) => Number(ref s) is var v && v >> 31 == 0 ? (int)v : throw Refuse("Error in input stream.");

        /// <summary>handleTypeIdentityImpl (0x710039fc10): the names and template arguments of the types.</summary>
        private void Identity(ReadOnlySpan<byte> s)
        {
            int n = Integer(ref s); if (n < _types.Length) throw Refuse("Fewer types than before");
            if (n > s.Length + _types.Length) throw Refuse("More types than would fit in the section");
            _types = new FileType?[n]; for (int i = 1; i < n; i++) _types[i] = new FileType();
            for (int i = 1; i < n; i++)
            {
                var t = _types[i]!; int name = Integer(ref s);
                if (name >= _strings.Count) throw Refuse($"Invalid type name string ID #{name} (out of bounds).");
                t.Name = _strings[name]; int c = Integer(ref s); if (c == 0) continue;
                if (c > s.Length / 2) throw Refuse("Too many template arguments");
                var a = t.Arguments = new (byte, FileType?, ulong)[c];
                for (int k = 0; k < c; k++)
                {
                    int x = Integer(ref s); ulong v = Number(ref s);
                    if (x >= _strings.Count) throw Refuse("Invalid template parameter name string ID (out of bounds)");
                    if (_strings[x] is not [(byte)'t' or (byte)'v', _, ..]) throw Refuse("Invalid template parameter name");
                    a[k] = (_strings[x][0], null, v); if (_strings[x][0] != 't') continue;
                    if (v == 0 || v >= (ulong)n) throw Refuse($"Invalid template type ID #{v} (out of bounds)");
                    a[k].Type = _types[v];
                }
            }
        }

        /// <summary>inplaceTypeHashes (0x7100391a28): finds the game's own type for each that the file has data of.</summary>
        private void Hashes(ReadOnlySpan<byte> s)
        {
            int n = Integer(ref s); if (n > s.Length / 5) throw Refuse("More hashes than would fit in the section");
            for (; n > 0; n--)
            {
                int i = Integer(ref s); if (s.Length < 4) throw Refuse("Error in input stream.");
                uint hash = BinaryPrimitives.ReadUInt32LittleEndian(s); s = s[4..];
                if (i < 1 || i >= _types.Length) throw Refuse($"Invalid type ID {i}");
                HavokType? found = null; foreach (var t in HavokTypeTable.Default.WithHash(hash)) if (Same(_types[i], t)) { found = t; break; }
                if (_native.Length <= i) throw Refuse($"No native pointer for type {i}");
                _native[i] = found ?? throw Refuse($"Type {Encoding.UTF8.GetString(_types[i]!.Name)} with hash {hash:x} does not match a native type");
            }
        }

        /// <summary>hkReflect::Type::compareName (0x71000aa520), TypeName::compare (0x71000aa398).</summary>
        private static bool Same(FileType? a, HavokType? b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (a.Name.Length != b.Name.Length || a.Arguments.Length != b.Arguments.Count) return false;
            for (int i = 0; i < a.Name.Length; i++) if (a.Name[i] != b.Name[i]) return false;
            for (int i = 0; i < a.Arguments.Length; i++)
            {
                var (x, y) = (a.Arguments[i], b.Arguments[i]); if (x.Kind != y.Name[0]) return false;
                if (x.Kind == 't' ? !Same(x.Type, y.Type) : x.Value != y.Value) return false;
            }
            return true;
        }

        /// <summary>handleItems (0x71003943c0).</summary>
        private void Items(ReadOnlySpan<byte> s)
        {
            if (s.Length % 12 != 0) throw Refuse("ITEMS section has the wrong size");
            if (_native.Length == 0) throw Refuse("No types found. Was this input created for inplace loading? (Save.withTarget())");
            var u = MemoryMarshal.Cast<byte, int>(s); var items = f._items = new Item[s.Length / 12];
            for (int i = 1; i < items.Length; i++)
            {
                uint x = (uint)u[i * 3]; int type = (int)(x & 0xffffff), kind = (int)(x >> 28);
                if (type >= _native.Length) throw new ResourceLoadException($"Item {i} of a Havok file is of type {type}, which the file does not have");
                items[i] = new Item(_native[type], kind, u[i * 3 + 1], u[i * 3 + 2]);
            }
        }

        /// <summary>handlePatchData (0x7100394870): links the objects, and has some types finish theirs.</summary>
        private void Patches(ReadOnlySpan<byte> s)
        {
            if (s.Length % 4 != 0) throw Refuse("PATCH_DATA section has the wrong size");
            var u = MemoryMarshal.Cast<byte, uint>(s); int i = 0; var data = f.Data.Span; var items = f._items; bool external = false;
            while (i + 2 < u.Length)
            {
                uint id = u[i]; int n = (int)u[i + 1];     // of a count below 0 the game goes on until it meets something invalid
                if (id == 0) { if (external) throw Refuse("Invalid sentinel at the end of external fixups"); external = true; i++; continue; }
                if (id >= (uint)_native.Length) throw Refuse($"Corrupt patch index body at index {i}: invalid TypeId {id}");
                if (_native[id] is not { } type) throw Refuse($"Corrupt patch index body at index {i}: TypeId {id} corresponds to a missing type");
                i += 2; if (n < 0 || i + (long)n > u.Length) throw Refuse($"Corrupt patch index body at index {i - 2}: invalid entries number {n}");
                if (!external) for (int k = 0; k < n; k++) { int o = Offset(u[i++]); Link(type, o, BinaryPrimitives.ReadUInt32LittleEndian(data[o..])); }
                else for (int k = 0; k < n; k++)
                {
                    uint target = u[i++]; if (target >= (uint)items.Length) throw Refuse($"Corrupt patch index body: invalid target index {target}");
                    int c = (int)u[i++]; if (c < 0 || i + (long)c > u.Length) throw Refuse("Corrupt patch index body: invalid offsets number");
                    for (; c > 0; c--) Link(type, Offset(u[i++]), target);
                }
            }
            CheckLinks(); Finish(); SortLinks();

            int Offset(uint o) => o < (uint)f.Data.Length ? (int)o : throw Refuse($"Corrupt patch index body: invalid offset {o}");
        }

        private void Link(HavokType type, int at, uint index)
        {
            var items = f._items; if (index != 0 && index >= (uint)items.Length) throw Refuse($"Corrupt data at offset {at}: invalid target index {index}");
            var item = items[index];
            if (index != 0)
            {
                if (type.Kind == HavokKind.String && (item is { Kind: 0 } || item.Type?.Name != "char")) throw Refuse($"Found string whose item type is '{item.Type}' instead of 'char'");
                if (type.Kind == HavokKind.Pointer && item.Kind is 2 or 3 && type.Kind == HavokKind.Pointer) throw Refuse("Found invalid fixup for pointer");
                if (item.Kind is 4 or 5) throw new NotSupportedException("A Havok file with a link to a type");
            }
            if (type.Link == HavokLink.Special) throw new NotSupportedException($"A Havok file with links of type {type}");
            if (type.Link == HavokLink.None) throw Refuse($"Failed to apply fixup of type '{type}'; at data offset {at} pointing to item {index}");
            if (at + LinkSize(type) > f.Data.Length) throw new ResourceLoadException("A Havok file has a link past its end");
            f._links.Add((at, type, (int)index));
        }

        private static int LinkSize(HavokType type) => type.Link switch { HavokLink.Array or HavokLink.RelativeArray => 16, HavokLink.Nothing => 4, _ => 8 };

        /// <summary>The game writes each address over the number that was there. Where links lie over each other, it would take a part of an address for a number.</summary>
        private void CheckLinks()
        {
            var at = new long[f._links.Count]; for (int i = 0; i < at.Length; i++) at[i] = (long)f._links[i].Offset << 8 | (uint)LinkSize(f._links[i].Type);
            Array.Sort(at); for (int i = 1; i < at.Length; i++) if ((at[i - 1] >> 8) + (at[i - 1] & 0xff) > at[i] >> 8) throw new ResourceLoadException("A Havok file has links that lie over each other");
        }

        /// <summary>hkReflect::Detail::AfterInitializer::init (0x71000ab670), item by item.</summary>
        private void Finish()
        {
            foreach (var x in f._items)
            {
                if (x.Type == null || x.Kind is not (1 or 2 or 3)) continue;
                foreach (var (offset, function) in x.Type.Functions) if (x.Count > 0) switch (function)
                {
                    case 0x71005f2fb4: break;       // hkaiStreamingSet: makes a hash map of its connections, which only the running game uses
                    case 0x710038b720:              // hkMemoryResourceContainer: tells its children who their parent is
                        for (int i = 0; i < x.Count; i++) Children(x, x.Offset + i * x.Type.Size);
                        break;
                    default: throw new NotSupportedException($"A Havok file with links that has a {x.Type}");
                }
                if (x.Type.Constants.Length == 0 || x.Count <= 0) continue;
                var d = (_copy ??= f.Data.ToArray()).AsSpan();
                for (int i = 0; i < x.Count; i++)
                    foreach (var (offset, size, value) in x.Type.Constants)
                        for (int k = 0; k < size; k++) d[x.Offset + i * x.Type.Size + offset + k] = (byte)(value >> 8 * k);
            }
        }

        private void Children(Item container, int at)
        {
            var children = container.Type!.Member("children")!; var parent = container.Type.Member("parent")!;
            if (f._links.Find(l => l.Offset == at + children.Offset) is not { Type: not null, Item: > 0 } list) return;
            var item = f._items[list.Item]; int self = Array.IndexOf(f._items, container); if (container.Count > 1) throw new NotSupportedException("A Havok file with an array of hkMemoryResourceContainer");
            for (int i = 0; i < item.Count; i++) if (f._links.Find(l => l.Offset == item.Offset + i * 8) is { Type: not null, Item: > 0 } child) f._links.Add((f._items[child.Item].Offset + parent.Offset, parent.Type, self));
        }

        private void SortLinks()
        {
            int n = f._links.Count; var offsets = f._linkOffsets = new int[n]; var items = f._linkItems = new int[n];
            for (int i = 0; i < n; i++) (offsets[i], _, items[i]) = f._links[i];
            // the later one counts, if there are two
            var order = new int[n]; for (int i = 0; i < n; i++) order[i] = i;
            var keys = new long[n]; for (int i = 0; i < n; i++) keys[i] = (long)offsets[i] << 32 | (uint)i;
            Array.Sort(keys, items); int m = 0;
            for (int i = 0; i < n; i++)
            {
                int o = (int)(keys[i] >> 32); if (i + 1 < n && (int)(keys[i + 1] >> 32) == o) continue;
                offsets[m] = o; items[m++] = items[i];
            }
            if (m != n) { Array.Resize(ref f._linkOffsets, m); Array.Resize(ref f._linkItems, m); }
        }
    }
}

/// <summary>A value inside of a <see cref="HavokFile"/>: an object, a member of one, or an element of an array.</summary>
public readonly struct HavokValue
{
    internal HavokValue(HavokFile file, HavokType type, int offset) { File = file; Type = type; Offset = offset; }

    public HavokFile File { get; }
    public HavokType Type { get; }
    /// <summary>Where it is in the <see cref="HavokFile.Data"/>.</summary>
    public int Offset { get; }

    /// <summary>The bytes of the value.</summary>
    public ReadOnlySpan<byte> Bytes => File.Part(Offset, Type.Size);
    /// <summary>The bytes of the value as a number, vector, or any other plain structure.</summary>
    public T Read<T>() where T : unmanaged => At<T>(0);
    private T At<T>(int more) where T : unmanaged => MemoryMarshal.Read<T>(File.Part((long)Offset + more, System.Runtime.CompilerServices.Unsafe.SizeOf<T>()));

    /// <summary>A member by its name.</summary>
    /// <exception cref="KeyNotFoundException">The type has no such member.</exception>
    public HavokValue this[string member] => Type.Member(member) is { } m ? new(File, m.Type, Offset + m.Offset) : throw new KeyNotFoundException($"{Type} has no member {member}");
    /// <summary>An element of an array.</summary>
    public HavokValue this[int index] => (uint)index < (uint)Count ? new(File, Type.SubType!, ElementsOffset + index * Type.SubType!.Size) : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>The number of elements of an array, 0 for all else.</summary>
    public int Count => Type.Kind != HavokKind.Array ? 0 : Type.FixedCount != 0 ? Type.FixedCount : Reference().Count;
    /// <summary>All elements of an array.</summary>
    public IEnumerable<HavokValue> Elements { get { var (o, n) = Type.FixedCount != 0 ? (Offset, Type.FixedCount) : Reference(); var t = Type.SubType!; var f = File; return Enumerable.Range(0, n).Select(i => new HavokValue(f, t, o + i * t.Size)); } }

    /// <summary>The elements of an array, as they are in the file.</summary>
    /// <exception cref="InvalidOperationException">The size of T is not that of an element.</exception>
    public ReadOnlySpan<T> Span<T>() where T : unmanaged
    {
        if (Type.Kind != HavokKind.Array || Type.SubType!.Size != System.Runtime.CompilerServices.Unsafe.SizeOf<T>()) throw new InvalidOperationException($"{Type} is no array of {typeof(T).Name}");
        var (o, n) = Type.FixedCount != 0 ? (Offset, Type.FixedCount) : Reference(); return n == 0 ? [] : MemoryMarshal.Cast<byte, T>(File.Part(o, (long)n * Type.SubType.Size));
    }

    private int ElementsOffset => Type.FixedCount != 0 ? Offset : Reference().Offset;

    /// <summary>What a pointer points to, with the exact type of the object. Null for a null pointer.</summary>
    public HavokValue? Target
    {
        get
        {
            if (Type.Kind != HavokKind.Pointer) throw new InvalidOperationException($"{Type} is no pointer");
            if (File.LinkAt(Offset) is >= 0 and var i) return i == 0 || File.Items[i] is { Kind: 0 } ? null : new(File, File.Items[i].Type!, File.Items[i].Offset);
            long v = Read<long>(); if (v == 0) return null;
            if (Type.Link != HavokLink.RelativePointer) throw new ResourceLoadException($"A {Type} at {Offset:x} has an address in the file");
            int at = File.Place(Offset + v); return new(File, File.ExactType(at, Type.SubType!), at);
        }
    }

    /// <summary>The elements of an array that is not inside of the object.</summary>
    private (int Offset, int Count) Reference()
    {
        if (File.LinkAt(Offset) is >= 0 and var i) { var x = File.Items[i]; return x.Kind == 0 || x.Count <= 0 ? (0, 0) : (x.Offset, x.Count); }
        var (distance, size) = Type.Link switch
        {
            HavokLink.RelativeView => (Read<int>(), At<int>(4)),
            HavokLink.RelativeArray => (Read<long>(), At<int>(8)),
            HavokLink.Array => Read<long>() == 0 || At<int>(8) <= 0 ? (0L, 0) : throw new ResourceLoadException($"A {Type} at {Offset:x} has an address in the file"),
            _ => throw new InvalidOperationException($"{Type} is no array this library can follow"),
        };
        return size <= 0 || distance == 0 ? (0, 0) : (File.Place(Offset + distance), size);
    }

    public bool ToBoolean() => Type.Kind == HavokKind.Bool && Bytes.IndexOfAnyExcept((byte)0) >= 0;

    /// <summary>A whole number, an enumeration, or a record that is only made of one.</summary>
    public long ToInt64()
    {
        if (Type.Kind == HavokKind.Record && Type.Members is [{ Offset: 0 } m]) return new HavokValue(File, m.Type, Offset).ToInt64();
        if (Type.Kind == HavokKind.Bool) return ToBoolean() ? 1 : 0;
        if (Type.Kind != HavokKind.Int) throw new InvalidOperationException($"{Type} is no whole number");
        var s = Bytes; ulong v = 0; for (int i = 0; i < s.Length; i++) v |= (ulong)s[Type.IsBigEndian ? s.Length - 1 - i : i] << 8 * i;
        int shift = 64 - 8 * s.Length; return Type.IsSigned ? (long)(v << shift) >> shift : (long)v;
    }
    public int ToInt32() => unchecked((int)ToInt64());

    /// <summary>A number with a fraction. A hkHalf16 is the upper half of a float.</summary>
    public double ToDouble()
    {
        if (Type.Kind != HavokKind.Float) throw new InvalidOperationException($"{Type} is no number with a fraction");
        var s = Bytes[..((Type.Format >> 16) switch { 7 => 2, 0x17 => 4, _ => 8 })]; bool big = Type.IsBigEndian;
        return s.Length switch
        {
            2 => BitConverter.Int32BitsToSingle((big ? BinaryPrimitives.ReadUInt16BigEndian(s) : BinaryPrimitives.ReadUInt16LittleEndian(s)) << 16),
            4 => big ? BinaryPrimitives.ReadSingleBigEndian(s) : BinaryPrimitives.ReadSingleLittleEndian(s), _ => big ? BinaryPrimitives.ReadDoubleBigEndian(s) : BinaryPrimitives.ReadDoubleLittleEndian(s),
        };
    }
    public float ToSingle() => (float)ToDouble();

    /// <summary>The text of a string, null if it has none.</summary>
    public string? ToText()
    {
        if (Type.Kind != HavokKind.String) throw new InvalidOperationException($"{Type} is no text");
        int at; if (Type.Link != HavokLink.Text) at = Type.Format >> 8 > 0 && Type.Name == "char[N]" ? Offset : throw new InvalidOperationException($"{Type} is no text this library can follow");
        else if (File.LinkAt(Offset) is >= 0 and var i) { if (i == 0 || File.Items[i] is { Kind: 2, Count: 0 }) return null; at = File.Items[i].Offset; }
        else return Read<long>() == 0 ? null : throw new ResourceLoadException($"A {Type} at {Offset:x} has an address in the file");
        return IO.CString.Read(File.Data.Span, at);
    }

    public override string ToString() => $"{Type} at {Offset:x}";
}
