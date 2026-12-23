using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using MSysROMSharp.AI;

namespace MSysROMSharp.Animation;

/// <summary>The types of values, in the order in which a file's blackboard keeps them.</summary>
public enum ASType { String, Int, Float, Bool, Vector3, Pointer }

/// <summary>Where a value comes from.</summary>
public enum ASValueSource
{
    Value, Blackboard, Expression,
    /// <summary>Floats only: from the blackboard or the command data, through <see cref="ASValue.Controller"/>.</summary>
    Controller,
    /// <summary>Floats and strings only: from what the engine knows about the running command; <see cref="ASValue.Index"/> is an <see cref="ASCommandData"/>.</summary>
    Command,
}

/// <summary>
/// What the engine keeps about the running command. The numbers and names are those of as::ParseTransitionParameterType (0x7100dd6090).
/// As a value (as::CommandData::getValue 0x7100d091e0), <see cref="CurrentCommandName"/> is a string and the others are floats;
/// those without a float give 0.
/// </summary>
public enum ASCommandData { PlayFrameRate, RandomValueFloat, RandomValueFloatInFrame, CurrentCommandName, FadeInFrameAtCommandSet, InterpolationTypeAtCommandSet, CurrentCommandTime, SlotSyncTarget }

/// <summary>A value of a file, and the word that says where it really comes from (as::Context::parseParameter: 0x710087e444, 0x710076a978, 0x7100be5248, 0x7100f17ac8).</summary>
public readonly record struct ASValue(ASType Type, uint Flags, object Value, ASFloatController? Controller = null)
{
    private const uint Expression = 0x81000000;
    public ASValueSource Source => (int)Flags >= 0 ? ASValueSource.Value : (Flags & Expression) == Expression ? ASValueSource.Expression
        : Type == ASType.Float && Flags >> 30 == 3 ? ASValueSource.Controller
        : Type is ASType.Float or ASType.String && (Flags >> 25 & 1) != 0 ? ASValueSource.Command : ASValueSource.Blackboard;
    /// <summary>The number of the blackboard entry (among those of its type), expression, controller or <see cref="ASCommandData"/>.</summary>
    public int Index => (ushort)Flags;
    /// <summary>For a float from the blackboard, through a controller or not: 0: an entry of its own type. 1 to 3: the X, Y or Z of a vector, and the index counts the vectors.</summary>
    public int VectorPart => Type == ASType.Float ? (int)(Flags >> 26 & 3) : 0;
    public override string ToString() => Source == ASValueSource.Value ? $"{Value}" : $"{Source} {Index}";
}

/// <summary>
/// Follows a float of the blackboard or of the command data, and turns it into the value that a node gets:
/// from <see cref="Min"/> to <see cref="Max"/>, <see cref="Offset"/> + <see cref="Multiplier"/> * what it follows.
/// </summary>
/// <param name="Flags">Top bit: <see cref="Index"/> is an <see cref="ASCommandData"/>, otherwise an entry of the blackboard, among the floats or the vectors as <see cref="ASValue.VectorPart"/> of the value says.</param>
/// <param name="Rate">How far it goes per frame. 0 or less: at once.</param>
/// <param name="Multiplier">See above.</param>
/// <param name="Offset">See above.</param>
/// <param name="Min">See above.</param>
/// <param name="Max">See above. If <paramref name="Min"/> is larger, that one counts.</param>
/// <param name="Mode">1: degrees, the short way round. 2: radians. 3 and 4: the same, and the result is from -180 to 180 degrees. Others: a plain number.</param>
/// <param name="Initial">Where it starts. Below 0: at the first value it follows.</param>
public sealed record ASFloatController(uint Flags, float Rate, int Mode, float Initial, float Multiplier, float Offset, float Min, float Max)
{
    private static readonly GameFloat ToRadians = 0.01745329238474369f, ToDegrees = 57.2957763671875f, Turn = 6.2831854820251465f, Turns = 0.15915493667125702f, Half = 3.1415927410125732f, Same = 1.1920929e-07f;
    public bool IsCommand => (int)Flags < 0;
    public int Index => (ushort)Flags;

    /// <summary>
    /// One step, as in as::Context::parseParameter&lt;float&gt;. <paramref name="state"/> is what it keeps: infinite before the first
    /// step, null for a node that has no place for it (<see cref="ASNode.KeepsState"/>).
    /// </summary>
    public float Step(ref float? state, float target, float frames)
    {
        GameFloat v = target, initial = Initial, rate = Rate, min = Min;
        if (state is float old)
        {
            GameFloat s = old;
            if (float.IsPositiveInfinity(old)) state = s = initial >= 0 ? Initial : target;
            v = s;
            if (rate <= 0) state = v = target;
            else if (Mode is 1 or 3)
            {
                var a = Turned(s * ToRadians, target * ToRadians, rate * ToRadians, frames);
                state = v = (Mode == 3 ? Halved(a) : a) * ToDegrees;
            }
            else if (Mode == 2) state = v = Turned(s, target, rate, frames);
            else if (Mode == 4) state = v = Halved(Turned(s, target, rate, frames));
            else if (s != target) state = v = Toward(s, target, rate * frames);
        }
        v = Offset + Multiplier * v;
        GameFloat top = v > Max ? Max : (float)v;
        return v < min ? min : top;
    }

    private static GameFloat Toward(GameFloat from, GameFloat to, GameFloat by)
    {
        if (from < to) { var up = from + by; return up >= from && !(up >= to) ? up : to; }
        if (from > to) { var down = from - by; return down <= from && down > to ? down : to; }
        return from;
    }
    // 0x7100d09040
    private static GameFloat Turned(GameFloat from, GameFloat to, GameFloat rate, GameFloat frames)
    {
        from = Wrapped(from); to = Wrapped(to);
        var d = to - from;
        if (d >= -Same && d <= Same) return to;
        if (d > Half) from += Turn; else if (d < -Half) to += Turn;
        from = Wrapped(from < to || from > to ? Toward(from, to, rate * frames) : from);
        d = to - from;
        return d >= -Same && d <= Same ? to : from;
    }
    private static GameFloat Wrapped(GameFloat a)
    {
        GameFloat t = a * Turns; int n = (int)t; if (t != n && t < 0) n--;
        a -= n * Turn;
        return a >= Turn || a <= 0 ? 0 : a;
    }
    // 0x7100d08fa8
    private static GameFloat Halved(GameFloat a) { a = Wrapped(a); if (!(a >= Half)) return a; a += -Turn; return a > -Half ? a : -Half; }
}

/// <summary>A named value of a node.</summary>
public readonly record struct ASParameter(string Name, ASValue Value)
{
    public override string ToString() => $"{Name} = {Value}";
}

/// <summary>
/// What a node is. The numbers are those of as::Extractor::initialize (0x710105fbb0). The exe has no name for three of them, and no file of the
/// game has them: <see cref="Empty5"/> and <see cref="Empty15"/> become the plain as::Element, which does nothing and has no children, and
/// <see cref="PassThrough"/> plays its first child and says from the start that it is finished (0x71022eaaa8, 0x71022eab24).
/// </summary>
public enum ASNodeType
{
    FloatSelector = 1, StringSelector, SkeletalAnimation, State, Empty5, OneDimensionalBlender, Sequential, IntSelector, Simultaneous, Event,
    MaterialAnimation, FrameController, DummyAnimation, RandomSelector, Empty15, PreviousTagSelector, BonePositionSelector, BoneVisibilityAnimation,
    InitialFrame, BoneBlender, BoolSelector, Alert, SubtractAnimation, ShapeAnimation, PassThrough,
}

/// <summary>A link from a node to a child. The last child of a selector is taken if no other fits, whatever its value.</summary>
/// <param name="Node">The child's index.</param>
/// <param name="Value">
/// Selectors: what has to be equal, or the lowest value (<see cref="ASNodeType.FloatSelector"/>, <see cref="ASNodeType.BonePositionSelector"/>),
/// or the weight (<see cref="ASNodeType.RandomSelector"/>). <see cref="ASNodeType.OneDimensionalBlender"/>: the lower end.
/// </param>
/// <param name="Max">The highest value or upper end, for the types that have one.</param>
/// <param name="Tags">For <see cref="ASNodeType.PreviousTagSelector"/>: one of them is enough. Null for the last child, which is for everything else.</param>
public sealed record ASChild(int Node, ASValue? Value = null, ASValue? Max = null, IReadOnlyList<string>? Tags = null);

public enum ASCompare : ushort { Greater, GreaterOrEqual, Equal, NotEqual, LessOrEqual, Less }

/// <summary>One condition of a state link. Strings: equal is 0, and otherwise the order of the first different characters counts as -1 or 1 against 0.</summary>
public sealed record ASCondition(ASCompare Compare, ASValue Left, ASValue Right);

/// <summary>A way from a node of a state machine to the next (as::ResStateLink::isFinished 0x71022e3100, as::Extractor::getNextStateMachineNode 0x7100644cc8).</summary>
/// <param name="Target">The index of the next node.</param>
/// <param name="Check">When it counts. 0: when the game asks for the next node. 1: also between that. 2: only once the node says that it is over.</param>
/// <param name="StaysOnNode">With <paramref name="Check"/> 0 or 2: the state machine stays on its node.</param>
/// <param name="Conditions">All have to be true. None: the node has to be finished.</param>
public sealed record ASStateLink(int Target, int Check, bool StaysOnNode, IReadOnlyList<ASCondition> Conditions)
{
    /// <summary>as::ResStateLink::isFinished (0x71022e3100).</summary>
    /// <param name="nodeIsFinished">What counts without conditions.</param>
    /// <param name="get">Gives the string, int, float or bool that a value stands for.</param>
    public bool IsMet(bool nodeIsFinished, Func<ASValue, object> get) => Conditions.Count == 0 ? nodeIsFinished : Conditions.All(c =>
    {
        GameFloat same = 1.1920929e-07f;
        (GameFloat a, GameFloat b, bool equal) = (get(c.Left), get(c.Right)) switch
        {
            (float x, float y) => (x, y, Near(x, y)),
            (int x, int y) => (x, y, x == y),
            (bool x, bool y) => (x ? 1f : 0, y ? 1f : 0, x == y),
            var (x, y) => string.CompareOrdinal((string)x, (string)y) is var o ? (Math.Sign(o), 0f, o == 0) : default,
        };
        return c.Compare switch
        {
            ASCompare.Greater => !(a <= b), ASCompare.GreaterOrEqual => !(a < b), ASCompare.Equal => equal, ASCompare.NotEqual => !equal,
            ASCompare.LessOrEqual => !(b < a), ASCompare.Less => !(b <= a), _ => true,
        };
        bool Near(GameFloat x, GameFloat y) { var d = x - y; return d >= -same && d <= same; }
    });
}

/// <summary>What a node does when it is in step with others, or when a blend starts.</summary>
public sealed class ASSync
{
    /// <summary>0: a morph, <see cref="Frames"/> long. 1: where the node is in step: at <see cref="Frames"/>, or if below 0 at <see cref="Ratio"/> of its length. 3: its animation may be missing.</summary>
    public required int Type { get; init; }
    public required Guid Guid { get; init; }
    /// <summary>Types 0 and 1. For a morph, below 0: as long as the controller says.</summary>
    public ASValue? Frames { get; init; }
    /// <summary>Type 1.</summary>
    public ASValue? Ratio { get; init; }
    /// <summary>Type 0: the kind of interpolation.</summary>
    public int Interpolation { get; init; }
}

public sealed class ASNode
{
    public required int Index { get; init; }
    public required ASNodeType Type { get; init; }
    public required Guid Guid { get; init; }
    public required IReadOnlyList<string> Tags { get; init; }
    /// <summary>The state machine looks no further here: neither at this node's links nor below it.</summary>
    public required bool HasNoStateLinks { get; init; }
    /// <summary>The number of its entry in <see cref="ASFile.XLinkActions"/>, or -1.</summary>
    public required int XLinkProperty { get; init; }
    /// <summary>
    /// What the node's own code reads, in the order of the file. The names are not from the game: they say what its code does with the value.
    /// </summary>
    /// <remarks>
    /// <para><see cref="ASNodeType.RandomSelector"/>. ExcludeCount: how many of its last choices it does not choose again.</para>
    /// <para><see cref="ASNodeType.Sequential"/>. Unread: the exe makes the value ready but does not ask for it. 0 in all files.</para>
    /// <para>
    /// <see cref="ASNodeType.SkeletalAnimation"/>, for the movement that the model takes from its animation (as::RetargetScale::calc 0x710065b6f8).
    /// LeavingMotion, while the node is being left: 1, none, and otherwise all but the turning. StartMotion, in the step in which the animation starts:
    /// 1, none; 2, the animation does not count at all; otherwise that of a whole step from its start.
    /// </para>
    /// <para>
    /// <see cref="ASNodeType.MaterialAnimation"/>, <see cref="ASNodeType.BoneVisibilityAnimation"/>. EndsOnLeave: when the node is left, the animation
    /// is applied a last time and taken off the model (0x71022ea408, 0x71022e7a6c). Otherwise it stays on it.
    /// </para>
    /// <para>
    /// <see cref="ASNodeType.FrameController"/>. Reverse: the frames run from the end to the start (0x71006710ec). EventStart: the frame from which
    /// events count when the animation starts, or below 0 for its first (as::Context::updateEvent 0x7100912be0). SkipsEventsAfterPause: events at one
    /// frame do not happen in the first step after a pause (engine::component::ASComponent::onCancelPause 0x7102adbff8). GlobalClock: the frame comes
    /// from a clock that all actors share, so that they are in step (engine::as::ASModule::calc 0x7102adc670, as::Element_AnimationBase::calcFrame
    /// 0x71009307c0).
    /// </para>
    /// <para>
    /// <see cref="ASNodeType.InitialFrame"/>. OrSameAnimation: the frame is also taken over from the same animation, and not only from one with a
    /// fitting tag (0x7100ee9554).
    /// </para>
    /// <para>
    /// <see cref="ASNodeType.BoneBlender"/>. MainChild: the child that counts for the morph, for being in step and for the name: 0, the first,
    /// otherwise the second (0x71022e80b8, 0x71022e8770, 0x71022e8860). FinishesWith: the node is over with its first child (1), with its second (2), or
    /// only when both are (0x7100dc6b10).
    /// </para>
    /// </remarks>
    public required IReadOnlyList<ASParameter> Parameters { get; init; }
    public required IReadOnlyList<ASChild> Children { get; init; }
    public required IReadOnlyList<ASStateLink> StateLinks { get; init; }
    /// <summary>The nodes of type <see cref="ASNodeType.Event"/> that belong to it.</summary>
    public required IReadOnlyList<int> Events { get; init; }
    /// <summary>The nodes that set its frames. The exe takes the first <see cref="ASNodeType.FrameController"/> and the first <see cref="ASNodeType.InitialFrame"/>.</summary>
    public required IReadOnlyList<int> Frames { get; init; }
    public required IReadOnlyList<ASSync> Syncs { get; init; }
    /// <summary>The controllers for which the engine keeps a state per node.</summary>
    public required Range Controllers { get; init; }
    /// <summary>For <see cref="ASNodeType.Event"/>: its number in <see cref="ASFile.Events"/>. Also what other files know it by: its <see cref="Guid"/>.</summary>
    public int EventIndex => Type == ASNodeType.Event ? (int)this["Event"].Value : -1;
    public bool KeepsState(ASValue v) => v.Source == ASValueSource.Controller && v.Index >= Controllers.Start.Value && v.Index < Controllers.End.Value;
    /// <summary>
    /// The number of the child that a selector takes, in <see cref="Children"/>: the first that fits, and otherwise the last. Not for
    /// <see cref="ASNodeType.RandomSelector"/> and <see cref="ASNodeType.BonePositionSelector"/>.
    /// </summary>
    /// <param name="value">What the selector's own value is now. For <see cref="ASNodeType.PreviousTagSelector"/>: the tags, as a collection of strings.</param>
    /// <param name="get">Gives the string, int or float that the value of a child stands for.</param>
    public int SelectChild(object value, Func<ASValue, object> get)
    {
        if (Type == ASNodeType.BoolSelector) return (bool)value ? 0 : 1;
        for (int i = 0; i < Children.Count - 1; i++)
        {
            var c = Children[i];
            if (Type switch
            {
                ASNodeType.FloatSelector => (GameFloat)(float)get(c.Value!.Value) <= (float)value && (GameFloat)(float)value <= (float)get(c.Max!.Value),
                ASNodeType.IntSelector or ASNodeType.StringSelector => get(c.Value!.Value).Equals(value),
                ASNodeType.PreviousTagSelector => c.Tags!.Any(((IEnumerable<string>)value).Contains),
                _ => throw new InvalidOperationException($"{Type} does not select by a value"),
            }) return i;
        }
        return Children.Count - 1;
    }

    /// <summary>
    /// The way on from this node, or null (as::Extractor::getNextStateMachineNode 0x7100644cc8). The game looks at the active children first,
    /// and does not take a way with <see cref="ASStateLink.Check"/> 0 or 2 that leads round in a circle.
    /// </summary>
    /// <param name="asked">Whether the next node is asked for, or the game only looks if it has to go on.</param>
    /// <param name="isFinished">Whether the node is finished.</param>
    /// <param name="get">Gives the string, int, float or bool that a value stands for.</param>
    public ASStateLink? NextState(bool asked, bool isFinished, Func<ASValue, object> get) => HasNoStateLinks ? null
        : StateLinks.FirstOrDefault(l => (l.Check == 1 || asked && (l.Check == 0 || l.Check == 2 && isFinished)) && l.IsMet(isFinished, get));

    public ASValue this[string parameter] => Parameters.First(p => p.Name == parameter).Value;
    public override string ToString() => $"{Index}: {Type}";
}

/// <summary>What the game plays by name.</summary>
public sealed class ASCommand
{
    public required string Name { get; init; }
    public required Guid Guid { get; init; }
    public required IReadOnlyList<string> Tags { get; init; }
    /// <summary>The float at +8, for the most part -1. No code that reads it was found in the exe.</summary>
    public required ASValue Unread { get; init; }
    /// <summary>It does not start again while it runs, if the caller leaves that to the file (as::Context::morphCommand 0x7100d288ec).</summary>
    public required ASValue IgnoresSame { get; init; }
    /// <summary>The kind of interpolation, if neither the caller nor a transition says. 0: the controller's.</summary>
    public required int Interpolation { get; init; }
    /// <summary>The index of the node it starts at.</summary>
    public required int Node { get; init; }
    public override string ToString() => Name;
}

/// <summary>An event at a frame, or from one to another.</summary>
public sealed class ASEvent
{
    public required string Name { get; init; }
    /// <summary>The word at +0xc: room for the number that the game has for <see cref="Name"/>. The exe puts it there as the file loads, so what is in the file does not count.</summary>
    public required uint RuntimeId { get; init; }
    public required uint Hash { get; init; }
    public required float Start { get; init; }
    /// <summary>Null for an event at one frame.</summary>
    public float? End { get; init; }
    /// <summary>Always taken as they are: the exe does not look at their flags (as::Extractor::getEventParam).</summary>
    public required IReadOnlyList<ASValue> Parameters { get; init; }
    public override string ToString() => $"{Name} {Start}{(End is float e ? $"-{e}" : "")}";
}

/// <summary>What happens to a parameter when one command follows another.</summary>
/// <param name="BuiltIn">See <paramref name="Parameter"/>.</param>
/// <param name="Value">What the parameter gets.</param>
/// <param name="From">Empty: any.</param>
/// <param name="To">Empty: any but those of <paramref name="Except"/>.</param>
/// <param name="Except">A group of <see cref="ASFile.CommandGroups"/>.</param>
/// <param name="GoesOn">The next fitting transitions of the group count too.</param>
/// <param name="Parameter">A name for the game, or one of <see cref="ASCommandData"/> (<paramref name="BuiltIn"/>).</param>
public sealed record ASTransition(string From, string To, IReadOnlyList<string>? Except, bool GoesOn, string Parameter, ASCommandData? BuiltIn, ASValue Value);

/// <summary>Transitions that are looked through in order.</summary>
/// <param name="Slots">Bit n: it counts for slot n.</param>
/// <param name="Transitions">The first that fits counts, and see <see cref="ASTransition.GoesOn"/>.</param>
public sealed record ASTransitionGroup(uint Slots, IReadOnlyList<ASTransition> Transitions);

/// <summary>A bone of a <see cref="ASBoneGroup"/>.</summary>
/// <param name="Name">Its name in the model.</param>
/// <param name="Weight">Its weight, which the exe rounds to four decimals.</param>
/// <param name="ChildrenOnly">Only the bones below it get the weight (in the file: -1 - weight).</param>
public readonly record struct ASBone(string Name, float Weight, bool ChildrenOnly);

/// <summary>Weights for the bones of a model.</summary>
/// <param name="Name">What the nodes know it by.</param>
/// <param name="Inherits">Bones that are not named get the weight of their parent. Otherwise, and without a parent: 1.</param>
/// <param name="Bones">The bones that are named.</param>
public sealed record ASBoneGroup(string Name, bool Inherits, IReadOnlyList<ASBone> Bones)
{
    /// <summary>The weight of every bone of a model (as::BoneGroupSet::initialize 0x710090f3e8, as::Extractor::getBoneUnkFloatIndex 0x710090fbd0).</summary>
    /// <param name="model">The bones of the model: the name, and the number of the parent or -1.</param>
    public float[] GetWeights(IReadOnlyList<(string Name, int Parent)> model)
    {
        var own = new float?[model.Count]; var below = new float?[model.Count];
        float Of(int bone, bool forChild)
        {
            if (own[bone] == null)
            {
                foreach (var b in Bones)
                {
                    if (b.Name != model[bone].Name) continue;
                    float w = (GameFloat)MathF.Round((GameFloat)b.Weight * 10000f, MidpointRounding.AwayFromZero) / 10000f;
                    if (b.ChildrenOnly) below[bone] = w; else own[bone] = w;
                    if (own[bone] != null && below[bone] != null) break;
                }
                if (!(forChild && below[bone] != null)) own[bone] ??= Inherits && model[bone].Parent >= 0 ? Of(model[bone].Parent, true) : 1;
            }
            return forChild && below[bone] is float f ? f : own[bone]!.Value;
        }
        return model.Select((_, i) => Of(i, false)).ToArray();
    }
}

/// <summary>A part of the model that a slot plays on (as::Partial::reset 0x710090c1dc).</summary>
/// <param name="Name">The slot's name.</param>
/// <param name="ModelBone">Looked up in the model if not empty.</param>
/// <param name="Flag">Bit 0 of the u16 at +2. It is not set in any file of the game.</param>
/// <param name="Bones">Its bones.</param>
public sealed record ASPartial(string Name, string ModelBone, bool Flag, IReadOnlyList<ASPartialBone> Bones);

/// <summary>A bone of a <see cref="ASPartial"/>.</summary>
/// <param name="Name">The bone's name.</param>
/// <param name="Value">The s16 at +4, which the exe passes on to the model with <paramref name="Flag"/>.</param>
/// <param name="Flag">Whether the s16 at +6 is not 0.</param>
public readonly record struct ASPartialBone(string Name, short Value, bool Flag);

/// <summary>What a node sets for effects and sounds while it plays (as::Element::updateXLinkProperties 0x71022e734c).</summary>
/// <param name="Property">The name of the property.</param>
/// <param name="Description">The description that goes with it.</param>
/// <param name="Value">What the property gets.</param>
public readonly record struct ASXLinkAction(string Property, string Description, string Value);

public sealed class ASBlackboardEntry
{
    public required string Name { get; init; }
    public required ASType Type { get; init; }
    public object? Default { get; init; }
    /// <summary>The blackboard file that it comes from, if any, and the three words that go with it.</summary>
    public string? FileName { get; init; }
    public (uint, uint, uint)? FileInfo { get; init; }
    public override string ToString() => $"{Name} = {Default}";
}

/// <summary>
/// An animation sequence (.asb), read as as::Extractor (initialize 0x710105fbb0) and the nodes read it. Nothing in it is played.
/// </summary>
public sealed class ASFile
{
    public const uint SupportedVersion = 0x417;
    private const int HeaderSize = 0x6c, CommandSize = 0x30, NodeSize = 0x24;
    private readonly ReadOnlyMemory<byte> _data;
    private readonly Dictionary<int, ASFloatController> _controllers = [];
    private readonly Dictionary<Guid, int> _byGuid = [];

    public uint Version { get; }
    public string Name { get; }
    /// <summary>In the order of the names, as the search needs it.</summary>
    public IReadOnlyList<ASCommand> Commands { get; }
    public IReadOnlyList<ASNode> Nodes { get; }
    public IReadOnlyList<IReadOnlyList<ASEvent>> Events { get; }
    /// <summary>
    /// The <see cref="AnimationEventFile"/> that the game loads along with this file, or null if there are no <see cref="Events"/>
    /// (engine::resource::ASResource::initialize_ 0x710105f86c). It goes on without it if there is no such file.
    /// </summary>
    public string? EventFilePath => Events.Count > 0 ? $"AnimationEvent/AsNode/{Name}.baev" : null;
    public IReadOnlyList<ASTransitionGroup> Transitions { get; }
    public IReadOnlyList<IReadOnlyList<string>> CommandGroups { get; }
    public IReadOnlyList<ASPartial> Partials { get; }
    public IReadOnlyList<ASBoneGroup> BoneGroups { get; }
    public IReadOnlyList<ASBlackboardEntry> Blackboard { get; }
    /// <summary>The tags that count between commands.</summary>
    public IReadOnlyList<string> Tags { get; }
    public IReadOnlyList<ASXLinkAction> XLinkActions { get; }
    public IReadOnlyList<(string Name, float Value)> MaterialBlends { get; }
    /// <summary>How many nodes keep results between frames.</summary>
    public int ResultCount { get; }
    public AIExpressions? Expressions { get; }

    /// <exception cref="ResourceLoadException">Not a version that the exe takes (engine::resource::ASResource::initialize_ 0x710105f86c), or broken.</exception>
    public ASFile(ReadOnlyMemory<byte> data)
    {
        _data = data;
        try
        {
            if (data.Length < HeaderSize) throw new ResourceLoadException("Too short for an AS file");
            Version = (uint)I(4);
            if (Version != SupportedVersion) throw new ResourceLoadException($"AS file of version 0x{Version:x}, the game only takes 0x{SupportedVersion:x}");
            Name = Text(I(8));
            if (I(I(0x28)) > 0) ResolveEnums();
            ResultCount = I(0x44);
            Blackboard = ReadBlackboard(I(0x20));
            Expressions = I(0x60) == 0 ? null : new AIExpressions(_data[I(0x60)..]);
            Commands = List(I(0xc), i => ReadCommand(HeaderSize + CommandSize * i));
            Nodes = List(I(0x10), ReadNode);
            Events = List(I(0x14), i => ReadEvents(I(I(0x30) + 4 * i)));
            CommandGroups = I(0x64) <= 0 ? [] : List(I(I(0x64)), i => Texts(I(I(0x64) + 4 + 4 * i)));
            Transitions = List(I(I(0x54)), i => ReadTransitions(I(0x54) + 8 + 12 * i));
            Partials = ReadPartials(I(0x34), I(0x18));
            BoneGroups = List(I(0x4c), i => { int o = I(0x48) + 16 * i; return new ASBoneGroup(Text(I(o + 4)), I(o + 12) == 0, List(I(o + 8), k => { int b = I(o) + 8 * k; float w = F(b + 4); return new ASBone(Text(I(b)), w < 0 ? -1 - w : w, w < 0); })); });
            Tags = Texts(I(0x58));
            XLinkActions = I(0x5c) == 0 ? [] : List(I(I(0x5c)), i => { int o = I(0x5c) + 4 + 12 * i; return new ASXLinkAction(Text(I(o)), Text(I(o + 4)), Text(I(o + 8))); });
            MaterialBlends = I(0x68) <= 0 ? [] : List(I(I(0x68)), i => { int o = I(0x68) + 4 + 8 * i; return (Text(I(o)), F(o + 4)); });
            foreach (var n in Nodes) _byGuid.TryAdd(n.Guid, n.Index);
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException) { throw new ResourceLoadException("Broken AS file: something in it lies outside of it", e); }
    }

    /// <summary>The search of as::Handle::findCommandByNameFull (0x7100d0d63c). Null: the game reports "Command not found".</summary>
    public ASCommand? FindCommand(string name)
    {
        int low = -1, high = Commands.Count - 1; if (high < 0) return null;
        var bytes = Encoding.UTF8.GetBytes(name);
        int Order(int i) => bytes.AsSpan().SequenceCompareTo(Encoding.UTF8.GetBytes(Commands[i].Name));
        while (high - low > 1)
        {
            int at = low + (high - low >> 1), order = Order(at);
            if (order == 0) return Commands[at];
            if (order < 0) high = at; else low = at;
        }
        return Order(high) == 0 ? Commands[high] : null;
    }

    public ASNode? FindNode(Guid guid) => _byGuid.TryGetValue(guid, out int i) ? Nodes[i] : null;

    /// <summary>
    /// The transitions between two commands (as::Handle::handleTransition 0x7100dd5aac): in each group of the slot the first that
    /// fits, and those after it for as long as they go on.
    /// </summary>
    public IEnumerable<ASTransition> GetTransitions(string from, string to, int slot = 0)
    {
        foreach (var g in Transitions)
        {
            if ((g.Slots >> (slot & 31) & 1) == 0) continue;
            foreach (var t in g.Transitions)
            {
                if (t.From.Length > 0 && t.From != from || (t.To.Length > 0 ? t.To != to : t.Except?.Contains(to) == true)) continue;
                yield return t;
                if (!t.GoesOn) break;
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------------------
    private int I(int o) => BinaryPrimitives.ReadInt32LittleEndian(_data.Span[o..]);
    private uint U(int o) => (uint)I(o);
    private float F(int o) => BitConverter.Int32BitsToSingle(I(o));
    private ushort U16(int o) => BinaryPrimitives.ReadUInt16LittleEndian(_data.Span[o..]);
    private short S16(int o) => (short)U16(o);
    private byte B(int o) => _data.Span[o];
    private Guid G(int o) => new(_data.Span.Slice(o, 16));
    private string Text(int o)
    {
        var s = _data.Span[(I(0x24) + o)..]; int n = s.IndexOf((byte)0);
        return Encoding.UTF8.GetString(n < 0 ? throw new ResourceLoadException("Broken AS file: a string without an end") : s[..n]);
    }
    private List<T> List<T>(int count, Func<int, T> read)
    {
        if (count > _data.Length) throw new ResourceLoadException("Broken AS file: a count is larger than the file");
        var l = new List<T>(Math.Max(count, 0)); for (int i = 0; i < count; i++) l.Add(read(i)); return l;
    }
    /// <summary>A count, then names. 0: none.</summary>
    private List<string> Texts(int o) => o == 0 ? [] : List(I(o), i => Text(I(o + 4 + 4 * i)));

    /// <summary>as::ASMgr::resolveEnum (0x7101060e4c) asks the game's list of enums; no file of the game has any, so there is nothing to find out about it.</summary>
    private static void ResolveEnums() => throw new ResourceLoadException("AS file with enums, which are not supported: no file of the game has any");

    private ASValue Value(ASType type, int o)
    {
        uint flags = U(o);
        object v = type switch { ASType.String => (int)flags < 0 ? "" : Text(I(o + 4)), ASType.Int => I(o + 4), ASType.Float => F(o + 4), ASType.Bool => I(o + 4) != 0, _ => V3(o + 4) };
        var value = new ASValue(type, flags, v);
        return value.Source == ASValueSource.Controller ? value with { Controller = Controller(value.Index) } : value;
    }
    private Vector3 V3(int o) => new(F(o), F(o + 4), F(o + 8));
    private ASValue Raw(ASType type, int o) => new(type, 0, type switch { ASType.Int => I(o), ASType.Bool => I(o) != 0, _ => F(o) });
    private ASFloatController Controller(int i)
    {
        if (_controllers.TryGetValue(i, out var c)) return c;
        int o = I(0x40) + 0x20 * i;
        return _controllers[i] = new(U(o), F(o + 4), I(o + 8), F(o + 12), F(o + 16), F(o + 20), F(o + 24), F(o + 28));
    }

    private ASCommand ReadCommand(int o) => new()
    {
        Name = Text(I(o)), Tags = Texts(I(o + 4)), Unread = Value(ASType.Float, o + 8), IgnoresSame = Value(ASType.Bool, o + 0x10), Interpolation = I(o + 0x18), Guid = G(o + 0x1c), Node = U16(o + 0x2c),
    };

    private ASNode ReadNode(int index)
    {
        int o = HeaderSize + CommandSize * I(0xc) + NodeSize * index; var type = (ASNodeType)U16(o);
        if (!Bodies.TryGetValue(type, out var body)) throw new ResourceLoadException($"AS node {index}: the game has no type {(int)type}");
        int at = I(o + 8), con = at + body.Connections;
        // pairs of count and first, in this order: states, (not read by any node), children, state links, events, frames
        List<T> Linked<T>(int pair, Func<int, T> read) => body.Connections < 0 ? [] : List(B(con + 2 * pair), k => read(I(con + 12 + 4 * (B(con + 2 * pair + 1) + k))));
        int first = U16(o + 12), children = body.Connections < 0 ? 0 : B(con + 4), last = children == 0 ? -1 : I(con + 12 + 4 * (B(con + 5) + children - 1));
        return new()
        {
            Index = index, Type = type, Guid = G(o + 0x14), Tags = Texts(I(o + 4)), HasNoStateLinks = (B(o + 3) & 1) != 0, XLinkProperty = U16(o + 0x12) - 1, Controllers = first..(first + U16(o + 14)),
            Parameters = body.Parameters.Select(p => new ASParameter(p.Name, p.Kind switch
            {
                'S' => Value(ASType.String, at + p.Offset), 'I' => Value(ASType.Int, at + p.Offset), 'F' => Value(ASType.Float, at + p.Offset), 'B' => Value(ASType.Bool, at + p.Offset),
                'u' => Raw(ASType.Int, at + p.Offset), 's' => new ASValue(ASType.String, 0, Text(I(at + p.Offset))), _ => new ASValue(ASType.Pointer, 0, Texts(I(at + p.Offset))),
            })).ToList(),
            Children = Linked(2, c => body.Child switch
            {
                'S' or 'I' => new ASChild(S16(c + 8), Value(body.Child == 'S' ? ASType.String : ASType.Int, c)), 'W' => new ASChild(S16(c + 8), Value(ASType.Float, c)),
                'F' => new ASChild(S16(c + 16), Value(ASType.Float, c), Value(ASType.Float, c + 8)), 'T' => new ASChild(S16(c + 4), Tags: c == last ? null : Texts(I(c))), _ => new ASChild(S16(c)),
            }),
            StateLinks = Linked(3, c => ReadStateLink(I(c))).Where(l => l != null).ToList()!,
            Events = Linked(4, c => (int)S16(c)), Frames = Linked(5, c => (int)S16(c)),
            Syncs = List(B(o + 2), k => ReadSync(I(0x38) + 0x18 * I(I(0x3c) + 4 * (U16(o + 16) + k)))),
        };
    }

    private ASSync ReadSync(int o)
    {
        int type = U16(o), d = I(o + 4);
        return new() { Type = type, Guid = G(o + 8), Frames = type is 0 or 1 ? Value(ASType.Float, d) : null, Ratio = type == 1 ? Value(ASType.Float, d + 8) : null, Interpolation = type == 0 ? I(d + 8) : 0 };
    }

    private ASStateLink? ReadStateLink(int index)
    {
        if (index < 0) return null;
        int o = I(0x2c) + 4 + 0x60 * index; var list = new List<ASCondition>();
        for (int i = 0, c = o + 0x10; i < 4 && U16(c) != 0; i++, c += 0x14)
        {
            var type = U16(c) switch { 1 => ASType.Float, 2 => ASType.Int, 3 => ASType.Bool, _ => ASType.String };
            list.Add(new((ASCompare)U16(c + 2), Value(type, c + 4), Value(type, c + 12)));
        }
        return new(U16(o + 2), I(o + 4), B(o + 8) != 0, list);
    }

    private IReadOnlyList<ASEvent> ReadEvents(int o)
    {
        int points = I(o), spans = I(o + 4);
        ASEvent Read(int e, bool span) => new()
        {
            Name = Text(I(e)), RuntimeId = U(e + 12), Hash = U(e + 16), Start = F(e + 20), End = span ? F(e + 24) : null,
            Parameters = List(I(I(e + 8)), i =>
            {
                uint w = U(I(e + 8) + 4 + 4 * i); int v = (int)(w & 0xfffffff);
                var type = (w >> 24) switch { 0x40 => ASType.String, 0x30 => ASType.Float, 0x20 => ASType.Int, 0x10 => ASType.Bool, _ => throw new ResourceLoadException($"AS event parameter of type 0x{w >> 24:x}") };
                return type == ASType.String ? new ASValue(type, U(v), Text(I(v + 4))) : Raw(type, v + 4) with { Flags = U(v) };
            }),
        };
        return [.. List(points, i => Read(o + 8 + 0x18 * i, false)), .. List(spans, i => Read(o + 8 + 0x18 * Math.Max(points, 0) + 0x1c * i, true))];
    }

    private ASTransitionGroup ReadTransitions(int o) => new(U(o + 4), List(I(o), i =>
    {
        int t = I(o + 8) + 0x20 * i, except = S16(t + 10); string name = Text(I(t + 12));
        var type = B(t + 8) switch { 0 => ASType.Int, 1 => ASType.String, 2 => ASType.Float, 3 => ASType.Bool, _ => ASType.Vector3 };
        int known = Array.IndexOf(CommandDataNames, name);
        return new ASTransition(Text(I(t)), Text(I(t + 4)), except > 0 ? CommandGroups[except - 1] : null, B(t + 9) != 0, name, known < 0 ? null : (ASCommandData)known, Value(type, t + 16));
    }));
    private static readonly string[] CommandDataNames = ["__PLAY_FRAME_RATE__", "__RANDOM_VALUE_FLOAT__", "__RANDOM_VALUE_FLOAT_IN_FRAME__", "__CURRENT_COMMAND_NAME__", "__FADE_IN_FRAME_AT_COMMAND_SET__", "__INTERPOLATION_TYPE_AT_COMMAND_SET__", "__CURRENT_COMMAND_TIME__", "__SLOT_SYNC_TARGET__"];

    private List<ASPartial> ReadPartials(int o, int count) => List(count, _ =>
    {
        int at = o, n = S16(o); o += 12 + 8 * n;
        return new ASPartial(Text(I(at + 4)), Text(I(at + 8)), (U16(at + 2) & 1) != 0, List(n, k => new ASPartialBone(Text(I(at + 12 + 8 * k)), S16(at + 16 + 8 * k), S16(at + 18 + 8 * k) != 0)));
    });

    private List<ASBlackboardEntry> ReadBlackboard(int o)
    {
        int defaults = o + 0x30 + 4 * (U16(o + 0x28) + U16(o + 0x2a)), files = defaults + U16(o + 0x24) + 12 * U16(o + 0x20); var all = new List<ASBlackboardEntry>();
        for (int t = 0; t < 6; t++)
        {
            var type = (ASType)t; int size = type switch { ASType.Vector3 => 12, _ => 4 }, from = defaults + U16(o + 8 * t + 4);
            for (int i = 0; i < U16(o + 8 * t); i++)
            {
                uint w = U(o + 0x30 + 4 * (U16(o + 8 * t + 2) + i)); int v = from + size * i, f = files + 16 * (int)(w >> 24 & 0x7f); bool file = (int)w < 0;
                all.Add(new()
                {
                    Name = Text((int)(w & 0xffffff)), Type = type, FileName = file ? Text(I(f)) : null, FileInfo = file ? (U(f + 4), U(f + 8), U(f + 12)) : null,
                    Default = type switch { ASType.String => Text(I(v)), ASType.Int => I(v), ASType.Float => F(v), ASType.Bool => I(v) != 0, ASType.Vector3 => V3(v), _ => null },
                });
            }
        }
        return all;
    }

    /// <summary>
    /// What the node types read from their part of the file (offsets of the flags), and where their connections are. S, I, F, B: a value that
    /// can come from elsewhere; u: a plain number; s: a plain string; t: tags. The child letter: what goes with a child.
    /// </summary>
    internal sealed record Body(int Connections, char Child, params (int Offset, char Kind, string Name)[] Parameters);
    internal static readonly Dictionary<ASNodeType, Body> Bodies = new()
    {
        [ASNodeType.FloatSelector] = new(0x14, 'F', (0, 'F', "Value"), (8, 'B', "Sync"), (0x10, 'u', "Force")),
        [ASNodeType.StringSelector] = new(0x14, 'S', (0, 'S', "Value"), (8, 'B', "Sync"), (0x10, 'u', "Force")),
        [ASNodeType.IntSelector] = new(0x14, 'I', (0, 'I', "Value"), (8, 'B', "Sync"), (0x10, 'u', "Force")),
        [ASNodeType.BoolSelector] = new(0x14, '-', (0, 'B', "Value"), (8, 'B', "Sync"), (0x10, 'u', "Force")),
        [ASNodeType.RandomSelector] = new(0x18, 'W', (0, 'u', "SelectFlag"), (4, 'B', "Sync"), (0xc, 'I', "ExcludeCount"), (0x14, 'u', "Force")),
        [ASNodeType.PreviousTagSelector] = new(4, 'T', (0, 'u', "Mode")),
        [ASNodeType.BonePositionSelector] = new(0x20, 'F', (0, 'S', "Bone1"), (8, 'S', "Bone2"), (0x10, 'u', "Axis"), (0x14, 'u', "SelectFlag"), (0x18, 'B', "Sync")),
        [ASNodeType.OneDimensionalBlender] = new(0xc, 'F', (0, 'F', "Value"), (8, 'u', "Mode")),
        [ASNodeType.Sequential] = new(0x18, '-', (0, 'B', "UseSyncMultiplier"), (8, 'I', "SyncMultiplier"), (0x10, 'I', "Unread")),
        [ASNodeType.Simultaneous] = new(4, '-', (0, 'u', "Mode")),
        [ASNodeType.Event] = new(4, '-', (0, 'u', "Event")),
        [ASNodeType.SkeletalAnimation] = new(0x20, '-', (0, 'S', "Animation"), (8, 'u', "LeavingMotion"), (0xc, 'u', "StartMotion"), (0x10, 'B', "AddsFrames"), (0x18, 'F', "AddedFrames")),
        [ASNodeType.MaterialAnimation] = new(0x14, '-', (0, 'u', "Blend"), (4, 'S', "Animation"), (0xc, 'B', "EndsOnLeave")),
        [ASNodeType.BoneVisibilityAnimation] = new(0x20, '-', (0, 'S', "Animation"), (8, 'B', "EndsOnLeave"), (0x10, 'B', "AddsFrames"), (0x18, 'F', "AddedFrames")),
        [ASNodeType.ShapeAnimation] = new(8, '-', (0, 'S', "Animation")),
        [ASNodeType.DummyAnimation] = new(0x10, '-', (0, 'F', "Length"), (8, 'B', "Loop")),
        [ASNodeType.FrameController] = new(0x78, '-', (0, 'F', "Rate"), (8, 'F', "Start"), (0x10, 'F', "End"), (0x18, 'u', "LoopMode"), (0x1c, 'B', "StopsLoop"), (0x24, 'B', "Reverse"), (0x2c, 'I', "LoopCount"),
            (0x34, 'I', "RandomLoopCount"), (0x3c, 'B', "IgnoresRandomLoopCount"), (0x44, 'F', "Ratio"), (0x4c, 'F', "Frame"), (0x54, 'F', "LoopFrames"), (0x5c, 'u', "LoopFramesWithFirst"), (0x60, 'F', "EventStart"),
            (0x68, 'B', "SkipsEventsAfterPause"), (0x70, 'B', "GlobalClock")),
        [ASNodeType.InitialFrame] = new(0x34, '-', (0, 'u', "Mode"), (4, 't', "Tags"), (8, 'B', "OrSameAnimation"), (0x10, 'S', "Bone1"), (0x18, 'S', "Bone2"), (0x20, 'u', "Axis"), (0x24, 'B', "WithLoops"), (0x2c, 'B', "WithoutRandomLoops")),
        [ASNodeType.BoneBlender] = new(0x1c, '-', (0, 'S', "BoneGroup"), (8, 'u', "MainChild"), (0xc, 'F', "Weight"), (0x14, 'u', "Mode"), (0x18, 'u', "FinishesWith")),
        [ASNodeType.Alert] = new(8, '-', (0, 'S', "Message")),
        [ASNodeType.State] = new(0, '-'),
        [ASNodeType.SubtractAnimation] = new(0, '-'),
        [ASNodeType.PassThrough] = new(0, '-'),
        [ASNodeType.Empty5] = new(-1, '-'),
        [ASNodeType.Empty15] = new(-1, '-'),
    };
}
