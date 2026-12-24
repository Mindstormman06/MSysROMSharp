namespace MSysROMSharp.Events;

/// <summary>
/// A ".bfevfl" file (evfl::ResEventFlowFile): a flowchart (source ".evfc") or a timeline (".evtm"). The game only takes the first flowchart
/// (engine::event::Flowchart::setResource 0x7100cfd10c) or the first timeline (engine::event::Timeline::setResource 0x7100d03ba4). Every file of the game has one of either.
/// Nothing is checked when it is loaded; what lies outside of the file throws a <see cref="ResourceLoadException"/> once it is asked for.
/// </summary>
public sealed class EventFlowFile
{
    private const long File = EventData.Start;
    private readonly EventData _d;

    public EventFlowFile(ReadOnlyMemory<byte> data) => _d = new(data.Span);

    public int FlowchartCount => _d.U16(File + 0x20);
    public int TimelineCount => _d.U16(File + 0x22);
    /// <summary>The first flowchart, or null. (With none in the file, the exe would stop.)</summary>
    public Flowchart? Flowchart => _d.I64(File + 0x28) is not 0 and var a ? new(_d, _d.I64(a)) : null;
    /// <summary>The first timeline, or null. (With none in the file, the exe would stop.)</summary>
    public Timeline? Timeline => _d.I64(File + 0x38) is not 0 and var a ? new(_d, _d.I64(a)) : null;
}

/// <summary>An actor that takes part in a flowchart or a timeline (evfl::ResActor).</summary>
public sealed class EventActor
{
    private readonly EventData _d;
    internal readonly long Address;
    internal EventActor(EventData d, long at) { _d = d; Address = at; }

    public string Name => _d.TextAt(Address);
    /// <summary>Which one of the actors of that name, often empty.</summary>
    public string InstanceName => _d.TextAt(Address + 8);
    /// <summary>Not empty: the actor comes from the parameter of this name that the entry point <see cref="EntryPoint"/> is called with.</summary>
    public string ArgumentName => _d.TextAt(Address + 0x10);
    /// <summary>What the actor is asked to do anywhere in the flowchart.</summary>
    public IReadOnlyList<string> Actions => new EventList<string>(_d.U16(Address + 0x30), i => _d.TextAt(_d.I64(Address + 0x18) + i * 8L));
    public IReadOnlyList<string> Queries => new EventList<string>(_d.U16(Address + 0x32), i => _d.TextAt(_d.I64(Address + 0x20) + i * 8L));
    public EventParameters? Parameters => EventParameters.At(_d, Address + 0x28);
    /// <summary>The number of the entry point that <see cref="ArgumentName"/> belongs to, 0xffff without one.</summary>
    public int EntryPoint => _d.U16(Address + 0x34);
    /// <summary>
    /// How many tracks the actor has in a timeline, for the <see cref="TimelineClip.Track"/> of its clips; 1 in flowcharts. Nothing in the exe reads it: that it is this
    /// shows in the files, where it is one more than the highest track of the actor's clips. (For 4 of 2424 actors it is higher still: they have a track without a clip.)
    /// </summary>
    public int TrackCount => _d.U16(Address + 0x36);
}

/// <summary>A list whose items are only read from the file when they are asked for.</summary>
internal sealed class EventList<T>(int count, Func<int, T> get) : IReadOnlyList<T>
{
    public int Count => count;
    public T this[int index] => (uint)index < (uint)count ? get(index) : throw new ArgumentOutOfRangeException(nameof(index));
    public IEnumerator<T> GetEnumerator() { for (int i = 0; i < count; i++) yield return get(i); }
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
