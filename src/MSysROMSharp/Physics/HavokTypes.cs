using System.Collections.Frozen;
using System.Globalization;

namespace MSysROMSharp.Physics;

/// <summary>What a value of a type is made of (the low bits of its hkReflect::Format).</summary>
public enum HavokKind
{
    Void, Opaque, Bool, String, Int, Float, Pointer, Record,
    /// <summary>A vector, a matrix or an array with a fixed length (<see cref="HavokType.FixedCount"/>), or a reference to a number of elements.</summary>
    Array,
}

/// <summary>How a value of a type is linked to other data of its file: what the type's hkReflect::Detail::Impl writes.</summary>
public enum HavokLink
{
    /// <summary>It is not. A file that asks for it is refused.</summary>
    None,
    /// <summary>The address: hkRefPtr, hkViewPtr, T*, ….</summary>
    Pointer,
    /// <summary>hkRelPtr: the distance from the value itself, 8 bytes.</summary>
    RelativePointer,
    /// <summary>hkStringPtr: the address, only of characters.</summary>
    Text,
    /// <summary>hkArray: the address and the number of elements.</summary>
    Array,
    /// <summary>hkRelArray: the distance from the value itself, 8 bytes, and the number of elements.</summary>
    RelativeArray,
    /// <summary>hkRelArrayView: the distance from the value itself, 4 bytes, and the number of elements.</summary>
    RelativeView,
    /// <summary>nullptr_t: always 0.</summary>
    Nothing,
    /// <summary>More than that, for types that no file of the game links: hkReflect::Var, hkReflect::Any and characters inside of an object.</summary>
    Special,
}

/// <summary>A member of a <see cref="HavokType"/>.</summary>
public sealed record HavokMember(string Name, int Offset, int Flags, HavokType Type)
{
    /// <summary>False for what only the running game uses, like a cache. A file has nothing meaningful there.</summary>
    public bool IsSerialized => (Flags & 1) == 0;
}

/// <summary>A template argument: a type if the name begins with t, a number if it begins with v.</summary>
public readonly record struct HavokArgument(string Name, HavokType? Type, ulong Value);

/// <summary>A type of the Havok library that is built into the game (hkReflect::Type).</summary>
public sealed class HavokType
{
    internal HavokType(int index) => Index = index;

    internal int Index { get; }
    public string Name { get; internal set; } = "";
    public IReadOnlyList<HavokArgument> Arguments { get; internal set; } = [];
    /// <summary>hkReflect::TypeHasher::calc (0x71000b9258). A file says with it which version of the type it was made for.</summary>
    public uint Hash { get; internal set; }
    public HavokType? Parent { get; internal set; }
    /// <summary>hkReflect::Format as the exe has it.</summary>
    public uint Format { get; internal set; }
    /// <summary>What a pointer points to, or an array is made of.</summary>
    public HavokType? SubType { get; internal set; }
    public int Size { get; internal set; }
    public int Alignment { get; internal set; }
    public int Flags { get; internal set; }
    public HavokLink Link { get; internal set; }
    /// <summary>The members that the type adds to those of <see cref="Parent"/>.</summary>
    public IReadOnlyList<HavokMember> OwnMembers { get; internal set; } = [];

    /// <summary>What the game sets to a constant after loading: offset, size, value.</summary>
    internal (int Offset, int Size, ulong Value)[] Constants = [];
    /// <summary>The functions that do more than that after loading: offset, address.</summary>
    internal (int Offset, ulong Function)[] Functions = [];

    public HavokKind Kind => (HavokKind)(Format & 0x1f);
    /// <summary>The number of elements of an <see cref="HavokKind.Array"/> that is part of the object, else 0.</summary>
    public int FixedCount => Kind == HavokKind.Array ? (int)(Format >> 8) : 0;
    public bool IsSigned => Kind == HavokKind.Int && (Format & 0x200) != 0;
    public bool IsBigEndian => Kind is HavokKind.Int or HavokKind.Bool or HavokKind.Float && (Format & 0x100) != 0;

    /// <summary>All members, those of the parents first.</summary>
    public IReadOnlyList<HavokMember> Members => _members ??= Parent == null ? OwnMembers : [.. Parent.Members, .. OwnMembers];
    private IReadOnlyList<HavokMember>? _members;

    /// <summary>A member by its name, null if there is none. A member of a derived type comes before one of its parent.</summary>
    public HavokMember? Member(string name)
    {
        for (var t = this; t != null; t = t.Parent) foreach (var m in t.OwnMembers) if (m.Name == name) return m;
        return null;
    }

    /// <summary>hkReflect::Type::extendsOrEquals.</summary>
    public bool Extends(HavokType other)
    {
        for (var t = this; t != null; t = t.Parent) if (t == other) return true;
        return false;
    }

    /// <summary>The name with its template arguments, as in C++.</summary>
    public override string ToString() => Arguments.Count == 0 ? Name : Name switch
    {
        "T*" => $"{Arguments[0].Type}*", "T&" => $"{Arguments[0].Type}&", "T[N]" when Arguments.Count == 2 => $"{Arguments[0].Type}[{Arguments[1].Value}]",
        _ => $"{Name}<{string.Join(", ", Arguments.Select(a => a.Type?.ToString() ?? a.Value.ToString(CultureInfo.InvariantCulture)))}>",
    };
}

/// <summary>
/// The types that the Havok library inside the TotK 1.2.1 exe has registered, read out of the running exe by tools/PhysicsFiles/typeexe.py.
/// A file only names the types it uses. How they are laid out, the game takes from its own.
/// </summary>
public sealed class HavokTypeTable
{
    public static HavokTypeTable Default { get; } = Read();       // one for all threads: types are compared as objects

    public IReadOnlyList<HavokType> Types { get; }
    private readonly FrozenDictionary<uint, HavokType[]> _byHash;
    private readonly FrozenDictionary<string, HavokType[]> _byName;

    /// <summary>The type of a name that has no template arguments, null if there is none.</summary>
    public HavokType? Find(string name) => _byName.GetValueOrDefault(name) is [var t, ..] && t.Arguments.Count == 0 ? t : null;

    /// <summary>hkReflect::TypeReg::findNative (0x71000ab730): the types with a hash. The caller compares the names.</summary>
    internal ReadOnlySpan<HavokType> WithHash(uint hash) => _byHash.GetValueOrDefault(hash);

    private static HavokTypeTable Read()
    {
        using var s = typeof(HavokTypeTable).Assembly.GetManifestResourceStream("MSysROMSharp.HavokTypes-1.2.1.txt") ?? throw new InvalidDataException("HavokTypes is missing");
        return new HavokTypeTable(new StreamReader(s).ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    private HavokTypeTable(string[] lines)
    {
        var all = new List<HavokType>(); foreach (string l in lines) if (l.StartsWith("T\t")) all.Add(new HavokType(all.Count + 1));
        int n = -1; var members = new List<HavokMember>(); Types = all;
        foreach (string l in lines)
        {
            var f = l.Split('\t');
            if (f[0] == "M") members.Add(new HavokMember(f[1] == "-" ? "" : f[1], Hex(f[2]), Hex(f[3]), Type(f[4])!));
            if (f[0] != "T") continue;
            End(); var t = all[++n]; int size = Hex(f[7]);
            t.Name = f[1]; t.Hash = uint.Parse(f[2], NumberStyles.HexNumber); t.Parent = Type(f[3]); t.Format = (uint)Hex(f[4]); t.SubType = Type(f[5]); t.Size = Hex(f[6]); t.Alignment = size; t.Flags = Hex(f[8]);
            t.Link = f[10] switch
            {
                "P" => HavokLink.Pointer, "R" => HavokLink.RelativePointer, "S" => HavokLink.Text, "A" => HavokLink.Array, "B" => HavokLink.RelativeArray, "V" => HavokLink.RelativeView,
                "N" => HavokLink.Nothing, "?" => HavokLink.Special, _ => HavokLink.None,
            };
            if (f[12] != "-")
            {
                var after = f[12].Split(';');
                t.Constants = [.. after.Where(x => x.Contains(':')).Select(x => x.Split(':')).Select(x => (Hex(x[0]), Hex(x[1]), ulong.Parse(x[2], NumberStyles.HexNumber)))];
                t.Functions = [.. after.Where(x => x.Contains('@')).Select(x => x.Split('@')).Select(x => (Hex(x[0]), ulong.Parse(x[1], NumberStyles.HexNumber)))];
            }
            t.Arguments = [.. f.Skip(13).Select(a => (Name: a[..a.IndexOf('=')], Value: a[(a.IndexOf('=') + 1)..])).Select(a => a.Name[0] == 't' ? new HavokArgument(a.Name, Type(a.Value), 0) : new(a.Name, null, ulong.Parse(a.Value, NumberStyles.HexNumber)))];
        }
        End();
        _byHash = all.GroupBy(t => t.Hash).ToFrozenDictionary(g => g.Key, g => g.ToArray()); _byName = all.GroupBy(t => t.Name).ToFrozenDictionary(g => g.Key, g => g.ToArray());

        void End() { if (n >= 0) all[n].OwnMembers = members.ToArray(); members.Clear(); }
        HavokType? Type(string s) => s == "0" ? null : all[int.Parse(s, CultureInfo.InvariantCulture) - 1];
        static int Hex(string s) => s == "-" ? 0 : unchecked((int)uint.Parse(s, NumberStyles.HexNumber));
    }
}
