using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace MSysROMSharp.AI;

/// <summary>The types of AI parameters, in the order the files keep them.</summary>
public enum AIType { Int, Bool, Float, String, Vector3, Pointer }

/// <summary>Where a parameter gets its value.</summary>
public enum AIValueSource { Value, Blackboard, Expression }

/// <summary>
/// The word with which a parameter says where its value comes from. All bits but <see cref="PointerBits"/> 0: the value in the
/// file. The top bits 0xC2000000 all set: an expression. Otherwise: an entry of the file's blackboard.
/// </summary>
public readonly record struct AIValueFlags(uint Raw)
{
    /// <summary>Two bits that the exe passes on with the address of an input's own value: 0x01000000 as bit 0, 0x00800000 as bit 1 (Element::parseInput; not for bools and pointers).</summary>
    public const uint PointerBits = 0x01800000;
    private const uint Expression = 0xC2000000;
    public AIValueSource Source => (Raw & ~PointerBits) == 0 ? AIValueSource.Value : IsExpression ? AIValueSource.Expression : AIValueSource.Blackboard;
    internal bool IsExpression => (Raw & Expression) == Expression;
    /// <summary>The number of the blackboard entry (among those of its type) or of the expression.</summary>
    public int Index => (ushort)Raw;
    /// <summary>
    /// For a float of a node that comes from the blackboard: 0: from an entry of its own type. 1 to 3: from the X, Y or Z of a vector, and
    /// <see cref="Index"/> counts the vectors.
    /// </summary>
    public int VectorPart => (int)(Raw >> 26 & 3);
}

/// <summary>A constant parameter of a node or attachment.</summary>
public sealed class AIProperty
{
    public required string Name { get; init; }
    public required AIType Type { get; init; }
    /// <summary>For pointers: the class of what it points to.</summary>
    public string? Class { get; init; }
    public required AIValueFlags Flags { get; init; }
    /// <summary>int, bool, float, string or Vector3. Null for pointers. It counts only if <see cref="AIValueFlags.Source"/> is Value.</summary>
    public object? Value { get; init; }
    public override string ToString() => $"{Name} = {(Flags.Source == AIValueSource.Value ? Value : $"{Flags.Source} {Flags.Index}")}";
}

/// <summary>An output of another node. The exe turns <paramref name="Node"/> and <paramref name="Output"/> into an address in that node's outputs.</summary>
/// <param name="Node">The node's index.</param>
/// <param name="Output">The number of the output among those of its type (of the expression's input type, if it goes through one).</param>
/// <param name="Flags">Only an expression matters here: the output's value goes through it.</param>
public readonly record struct AIConnection(int Node, int Output, AIValueFlags Flags);

/// <summary>A parameter of a node that can come from other nodes.</summary>
public sealed class AIInput
{
    public required string Name { get; init; }
    public required AIType Type { get; init; }
    /// <summary>For pointers: the class of what it points to.</summary>
    public string? Class { get; init; }
    public required AIValueFlags Flags { get; init; }
    /// <summary>Its value without a connection. Null for pointers.</summary>
    public object? Default { get; init; }
    /// <summary>The outputs it takes. Empty: <see cref="Default"/>, or what <see cref="Flags"/> name.</summary>
    public required IReadOnlyList<AIConnection> Connections { get; init; }
    /// <summary>It takes a list of outputs, and not just one.</summary>
    public required bool IsMultiple { get; init; }
    public override string ToString() => $"{Name}: {(Connections.Count > 0 ? string.Join(", ", Connections.Select(c => $"{c.Node}.{c.Output}")) : Default)}";
}

public sealed class AIOutput
{
    public required string Name { get; init; }
    public required AIType Type { get; init; }
    /// <summary>For pointers: the class of what it points to.</summary>
    public string? Class { get; init; }
    /// <summary>The top bit of the name's offset, which the exe passes on in the low bit of the pointer (Element::parseOutput).</summary>
    public required bool Flag { get; init; }
    public override string ToString() => Name;
}

/// <summary>A link from a node to a child.</summary>
public sealed class AIChildLink
{
    /// <summary>The child's index, or -1: none.</summary>
    public required int Node { get; init; }
    /// <summary>The name of the link, by which nodes find their child (Node::parseInlineChildNode).</summary>
    public required string Name { get; init; }
    /// <summary>
    /// For the selectors: when the node takes this link. The last link of an S32, F32 or StringSelector is the one it takes
    /// if no other fits, whatever is here.
    /// </summary>
    public AICondition? Condition { get; init; }
}

/// <summary>
/// What a selector compares with. S32Selector and StringSelector: equal to <paramref name="Value"/>. F32Selector: from
/// <paramref name="Value"/> to <paramref name="Max"/>; its PlugJudgeType says which ends belong to it. RandomSelector:
/// <paramref name="Value"/> is the weight. A number instead of a value: the entry of the blackboard that has it.
/// </summary>
public sealed record AICondition(object? Value, int? ValueBlackboard, object? Max = null, int? MaxBlackboard = null);

/// <summary>A transition of a node: with a name it is a command to its module's caller, otherwise it goes to a node.</summary>
/// <param name="Node">The index of the node, if it goes to one.</param>
/// <param name="Name">For type 0.</param>
/// <param name="Type">0: found by name (Element_ModuleCaller::getTransitionIndex). 1: to <paramref name="Node"/> (Element::updateActiveNode_).</param>
/// <param name="Flag">The top bit of the type's word, which the exe gives to Context::addActiveNode.</param>
public sealed record AITransition(int Node, int Type, bool Flag, string? Name);

/// <summary>What is attached to a node and works on it.</summary>
public sealed class AIAttachment
{
    public required string Name { get; init; }
    /// <summary>What the exe finds the class by: the MurmurHash3 of the name.</summary>
    public required uint Hash { get; init; }
    public required IReadOnlyList<AIProperty> Properties { get; init; }
    public override string ToString() => Name;
}

/// <summary>What a node does before its class matters. The numbers are those of ai::ElementCreator::createElement (0x71022d0fa4).</summary>
public enum AINodeType
{
    /// <summary>A class of the game, found by <see cref="AINode.Name"/>.</summary>
    UserDefined = 0,
    S32Selector = 1, Sequential = 2, Simultaneous = 3, F32Selector = 4, StringSelector = 5, RandomSelector = 6, BoolSelector = 7, Fork = 8, Join = 9, Alert = 10,
    Expression = 20,
    ModuleInputS32 = 100, ModuleInputF32, ModuleInputVector3, ModuleInputString, ModuleInputBool, ModuleInputPointer,
    ModuleOutputS32 = 200, ModuleOutputF32, ModuleOutputVector3, ModuleOutputString, ModuleOutputBool, ModuleOutputPointer,
    ModuleChild = 300, StateEnd = 400, SplitTiming = 500,
}

[Flags]
public enum AINodeFlags : ushort { None = 0, Query = 1, ModuleCaller = 2, Root = 4 }

public sealed class AINode
{
    public required int Index { get; init; }
    public required AINodeType Type { get; init; }
    public required AINodeFlags Flags { get; init; }
    /// <summary>The class of a <see cref="AINodeType.UserDefined"/> node, or the module it calls. Empty for the other types.</summary>
    public required string Name { get; init; }
    /// <summary>What the exe finds the class by: the MurmurHash3 of the name.</summary>
    public required uint Hash { get; init; }
    public required Guid Guid { get; init; }
    public required IReadOnlyList<AIProperty> Properties { get; init; }
    public required IReadOnlyList<AIInput> Inputs { get; init; }
    public required IReadOnlyList<AIOutput> Outputs { get; init; }
    public required IReadOnlyList<AIChildLink> Children { get; init; }
    public required IReadOnlyList<AITransition> Transitions { get; init; }
    public required IReadOnlyList<AIAttachment> Attachments { get; init; }
    /// <summary>The nodes with <see cref="AINodeFlags.Query"/> that this one needs: their indices.</summary>
    public required IReadOnlyList<int> Queries { get; init; }
    /// <summary>
    /// False: a replacement of the file cuts the nodes off before this one, so the game does not make it.
    /// </summary>
    public required bool IsUsed { get; init; }
    public override string ToString() => $"{Index} {(Name.Length > 0 ? Name : Type)}";
}

/// <summary>A command: a way to start the file.</summary>
/// <param name="Name">What it is asked for by.</param>
/// <param name="Node">The node it starts at (ControllerBase::getRootNodeByCommand 0x71007de810).</param>
public sealed record AICommand(string Name, int Node);

/// <summary>A module that the file loads.</summary>
/// <param name="Name">The file name.</param>
/// <param name="Category">The folder; empty: that of the caller.</param>
/// <param name="Count">How often the file uses it.</param>
public sealed record AIModuleReference(string Name, string Category, int Count);

/// <summary>A module that was loaded for a root file, see <see cref="AIFile.LoadModules"/>.</summary>
public sealed class AIModule(AIModuleReference reference, AIModule? namedBy)
{
    public AIModuleReference Reference { get; } = reference;
    /// <summary>The module that names it. That of the root has no <see cref="NamedBy"/> itself.</summary>
    public AIModule? NamedBy { get; } = namedBy;
    /// <summary>Null: missing, or not reached because another one is.</summary>
    public AIFile? File { get; internal set; }

    public override string ToString() => Reference.Name;
}

/// <summary>An entry of the blackboard.</summary>
public sealed class AIBlackboardEntry
{
    public required string Name { get; init; }
    public required AIType Type { get; init; }
    public required string Description { get; init; }
    /// <summary>Its value at the start. Null for pointers.</summary>
    public required object? Default { get; init; }
    /// <summary>A file that gives the value instead, or null.</summary>
    public required string? FileName { get; init; }
    /// <summary>It is the entry of the same name in the caller's blackboard, if that has one (Blackboard::initialize 0x71022cc4e8).</summary>
    public required bool IsShared { get; init; }
    public override string ToString() => $"{Name} = {Default}";
}

/// <summary>
/// A file of the AI system (".ainb"), read the way ai::Extractor (0x71009b6908) and the parse functions of ai::Element and
/// ai::Attachment read it.
/// </summary>
/// <remarks>
/// The exe does not look at the magic number. It reports another version than 0x407 and reads on. It reads nothing of the header words 0x50, 0x54, 0x58,
/// 0x60, 0x64, 0x6C and 0x70, nor of the links of the kinds 0, 1, 4 to 7 of a node, so they are not here either.
/// </remarks>
public sealed class AIFile
{
    public const int CurrentVersion = 0x407;
    private const int CommandsStart = 0x74, CommandSize = 0x18, NodeSize = 0x3C, LinkCounts = 0x90, Links = 0xA4, NoNode = 0x7FFF, MaxModules = 0x200;
    private static readonly int[] PropertySizes = [12, 12, 12, 12, 20, 12], InputSizes = [16, 16, 16, 16, 24, 20], OutputSizes = [4, 4, 4, 4, 4, 8];

    private readonly byte[] _b;
    private readonly int _nodes, _strings;

    public int Version { get; }
    public string Name { get; }
    public IReadOnlyList<AICommand> Commands { get; }
    public IReadOnlyList<AINode> Nodes { get; }
    public IReadOnlyList<AIBlackboardEntry> Blackboard { get; }
    public IReadOnlyList<AIModuleReference> Modules { get; }
    /// <summary>Null: the file has none.</summary>
    public AIExpressions? Expressions { get; }
    /// <summary>The file as it is in memory after loading, with its replacements done.</summary>
    public ReadOnlyMemory<byte> Data => _b;

    public AIFile(ReadOnlyMemory<byte> data)
    {
        _b = data.ToArray();
        try
        {
            Version = I(4);
            _strings = I(0x24);
            _nodes = CommandsStart + I(0xC) * CommandSize;
            Name = Text(I(8));
            ResolveEnums();
            int limit = Replace();
            if (I(0x44) != 0) Expressions = new AIExpressions(data[I(0x44)..]);
            Blackboard = ReadBlackboard(I(0x20));
            Commands = Read(I(0xC), i => new AICommand(Text(I(CommandsStart + i * CommandSize)), U16(CommandsStart + i * CommandSize + 0x14)));
            Modules = I(0x5C) is var m and not 0 ? Read(I(m), i => new AIModuleReference(Text(I(m + 4 + 12 * i)), Text(I(m + 8 + 12 * i)), I(m + 12 + 12 * i))) : [];
            int[] queries = Enumerable.Range(0, I(0x10)).Where(i => (U16(_nodes + i * NodeSize + 6) & (int)AINodeFlags.Query) != 0).ToArray();
            Nodes = Read(I(0x10), i => ReadNode(i, limit < 0 || i < limit, queries));
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException) { throw new ResourceLoadException("The AI file points outside itself.", e); }
    }

    public AICommand? FindCommand(string name) => Commands.FirstOrDefault(c => c.Name == name);

    /// <summary>
    /// Every module that <paramref name="root"/> needs, with what those need, in the order the game finds them (engine::ai::AIControllerSet::initialize
    /// 0x71007a3dc0 with ai::Extractor::loadModules 0x71007a5cc4). A name that is there already is not loaded again,
    /// except that a file which uses a module more than once gets as many. At most 0x200 together with the root.
    /// </summary>
    /// <param name="rootName">The root's file name, without folder.</param>
    /// <param name="root">The file that needs them.</param>
    /// <param name="load">
    /// Gives the file of a module, and whether it is from the global pack. Null: missing, for which the game refuses the root;
    /// what is after it stays without a file.
    /// </param>
    public static IReadOnlyList<AIModule> LoadModules(string rootName, AIFile root, Func<AIModuleReference, (AIFile? File, bool Global)> load)
    {
        var all = new List<AIModule> { new(new(rootName, "", 1), null) { File = root } };
        Add(all[0]);
        for (int done = 1; done < all.Count;)
        {
            // those of the global pack are there at once, and so are the names of their modules; the others are waited for
            int end = all.Count; var others = new List<(AIModule Module, AIFile? File)>();
            for (int i = done; i < end; i++)
            {
                var (file, global) = load(all[i].Reference);
                if (global && file != null) { all[i].File = file; Add(all[i]); } else others.Add((all[i], file));
            }
            foreach (var (module, file) in others)
            {
                if ((module.File = file) == null) return all.GetRange(1, all.Count - 1);
                Add(module);
            }
            done = end;
        }
        return all.GetRange(1, all.Count - 1);

        void Add(AIModule by)
        {
            foreach (var m in by.File!.Modules)
            {
                if (m.Count == 1 && all.Any(x => x.Reference.Name == m.Name)) continue;
                for (int i = 0; i < m.Count && all.Count < MaxModules; i++) all.Add(new(m, by));
            }
        }
    }

    // ---- what ai::Extractor::initialize changes

    /// <summary>ai::AIMgr::resolveEnum gives 0 for every name, as the retail game registers no enums. No file of the game has any.</summary>
    private void ResolveEnums()
    {
        int t = I(0x28);
        for (int i = 0, n = I(t); i < n; i++) BinaryPrimitives.WriteInt32LittleEndian(_b.AsSpan(I(t + 4 + 12 * i)), 0);
    }

    /// <summary>ai::Extractor::resolveReplacements (0x71009b6bfc). Returns the index from which on nodes are not made, or a negative number.</summary>
    private int Replace()
    {
        int t = I(0x48);
        if (t <= 0) return -1;
        if (_b[t] == 0)
        {
            for (int i = 0, n = S16(t + 2); i < n; i++)
            {
                int r = t + 8 + 8 * i, node = _nodes + U16(r + 2) * NodeSize, index = U16(r + 4), p = I(node + 0x14);
                int links = p + Links + 4 * _b[p + LinkCounts + 5];
                switch (_b[r])
                {
                    case 0:         // a child less
                        int last = _b[p + LinkCounts + 4] - 1;
                        for (int k = index; k < last; k++) I(links + 4 * k, I(links + 4 * (k + 1)));
                        _b[p + LinkCounts + 4] = (byte)last;
                        break;
                    case 1:         // another node as the child
                        BinaryPrimitives.WriteUInt16LittleEndian(_b.AsSpan(I(links + 4 * index)), U16(r + 6));
                        break;
                    case 2:         // an attachment less
                        int count = U16(node + 4), first = I(0x40) + 4 * I(node + 0x20);
                        for (int k = index; k < count - 1; k++) I(first + 4 * k, I(first + 4 * (k + 1)));
                        BinaryPrimitives.WriteUInt16LittleEndian(_b.AsSpan(node + 4), (ushort)(count - 1));
                        break;
                }
            }
            if (S16(t + 6) >= 0) I(0x18, S16(t + 6));
            _b[t] = 1;
        }
        return S16(t + 4);
    }

    // ---- reading

    private AINode ReadNode(int index, bool used, int[] queries)
    {
        int n = _nodes + index * NodeSize, p = I(n + 0x14);
        var type = (AINodeType)U16(n);
        return new AINode
        {
            Index = U16(n + 2), Type = type, Flags = (AINodeFlags)U16(n + 6), Name = Text(I(n + 8)), Hash = (uint)I(n + 0xC), Guid = new Guid(_b.AsSpan(n + 0x2C, 16)), IsUsed = used,
            Properties = ReadProperties(p),
            Inputs = Typed(t => Read(I(p + 0x34 + 0x10 * (int)t), i => ReadInput(t, I(p + 0x30 + 0x10 * (int)t) + i))),
            Outputs = Typed(t => Read(I(p + 0x3C + 0x10 * (int)t), i => ReadOutput(t, I(p + 0x38 + 0x10 * (int)t) + i))),
            Children = Read(_b[p + LinkCounts + 4], i => ReadChild(type, I(p + Links + 4 * (_b[p + LinkCounts + 5] + i)))),
            Transitions = Read(_b[p + LinkCounts + 6], i => ReadTransition(I(p + Links + 4 * (_b[p + LinkCounts + 7] + i)))),
            Attachments = Read(U16(n + 4), i => ReadAttachment(I(I(0x40) + 4 * (I(n + 0x20) + i)))),
            // the list counts only the nodes that are queries; for a number that is too high the exe takes the first (Context::addQuery 0x710077a8cc)
            Queries = Read(U16(n + 0x26), i => (int)S16(I(0x4C) + 4 * (U16(n + 0x24) + i)) is var q && (uint)q < queries.Length ? queries[q] : queries[0]),
        };
    }

    private List<AIProperty> ReadProperties(int block) => Typed(t => Read(I(block + 8 * (int)t + 4), i =>
    {
        int e = I(I(0x2C) + 4 * (int)t) + (I(block + 8 * (int)t) + i) * PropertySizes[(int)t];
        bool pointer = t == AIType.Pointer;
        return new AIProperty { Name = Text(I(e)), Type = t, Class = pointer ? Text(I(e + 4)) : null, Flags = new((uint)I(e + (pointer ? 8 : 4))), Value = pointer ? null : Value(t, e + 8) };
    }));

    private AIInput ReadInput(AIType t, int i)
    {
        int e = I(I(0x34) + 8 * (int)t) + i * InputSizes[(int)t], at = e;
        string? cls = null;
        if (t == AIType.Pointer) { cls = Text(I(e + 4)); at += 4; }
        int node = S16(at + 4), index = U16(at + 6); var flags = new AIValueFlags((uint)I(at + 8));
        bool multiple = node <= -100;
        return new AIInput
        {
            Name = Text(I(e)), Type = t, Class = cls, Flags = flags, Default = t == AIType.Pointer ? null : Value(t, at + 0xC), IsMultiple = multiple,
            Connections = multiple ? Read(index & 0x7FFF, k => { int m = I(0x38) + (-100 - node + k) * 8; return new AIConnection(S16(m), S16(m + 2), new((uint)I(m + 4))); })
                : node >= 0 ? [new(node, index & 0x7FFF, flags)] : [],
        };
    }

    private AIOutput ReadOutput(AIType t, int i)
    {
        int e = I(I(0x34) + 8 * (int)t + 4) + i * OutputSizes[(int)t], name = I(e);
        return new AIOutput { Name = Text(name & 0x7FFFFFFF), Type = t, Class = t == AIType.Pointer ? Text(I(e + 4)) : null, Flag = name < 0 };
    }

    private AIChildLink ReadChild(AINodeType type, int l)
    {
        var condition = type switch
        {
            AINodeType.S32Selector => One(AIType.Int),
            AINodeType.StringSelector => One(AIType.String),
            AINodeType.RandomSelector => One(AIType.Float),
            AINodeType.F32Selector => One(AIType.Float) with { Max = I(l + 0x10) < 0 ? null : Value(AIType.Float, l + 0x14), MaxBlackboard = I(l + 0x10) < 0 ? U16(l + 0x10) : null },
            _ => null,
        };
        return new AIChildLink { Node = Target(l), Name = Text(I(l + 4)), Condition = condition };

        AICondition One(AIType t) => I(l + 8) < 0 ? new(null, U16(l + 8)) : new(Value(t, l + 0xC), null);
    }

    private AITransition ReadTransition(int l)
    {
        int t = I(I(0x30) + 4 * I(l + 4));
        return new AITransition(Target(l), _b[t], I(t) < 0, _b[t] == 0 ? Text(I(t + 4)) : null);
    }

    private int Target(int link) => S16(link) is var n && n is NoNode or < 0 ? -1 : n;

    private AIAttachment ReadAttachment(int index)
    {
        int a = I(0x3C) + index * 0x10;
        return new AIAttachment { Name = Text(I(a)), Hash = (uint)I(a + 0xC), Properties = ReadProperties(I(a + 4) + 4) };
    }

    private List<AIBlackboardEntry> ReadBlackboard(int bb)
    {
        AIType[] order = [AIType.String, AIType.Int, AIType.Float, AIType.Bool, AIType.Vector3, AIType.Pointer];
        int entries = bb + 0x30, values = entries + (U16(bb + 0x28) + U16(bb + 0x2A)) * 8, files = values + U16(bb + 0x24) + U16(bb + 0x20) * 12;
        var all = new List<AIBlackboardEntry>();
        for (int k = 0; k < order.Length; k++)
        {
            var t = order[k];
            for (int i = 0, n = U16(bb + 8 * k); i < n; i++)
            {
                int e = entries + (U16(bb + 8 * k + 2) + i) * 8, w = I(e), v = values + U16(bb + 8 * k + 4);
                all.Add(new AIBlackboardEntry
                {
                    Name = Text(w & 0x3FFFFF), Type = t, Description = Text(I(e + 4)), IsShared = (w & 0x80C00000) == 0, FileName = w < 0 ? Text(I(files + (w >> 24 & 0x7F) * 0x10)) : null,
                    Default = t switch { AIType.Pointer => null, AIType.Bool => _b[v + i] != 0, AIType.Vector3 => Value(t, v + 12 * i), _ => Value(t, v + 4 * i) },
                });
            }
        }
        return all;
    }

    private object Value(AIType t, int at) => t switch
    {
        AIType.Int => I(at),
        AIType.Bool => I(at) != 0,
        AIType.Float => F(at),
        AIType.String => Text(I(at)),
        _ => new Vector3(F(at), F(at + 4), F(at + 8)),
    };

    private static List<T> Typed<T>(Func<AIType, List<T>> read) => Enum.GetValues<AIType>().SelectMany(read).ToList();
    private static List<T> Read<T>(int count, Func<int, T> read)
    {
        var l = new List<T>();
        for (int i = 0; i < count; i++) l.Add(read(i));
        return l;
    }

    private string Text(int offset)
    {
        var s = _b.AsSpan(checked(_strings + offset));
        return Encoding.UTF8.GetString(s[..s.IndexOf((byte)0)]);
    }
    private int I(int at) => BinaryPrimitives.ReadInt32LittleEndian(_b.AsSpan(at));
    private void I(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(_b.AsSpan(at), value);
    private float F(int at) => BinaryPrimitives.ReadSingleLittleEndian(_b.AsSpan(at));
    private ushort U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(_b.AsSpan(at));
    private short S16(int at) => BinaryPrimitives.ReadInt16LittleEndian(_b.AsSpan(at));
}
