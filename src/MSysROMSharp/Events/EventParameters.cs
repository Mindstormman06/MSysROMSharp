namespace MSysROMSharp.Events;

/// <summary>The type of a value. The names are those of evfl::ResMetaData::DataType (0x710133f844).</summary>
public enum EventValueType : byte
{
    /// <summary>The name of a parameter of the call that runs the entry point. The value comes from there.</summary>
    Argument, Container, Int, Bool, Float, String,
    /// <summary>In no file of the game, and nothing in the exe reads it.</summary>
    WString,
    /// <summary>In no file of the game; the exe only knows it for the variables of entry points.</summary>
    IntArray,
    /// <summary>In no file of the game, and nothing in the exe reads it.</summary>
    BoolArray,
    FloatArray,
    /// <summary>In no file of the game, and nothing in the exe reads it.</summary>
    StringArray,
    /// <summary>In no file of the game, and nothing in the exe reads it.</summary>
    WStringArray,
    /// <summary>An actor of the flowchart that calls (<see cref="EventActorName"/>).</summary>
    ActorIdentifier,
    /// <summary>What the exe takes for "no such value".</summary>
    None
}

/// <summary>What an actor is known by: the name of the actor, and which one of that name.</summary>
public readonly record struct EventActorName(string Name, string InstanceName);

/// <summary>
/// The parameters of an action, a query, a call, a clip or an actor: evfl::ResMetaData of type Container. <see cref="EventArguments"/> gives them as an
/// action gets them.
/// </summary>
public sealed class EventParameters
{
    internal readonly EventData Data;
    internal readonly long Address;
    private EventParameters(EventData d, long at) { Data = d; Address = at; }
    internal static EventParameters? At(EventData d, long pointer) => d.I64(pointer) is not 0 and var at ? new(d, at) : null;

    public int Count => Data.U16(Address + 2);
    public EventDictionary Names => new(Data, Data.I64(Address + 8));
    internal long ValueAddress(int index) => Data.I64(Address + 0x10 + index * 8L);

    public EventValueType GetType(int index) => (EventValueType)Data.U8(ValueAddress(index));

    /// <summary>
    /// The value as it is in the file: int, bool, float, string, an array of float, <see cref="EventActorName"/>, for
    /// <see cref="EventValueType.Argument"/> the name of the other parameter, and null for types that the exe never reads.
    /// </summary>
    public object? this[int index]
    {
        get
        {
            long a = ValueAddress(index);
            return (EventValueType)Data.U8(a) switch
            {
                EventValueType.Argument or EventValueType.String => Data.TextAt(a + 0x10),
                EventValueType.Int => Data.I32(a + 0x10),
                EventValueType.Bool => Data.I32(a + 0x10) != 0,
                EventValueType.Float => Data.F32(a + 0x10),
                EventValueType.FloatArray => Floats(a + 0x10, Data.U16(a + 2)),
                EventValueType.ActorIdentifier => new EventActorName(Data.TextAt(a + 0x10), Data.TextAt(a + 0x18)),
                _ => null
            };
        }
    }

    internal float[] Floats(long at, int count) { var f = new float[count]; for (int i = 0; i < count; i++) f[i] = Data.F32(at + i * 4L); return f; }
}

/// <summary>The variables that an entry point has, with the values they start with (evfl::VariablePack::Init 0x710267c6e8).</summary>
public sealed class EventVariables
{
    private readonly EventData _d;
    private readonly long _names, _values;
    internal EventVariables(EventData d, long entryPoint) { _d = d; _names = d.I64(entryPoint + 8); _values = d.I64(entryPoint + 0x10); }

    public EventDictionary Names => new(_d, _names);
    public int Count => Math.Max(0, Names.Count);
    public EventValueType GetType(int index) => (EventValueType)_d.U8(_values + index * 0x10L + 10);

    /// <summary>int, bool, float, an array of int or float, or null for types that the exe leaves out.</summary>
    public object? this[int index]
    {
        get
        {
            long a = _values + index * 0x10L; int count = _d.U16(a + 8);
            switch (GetType(index))
            {
                case EventValueType.Int: return _d.I32(a);
                case EventValueType.Bool: return _d.I32(a) != 0;
                case EventValueType.Float: return _d.F32(a);
                case EventValueType.IntArray: { var v = new int[count]; for (int i = 0; i < count; i++) v[i] = _d.I32(_d.I64(a) + i * 4L); return v; }
                case EventValueType.FloatArray: { var v = new float[count]; for (int i = 0; i < count; i++) v[i] = _d.F32(_d.I64(a) + i * 4L); return v; }
                default: return null;
            }
        }
    }
}
