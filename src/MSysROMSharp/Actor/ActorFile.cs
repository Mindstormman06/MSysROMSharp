using System.Globalization;
using System.Text.RegularExpressions;
using MSysROMSharp.AI;
using MSysROMSharp.Animation;
using MSysROMSharp.Models;
using MSysROMSharp.Physics;
using MSysROMSharp.Param;

namespace MSysROMSharp.Actor;

/// <summary>What a member of a component's parameters names.</summary>
public enum ActorFileKind
{
    /// <summary>A parameter document.</summary>
    Document,
    /// <summary>A file of the AI system, see <see cref="RuntimePath.AI"/>.</summary>
    AI,
    /// <summary>A file of the physics library, see <see cref="RuntimePath.Physics"/>.</summary>
    Physics,
    /// <summary>Another file, e.g. a model or an actor pack.</summary>
    Other,
}

/// <summary>A file that a component loads because its parameters name it.</summary>
public sealed class ActorFile
{
    public required ActorFileKind Kind { get; init; }
    /// <summary>
    /// Where the name is, e.g. "Object[]/ChemicalMaterial &gt; BurnElement[]": "a/b" is member b of the structure a, "[]" an entry
    /// of a list, "{}" one of a map, "&gt;" goes on in the document named there. <see cref="ActorFileKind.Other"/>: the file name
    /// with the members in {}. "Modules[]": a module that an AI file names, see <see cref="AIFile.LoadModules"/>.
    /// </summary>
    public required string Member { get; init; }
    /// <summary>The name as the parameters have it. With more than one member in it: the same as <see cref="FilePath"/>.</summary>
    public required string Reference { get; init; }
    public required string FilePath { get; init; }
    public required bool FileExists { get; init; }
    /// <summary>For <see cref="ActorFileKind.Document"/>. Null if it is missing.</summary>
    public required GeneralFormatDocument? Document { get; init; }
    /// <summary>For <see cref="ActorFileKind.AI"/>. Null if it is missing.</summary>
    public AIFile? AI { get; init; }
    /// <summary>What is in a .baev, read when it is first asked for. Null for other files, and if it is missing.</summary>
    /// <exception cref="ResourceLoadException">The exe refuses the file.</exception>
    public AnimationEventFile? AnimationEvents => _events?.Value;
    internal Lazy<AnimationEventFile>? _events;
    /// <summary>What is in a .bfres: a model, or animations. Read when it is first asked for. Null for other files, and if it is missing.</summary>
    /// <exception cref="ResourceLoadException">The file is broken.</exception>
    public ModelFile? Model => _model?.Value;
    internal Lazy<ModelFile>? _model;
    /// <summary>What is in a .bphsh: a collision mesh. Read when it is first asked for. Null for other files, and if it is missing.</summary>
    public ShapeFile? Shape => _shape?.Value;
    internal Lazy<ShapeFile>? _shape;
    /// <summary>What is in a .bphcl: clothes, hair and the like. Read when it is first asked for. Null for other files, and if it is missing.</summary>
    public ClothFile? Cloth => _cloth?.Value;
    internal Lazy<ClothFile>? _cloth;
    /// <summary>What is in a .bphhb: bones that follow others. Read when it is first asked for. Null for other files, and if it is missing.</summary>
    public HelperBoneFile? HelperBones => _helperBones?.Value;
    internal Lazy<HelperBoneFile>? _helperBones;
    /// <summary>What is in a .bphnm: where characters can walk. Read when it is first asked for. Null for other files, and if it is missing.</summary>
    public NavMeshFile? NavMesh => _navMesh?.Value;
    internal Lazy<NavMeshFile>? _navMesh;
    /// <summary>The initialization step that asks for the file. Null: postInitialize.</summary>
    public required int? Step { get; init; }
    /// <summary>The file whose parameters name this one. Null: the component's own document.</summary>
    public required ActorFile? NamedBy { get; init; }

    public override string ToString() => $"{Member}: {FilePath}";
}

/// <summary>
/// The members of component parameters that name further files (Actor/ActorFiles-1.2.1.txt, embedded). Written by
/// tools/ActorSchema/files.py, which runs the exe's component code on documents whose strings are all different.
/// </summary>
internal sealed partial class ActorFileTable
{
    /// <summary>One line. Path: how to get from the document to the structure with the names. Direct: the loader gets the name as it is, without FormatRuntimePath.</summary>
    internal sealed record Entry(int? Step, ActorFileKind Kind, string Member, Hop[] Path, string Leaf, Condition[] When, ParamType? Class, Judgement Missing, Judgement Other, bool Direct)
    {
        /// <summary>Only for what <see cref="ActorFileTable.Created"/> gives.</summary>
        public bool Created { get; init; }
        /// <summary>For <see cref="ActorFileKind.Other"/>: the file is asked for even if the first name in it is empty.</summary>
        public bool AlsoEmpty { get; init; }
        /// <summary>Of the structures with the same value in this member, only the first that names a file counts.</summary>
        public string? First { get; init; }
        public readonly List<Entry> Next = new();
        /// <summary>What the component refuses because of the values in this document.</summary>
        public readonly List<Rule> Rules = new();
    }
    /// <summary>A bool that has to be true or false, or a name that must not be empty, in the structure that is Depth steps down from the document.</summary>
    internal readonly record struct Condition(int Depth, string Name, bool Negative)
    {
        public bool Holds(ParamStruct s) => True(s, Name) != Negative;
        public static Condition Parse(string s)
        {
            bool no = s.StartsWith('!');
            var p = s[(no ? 1 : 0)..]; p = p[(p.LastIndexOf('>') + 1)..].TrimStart();
            return new(p.Count(c => c == '/'), p[(p.LastIndexOf('/') + 1)..], no);
        }
    }
    /// <summary>What happens without the file or with one of another class, and in which step.</summary>
    internal readonly record struct Judgement(DocumentRule Rule, int? Step);
    /// <summary>
    /// Values that make a component refuse its files. Leaves: the members, which all have to be empty for "empty".
    /// When: the member that has to be true, or with ! false or 0. With / it is one of the document, and a name that must not be empty.
    /// </summary>
    internal sealed record Rule(int? Step, string Member, Hop[] Path, Hop[] Leaves, string Test, string? When)
    {
        /// <summary>What is wrong with the document, or null.</summary>
        public string? Broken(ParamStruct root)
        {
            if (When is ['/', ..] && !True(root, When[1..])) return null;
            var all = Structures(root, Path, 0).ToList();
            if (Test == "key")
            {
                var keys = all.Select(Key).ToList();
                return keys.Contains(0) || keys.Distinct().Count() < keys.Count ? $"has a {Member} that is 0 or there twice" : null;
            }
            if (Test == "none") return all.Count > 0 && all.All(s => !True(s, Leaves[0].Name)) ? $"has no {Member} that is true" : null;
            foreach (var s in all)
            {
                if (When != null && When[0] != '/' && (When[0] == '!' ? True(s, When[1..]) : !True(s, When))) continue;
                string leaf = Leaves[0].Name;
                if (Test == "gamedata") { if (RuntimePath.GameData(Text(s.Read(leaf))).Length == 0) return $"has a {Member} that names nothing"; }
                else if (Test == "empty") { if (Leaves.All(l => Empty(s, l))) return $"has an empty {Member}"; }
                else if (Test.StartsWith('>')) { if (Number(s, leaf) > 2 * Count(s, Test[3..])) return $"has a {Member} of more than twice its {Test[3..]}"; }
                else if (Number(s, leaf) < (Test == "<1" ? 1 : Number(s, Test[1..]))) return $"has a {Member} below {Test[1..]}";
            }
            return null;

            static bool Empty(ParamStruct s, Hop l) => l.All ? Values(s, l).Any(v => v.Length == 0) : s.IsValue(l.Name) ? Text(s.Read(l.Name)).Length == 0 : Count(s, l.Name) == 0;
        }
    }
    /// <summary>A member on the way. All: every entry of it.</summary>
    internal readonly record struct Hop(string Name, bool All)
    {
        public static Hop Parse(string s) => s.EndsWith("[]") || s.EndsWith("{}") ? new(s[..^2], true) : new(s, false);
    }

    public static readonly ActorFileTable Default = new();
    private readonly Dictionary<int, List<Entry>> _slots = new();
    private readonly Dictionary<int, List<Rule>> _rules = new();

    /// <summary>The members of a slot's own document.</summary>
    public IReadOnlyList<Entry> this[int slot] => _slots.GetValueOrDefault(slot) ?? [];

    /// <summary>The slots with a line of any kind.</summary>
    public IEnumerable<int> Slots => _slots.Keys.Union(_rules.Keys);

    /// <summary>What a slot refuses because of the values in its own document.</summary>
    public IReadOnlyList<Rule> Rules(int slot) => _rules.GetValueOrDefault(slot) ?? [];

    private ActorFileTable()
    {
        using var r = new StreamReader(typeof(ActorFileTable).Assembly.GetManifestResourceStream("MSysROMSharp.ActorFiles-1.2.1.txt")!);
        var rows = new List<string[]>(); var rules = new List<string[]>();
        while (r.ReadLine() is { } line)
            if (line.StartsWith("F\t")) rows.Add(line.Split('\t'));
            else if (line.StartsWith("R\t")) rules.Add(line.Split('\t'));
        var documents = new Dictionary<(string, string), Entry>();
        // a document's line can come after those of the files it names
        foreach (var f in rows.OrderBy(f => f[4].Split(" > ").Length))
        {
            string member = f[4]; int up = f[3] == "raw" ? -1 : member.LastIndexOf(" > ", StringComparison.Ordinal);
            string local = up < 0 ? member : member[(up + 3)..];
            string at = f[3] == "raw" ? Placeholder().Match(member).Groups[1].Value : local;
            var hops = at.Split('/');
            // a member of a document that is named further up
            static Condition[] When(string s) => [.. Regex.Matches(s, @"!?(?:\S+ > )*\S+").Where(m => m.Value[0] != '?' && !m.Value.EndsWith("=first")).Select(m => Condition.Parse(m.Value))];
            var e = new Entry(Step(f[2]),
                f[3] switch { "doc" => ActorFileKind.Document, "ai" => ActorFileKind.AI, "phive" => ActorFileKind.Physics, _ => ActorFileKind.Other },
                member, hops[..^1].Select(Hop.Parse).ToArray(), f[3] == "raw" ? member : hops[^1], f[5] is "-" or "created" ? [] : When(f[5]),
                f[6] == "-" ? null : ParamSchema.Default.Find(f[6]) ?? throw new InvalidDataException($"ActorFiles: no class {f[6]}"), Judge(f[7], f[2]), Judge(f[8], f[2]), f[9] == "direct") { Created = f[5] == "created", AlsoEmpty = f[5].Contains('?'), First = FirstOf().Match(f[5]) is { Success: true } m ? m.Groups[1].Value : null };
            if (up >= 0) documents[(f[1], member[..up])].Next.Add(e);
            else
            {
                int slot = int.Parse(f[1], CultureInfo.InvariantCulture);
                if (!_slots.TryGetValue(slot, out var l)) _slots[slot] = l = new();
                l.Add(e);
            }
            if (e.Kind == ActorFileKind.Document) documents[(f[1], member)] = e;
        }
        foreach (var f in rules)
        {
            int up = f[3].LastIndexOf(" > ", StringComparison.Ordinal), slot = int.Parse(f[1], CultureInfo.InvariantCulture);
            var hops = f[3][(up < 0 ? 0 : up + 3)..].Split('/');
            var rule = new Rule(Step(f[2]), f[3], hops[..^1].Select(Hop.Parse).ToArray(),
                hops[^1].Split(' ').Select(Hop.Parse).ToArray(), f[4], f[5] == "-" ? null : f[5]);
            if (up >= 0) documents[(f[1], f[3][..up])].Rules.Add(rule);
            else
            {
                if (!_rules.TryGetValue(slot, out var l)) _rules[slot] = l = new();
                l.Add(rule);
            }
        }

        static int? Step(string s) => s == "post" ? null : int.Parse(s, CultureInfo.InvariantCulture);
        static Judgement Judge(string s, string step)
        {
            var p = s.Split(':');
            return new(p[0] switch { "accept" => DocumentRule.Accept, "refuse" => DocumentRule.Refuse, "crash" => DocumentRule.Crash, _ => DocumentRule.Unknown }, Step(p.Length > 1 ? p[1] : step));
        }
    }

    /// <summary>{member:form}</summary>
    [GeneratedRegex(@"\{((?:[^{}:]|\{\})+)(?::(\w+))?\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"(\w+)=first")]
    private static partial Regex FirstOf();

    /// <summary>The names an entry finds in a document: as written, and the file. Empty ones only for <see cref="Entry.AlsoEmpty"/>.</summary>
    internal static IEnumerable<(string Reference, string? File, bool Empty)> Names(Entry e, ParamStruct root)
    {
        var seen = new HashSet<int>();
        foreach (var s in e.Created ? Created(Structures(root, e.Path, 0)) : Structures(root, e.Path, 0, e.When))
        {
            if (e.Kind == ActorFileKind.Other)
            {
                bool empty = false; string first = ""; int n = 0;
                string file = Placeholder().Replace(e.Member, m =>
                {
                    var name = Values(s, Hop.Parse(m.Groups[1].Value[(m.Groups[1].Value.LastIndexOf('/') + 1)..])).First();
                    empty |= n++ == 0 && name.Length == 0; first = name;
                    return m.Groups[2].Value switch { "file" => RuntimePath.FileName(name), "stem" => RuntimePath.Stem(name), "base" => RuntimePath.BaseName(name), _ => name };
                });
                if (!empty || e.AlsoEmpty) yield return (n == 1 ? first : file, file, empty);
                continue;
            }
            var leaf = Hop.Parse(e.Leaf);
            if (e.First != null && (leaf.All || Text(s.Read(leaf.Name)).Length != 0) && !seen.Add(s.EnumValue(e.First))) continue;
            foreach (var name in Values(s, leaf))
                if (name.Length != 0)
                    yield return (name, e.Kind switch { ActorFileKind.AI => RuntimePath.AI(name), ActorFileKind.Physics => RuntimePath.Physics(name), _ => e.Direct ? name : RuntimePath.Format(name) }, false);
        }
    }

    /// <summary>
    /// The ShootableActorSettings whose actors game::component::Shooter::postInitialize (0x7101017b54) creates. Without what it does
    /// for a weapon that was made from the pouch (IsAttachInitAllCreate).
    /// </summary>
    private static IEnumerable<ParamStruct> Created(IEnumerable<ParamStruct> settings) => settings.Where(s =>
    {
        int max = (int)Number(s, "MaxActors"), method = s.EnumValue("CreateMethod"), reserve = True(s, "IsMakeReserveActorShooting") && True(s, "IsMakeReserveActor") && max > 1 ? 1 : 0;
        if (method is not (0 or 2)) return false;       // OnInitialization, Mixed. 1: OnRequest
        int n = (byte)((method == 0 ? max : (int)Number(s, "CreateNumOnInitialization")) + reserve);
        return Math.Min(n, Math.Max(max + reserve, 0)) > 0;
    });
    /// <summary>What it finds an entry by.</summary>
    private static uint Key(ParamStruct s) => (uint)Number(s, "KeyHash") is not 0 and var key ? key : Hashing.Murmur3.Hash(RuntimePath.Cut(RuntimePath.BaseName(Text(s.Read("Actor"))), 63));

    private static bool True(ParamStruct s, string name) => s.Read(name).Value switch { bool b => b, string t => t.Length != 0, null => false, _ => Number(s, name) != 0 };
    private static double Number(ParamStruct s, string name) => s.Read(name).Value is { } v and not string ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : 0;
    private static string Text(Byml.ByamlNode? n) => n?.Value as string ?? "";
    private static int Count(ParamStruct s, string name) => s.GetComposite(name) switch
    {
        ParamList l => l.Elements.Count,
        ParamMap m => m.All().Count,
        ParamValueList l => l.All().Count(),
        ParamValueMap m => m.All().Count,
        _ => 0,
    };

    private static IEnumerable<ParamStruct> Structures(ParamStruct s, Hop[] path, int i, Condition[]? when = null)
    {
        if (when != null) foreach (var c in when) if (c.Depth == i && !c.Holds(s)) return [];
        if (i == path.Length) return [s];
        return (s.GetComposite(path[i].Name) ?? s.Default(path[i].Name)) switch
        {
            ParamStruct x => Structures(x, path, i + 1, when),
            ParamList l => l.Elements.SelectMany(x => Structures(x, path, i + 1, when)),
            ParamMap m => m.All().Values.SelectMany(x => Structures(x.Value, path, i + 1, when)),
            ParamEnumMap m => Enumerable.Range(0, m.Count).SelectMany(k => Structures(m.Get(k), path, i + 1, when)),
            _ => [],
        };
    }

    private static IEnumerable<string> Values(ParamStruct s, Hop h)
    {
        if (!h.All) return [Text(s.Read(h.Name))];
        return s.GetComposite(h.Name) switch
        {
            ParamValueList l => l.All().Select(Text),
            ParamValueMap m => m.All().Values.Select(v => Text(v.Value)),
            ParamValueEnumMap m => Enumerable.Range(0, m.Count).Select(k => Text(m.Get(k) ?? m.Default)),
            _ => [],
        };
    }
}
