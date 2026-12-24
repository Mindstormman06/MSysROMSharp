using System.Numerics;
using System.Text;

namespace MSysROMSharp.Events;

/// <summary>
/// Where a flow is: an event of a flowchart that runs, and the call that led there (evfl::FlowchartContextNode). The game keeps these while an event runs;
/// here they are only needed for parameters that come from the caller.
/// </summary>
public sealed class EventStep
{
    public Flowchart Flowchart { get; }
    /// <summary>The number of the event.</summary>
    public int Event { get; }
    /// <summary>The call or the fork that led here, or null in the entry point that the event starts with.</summary>
    public EventStep? Caller { get; }
    /// <summary>The variables of the entry point.</summary>
    public EventVariables? Variables { get; }
    /// <summary>What the game gave the event as it started it: int, bool, float, string, an array of float, or an array of char for a wide text, by name (evfl::MetaDataPack). The first of a name counts. No action gets a wide text: the exe leaves it out.</summary>
    public IReadOnlyList<KeyValuePair<string, object>>? Given { get; }

    public EventStep(Flowchart flowchart, int @event, EventStep? caller = null, EventVariables? variables = null, IReadOnlyList<KeyValuePair<string, object>>? given = null)
    { Flowchart = flowchart; Event = @event; Caller = caller; Variables = variables; Given = caller != null ? caller.Given : given; }

    /// <summary>
    /// The first step of what a call starts, or null if there is nothing in it (evfl::FlowchartContext::ProcessContextNode 0x710267d570).
    /// A call without parameters after which nothing comes is left behind: its caller becomes the caller of the new step.
    /// </summary>
    /// <param name="flowcharts">The flowcharts of the event.</param>
    /// <param name="exists">Whether there is such a flowchart and entry point. If not, the flow never goes on in the game; if there is only nothing in it, it does.</param>
    public EventStep? Enter(FlowchartSet flowcharts, out bool exists)
    {
        exists = false; var e = Flowchart.GetEvent(Event); if (e.Type != FlowEventType.SubFlow) return null;
        var name = e.SubFlowchartBytes; var flow = name.Length == 0 ? Flowchart : flowcharts.Find(name.Span); if (flow == null) return null;
        int at = flow.EntryPointNames.Find(e.SubEntryPointBytes.Span); if (at < 0) return null; exists = true;
        var entry = flow.EntryPointAt(at); if (entry.Event == FlowEvent.None) return null;
        return new(flow, entry.Event, e.Next == FlowEvent.None && e.Parameters == null ? Caller : this, entry.Variables, Given);
    }
}

/// <summary>The type of an <see cref="EventArgument"/>, with the numbers of the game.</summary>
public enum EventArgumentType { String = 1, Int, Float, Bool, Vector3 }

/// <summary>One argument as an action or a query of the game gets it.</summary>
/// <param name="Name">Up to 127 bytes long.</param>
/// <param name="Type">The type.</param>
/// <param name="Value">string, int, float, bool or <see cref="Vector3"/>.</param>
public readonly record struct EventArgument(string Name, EventArgumentType Type, object Value);

/// <summary>
/// The parameters of an action, a query or a clip as the exe hands them out (evfl::ParamAccessor): a parameter of type <see cref="EventValueType.Argument"/> has the
/// value that the variables of the entry point, the call, or what the game gave have under the name in it.
/// </summary>
public sealed class EventArguments
{
    private readonly EventParameters? _own;
    private readonly EventStep? _step;

    /// <summary>For a clip, or without regard to who called.</summary>
    public EventArguments(EventParameters? parameters) => _own = parameters;
    /// <summary>For the event of a step.</summary>
    public EventArguments(EventStep step) { _step = step; _own = Raw(step); }

    // the exe takes them from any event, whatever its type
    private static EventParameters? Raw(EventStep s) => EventAt(s).RawParameters;
    private static FlowEvent EventAt(EventStep s) => s.Flowchart.GetEvent(s.Event);

    public int Count => _own?.Count ?? 0;
    public string GetName(int index) => EventData.Decode(_own!.Names.NameBytes(index).Span);

    private readonly record struct Source(ReadOnlyMemory<byte> Name, EventParameters? Parameters, EventVariables? Variables, bool Given);

    /// <summary>evfl::ParamAccessor::TrackBackArgument (0x710267bda0).</summary>
    private Source Track(ReadOnlyMemory<byte> name)
    {
        if (_step == null) return new(name, _own, null, false);
        for (var s = _step; s != null; s = s.Caller)
        {
            var e = EventAt(s); var type = e.Type; if (type != FlowEventType.SubFlow && !(s == _step && type is (FlowEventType.Action or FlowEventType.Switch))) continue;
            var p = e.RawParameters; if (p == null) return default;
            int i = p.Names.Find(name.Span); if (i < 0 || p.GetType(i) != EventValueType.Argument) return new(name, p, null, false);
            name = p.Data.Text(p.Data.I64(p.ValueAddress(i) + 0x10));
            if (s.Variables is { } v && v.Names.Find(name.Span) >= 0) return new(name, null, v, false);
        }
        return _step.Given != null ? new(name, null, null, true) : default;
    }

    private object? FindGiven(ReadOnlyMemory<byte> name)
    {
        foreach (var g in _step!.Given!) if (EventData.Same(Encoding.UTF8.GetBytes(g.Key), name.Span)) return g.Value;
        return null;
    }

    private static object? Variable(EventVariables v, ReadOnlyMemory<byte> name, EventValueType type) => v.Names.Find(name.Span) is >= 0 and var i && v.GetType(i) == type ? v[i] : null;

    private object? Get(ReadOnlyMemory<byte> name, EventValueType type)
    {
        var s = Track(name);
        if (s.Parameters is { } p) return p.Names.Find(s.Name.Span) is >= 0 and var i && p.GetType(i) == type ? p[i] : null;
        if (s.Variables is { } v) return type == EventValueType.String ? null : Variable(v, s.Name, type);
        return s.Given && FindGiven(s.Name) is { } g && TypeOf(g) == type ? g : null;
    }

    // the exe hands on where a text starts, without its length
    private string Text(ReadOnlyMemory<byte> name)
    {
        var s = Track(name); if (s.Parameters is not { } p) return Get(name, EventValueType.String) as string ?? "";
        return p.Names.Find(s.Name.Span) is >= 0 and var i && p.GetType(i) == EventValueType.String ? p.Data.Terminated(p.Data.I64(p.ValueAddress(i) + 0x10) + 2) : "";
    }

    private static EventValueType TypeOf(object g) => g switch
    {
        int => EventValueType.Int, bool => EventValueType.Bool, float => EventValueType.Float, string => EventValueType.String, float[] => EventValueType.FloatArray, char[] => EventValueType.WString,
        _ => throw new ArgumentException($"The game gives an event no value of type {g.GetType().Name}")
    };

    /// <summary>The type of a parameter once it is known where it comes from (0x7100f55a44); null if it comes from a caller that does not have it.</summary>
    public EventValueType? GetType(int index)
    {
        var s = Track(_own!.Names.NameBytes(index));
        if (s.Parameters is { } p) return p.Names.Find(s.Name.Span) is >= 0 and var i ? p.GetType(i) : null;
        if (s.Variables is { } v) return v.Names.Find(s.Name.Span) is >= 0 and var k ? v.GetType(k) : EventValueType.None;
        return !s.Given ? null : FindGiven(s.Name) is { } g ? TypeOf(g) : EventValueType.None;
    }

    private bool Find<T>(string name, EventValueType type, out T value) { if (Get(Encoding.UTF8.GetBytes(name), type) is T v) { value = v; return true; } value = default!; return false; }
    /// <summary>evfl::ParamAccessor::FindInt (0x7100f54fbc).</summary>
    public bool TryGetInt(string name, out int value) => Find(name, EventValueType.Int, out value);
    /// <summary>evfl::ParamAccessor::FindBool (0x7100f55d80).</summary>
    public bool TryGetBool(string name, out bool value) => Find(name, EventValueType.Bool, out value);
    /// <summary>evfl::ParamAccessor::FindFloat (0x7100f56038).</summary>
    public bool TryGetFloat(string name, out float value) => Find(name, EventValueType.Float, out value);
    /// <summary>evfl::ParamAccessor::FindString (0x7100f55bf8). It does not look into variables.</summary>
    public bool TryGetString(string name, out string value) => Find(name, EventValueType.String, out value);
    /// <summary>evfl::ParamAccessor::FindFloatArray (0x7100f56d58).</summary>
    public bool TryGetFloats(string name, out float[] value) => Find(name, EventValueType.FloatArray, out value);

    /// <summary>
    /// All of them as engine::event::EventArg::parseArguments (0x7100f55350) gets them ready for an action or a query. The bool "IsWaitEnd" is not among them: it is
    /// <paramref name="waitsForEnd"/> (null if it is not there), whether the flow waits until the action is over. Three numbers are a <see cref="Vector3"/>; with
    /// fewer, the first stands for those that are missing. Parameters of other types are left out.
    /// </summary>
    public IReadOnlyList<EventArgument> Read(out bool? waitsForEnd)
    {
        var all = new List<EventArgument>(); waitsForEnd = null; EventValueType? type = null; int count = Count;
        for (int i = 0; i < count; i++)
        {
            var bytes = _own!.Data.TerminatedBytes(_own.Names.NameAddress(i) + 2); string name = EventData.Decode(bytes.Span[..Math.Min(bytes.Length, 127)]);
            // The exe goes on with the type of the one before. If there is none before it, the exe uses a local that it has not set (0x7100f55458). For an
            // action, that is what the thread left there earlier; for a query, mostly the upper half of an address. So it does not come from the files. It is left out
            // here, as the exe does with every type but 2 to 9. That takes an event that was started without the values it wants from the game.
            type = GetType(i) ?? type;
            switch (type)
            {
                case EventValueType.Int: all.Add(new(name, EventArgumentType.Int, Get(bytes, EventValueType.Int) ?? 0)); break;
                case EventValueType.Bool:
                    if (Get(bytes, EventValueType.Bool) is bool b) { if (bytes.Span.SequenceEqual("IsWaitEnd"u8)) { waitsForEnd = b; break; } all.Add(new(name, EventArgumentType.Bool, b)); }
                    else all.Add(new(name, EventArgumentType.Bool, false));
                    break;
                case EventValueType.Float: all.Add(new(name, EventArgumentType.Float, Get(bytes, EventValueType.Float) ?? 0f)); break;
                case EventValueType.String: all.Add(new(name, EventArgumentType.String, Text(bytes))); break;
                case EventValueType.FloatArray:
                    var f = Get(bytes, EventValueType.FloatArray) as float[];
                    all.Add(new(name, EventArgumentType.Vector3, f == null ? Vector3.Zero : new Vector3(f[0], f[f.Length > 1 ? 1 : 0], f[f.Length > 2 ? 2 : 0]))); break;
            }
        }
        return all;
    }

    /// <summary>
    /// The actor that an event of the step is for (evfl::FlowchartContext::TrackBackArgumentActor 0x710267e2f4): the flowchart it is in, and its number there. Null if
    /// the callers name none; the flow then stays where it is.
    /// </summary>
    public static (Flowchart Flowchart, int Actor)? FindActor(EventStep step)
    {
        var e = EventAt(step); if (e.Type is not (FlowEventType.Action or FlowEventType.Switch)) return null;
        var name = step.Flowchart.Data.Text(step.Flowchart.Data.I64(step.Flowchart.Data.I64(step.Flowchart.Address + 0x28) + e.Actor * 0x38L + 0x10));
        if (name.Length == 0) return e.Actor < step.Flowchart.Actors.Count ? (step.Flowchart, e.Actor) : throw FlowchartSet.Outside();
        if (step.Caller == null) return null;
        for (var s = step.Caller; s != null; s = s.Caller)
        {
            var c = EventAt(s); if (c.Type != FlowEventType.SubFlow && !(s == step.Caller && c.Type is (FlowEventType.Action or FlowEventType.Switch))) continue;
            var p = c.RawParameters; if (p == null) return null;
            int i = p.Names.Find(name.Span); if (i < 0 || name.Length == 0) return null; long v = p.ValueAddress(i); var d = p.Data;
            switch (p.GetType(i))
            {
                case EventValueType.ActorIdentifier:
                    int a = s.Flowchart.FindActor(d.Text(d.I64(v + 0x10)).Span, d.Text(d.I64(v + 0x18)).Span);
                    return a >= 0 && d.U16(d.I64(s.Flowchart.Actors[a].Address + 0x10)) == 0 ? (s.Flowchart, a) : null;
                case EventValueType.Argument:
                    name = d.Text(d.I64(v + 0x10)); if (s.Variables is { } vars && vars.Names.Find(name.Span) >= 0) return null; break;
                default: return null;
            }
        }
        return null;
    }
}
