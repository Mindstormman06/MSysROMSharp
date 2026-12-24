using System.Text;

namespace MSysROMSharp.Events;

/// <summary>evfl::FlowchartContext::Builder::BuildResultType (0x7102482234).</summary>
public enum FlowchartBuildResultType { Success, InvalidOperation, ResFlowchartNotFound, EntryPointNotFound }

/// <summary>Whether an event can be run, and what is missing.</summary>
/// <param name="Type">The outcome.</param>
/// <param name="Flowchart">The flowchart that is missing, or that has no such entry point.</param>
/// <param name="EntryPoint">The entry point that is missing.</param>
public readonly record struct FlowchartBuildResult(FlowchartBuildResultType Type, string Flowchart, string EntryPoint);

/// <summary>What an event needs of an actor of a flowchart (evfl::ActorBinding).</summary>
/// <param name="Actor">The actor.</param>
/// <param name="IsUsed">Whether the event uses it, so that the game has to find or make it. Never for an actor that comes from a call.</param>
/// <param name="Actions">What it is asked to do, in the order in which the exe comes across it.</param>
/// <param name="Queries">What it is asked, in the same way.</param>
public sealed record FlowchartActorBinding(EventActor Actor, bool IsUsed, IReadOnlyList<string> Actions, IReadOnlyList<string> Queries);

/// <summary>What an event needs of a flowchart (evfl::FlowchartObj).</summary>
/// <param name="Flowchart">The flowchart.</param>
/// <param name="IsUsed">Whether the event gets there at all.</param>
/// <param name="Actors">One for every actor of the flowchart.</param>
public sealed record FlowchartBinding(Flowchart Flowchart, bool IsUsed, IReadOnlyList<FlowchartActorBinding> Actors);

/// <summary>
/// The flowcharts of an event: its own, then those it calls (<see cref="EventSetting.FlowchartNames"/>). <see cref="Build"/> does what the game does before the event
/// can run: look whether all calls lead somewhere, and which actors, actions and queries are needed (engine::event::Flowchart::build 0x7100d01f2c).
/// </summary>
/// <param name="flowcharts">In the order of the game: the first of a name counts.</param>
public sealed class FlowchartSet(IReadOnlyList<Flowchart> flowcharts)
{
    public IReadOnlyList<Flowchart> Flowcharts { get; } = flowcharts;

    /// <summary>The flowchart of this name, or null.</summary>
    public Flowchart? Find(string name) => Find(Encoding.UTF8.GetBytes(name));
    internal Flowchart? Find(ReadOnlySpan<byte> name) => Number(name) is >= 0 and var i ? Flowcharts[i] : null;
    private int Number(ReadOnlySpan<byte> name) { for (int i = 0; i < Flowcharts.Count; i++) if (EventData.Same(Flowcharts[i].NameBytes.Span, name)) return i; return -1; }

    /// <summary>evfl::FlowchartContext::Builder::SetEntryPoint (0x710267e594) and Build (0x710267e7b8).</summary>
    /// <param name="flowchart">The name of the flowchart.</param>
    /// <param name="entryPoint">The name of the entry point.</param>
    /// <param name="bindings">
    /// One for every flowchart; empty if it did not succeed. Only calls that the entry points list (<see cref="FlowEntryPoint.SubFlowEvents"/>) are followed: at an
    /// action or a query that the flow only comes to by another call, which no file of the game has, the exe stops: its actor then doesn't have it in
    /// <see cref="FlowchartActorBinding.Actions"/> or <see cref="FlowchartActorBinding.Queries"/>. Numbers of actors or events for which the exe has no room throw:
    /// it would read and write what lies next to its own lists.
    /// </param>
    public FlowchartBuildResult Build(string flowchart, string entryPoint, out IReadOnlyList<FlowchartBinding> bindings)
    {
        bindings = []; int flow = Number(Encoding.UTF8.GetBytes(flowchart)); if (flow < 0) return new(FlowchartBuildResultType.ResFlowchartNotFound, flowchart, "");
        int entry = Flowcharts[flow].EntryPointNames.IndexOf(entryPoint); if (entry < 0) return new(FlowchartBuildResultType.EntryPointNotFound, flowchart, entryPoint);
        var reached = Flowcharts.Select(f => new bool[f.EntryPoints.Count]).ToArray();
        var result = CheckSubFlowCalls(reached, flow, entry); if (result.Type != FlowchartBuildResultType.Success) return result;
        bindings = [.. Flowcharts.Select((f, i) => new Binder(this, f).Build(reached[i]))]; return result;
    }

    private static T At<T>(T[] list, int i) => (uint)i < (uint)list.Length ? list[i] : throw Outside();
    internal static ResourceLoadException Outside() => new("Broken event flow file: a number of an event, an actor or an entry point is too large");

    /// <summary>evfl::FlowchartContext::Builder::BuildResult::CheckSubFlowCalls (0x710267f050).</summary>
    private FlowchartBuildResult CheckSubFlowCalls(bool[][] reached, int flow, int entry)
    {
        if (At(reached[flow], entry)) return default; reached[flow][entry] = true; var f = Flowcharts[flow];
        foreach (int i in f.EntryPointAt(f.EntryPointNames.Leaf(f.EntryPointNames.NameBytes(entry).Span)).SubFlowEvents)
        {
            var e = new FlowEvent(f.Data, f.Data.I64(f.Address + 0x30) + i * 0x28L); var name = e.SubFlowchartBytes; var point = e.SubEntryPointBytes; int to = flow; if (name.Length != 0) to = Number(name.Span); else name = f.NameBytes;
            if (to < 0) return new(FlowchartBuildResultType.ResFlowchartNotFound, EventData.Decode(name.Span), "");
            int at = Flowcharts[to].EntryPointNames.Find(point.Span); if (at < 0) return new(FlowchartBuildResultType.EntryPointNotFound, EventData.Decode(name.Span), EventData.Decode(point.Span));
            var r = CheckSubFlowCalls(reached, to, at); if (r.Type != FlowchartBuildResultType.Success) return r;
        }
        return default;
    }

    /// <summary>evfl::FlowchartObj::Builder::Build (0x710267fd88).</summary>
    private sealed class Binder(FlowchartSet set, Flowchart flow)
    {
        private readonly EventData _d = flow.Data;
        private readonly long _actors = flow.Data.I64(flow.Address + 0x28), _events = flow.Data.I64(flow.Address + 0x30);
        // the exe has a bit for each event, in groups of 64: numbers of events that are not there are fine up to the end of the last group
        private readonly bool[] _seen = new bool[flow.Events.Count + 63 & ~63], _used = new bool[flow.Actors.Count];
        private readonly List<ReadOnlyMemory<byte>>[] _actions = New(flow.Actors.Count), _queries = New(flow.Actors.Count);
        private readonly List<(Flowchart Flow, int Entry, ReadOnlyMemory<byte> Name)> _calls = [];

        private static List<ReadOnlyMemory<byte>>[] New(int n) { var l = new List<ReadOnlyMemory<byte>>[n]; for (int i = 0; i < n; i++) l[i] = []; return l; }

        public FlowchartBinding Build(bool[] entries)
        {
            bool used = false;
            for (int i = 0; i < entries.Length; i++)
            {
                if (!entries[i]) continue; var entry = flow.EntryPointAt(i); Register(entry.Event);
                foreach (int k in entry.SubFlowEvents)
                {
                    var e = new FlowEvent(_d, _events + k * 0x28L); if (e.RawParameters is not { } p) continue;
                    var name = e.SubFlowchartBytes; var point = e.SubEntryPointBytes; var to = name.Length != 0 ? set.Find(name.Span) : flow; int n = p.Count;
                    for (int j = 0; j < n; j++)
                    {
                        long v = p.ValueAddress(j); if ((EventValueType)_d.U8(v) != EventValueType.ActorIdentifier) continue;
                        int actor = flow.FindActor(_d.Text(_d.I64(v + 0x10)).Span, _d.Text(_d.I64(v + 0x18)).Span);
                        RegisterForArguments(actor < 0 ? flow.Actors.Count : actor, to!, to!.EntryPointNames.Find(point.Span), p.Names.NameBytes(j));
                    }
                }
                used = true;
            }
            return new(flow, used, [.. _used.Select((u, i) => new FlowchartActorBinding(new(_d, _actors + i * 0x38L), u, Names(_actions[i]), Names(_queries[i])))]);
        }

        private static string[] Names(List<ReadOnlyMemory<byte>> l) => [.. l.Select(n => EventData.Decode(n.Span))];

        private void Add(int actor, bool query, EventData d, long name)
        {
            if (!At(_used, actor) && _d.U16(_d.I64(_actors + actor * 0x38L + 0x10)) == 0) _used[actor] = true;
            var l = (query ? _queries : _actions)[actor]; var text = d.Text(d.I64(name)); foreach (var n in l) if (EventData.Same(n.Span, text.Span)) return; l.Add(text);
        }

        /// <summary>evfl::RegisterBindings (0x7102680310): goes along the events once and takes down what they ask of the actors.</summary>
        private void Register(int at)
        {
            while (at != FlowEvent.None)
            {
                if (At(_seen, at)) return; _seen[at] = true; long e = _events + at * 0x28L; int type = _d.U8(e + 8);
                switch (type)
                {
                    case 0 or 1:
                        int actor = _d.U16(e + 12); long a = _actors + actor * 0x38L; if (_d.U16(_d.I64(a + 0x10)) == 0) Add(actor, type == 1, _d, _d.I64(a + 0x18 + type * 8) + _d.U16(e + 14) * 8L);
                        if (type == 0) { at = _d.U16(e + 10); break; }
                        int cases = _d.U16(e + 10); long c = cases == 0 ? 0 : _d.I64(e + 0x18); for (int i = 0; i < cases; i++) Register(_d.U16(c + i * 8L + 4)); return;
                    case 2:
                        int branches = _d.U16(e + 10); long b = branches == 0 ? 0 : _d.I64(e + 0x10); for (int i = 0; i < branches; i++) Register(_d.U16(b + i * 2L)); at = _d.U16(e + 12); break;
                    case 3 or 4: at = _d.U16(e + 10); break;
                    default: return;
                }
            }
        }

        /// <summary>evfl::RegisterBindingsForArguments (0x7102680560): what the entry point that an actor is handed to asks of it, and those it hands it on to.</summary>
        private void RegisterForArguments(int actor, Flowchart to, int entry, ReadOnlyMemory<byte> name)
        {
            foreach (var x in _calls) if (x.Entry == entry && x.Flow.Address == to.Address && x.Flow.Data == to.Data && EventData.Same(name.Span, x.Name.Span)) return;
            if (_calls.Count >= 64) throw new ResourceLoadException("Event flows that hand on an actor more than 64 times, for which the exe has no room");
            _calls.Add((to, entry, name)); var d = to.Data; long actors = d.I64(to.Address + 0x28); int count = d.U16(to.Address + 0x10);
            for (int i = 0; i < count; i++)
            {
                long a = actors + i * 0x38L; var n = d.Text(d.I64(a + 0x10)); if (n.Length == 0 || d.U16(a + 0x34) != entry || !EventData.Same(name.Span, n.Span)) continue;
                int all = d.U16(a + 0x30); for (int k = 0; k < all; k++) Add(actor, false, d, d.I64(a + 0x18) + k * 8L);
                all = d.U16(a + 0x32); for (int k = 0; k < all; k++) Add(actor, true, d, d.I64(a + 0x20) + k * 8L);
                break;
            }
            foreach (int i in to.EntryPointAt(entry).SubFlowEvents)
            {
                var e = new FlowEvent(d, d.I64(to.Address + 0x30) + i * 0x28L); if (e.RawParameters is not { } p) continue; int n = p.Count; if (n == 0) continue;
                var other = e.SubFlowchartBytes; var point = e.SubEntryPointBytes;
                for (int k = 0; k < n; k++)
                {
                    long v = p.ValueAddress(k); if (d.U8(v) != 0 || !EventData.Same(name.Span, d.Text(d.I64(v + 0x10)).Span)) continue;
                    var next = other.Length != 0 ? set.Find(other.Span) : to; RegisterForArguments(actor, next!, next!.EntryPointNames.Find(point.Span), p.Names.NameBytes(k));
                }
            }
            _calls.RemoveAt(_calls.Count - 1);
        }
    }
}
