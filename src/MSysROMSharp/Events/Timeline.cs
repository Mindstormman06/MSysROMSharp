namespace MSysROMSharp.Events;

/// <summary>Something an actor does for a while (evfl::ResClip).</summary>
/// <param name="Start">The time at which it starts.</param>
/// <param name="Duration">How long it lasts.</param>
/// <param name="Actor">The number of the actor.</param>
/// <param name="Action">The number in <see cref="EventActor.Actions"/>.</param>
/// <param name="Track">
/// The track of the actor that the clip is on; clips that an actor has at the same time are on different ones. Only one on track 0 is a lasting action for the
/// game: it runs from start to end, and is left at the end (with the tag "EventTrigger" on the action, it is left right after it is triggered, too). One on another
/// track is triggered as it starts, and nothing happens at its end (engine::event::Action::process_ 0x7100f54248).
/// </param>
/// <param name="Parameters">What goes with it.</param>
public sealed record TimelineClip(float Start, float Duration, int Actor, int Action, int Track, EventParameters? Parameters);

/// <summary>Something an actor does at one time (evfl::ResOneshot). No file of the game has one.</summary>
/// <param name="Time">When.</param>
/// <param name="Actor">The number of the actor.</param>
/// <param name="Action">The number in <see cref="EventActor.Actions"/>.</param>
/// <param name="Parameters">What goes with it.</param>
public sealed record TimelineOneshot(float Time, int Actor, int Action, EventParameters? Parameters);

/// <summary>evfl::TriggerType (0x710133fa18) of a clip.</summary>
public enum TimelineTriggerType : byte { Normal, Enter, Leave }

/// <summary>The start or the end of a clip.</summary>
/// <param name="Clip">The number of the clip.</param>
/// <param name="Type">Whether it starts or ends.</param>
public readonly record struct TimelineTrigger(int Clip, TimelineTriggerType Type);

/// <summary>A cut (evfl::ResCut).</summary>
/// <param name="Start">When it starts.</param>
/// <param name="Name">What it is called.</param>
/// <param name="Parameters">Null in all files of the game.</param>
public sealed record TimelineCut(float Start, string Name, EventParameters? Parameters);

/// <summary>What happens at which time in a cutscene (evfl::ResTimeline). Times are in frames.</summary>
public sealed class Timeline
{
    private readonly EventData _d;
    private readonly long _at;
    internal Timeline(EventData d, long at) { _d = d; _at = at; }

    public string Name => _d.TextAt(_at + 0x20);
    public float Duration => _d.F32(_at + 0x10);
    public IReadOnlyList<EventActor> Actors => new EventList<EventActor>(_d.U16(_at + 0x14), i => new(_d, _d.I64(_at + 0x28) + i * 0x38L));
    /// <summary>How many actions all actors have together.</summary>
    public int ActionCount => _d.U16(_at + 0x16);
    public IReadOnlyList<TimelineClip> Clips => new EventList<TimelineClip>(_d.U16(_at + 0x18), i =>
    {
        long c = _d.I64(_at + 0x30) + i * 0x18L; return new(_d.F32(c), _d.F32(c + 4), _d.U16(c + 8), _d.U16(c + 10), _d.U8(c + 12), EventParameters.At(_d, c + 0x10));
    });
    public IReadOnlyList<TimelineOneshot> Oneshots => new EventList<TimelineOneshot>(_d.U16(_at + 0x1a), i =>
    {
        long c = _d.I64(_at + 0x38) + i * 0x18L; return new(_d.F32(c), _d.U16(c + 4), _d.U16(c + 6), EventParameters.At(_d, c + 0x10));
    });
    /// <summary>The starts and the ends of all clips, in the order of time: two for every clip. As the time goes on, the exe goes along this list (evfl::TimelineObj::CalcImpl 0x7102680b30).</summary>
    public IReadOnlyList<TimelineTrigger> Triggers => new EventList<TimelineTrigger>(_d.U16(_at + 0x18) * 2, i =>
    {
        long c = _d.I64(_at + 0x40) + i * 4L; return new(_d.U16(c), (TimelineTriggerType)_d.U8(c + 2));
    });
    /// <summary>The names of other timelines. The game does not load them from here, but by <see cref="EventSetting.SubTimelineNames"/>.</summary>
    public IReadOnlyList<string> SubTimelines => new EventList<string>(_d.U16(_at + 0x1c), i => _d.TextAt(_d.I64(_at + 0x48) + i * 8L));
    public IReadOnlyList<TimelineCut> Cuts => new EventList<TimelineCut>(_d.U16(_at + 0x1e), i =>
    {
        long c = _d.I64(_at + 0x50) + i * 0x18L; return new(_d.F32(c), _d.TextAt(c + 8), EventParameters.At(_d, c + 0x10));
    });
    public EventParameters? Parameters => EventParameters.At(_d, _at + 0x58);

    /// <summary>The number of the cut at a time: the last that has started, or 0 (engine::event::EventControllerTimeline::getCutIndexByCurrentTime 0x7100ea6254).</summary>
    public int GetCutIndex(float time)
    {
        for (int i = _d.U16(_at + 0x1e) - 1; i >= 0; i--) if ((GameFloat)time >= _d.F32(_d.I64(_at + 0x50) + i * 0x18L)) return i;
        return 0;
    }
}
