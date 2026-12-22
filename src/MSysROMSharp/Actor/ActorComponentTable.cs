using System.Globalization;
using MSysROMSharp.Param;

namespace MSysROMSharp.Actor;

/// <summary>When the game makes the component of a slot.</summary>
public enum ComponentCreation
{
    /// <summary>When the actor names a file for it.</summary>
    WithReference,
    Always,
    /// <summary>After all others, if the actor has what it needs (initializeAdditionalComponents_).</summary>
    Late,
    /// <summary>Never by itself. The slot can still hold a component whose class derives from this one.</summary>
    Never,
}

/// <summary>Where a component loads its file.</summary>
public enum ComponentLoading
{
    /// <summary>It has none, or leaves it to another component.</summary>
    None,
    /// <summary>preloadPrepare, before any component is initialized.</summary>
    Preload,
    /// <summary>The first initialize step.</summary>
    Initialize,
    PostInitialize,
    /// <summary>The first initialize step; the document names further ones, see <see cref="ActorComponent.GameParameters"/>.</summary>
    GameParameterTable,
    /// <summary>
    /// A file that is not a parameter document, in the first initialize step. A game component (one with a
    /// <see cref="ActorComponentType.BlackboardTableType"/>) also loads the same reference as a document before that,
    /// like <see cref="Preload"/>, for its blackboard table alone.
    /// </summary>
    RawFile,
}

/// <summary>What a component does about a document it cannot use.</summary>
public enum DocumentRule
{
    /// <summary>Not known: the component needs the running game before it gets to its document. Or there is nothing to load.</summary>
    Unknown,
    /// <summary>The actor is made anyway.</summary>
    Accept,
    /// <summary>The game gives up on the actor.</summary>
    Refuse,
    /// <summary>The game reads it without a check and crashes.</summary>
    Crash,
}

/// <summary>One of the 167 component slots of an actor.</summary>
public sealed class ActorComponentType
{
    /// <summary>0-22: engine components, 23-166: game components.</summary>
    public required int Slot { get; init; }
    /// <summary>The key in the actor's Components, e.g. "LifeRef". Some slots share one.</summary>
    public required string ReferenceName { get; init; }
    /// <summary>The component's own name (getComponentName), often Japanese. Empty if it is never made.</summary>
    public required string Name { get; init; }
    public required ComponentCreation Creation { get; init; }
    public required ComponentLoading Loading { get; init; }
    /// <summary>Longest file name in bytes. The rest is cut off.</summary>
    public required int MaxPathLength { get; init; }
    /// <summary>Number of initialize steps before postInitialize.</summary>
    public required int InitializeSteps { get; init; }
    /// <summary>The class the component takes its document as, if known.</summary>
    public required ParamType? DocumentType { get; init; }
    /// <summary>The class of document that can name a blackboard table for this component.</summary>
    public required ParamType? BlackboardTableType { get; init; }
    public required DocumentRule MissingDocument { get; init; }
    /// <summary>A document that is not of <see cref="DocumentType"/>.</summary>
    public required DocumentRule OtherDocument { get; init; }
    /// <summary>The slots of its base classes. The component is put in those too.</summary>
    public required IReadOnlyList<int> BaseSlots { get; init; }
    /// <summary>Initialized before all other components.</summary>
    public bool IsInitializedFirst { get; internal set; }

    public override string ToString() => $"{Slot} {ReferenceName} ({Name})";
}

/// <summary>
/// The component slots of game::actor::GameActor, the only actor class TotK 1.2.1 registers
/// (GameSystem::registerActorClasses, 0x71010c28dc). The table (Actor/ActorComponents-1.2.1.txt, embedded) is written by
/// tools/ActorSchema/extract.py, which runs the exe's own component code.
/// </summary>
public sealed class ActorComponentTable
{
    /// <summary>The first of the game components. The game's factory table (0x71042eb9d8) comes before the engine's (0x71045fe190).</summary>
    internal const int FirstGameSlot = 23;

    private static readonly Lazy<ActorComponentTable> _default = new(() =>
    {
        using var s = typeof(ActorComponentTable).Assembly.GetManifestResourceStream("MSysROMSharp.ActorComponents-1.2.1.txt")!;
        using var r = new StreamReader(s);
        return new ActorComponentTable(r);
    });

    /// <summary>The TotK 1.2.1 components.</summary>
    public static ActorComponentTable Default => _default.Value;

    /// <summary>All slots, by number.</summary>
    public IReadOnlyList<ActorComponentType> Slots { get; }
    /// <summary>Slot numbers in the order the components are initialized within a step (GameActor::getComponentOrderList, 0x7101409848).</summary>
    public IReadOnlyList<int> InitializeOrder { get; } = [];

    private ActorComponentTable(TextReader reader)
    {
        var slots = new List<ActorComponentType>();
        while (reader.ReadLine() is { } line)
        {
            var f = line.Split('\t');
            switch (f[0])
            {
                case "C":
                    if (Int(f[1]) != slots.Count) throw new InvalidDataException($"ActorComponents: '{line}'");
                    slots.Add(new ActorComponentType
                    {
                        Slot = slots.Count, ReferenceName = f[2], Name = f[3] == "-" ? "" : f[3],
                        Creation = f[4] switch { "path" => ComponentCreation.WithReference, "always" => ComponentCreation.Always, "late" => ComponentCreation.Late, _ => ComponentCreation.Never },
                        Loading = f[5] switch
                        {
                            "pre" => ComponentLoading.Preload, "init" => ComponentLoading.Initialize, "post" => ComponentLoading.PostInitialize,
                            "table" => ComponentLoading.GameParameterTable, "raw" => ComponentLoading.RawFile, _ => ComponentLoading.None,
                        },
                        MaxPathLength = Int(f[6]), InitializeSteps = Int(f[7]), DocumentType = Type(f[8]), BlackboardTableType = Type(f[9]),
                        MissingDocument = Rule(f[10]), OtherDocument = Rule(f[11]), BaseSlots = Ints(f[12]),
                    });
                    break;
                case "First": foreach (int i in Ints(f[1])) slots[i].IsInitializedFirst = true; break;
                case "Order": InitializeOrder = Ints(f[1]); break;
            }
        }
        Slots = slots;

        static int Int(string s) => int.Parse(s, CultureInfo.InvariantCulture);
        static int[] Ints(string s) => s == "-" ? [] : s.Split(' ').Select(Int).ToArray();
        static ParamType? Type(string s) => s == "-" ? null : ParamSchema.Default.Find(s) ?? throw new InvalidDataException($"ActorComponents: no class {s}");
        static DocumentRule Rule(string s) => s switch { "accept" => DocumentRule.Accept, "refuse" => DocumentRule.Refuse, "crash" => DocumentRule.Crash, _ => DocumentRule.Unknown };
    }
}
