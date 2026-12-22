using MSysROMSharp.Animation;
using MSysROMSharp.Archive;
using MSysROMSharp.Byml;
using MSysROMSharp.Param;

namespace MSysROMSharp.Actor;

/// <summary>One document a GameParameterTable names.</summary>
public sealed class ActorGameParameter
{
    /// <summary>The key in the table, e.g. "GuardParam".</summary>
    public required string Key { get; init; }
    /// <summary>The path as the table has it.</summary>
    public required string Reference { get; init; }
    public required string FilePath { get; init; }
    /// <summary>Null if the document is missing or its class does not derive from engine::actor::GameParameterBase.</summary>
    public required GeneralFormatDocument? Document { get; init; }
    /// <summary>What the game finds it by: the MurmurHash3 of the class name. 0 without a document.</summary>
    public required uint Hash { get; init; }

    public override string ToString() => $"{Key}: {FilePath}";
}

/// <summary>A component of an actor, with the document it reads.</summary>
public sealed class ActorComponent
{
    /// <summary>The slot this component was made for. It can be in more slots, see <see cref="ActorComponentType.BaseSlots"/>.</summary>
    public required ActorComponentType Type { get; init; }
    /// <summary>The component's own name.</summary>
    public required string Name { get; init; }
    /// <summary>The path as the actor has it. Empty for components that need none, "SystemBlackboard" for the one the game adds for blackboard tables alone.</summary>
    public required string Reference { get; init; }
    /// <summary>The file it names. Null if this component does not load one.</summary>
    public string? FilePath { get; internal set; }
    /// <summary>Whether <see cref="FilePath"/> is there.</summary>
    public bool FileExists { get; internal set; }
    /// <summary>
    /// The component's parameters. <see cref="GeneralFormatDocument.MergedWithDefaults"/> has the final values. Null if the
    /// file is missing or not a parameter document.
    /// </summary>
    public GeneralFormatDocument? Document { get; internal set; }
    /// <summary>For the AS component: its animation sequence, read when it is first asked for. Null for the others, and if the file is missing.</summary>
    /// <exception cref="ResourceLoadException">The exe refuses the file.</exception>
    public ASFile? AS => _as?.Value;
    internal Lazy<ASFile>? _as;
    /// <summary>For the GameParameterTable component: what the table names, in the game's order (by <see cref="ActorGameParameter.Hash"/>).</summary>
    public IReadOnlyList<ActorGameParameter> GameParameters { get; internal set; } = [];

    /// <summary>The files its parameters name, with those that they name in turn. Missing ones are listed too.</summary>
    public IReadOnlyList<ActorFile> Files => _files;
    internal readonly List<ActorFile> _files = new();
    /// <summary>The steps at which it refuses its files. Null: postInitialize.</summary>
    internal readonly List<(int? Step, bool Crash)> _refusedAt = new();

    public int Slot => Type.Slot;
    public override string ToString() => FilePath == null ? $"{Slot} {Name}" : $"{Slot} {Name}: {FilePath}";
}

/// <summary>A step of the initialization: initialize(<see cref="Step"/>), or postInitialize if that is null.</summary>
public readonly record struct ActorInitializeStep(ActorComponent Component, int? Step);

/// <summary>
/// An actor put together the way the game does it (engine::actor::ActorBase::initializeActor_, 0x7100e58ce0), as far as files
/// decide it. Made by <see cref="ActorLoader"/>.
/// </summary>
public sealed class Actor
{
    internal readonly ActorComponent?[] _slots = new ActorComponent?[ActorComponentTable.Default.Slots.Count];
    internal readonly List<ActorComponent> _components = new(), _order = new();
    internal readonly List<ActorInitializeStep> _steps = new();
    internal readonly List<string> _tables = new(), _refusals = new();

    public required ActorInfo Info { get; init; }
    /// <summary>The actor's pack, where its files are looked up, after the resident ones and before the romfs.</summary>
    public required SarcArchive Pack { get; init; }
    /// <summary>"Actor/&lt;name&gt;.engine__actor__ActorParam.bgyml".</summary>
    public required GeneralFormatDocument Param { get; init; }
    /// <summary>The actor's Components with those of its parents: reference name to path.</summary>
    public required IReadOnlyDictionary<string, string> References { get; init; }

    public string Name => Info.Name;
    /// <summary>What is in each of the 167 slots. A component is in its own slot and in those of its base classes.</summary>
    public IReadOnlyList<ActorComponent?> Slots => _slots;
    /// <summary>Every component once, by slot; the ones added late at the end.</summary>
    public IReadOnlyList<ActorComponent> Components => _components;
    /// <summary>The components in the order the actor keeps for them.</summary>
    public IReadOnlyList<ActorComponent> InitializeOrder => _order;
    /// <summary>Every initialize and postInitialize call, in order.</summary>
    public IReadOnlyList<ActorInitializeStep> InitializeSteps => _steps;
    /// <summary>The blackboard tables of all components, as paths of the source files.</summary>
    public IReadOnlyList<string> BlackboardTables => _tables;
    /// <summary>
    /// Why the game does not make this actor, as far as its files tell. Empty: nothing found. The components are still
    /// listed. Not judged: what is in the files beyond their class, and where <see cref="DocumentRule.Unknown"/> applies.
    /// </summary>
    public IReadOnlyList<string> Refusals => _refusals;

    /// <summary>The component in a slot named "LifeRef", "PhysicsRef", ... If several slots have that name, the first with a component.</summary>
    public ActorComponent? Find(string referenceName) =>
        ActorComponentTable.Default.Slots.Where(t => t.ReferenceName == referenceName).Select(t => _slots[t.Slot]).FirstOrDefault(c => c != null);

    public override string ToString() => $"{Name}: {_components.Count} components";
}
