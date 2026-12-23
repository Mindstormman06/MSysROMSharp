namespace MSysROMSharp.Models;

public enum CurveType { Cubic, Linear, BakedFloat, StepInt = 4, BakedInt, StepBool, BakedBool }

/// <summary>What a curve does before its first and after its last frame.</summary>
public enum CurveWrap { Clamp, Repeat, Mirror, RelativeRepeat }

/// <summary>A value over time (nn::g3d2::ResAnimCurve).</summary>
public sealed class AnimationCurve
{
    private readonly ModelBinary _f;
    private readonly int _o, _frames, _keys;

    /// <summary>What it changes: a place in what the animation makes, see there.</summary>
    public int Target { get; }
    public CurveType Type { get; }
    public bool IsInteger => Type >= CurveType.StepInt;
    public CurveWrap Before { get; }
    public CurveWrap After { get; }
    public int KeyCount { get; }
    public float StartFrame { get; }
    public float EndFrame { get; }
    private readonly int _frameType, _keyType;

    internal AnimationCurve(ModelBinary f, int o)
    {
        _f = f; _o = o; _frames = f.At(o); _keys = f.At(o + 8);
        int flags = f.U16(o + 0x10);
        _frameType = flags & 3; _keyType = flags >> 2 & 3; Type = (CurveType)(flags >> 4 & 7);
        Before = (CurveWrap)(flags >> 8 & 3); After = (CurveWrap)(flags >> 12 & 3);
        KeyCount = f.U16(o + 0x12); Target = f.I(o + 0x14); StartFrame = f.F(o + 0x18); EndFrame = f.F(o + 0x1c);
    }

    /// <summary>nn::g3d2::ResAnimCurve::EvaluateFloat (0x7100073d90)</summary>
    /// <exception cref="ResourceLoadException">The curve has whole numbers, is of a type the exe does not have, or is broken.</exception>
    public float Evaluate(float frame) => Read<float>(() =>
    {
        if (Type > CurveType.BakedFloat) throw new ResourceLoadException("Not a curve of floats");
        var at = Wrap(frame, out int times);
        GameFloat offset = _f.F(_o + 0x24), v;
        if (times != 0) offset += (GameFloat)_f.F(_o + 0x28) * times;
        if (Type == CurveType.BakedFloat)
        {
            int key = (int)at - (int)StartFrame; var part = at - (int)at;
            v = part * Key(key + 1) + (1 - part) * Key(key);
        }
        else
        {
            int k = Find(at, out var from, out var to); var t = (at - from) * (1 / (to - from));
            v = Type == CurveType.Linear ? Key(2 * k) + t * Key(2 * k + 1) : Key(4 * k) + t * Key(4 * k + 1) + t * (t * (Key(4 * k + 2) + t * Key(4 * k + 3)));
        }
        return offset + v * _f.F(_o + 0x20);
    });

    /// <summary>nn::g3d2::ResAnimCurve::EvaluateInt (0x71009b774c). Curves of bools: 0 or 1.</summary>
    /// <inheritdoc cref="Evaluate" path="/exception"/>
    public int EvaluateInt(float frame) => Read(() =>
    {
        if (!IsInteger) throw new ResourceLoadException("Not a curve of whole numbers");
        frame = Wrap(frame, out int times);
        int offset = unchecked(_f.I(_o + 0x24) + _f.I(_o + 0x28) * times);
        int k = Type is CurveType.BakedInt or CurveType.BakedBool ? (int)frame - (int)StartFrame : Find(frame, out _, out _);
        return unchecked(offset + (Type >= CurveType.StepBool ? (int)(_f.U(_keys + (k >> 5) * 4) >> (k & 31) & 1) : _keyType switch { 0 => _f.I(_keys + 4 * k), 1 => _f.S16(_keys + 2 * k), _ => (sbyte)_f.B(_keys + k) }));
    });

    private T Read<T>(Func<T> read)
    {
        if (_frameType == 3 || _keyType == 3 || (int)Type == 3) throw new ResourceLoadException("Animation curve of a type that does not exist");
        try { return read(); }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException) { throw new ResourceLoadException("Broken animation curve: something in it lies outside of the file", e); }
    }

    /// <summary>Puts a frame between the first and the last one. times: with <see cref="CurveWrap.RelativeRepeat"/> how often the curve was over, below 0 before it.</summary>
    private GameFloat Wrap(GameFloat frame, out int times)
    {
        times = 0; if (StartFrame <= frame && EndFrame >= frame) return frame;
        var before = StartFrame - frame; bool after = before <= 0;
        var wrap = after ? After : Before; if (wrap == CurveWrap.Clamp) return after ? EndFrame : StartFrame;
        GameFloat over = after ? frame - EndFrame : before, length = (GameFloat)EndFrame - StartFrame; int n = (int)(over / length);
        over -= length * n;
        if (wrap == CurveWrap.RelativeRepeat) times = after ? unchecked(n + 1) : unchecked(-(n + 1));
        return (wrap != CurveWrap.Mirror || (n & 1) != 0) == after ? StartFrame + over : EndFrame - over;
    }

    private GameFloat Key(int i) => _keyType switch { 0 => _f.F(_keys + 4 * i), 1 => _f.S16(_keys + 2 * i), _ => (sbyte)_f.B(_keys + i) };
    private GameFloat Frame(int i) => _frameType switch { 0 => _f.F(_frames + 4 * i), 1 => _f.S16(_frames + 2 * i) * 0.03125f, _ => _f.B(_frames + i) };

    /// <summary>The key a frame comes after (0x710007316c, 0x7100073218, 0x7100073308).</summary>
    private int Find(GameFloat frame, out GameFloat from, out GameFloat to)
    {
        int last = KeyCount - 1;
        int k = (int)((frame - StartFrame) * (1 / ((GameFloat)EndFrame - StartFrame)) * KeyCount); if ((uint)k >= (uint)KeyCount) k = last;
        if (!Later(last)) { from = Frame(last); to = from + 1; return last; }
        if (Later(k)) do k--; while (Later(k)); else while (!Later(k + 1)) k++;
        from = Frame(k); to = Frame(k + 1); return k;

        bool Later(int i)
        {
            if (i < 0) throw new ResourceLoadException("Broken animation curve: it has no key for its first frame");
            return _frameType switch { 0 => _f.F(_frames + 4 * i) > frame, 1 => _f.S16(_frames + 2 * i) > (int)MathF.Floor(frame * 32), _ => _f.B(_frames + i) > (uint)(int)frame };
        }
    }
}
