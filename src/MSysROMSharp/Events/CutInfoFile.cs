using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace MSysROMSharp.Events;

/// <summary>Where the parts of an actor's cloth are at the start of a cut.</summary>
/// <param name="Name">The name of the actor.</param>
/// <param name="InstanceName">Which one of the actors of that name.</param>
/// <param name="Positions">
/// The place of every particle of the cloth. If there are none, which is so in no file of the game, those of an earlier cut count: see <see cref="CutInfoPositions"/>.
/// </param>
public readonly record struct CutInfoActor(string Name, string InstanceName, ReadOnlyMemory<byte> Positions)
{
    /// <summary>The places as numbers.</summary>
    public ReadOnlySpan<Vector3> Points => MemoryMarshal.Cast<byte, Vector3>(Positions.Span);
}

/// <summary>
/// What the game keeps of a cut info while an event runs: the places that it has last given to an actor (CutInfoResource::applyToActor 0x710124a7d0). It starts out empty.
/// </summary>
public sealed class CutInfoPositions
{
    private readonly ReadOnlyMemory<byte>[] _last = new ReadOnlyMemory<byte>[16];

    /// <summary>
    /// The places that an actor gets: its own, or without any those that the last one with the same number had. All from number 16 on share those of number 0. Only to
    /// be called for an actor that is there and has cloth, in the order of <see cref="CutInfoFile.GetCuts"/>: the exe passes over others.
    /// </summary>
    /// <param name="number">The number of the actor in <see cref="CutInfoCut.Actors"/>.</param>
    /// <param name="actor">The actor.</param>
    public ReadOnlyMemory<byte> Take(int number, CutInfoActor actor)
    {
        ref var last = ref _last[(uint)number < 16 ? number : 0]; if (actor.Positions.Length != 0) last = actor.Positions; return last;
    }
}

/// <summary>A cut. It is only read from the file as it is asked for, as in the game.</summary>
public sealed class CutInfoCut
{
    private readonly CutInfoFile _file;
    private readonly long _at;
    internal CutInfoCut(CutInfoFile file, long at) { _file = file; _at = at; }

    /// <summary>When it starts. The exe takes one that is at most 2 frames away from the time it looks for.</summary>
    public float Frame => _file.Frame(_at);
    /// <summary>The actors whose cloth is put in place.</summary>
    public IReadOnlyList<CutInfoActor> Actors => _file.Actors(_at);
}

/// <summary>
/// "Event/CutInfo/&lt;name&gt;.cutinfo" ("GECR", game::event::CutInfoResource): how cloth lies as a cut starts, so that it doesn't jump.
/// As game::event::EventContext::onCutEnd (0x710124a3c8) and CutInfoResource::applyToActor (0x710124a7d0) read it.
/// </summary>
public sealed class CutInfoFile
{
    private readonly ReadOnlyMemory<byte> _data;
    public IReadOnlyList<CutInfoCut> Cuts { get; }

    /// <summary>A file of another version than 0x1002 has no cuts for the game (CutInfoResource::setResource 0x71013e7a04).</summary>
    public CutInfoFile(ReadOnlyMemory<byte> data)
    {
        _data = data; Cuts = I(4) != 0x1002 ? [] : new EventList<CutInfoCut>(Math.Max(I(8), 0), i => new(this, 0x10L + I(0x10 + i * 4L)));
    }

    internal float Frame(long cut) => BitConverter.Int32BitsToSingle(I(cut));

    internal IReadOnlyList<CutInfoActor> Actors(long cut)
    {
        long names = 0x10L + I(0xc), a = cut + 8; int n = I(cut + 4); var actors = new List<CutInfoActor>();
        for (int k = 0; k < n; k++)
        {
            int size = I(a + 8), points = unchecked((int)((ulong)(long)size / 12));
            actors.Add(new(Text(names + I(a)), Text(names + I(a + 4)), points > 0 ? _data.Slice(At(a + 12, points * 12L), points * 12) : default));
            a += size + 12L;
        }
        return actors;
    }

    /// <summary>The cuts whose cloth the exe puts in place as a cut ends at a time: those that start at most two frames away from it. None before the time 0.</summary>
    public IEnumerable<CutInfoCut> GetCuts(float time) => (GameFloat)time >= 0 ? Cuts.Where(c => { float d = (GameFloat)time - c.Frame; return ((GameFloat)d >= 0 ? d : -d) <= 2; }) : [];

    private int At(long o, long size) => o >= 0 && o <= _data.Length - size ? (int)o : throw new ResourceLoadException("Broken cut info: something in it lies outside of the file");
    private int I(long o) => BinaryPrimitives.ReadInt32LittleEndian(_data.Span[At(o, 4)..]);
    private string Text(long o) { var s = _data.Span[At(o, 1)..]; int n = s.IndexOf((byte)0); return n < 0 ? throw new ResourceLoadException("Broken cut info: a text without an end") : Encoding.UTF8.GetString(s[..n]); }
}
