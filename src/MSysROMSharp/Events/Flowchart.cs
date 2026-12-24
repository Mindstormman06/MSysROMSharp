using System.Text;

namespace MSysROMSharp.Events;

/// <summary>evfl::ResEvent::EventType (0x710133fb48). An event of any other type leads nowhere: the exe looks for an event with the number 65535 then.</summary>
public enum FlowEventType : byte
{
    /// <summary>An actor does something.</summary>
    Action,
    /// <summary>An actor is asked something, and the answer decides what comes next.</summary>
    Switch,
    /// <summary>Several events start at once.</summary>
    Fork,
    /// <summary>Goes on once all that a fork has started is over.</summary>
    Join,
    /// <summary>Another entry point is run, of this flowchart or another.</summary>
    SubFlow
}

/// <summary>What comes next after an answer to a <see cref="FlowEventType.Switch"/>.</summary>
/// <param name="Value">The answer.</param>
/// <param name="Next">The number of the event.</param>
public readonly record struct FlowCase(int Value, int Next);

/// <summary>One step of a flowchart (evfl::ResEvent), read as evfl::FlowchartContext::ProcessContextNode (0x710267d570) does. What does not belong to its type is null or <see cref="None"/>.</summary>
public sealed class FlowEvent
{
    /// <summary>The number that stands for no event.</summary>
    public const int None = 0xffff;
    private readonly EventData _d;
    internal readonly long Address;
    internal FlowEvent(EventData d, long at) { _d = d; Address = at; }

    public string Name => _d.TextAt(Address);
    public FlowEventType Type => (FlowEventType)_d.U8(Address + 8);
    private bool Is(FlowEventType a, FlowEventType b) => Type is var t && (t == a || t == b);

    /// <summary>The number of the event after this one. After a fork: of the join where its branches end. For a switch see <see cref="Cases"/>.</summary>
    public int Next => Type switch { FlowEventType.Action or FlowEventType.Join or FlowEventType.SubFlow => _d.U16(Address + 10), FlowEventType.Fork => _d.U16(Address + 12), _ => None };
    /// <summary>The number of the actor, for an action or a switch.</summary>
    public int Actor => Is(FlowEventType.Action, FlowEventType.Switch) ? _d.U16(Address + 12) : None;
    /// <summary>The number in <see cref="EventActor.Actions"/>, or for a switch in <see cref="EventActor.Queries"/>.</summary>
    public int ActionOrQuery => Is(FlowEventType.Action, FlowEventType.Switch) ? _d.U16(Address + 14) : None;
    /// <summary>For an action, a switch or a call.</summary>
    public EventParameters? Parameters => Type is FlowEventType.Action or FlowEventType.Switch or FlowEventType.SubFlow ? EventParameters.At(_d, Address + 0x10) : null;
    /// <summary>The first with the value counts. Without one, the flow ends here.</summary>
    public IReadOnlyList<FlowCase> Cases => new EventList<FlowCase>(Type == FlowEventType.Switch ? _d.U16(Address + 10) : 0, i => { long c = _d.I64(Address + 0x18) + i * 8L; return new(_d.I32(c), _d.U16(c + 4)); });
    /// <summary>The numbers of the events that a fork starts.</summary>
    public IReadOnlyList<int> Branches => new EventList<int>(Type == FlowEventType.Fork ? _d.U16(Address + 10) : 0, i => _d.U16(_d.I64(Address + 0x10) + i * 2L));
    /// <summary>The flowchart that a call goes to; empty for the same one.</summary>
    public string? SubFlowchart => Type == FlowEventType.SubFlow ? _d.TextAt(Address + 0x18) : null;
    /// <summary>The entry point that a call goes to.</summary>
    public string? SubEntryPoint => Type == FlowEventType.SubFlow ? _d.TextAt(Address + 0x20) : null;

    internal ReadOnlyMemory<byte> SubFlowchartBytes => _d.Text(_d.I64(Address + 0x18));
    internal ReadOnlyMemory<byte> SubEntryPointBytes => _d.Text(_d.I64(Address + 0x20));
    internal EventParameters? RawParameters => EventParameters.At(_d, Address + 0x10);
}

/// <summary>Where a flowchart can be started (evfl::ResEntryPoint).</summary>
public sealed class FlowEntryPoint
{
    private readonly EventData _d;
    private readonly long _at;
    internal FlowEntryPoint(EventData d, long at) { _d = d; _at = at; }

    /// <summary>The number of the first event, or <see cref="FlowEvent.None"/>.</summary>
    public int Event => _d.U16(_at + 0x1c);
    /// <summary>The numbers of all calls (<see cref="FlowEventType.SubFlow"/>) that can be reached from here.</summary>
    public IReadOnlyList<int> SubFlowEvents => new EventList<int>(_d.U16(_at + 0x18), i => _d.U16(_d.I64(_at) + i * 2L));
    /// <summary>Null without any.</summary>
    public EventVariables? Variables => _d.U16(_at + 0x1a) != 0 ? new(_d, _at) : null;
}

/// <summary>A flowchart: what happens, and in which order (evfl::ResFlowchart).</summary>
public sealed class Flowchart
{
    internal readonly EventData Data;
    internal readonly long Address;
    internal Flowchart(EventData d, long at) { Data = d; Address = at; }

    public string Name => EventData.Decode(NameBytes.Span);
    internal ReadOnlyMemory<byte> NameBytes => Data.Text(Data.I64(Address + 0x20));
    public IReadOnlyList<EventActor> Actors => new EventList<EventActor>(Data.U16(Address + 0x10), i => new(Data, Data.I64(Address + 0x28) + i * 0x38L));
    /// <summary>How many actions all actors have together.</summary>
    public int ActionCount => Data.U16(Address + 0x12);
    /// <summary>How many queries all actors have together.</summary>
    public int QueryCount => Data.U16(Address + 0x14);
    /// <summary>See <see cref="GetEvent"/>, too.</summary>
    public IReadOnlyList<FlowEvent> Events => new EventList<FlowEvent>(Data.U16(Address + 0x16), i => new(Data, Data.I64(Address + 0x30) + i * 0x28L));
    /// <summary>
    /// The event with a number, as the exe finds it. It does not look whether there are that many: in a broken file, what lies behind the last one is taken for an event.
    /// </summary>
    public FlowEvent GetEvent(int number) => new(Data, Data.I64(Address + 0x30) + number * 0x28L);
    /// <summary>What an action or a switch asks of its actor: the name in <see cref="EventActor.Actions"/> or <see cref="EventActor.Queries"/>. The exe does not look at how many there are, either.</summary>
    public string GetAsked(FlowEvent e) => Data.TextAt(Data.I64(Data.I64(Address + 0x28) + e.Actor * 0x38L + (e.Type == FlowEventType.Switch ? 0x20 : 0x18)) + e.ActionOrQuery * 8L);
    /// <summary>The names of <see cref="EntryPoints"/>, in the same order.</summary>
    public EventDictionary EntryPointNames => new(Data, Data.I64(Address + 0x38));
    public IReadOnlyList<FlowEntryPoint> EntryPoints => new EventList<FlowEntryPoint>(Data.U16(Address + 0x18), EntryPointAt);
    internal FlowEntryPoint EntryPointAt(int index) => new(Data, Data.I64(Address + 0x40) + index * 0x20L);

    /// <summary>The entry point of this name, or null.</summary>
    public FlowEntryPoint? FindEntryPoint(string name) => EntryPointNames.Find(Encoding.UTF8.GetBytes(name)) is >= 0 and var i ? EntryPointAt(i) : null;

    /// <summary>
    /// The actor that a value of type <see cref="EventValueType.ActorIdentifier"/> in this flowchart means (evfl::FlowchartContext::TrackBackArgumentActor 0x710267e2f4), or -1.
    /// </summary>
    internal int FindActor(ReadOnlySpan<byte> name, ReadOnlySpan<byte> instance)
    {
        int n = Data.U16(Address + 0x10);
        for (int i = 0; i < n; i++)
        {
            long a = Data.I64(Address + 0x28) + i * 0x38L;
            if (EventData.Same(Data.Text(Data.I64(a)).Span, name) && EventData.Same(Data.Text(Data.I64(a + 8)).Span, instance)) return i;
        }
        return -1;
    }
}
