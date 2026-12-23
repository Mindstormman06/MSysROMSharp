using MSysROMSharp.AI;
using MSysROMSharp.Animation;
using MSysROMSharp.Archive;
using MSysROMSharp.Byml;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Hashing;
using MSysROMSharp.Param;

namespace MSysROMSharp.Actor;

/// <summary>
/// Makes actors from their packs, as engine::actor::ActorMgr::requestCreateActorAsync (0x7100ab92cc) and
/// ActorBase::initializeActor_ (0x7100e58ce0) do: ActorInfo, pack, ActorParam, the components in their slots with their
/// documents, the blackboard tables, the initialization order and the components the game adds at the end.
/// Not thread-safe; use one loader per thread.
/// </summary>
public sealed class ActorLoader
{
    private const int MaxBlackboardTables = 0x40, Model = 1, AS = 8, ASInfo = 4, Physics = 10, SLink = 12, XLink = 13, LookIK = 99, Player = 117, SoundOcclusion = 142;
    // phive::CreateGraphicsControllerSet (0x7100718520) makes a controller set for these InitializerNames
    private static readonly string[] LookIKInitializers = ["Default", "Area", "Character", "Arrow", "ForbidAutoPlacementArea"];

    private static readonly ActorComponentTable Table = ActorComponentTable.Default;
    private static readonly ParamType GameParameterTable = Class("engine__actor__GameParameterTable"), GameParameterBase = Class("engine__actor__GameParameterBase"),
        BlackboardInfo = Class("engine__component__BlackboardInfo"), PhysicsParam = Class("engine__component__PhysicsParam"), ControllerSetParam = Class("phive__ControllerSetParam");
    private static ParamType Class(string name) => ParamSchema.Default.Find(name)!;

    private readonly ResourceSystem _sys;
    private readonly GeneralFormatCache? _cache;

    /// <param name="sys">The romfs.</param>
    /// <param name="cache">
    /// Documents that stay loaded from one actor to the next, as in the game: one that is in here is used even if the
    /// actor's own pack has a different file. Make it with <see cref="ResourceSystem.ChallengeDocuments"/>. Null: every actor
    /// starts from its own pack and the files that are always loaded.
    /// </param>
    public ActorLoader(ResourceSystem sys, GeneralFormatCache? cache = null)
    {
        _sys = sys; _cache = cache;
    }

    /// <summary>The names in the ActorInfo table. Not all of them have a pack, and some packs are not in the table.</summary>
    public IReadOnlyCollection<string> TableNames => _sys.ActorInfos.Names;

    /// <summary>
    /// Makes the actor <paramref name="name"/>. Throws <see cref="ResourceNotFoundException"/> if it has no pack or its pack no
    /// ActorParam: the game then has nothing to make it from. What else would stop the game is in <see cref="Actor.Refusals"/>.
    /// </summary>
    public Actor Load(string name)
    {
        var pack = new SarcArchive(_sys.Load($"Pack/Actor/{name}.pack", new LoadOptions { IgnoreResidentCache = true }).Data);
        return new Assembly(_sys, pack, Documents()).Run(name, _sys.ActorInfos.Find(name));
    }

    private GeneralFormatCache Documents() => _cache ?? new GeneralFormatCache(_sys.ChallengeDocuments);

    /// <summary>Makes an actor from a pack that is not in the romfs.</summary>
    public Actor Load(string name, SarcArchive pack) =>
        new Assembly(_sys, pack, Documents()).Run(name, _sys.ActorInfos.Find(name));

    private sealed class Assembly(ResourceSystem sys, SarcArchive pack, GeneralFormatCache cache)
    {
        private Actor _a = null!;
        private ActorComponent?[] _slots = null!;

        public Actor Run(string name, ActorInfo? info)
        {
            var param = sys.LoadGeneralFormat($"Actor/{RuntimePath.Cut(name, 63)}.engine__actor__ActorParam.bgyml", pack, cache);
            var references = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, value) in Entries(param)) references[key] = value;
            string Reference(string key) => references.GetValueOrDefault(key, "");

            info ??= new ActorInfo(name, Reference, p => Document(RuntimePath.Format(p)), sys.ActorInfos);
            _a = new Actor { Info = info, Pack = pack, Param = param, References = references };
            _slots = _a._slots;
            if (info.ClassName != "GameActor") _a._refusals.Add($"the game has no actor class '{info.ClassName}'");

            // The game's components come before the engine's, so a derived one takes the slot of its base class.
            foreach (var t in Table.Slots.Skip(ActorComponentTable.FirstGameSlot).Concat(Table.Slots.Take(ActorComponentTable.FirstGameSlot)))
            {
                if (_slots[t.Slot] is { } there && there.Type.ReferenceName == t.ReferenceName) continue;
                string path = Reference(t.ReferenceName);
                if (t.Creation == ComponentCreation.Always || t.Creation == ComponentCreation.WithReference && path.Length != 0) Place(Create(t, path));
            }
            for (int i = 0; i < _slots.Length; i++) if (_slots[i] is { } c && c.Slot == i) _a._components.Add(c);

            foreach (var c in _a._components) Load(c);
            foreach (var c in _a._components) AddBlackboardTables(c);
            if (_a._tables.Count > 0 && _slots[0] == null)
            {
                _slots[0] = new ActorComponent { Type = Table.Slots[0], Name = Table.Slots[0].Name, Reference = "SystemBlackboard" };
                _a._components.Insert(0, _slots[0]!);
            }
            foreach (var c in _a._components) AddFiles(c);
            CheckEventAI();
            Order(first: true);
            Order(first: false);
            AddLate(Reference);
            return _a;
        }

        private static ActorComponent Create(ActorComponentType t, string path) => new() { Type = t, Name = t.Name, Reference = path };

        private void Place(ActorComponent c)
        {
            foreach (int i in c.Type.BaseSlots.Prepend(c.Slot))
            {
                if (_slots[i] == null) _slots[i] = c;
                else _a._refusals.Add($"{c.Type.ReferenceName} and {_slots[i]!.Type.ReferenceName} both want slot {i} ({Table.Slots[i].ReferenceName})");
            }
        }

        /// <summary>A document by its path in the romfs, or null where the game gets none.</summary>
        private GeneralFormatDocument? Document(string path)
        {
            if (GeneralFormatPath.ToResourcePath(path) is not { } file) return null;
            if (ParamSchema.Default.Find(GeneralFormatPath.GetTypeName(file)!) == null)
            {
                // ResourceGeneralFormat::initialize_ (0x7100ab2bd4) does not ask whether CreateDocument found the class
                if (sys.IsResident(file) || sys.Exists(file, pack)) _a._refusals.Add($"'{file}' is of a class the game does not have, which crashes the game");
                return null;
            }
            try { return sys.LoadGeneralFormatResource(file, pack, cache); }
            catch (ResourceNotFoundException e) when (e.ResourcePath == file) { return null; }
        }

        private void Load(ActorComponent c)
        {
            var t = c.Type;
            if (t.Loading == ComponentLoading.None) return;
            string file = c.FilePath = RuntimePath.Format(c.Reference, t.MaxPathLength);
            if (t.Loading == ComponentLoading.RawFile)
            {
                // game::component::GameComponentBase::preloadPrepare (0x7100787484) comes first, with its own, longer buffer
                if (t.BlackboardTableType != null) c.Document = Document(RuntimePath.Format(c.Reference));
                c.FileExists = sys.IsResident(file) || sys.Exists(file, pack);
                if (!c.FileExists) Judge(t.MissingDocument, "is missing");
                else if (t.Slot == AS && _slots[Model] == null) _a._refusals.Add($"{t.ReferenceName} needs a model");
                return;
            }
            c.Document = Document(file);
            c.FileExists = c.Document != null || sys.IsResident(file) || sys.Exists(file, pack);
            if (c.Document == null) Judge(t.MissingDocument, c.FileExists ? "is not a parameter document" : "is missing");
            else if (t.DocumentType != null && !c.Document.Type.IsDerivedFrom(t.DocumentType)) Judge(t.OtherDocument, $"is not a {t.DocumentType}");
            else if (t.Loading == ComponentLoading.GameParameterTable) c.GameParameters = GameParameters(c.Document);

            void Judge(DocumentRule rule, string what)
            {
                if (rule == DocumentRule.Refuse) _a._refusals.Add($"{t.ReferenceName}: '{file}' {what}");
                else if (rule == DocumentRule.Crash) _a._refusals.Add($"{t.ReferenceName}: '{file}' {what}, which crashes the game");
            }
        }

        private void AddFiles(ActorComponent c)
        {
            if (c.Slot == AS && c.FilePath != null) Sequence(c, c.FilePath);
            if (c.Document is { } d && (c.Type.DocumentType == null || d.Type.IsDerivedFrom(c.Type.DocumentType))) { Check(d, null, ActorFileTable.Default.Rules(c.Slot)); Follow(d, ActorFileTable.Default[c.Slot], null); }

            void Refuse(int? step, string why, bool crash = false) { c._refusedAt.Add((step, crash)); _a._refusals.Add($"{c.Type.ReferenceName}: {why}"); }
            void Check(GeneralFormatDocument doc, string? file, IReadOnlyList<ActorFileTable.Rule> rules)
            {
                foreach (var r in rules) if (r.Broken(doc.Root) is { } what) Refuse(r.Step, $"'{file ?? c.FilePath}' {what}{(r.Test == "key" ? ", which crashes the game" : "")}", r.Test == "key");
            }
            void Follow(GeneralFormatDocument from, IReadOnlyList<ActorFileTable.Entry> entries, ActorFile? by)
            {
                foreach (var e in entries)
                    foreach (var (reference, path, empty) in ActorFileTable.Names(e, from.Root))
                    {
                        if (path == null) continue;
                        var doc = e.Kind == ActorFileKind.Document ? Document(path) : null;
                        string file = e.Kind switch { ActorFileKind.Document => GeneralFormatPath.ToResourcePath(path) ?? path, ActorFileKind.AI => sys.GetAIFilePath(path), _ => path };
                        var ai = e.Kind == ActorFileKind.AI ? AI(file).File : null;
                        var f = new ActorFile
                        {
                            Kind = e.Kind, Member = e.Member, Reference = reference, FilePath = file, Document = doc, AI = ai, Step = e.Step, NamedBy = by,
                            FileExists = doc != null || ai != null || e.Kind != ActorFileKind.AI && (sys.IsResident(file) || sys.Exists(file, pack)),
                        };
                        if (f.FileExists && file.EndsWith(".baev", StringComparison.Ordinal)) f._events = Events(file);
                        if (f.FileExists && file.EndsWith(".bfres", StringComparison.Ordinal)) f._model = new(() => sys.LoadModel(file, new LoadOptions { Archive = pack }));
                        if (f.FileExists && file.EndsWith(".bphsh", StringComparison.Ordinal)) f._shape = new(() => sys.LoadShape(file, new LoadOptions { Archive = pack }));
                        if (f.FileExists && file.EndsWith(".bphcl", StringComparison.Ordinal)) f._cloth = new(() => sys.LoadCloth(file, new LoadOptions { Archive = pack }));
                        if (f.FileExists && file.EndsWith(".bphhb", StringComparison.Ordinal)) f._helperBones = new(() => sys.LoadHelperBones(file, new LoadOptions { Archive = pack }));
                        if (f.FileExists && file.EndsWith(".bphnm", StringComparison.Ordinal)) f._navMesh = new(() => sys.LoadNavMesh(file, new LoadOptions { Archive = pack }));
                        c._files.Add(f);
                        if (e.Kind != ActorFileKind.Document)
                        {
                            if (!f.FileExists && !empty && e.Missing.Rule == DocumentRule.Refuse) Refuse(e.Missing.Step, $"'{file}' is missing");
                            if (ai != null) Modules(e, f);
                            continue;
                        }
                        bool fits = doc != null && (e.Class == null || doc.Type.IsDerivedFrom(e.Class));
                        if (fits) { Check(doc!, file, e.Rules); Follow(doc!, e.Next, f); continue; }
                        var (rule, step) = doc == null ? e.Missing : e.Other;
                        if (rule is DocumentRule.Refuse or DocumentRule.Crash)
                            Refuse(step, $"'{file}' {(doc != null ? $"is not a {e.Class}" : f.FileExists ? "is not a parameter document" : "is missing")}{(rule == DocumentRule.Crash ? ", which crashes the game" : "")}", rule == DocumentRule.Crash);
                    }
            }

            // the files of all modules, in the order they are loaded in; without one of them the component refuses the root
            void Modules(ActorFileTable.Entry e, ActorFile root)
            {
                var files = new Dictionary<AIModule, ActorFile>();
                foreach (var m in AIFile.LoadModules(RuntimePath.Stem(root.Reference) + ".ainb", root.AI!, x => AI(sys.GetAIFilePath(RuntimePath.Module(x.Name, x.Category)))))
                {
                    string file = sys.GetAIFilePath(RuntimePath.Module(m.Reference.Name, m.Reference.Category));
                    var f = files[m] = new ActorFile
                    {
                        Kind = ActorFileKind.AI, Member = "Modules[]", Reference = m.Reference.Name, FilePath = file, Document = null, AI = m.File, Step = e.Step,
                        NamedBy = files.GetValueOrDefault(m.NamedBy!, root), FileExists = m.File != null || AI(file).File != null,
                    };
                    c._files.Add(f);
                    if (!f.FileExists && e.Missing.Rule == DocumentRule.Refuse) Refuse(e.Missing.Step, $"'{file}' is missing");
                }
            }
        }

        /// <summary>
        /// EventPerformer::postInitialize (0x7100e5e7ac): without an AI of its own for events, the component takes one of those of the AI component,
        /// and refuses if that one is not there.
        /// </summary>
        private void CheckEventAI()
        {
            const int AIComponent = 9, EventPerformer = 18;
            if (_slots[EventPerformer] is not { } c || c.Slot != EventPerformer || c.Document is not { } d || !d.Type.IsDerivedFrom(c.Type.DocumentType!) || d.Root.Read("UseEventUniqueAin").Value is true) return;
            // ActorBase::getRootAIController, getPostCalcController, getPostSensorController, getPostUpdateMatrixController
            string? member = d.Root.EnumValue("DriveAIType") switch { 0 => "RootAIRef", 1 => "PostCalcAIRef", 2 => "PostSensorAIRef", 3 => "PostUpdateMatrix", _ => null };
            if (_slots[AIComponent] is { } ai)
            {
                if (ai._refusedAt.Count > 0 || ai.Document is not { } info || !info.Type.IsDerivedFrom(ai.Type.DocumentType!)) return;     // the game stops at that component, before this one
                if (member != null && info.Root.Read(member).Value is string { Length: > 0 }) return;
            }
            c._refusedAt.Add((null, false));
            _a._refusals.Add($"{c.Type.ReferenceName}: '{c.FilePath}' has no AI of its own for events, and the actor has no {member ?? "such AI"}");
        }

        private Lazy<AnimationEventFile> Events(string path) => new(() => new AnimationEventFile(sys.Load(path, new LoadOptions { Archive = pack }).Data));

        /// <summary>engine::component::ASComponent::initialize (0x710245e2f4): the animation sequence, and the events of its nodes if there is such a file.</summary>
        private void Sequence(ActorComponent c, string path)
        {
            if (c.FileExists) c._as = new(() => new ASFile(sys.Load(path, new LoadOptions { Archive = pack }).Data));
            string file = $"AnimationEvent/AsNode/{RuntimePath.Stem(RuntimePath.FileName(path))}.baev";
            if (sys.IsResident(file) || sys.Exists(file, pack))
                c._files.Add(new ActorFile { Kind = ActorFileKind.Other, Member = "ASRef", Reference = c.Reference, FilePath = file, FileExists = true, Document = null, Step = 0, NamedBy = null, _events = Events(file) });
        }

        /// <summary>A file of the AI system: from the global pack before any other place.</summary>
        private (AIFile? File, bool Global) AI(string path) =>
            sys.GlobalAI.TryGetValue(path, out var g) ? (g, true) : (sys.IsResident(path) || sys.Exists(path, pack) ? new AIFile(sys.Load(path, new LoadOptions { Archive = pack }).Data) : null, false);

        // engine::component::GameParameterTableComponent::loadComponents (0x7100e89018)
        private List<ActorGameParameter> GameParameters(GeneralFormatDocument table)
        {
            var all = new List<ActorGameParameter>();
            foreach (var (key, path) in Entries(table))
            {
                string file = RuntimePath.Format(path);
                var doc = Document(file) is { } d && d.Type.IsDerivedFrom(GameParameterBase) ? d : null;
                all.Add(new() { Key = key, Reference = path, FilePath = file, Document = doc, Hash = doc == null ? 0 : Murmur3.Hash(doc.Type.Name) });
            }
            HeapSort(all);
            return all;
        }

        /// <summary>
        /// The heap sort in loadComponents: by hash, then class name. Which of two documents of one class comes first is up to
        /// the algorithm. Entries without a document go by their address, which is the order they were added in.
        /// </summary>
        private static void HeapSort(List<ActorGameParameter> a)
        {
            var added = a.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => x.i);
            int n = a.Count;
            if (n < 2) return;
            for (int i = n / 2; i > 0; i--) Sift(a[i - 1], i, n);
            for (int size = n - 1; size > 0; size--)
            {
                var last = a[size];
                a[size] = a[0];
                Sift(last, 1, size);
            }

            void Sift(ActorGameParameter x, int i, int size)
            {
                for (int j = i * 2; j <= size; i = j, j *= 2)
                {
                    if (j < size && Less(a[j - 1], a[j])) j++;
                    if (!Less(x, a[j - 1])) break;
                    a[i - 1] = a[j - 1];
                }
                a[i - 1] = x;
            }

            bool Less(ActorGameParameter x, ActorGameParameter y) =>
                x.Hash != y.Hash ? x.Hash < y.Hash : x.Hash == 0 ? added[x] < added[y] : string.CompareOrdinal(x.Document!.Type.Name, y.Document!.Type.Name) < 0;
        }

        /// <summary>The Components of an ActorParam or GameParameterTable with those of its parents, in the game's order.</summary>
        private static IEnumerable<(string Key, string Path)> Entries(GeneralFormatDocument doc) =>
            doc.Root.GetComposite("Components") is ParamValueMap m ? m.All().Values.Select(e => (e.Key, e.Value?.Value as string ?? "")) : [];

        // IActorComponent::getBlackboardTables: 0x7101586f90, 0x710246e8a4 (Blackboard), 0x710248f518 (Physics), 0x7101281580, 0x7102472dc8
        private void AddBlackboardTables(ActorComponent c)
        {
            if (c.Type.BlackboardTableType is not { } wanted || c.Document is not { } d || !d.Type.IsDerivedFrom(wanted)) return;
            if (wanted == BlackboardInfo)
            {
                // the list says itself whether its parent's values belong to it; empty names count too
                if (d.Root.GetComposite("BlackboardParamTables") is ParamValueList l) foreach (var v in l.All()) Put(v?.Value as string ?? "");
            }
            else if (wanted != PhysicsParam) Add((string)d.Root.Read("BlackboardTableRef").Value!);
            else if ((bool)d.Root.Read("IsUseBlackboard").Value!) Put((string)d.Root.Read("BlackboardTablePath").Value!);

            void Add(string path) { if (path.Length != 0) Put(path); }
            void Put(string path) { if (_a._tables.Count < MaxBlackboardTables) _a._tables.Add(RuntimePath.Cut(path, 255)); }
        }

        /// <summary>One round of initialization. All components finish together, so those with more steps start earlier.</summary>
        private void Order(bool first)
        {
            var round = Table.InitializeOrder.Select(i => _slots[i]).Where((c, k) => c != null && c.Slot == Table.InitializeOrder[k] && c.Type.IsInitializedFirst == first).Select(c => c!).ToList();
            int max = round.Count == 0 ? -1 : round.Max(c => c.Type.InitializeSteps);
            for (int i = 0; i <= max; i++)
                foreach (var c in round)
                    if (c.Type.InitializeSteps - max + i is >= 0 and var s) _a._steps.Add(new(c, s == c.Type.InitializeSteps ? null : s));
            _a._order.AddRange(round);
        }

        // ActorBase::initializeAdditionalComponents_ (0x7100d5e7bc), GameActor's (0x7100d5e568)
        private void AddLate(Func<string, string> reference)
        {
            if (_slots[AS] == null && _slots[ASInfo]?.Document is { } info && AnyAutoPlay(info)) Add(AS, "Work/AS/Root/Dummy.root.as");
            if (_slots[XLink] != null && _slots[SLink] != null && reference("SoundOcclusionRef") is { Length: > 0 } sound) Add(SoundOcclusion, sound);
            if (_slots[LookIK] == null && _slots[Physics] is { } physics && _slots[Player] == null && HasLookIK(physics)) Add(LookIK, "");

            void Add(int slot, string path)
            {
                var c = Create(Table.Slots[slot], path);
                Place(c); Load(c); AddFiles(c);
                _a._components.Add(c); _a._order.Add(c);
                for (int s = 0; s < c.Type.InitializeSteps; s++) _a._steps.Add(new(c, s));
                _a._steps.Add(new(c, null));
            }
        }

        private static bool AnyAutoPlay(GeneralFormatDocument info) =>
            info.Type.Name == "engine__component__ASInfo" && new[] { "AutoPlaySkeletals", "AutoPlayMaterials", "AutoPlayBoneVisibilities", "AutoPlayShapes" }
                .Any(n => info.Root.GetComposite(n) is ParamList { Elements.Count: > 0 });

        private bool HasLookIK(ActorComponent physics) =>
            physics.Document is { } d && d.Type.IsDerivedFrom(PhysicsParam) && Document(RuntimePath.Format((string)d.Root.Read("ControllerSetPath").Value!)) is { } set
            && set.Type.IsDerivedFrom(ControllerSetParam) && LookIKInitializers.Contains((string)set.Root.Read("InitializerName").Value!)
            && set.Root.GetComposite("LookIKControllerNamePathAry") is ParamList { Elements.Count: > 0 };
    }
}
