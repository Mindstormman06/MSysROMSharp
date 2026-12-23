using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace MSysROMSharp.Animation;

/// <summary>One time at which an event happens, with what goes with it.</summary>
/// <param name="Start">The frame. For events at one frame also -1: as the animation starts, -2: as it ends, -3: at its last frame.</param>
/// <param name="End">The last frame of an event with a length; below 0: until the animation is over. Not used by the others.</param>
/// <param name="Parameters">Int, float, <see cref="Vector3"/> or string, as nn::aev::ResAnimEvent (0x710063b79c, 0x710075b304, 0x71009ffe28, 0x710063b914) reads them.</param>
public sealed record AnimationEventTime(float Start, float End, IReadOnlyList<object> Parameters);

/// <summary>An event of an animation or of a node of an animation sequence.</summary>
/// <param name="Name">What the game knows it by.</param>
/// <param name="Id">The number at +0x2c, by which the exe can pick events out.</param>
/// <param name="IsHold">Whether it lasts from one frame to another.</param>
/// <param name="Times">When it happens.</param>
public sealed record AnimationEvent(string Name, int Id, bool IsHold, IReadOnlyList<AnimationEventTime> Times)
{
    /// <summary>
    /// Whether it happens at this time as an animation goes from one frame to another (nn::aev::AnimationEvent::Initialize 0x710009aed0).
    /// With a length: whether it lasts at the frame <paramref name="to"/>.
    /// </summary>
    /// <param name="time">One of <see cref="Times"/>.</param>
    /// <param name="from">The frame before.</param>
    /// <param name="to">The frame now.</param>
    /// <param name="length">The length of the animation.</param>
    /// <param name="starts">Whether the animation starts.</param>
    /// <param name="ends">Whether it ends.</param>
    public bool Happens(AnimationEventTime time, float from, float to, float length, bool starts = false, bool ends = false)
    {
        GameFloat start = time.Start, end = time.End, now = to;
        if (IsHold) return start <= now && (!(end >= 0) || now <= end);
        GameFloat at = start == -3 ? length : time.Start;
        return starts && start == -1 || ends && start == -2 || at > from && at <= now;
    }

    /// <summary>For an event with a length: whether all of it lies between the two frames.</summary>
    public bool IsPassed(AnimationEventTime time, float from, float to) => IsHold && (GameFloat)time.End >= 0 && (GameFloat)from < time.Start && (GameFloat)time.End <= to;
}

/// <summary>
/// The events of animations ("AnimationEvent/Animation/&lt;name&gt;.anim.baev", by the name of the animation) or of the event nodes of an
/// animation sequence (<see cref="ASFile.EventFilePath"/>, by the <see cref="ASNode.Guid"/> of the node as text), as
/// nn::aev::ResourceConverter (0x7100db86e8) and nn::aev::AnimEvent read them.
/// </summary>
public sealed class AnimationEventFile
{
    private const string Id = "Nintendo.AnimationEvent.ResourceConverter.Resource.AnimationEventArchiveResData";
    private readonly ReadOnlyMemory<byte> _data;

    /// <summary>What comes before every key. Empty in all files of the game.</summary>
    public string Name { get; }
    public IReadOnlyList<IReadOnlyList<AnimationEvent>> Lists { get; }
    /// <summary>In the order of the hashes, as the search needs it: the hash of a key, and which <see cref="Lists"/> belong to it.</summary>
    public IReadOnlyList<(uint Hash, IReadOnlyList<int> Lists)> Index { get; }

    /// <exception cref="ResourceLoadException">The exe refuses the file (nn::aev::AnimationEventArchive::IsValid 0x7100db8690), or it is broken.</exception>
    public AnimationEventFile(ReadOnlyMemory<byte> data)
    {
        _data = data;
        try
        {
            if (Text(0x28) != Id) throw new ResourceLoadException("Not an animation event file");
            int r = At(0x20);
            if (B(r + 9) != 0 || U16(r + 10) != 1) throw new ResourceLoadException($"Animation event file of version {U16(r + 10)}.{B(r + 9)}, the game only takes 1.0");
            Name = At(r + 0x10) == 0 ? "" : Text(At(r + 0x10));
            Index = List(At(r + 0x18), I(r + 0x20), I(r + 0x24), o => ((uint)I(o), (IReadOnlyList<int>)List(At(o + 8), I(o + 0x10), I(o + 0x14), I)));
            Lists = List(At(r + 0x28), I(r + 0x30), I(r + 0x34), o => (IReadOnlyList<AnimationEvent>)List(At(o), I(o + 8), I(o + 12), ReadEvent));
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException) { throw new ResourceLoadException("Broken animation event file: something in it lies outside of it", e); }
    }

    /// <summary>The number in <see cref="Index"/> of a key, or -1 (nn::aev::AnimEvent::GetEventIndex 0x710091289c).</summary>
    public int IndexOf(string key)
    {
        uint hash = 0x811c9dc5;
        foreach (byte b in Encoding.UTF8.GetBytes(Name + key)) hash = (hash ^ b) * 0x1000193;
        for (int low = 0, high = Index.Count - 1; low <= high;)
        {
            int at = low + (high - low) / 2;
            if (Index[at].Hash == hash) return at;
            if (hash < Index[at].Hash) high = at - 1; else low = at + 1;
        }
        return -1;
    }

    /// <summary>The events of an animation, or none.</summary>
    public IEnumerable<AnimationEvent> Find(string animation) => IndexOf(animation) is >= 0 and var i ? Index[i].Lists.SelectMany(l => Lists[l]) : [];
    /// <summary>The events of a node of type <see cref="ASNodeType.Event"/>, or none (as::Element_Event::updateEvent).</summary>
    public IEnumerable<AnimationEvent> Find(ASNode node) => Find(node.Guid.ToString("D"));

    private AnimationEvent ReadEvent(int o)
    {
        int type = I(o + 0x28);
        if (type is not (0 or 1)) throw new ResourceLoadException($"Animation event of type {type}, which stops the game");
        int a = type == 0 ? o + 8 : o + 0x18;
        return new(At(o) == 0 ? "" : Text(At(o)), I(o + 0x2c), type == 1, List(At(a), I(a + 8), I(a + 12), t => new AnimationEventTime(F(t + 0x10), F(t + 0x14), List(At(t), I(t + 8), I(t + 12), p => Parameter(At(p))))));
    }

    private object Parameter(int o) => I(o) switch
    {
        0 => I(o + 8), 1 => F(o + 8), 3 => new Vector3(F(o + 8), F(o + 12), F(o + 16)), 5 => Text(At(o + 8)),
        var t => throw new ResourceLoadException($"Animation event parameter of type {t}: no file of the game has one, and what the exe reads there was not found out"),
    };

    private int I(int o) => BinaryPrimitives.ReadInt32LittleEndian(_data.Span[o..]);
    private int At(int o) => checked((int)BinaryPrimitives.ReadInt64LittleEndian(_data.Span[o..]));
    private float F(int o) => BitConverter.Int32BitsToSingle(I(o));
    private ushort U16(int o) => BinaryPrimitives.ReadUInt16LittleEndian(_data.Span[o..]);
    private byte B(int o) => _data.Span[o];
    private string Text(int o) { var s = _data.Span[o..]; int n = s.IndexOf((byte)0); return Encoding.UTF8.GetString(n < 0 ? throw new ResourceLoadException("Broken animation event file: a string without an end") : s[..n]); }
    private List<T> List<T>(int first, int count, int stride, Func<int, T> read)
    {
        if (count > _data.Length) throw new ResourceLoadException("Broken animation event file: a count is larger than the file");
        var l = new List<T>(Math.Max(count, 0)); for (int i = 0; i < count; i++) l.Add(read(first + stride * i)); return l;
    }
}
