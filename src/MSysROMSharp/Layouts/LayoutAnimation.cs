namespace MSysROMSharp.Layouts;

public enum LayoutCurveKind : byte { /// <summary>Nothing between two keys. Not in the game's files.</summary>
    Constant, Step, Hermite, /// <summary>Parts with one of 19 ways to get from a value to another. No menu of the game has them.</summary>
    Easing }
/// <summary>A key of a curve. A step has no slope, and its value is a whole number.</summary>
public readonly record struct LayoutKey(float Frame, float Value, float Slope);
public readonly record struct LayoutEasing(byte Kind, float From, float To, float Start, float Duration);

/// <summary>How one number changes.</summary>
public sealed class LayoutCurve
{
    /// <summary>For parts of which there are more than one (textures, for instance): which one.</summary>
    public byte Index { get; }
    /// <summary>Which number of the part. What it stands for goes by the kind of the track.</summary>
    public byte Target { get; }
    public LayoutCurveKind Kind { get; }
    public IReadOnlyList<LayoutKey> Keys => _keys;
    public IReadOnlyList<LayoutEasing> Easings { get; } = [];
    private readonly LayoutKey[] _keys = []; private readonly LayoutCurveKind _read;
    /// <summary>What the game does goes by the kind of the track more than by that of the curve: there are always steps for visibility and textures, and all but the curves of parts are smooth for the others.</summary>
    internal LayoutCurve(LayoutData d, long at, uint track)
    {
        Index = d.U8(at); Target = d.U8(at + 1); Kind = (LayoutCurveKind)d.U8(at + 2); _read = track is LayoutAnimationKinds.Visibility or LayoutAnimationKinds.TexturePattern ? LayoutCurveKind.Step
            : Kind == LayoutCurveKind.Easing && track is not (LayoutAnimationKinds.WindowFrame or LayoutAnimationKinds.ExtraData) ? LayoutCurveKind.Easing : LayoutCurveKind.Hermite; int count = d.U16(at + 4); long k = at + d.U32(at + 8);
        if (_read == LayoutCurveKind.Easing) Easings = [.. Enumerable.Range(0, d.U16(k)).Select(i => { long e = k + d.U32(k + 4 + 4 * i); return new LayoutEasing(d.U8(e), d.F32(e + 8), d.F32(e + 0xc), d.F32(e + 0x10), d.F32(e + 0x14)); })];
        else { _keys = new LayoutKey[count]; bool step = _read == LayoutCurveKind.Step; for (int i = 0; i < count; i++) _keys[i] = step ? new(d.F32(k + 8 * i), d.U16(k + 8 * i + 4), 0) : new(d.F32(k + 12 * i), d.F32(k + 12 * i + 4), d.F32(k + 12 * i + 8)); }
    }
    /// <summary>The value at a frame.</summary>
    /// <param name="frame">It need not be a whole one.</param>
    /// <param name="current">What the number is now. It stays so outside of the parts of an <see cref="LayoutCurveKind.Easing"/>.</param>
    public float Evaluate(float frame, float current = 0) => _read switch { LayoutCurveKind.Step => Step(frame), LayoutCurveKind.Easing => Ease(frame, current), _ => Hermite(frame) };

    /// <summary>The last key that is reached. A key counts already when it is less than 0.001 ahead (within 0x710003c25c and 0x710003cc60).</summary>
    private float Step(float frame)
    {
        var k = _keys; if (k.Length == 0) throw new ResourceLoadException("a curve of a layout has no keys"); int last = k.Length - 1; if (last == 0 || frame <= k[0].Frame) return k[0].Value; if (!(frame < k[last].Frame)) return k[last].Value;
        int low = 0, high = last; while (low != high && low != high - 1) { int middle = low + high >> 1; if (k[middle].Frame <= frame) low = middle; else high = middle; }
        return frame - k[high].Frame <= -0.001f ? k[low].Value : k[high].Value;
    }
    /// <summary>0x71000509d0. Two keys at the same frame make a jump: at that frame the second one counts.</summary>
    private float Hermite(float frame)
    {
        var k = _keys; if (k.Length == 0) throw new ResourceLoadException("a curve of a layout has no keys"); int last = k.Length - 1; if (last == 0 || frame <= k[0].Frame) return k[0].Value; if (!(frame < k[last].Frame)) return k[last].Value;
        int low = 0, high = last; while (low != high && low != high - 1) { int middle = low + high >> 1; if (frame <= k[middle].Frame) high = middle; else low = middle; }
        ref var a = ref k[low]; ref var b = ref k[high]; GameFloat near = (GameFloat)frame - b.Frame; if (near > -0.001f && near < 0.001f) return high < last && b.Frame == k[high + 1].Frame ? k[high + 1].Value : b.Value;
        GameFloat x = (GameFloat)frame - a.Frame, scale = (GameFloat)1 / ((GameFloat)b.Frame - a.Frame), square = x * x * scale, cube = scale * square, three = cube * 3; cube = x * cube; var two = scale * cube; two += two;
        return b.Slope * (cube - square) + (a.Slope * (x + (cube - (square + square))) + (b.Value * (three - two) + a.Value * (two - three + 1)));
    }
    /// <summary>0x7100050bd0</summary>
    private float Ease(float frame, float current)
    {
        foreach (var e in Easings)
        {
            if (!(e.Start <= frame && frame <= e.Start + e.Duration)) continue; float x = frame - e.Start, all = e.Duration, part = Math.Min(Math.Max(x / all, 0), 1), from = e.From, way = e.To - from; x = Math.Min(Math.Max(x, 0), all); const float pi = MathF.PI; float t;
            switch (e.Kind)
            {
                case 0: return way * part + from;
                case 1: return way + (from - way * MathF.Cos(pi * 0.5f * part));
                case 2: return way * MathF.Sin(pi * 0.5f * part) + from;
                case 3: return from + way * -0.5f * (MathF.Cos(pi * part) - 1);
                case 4: return way * part * part * part + from;
                case 5: t = part - 1; return way * (t * t * t + 1) + from;
                case 6: t = x / (all * 0.5f); if (t >= 1) { t -= 2; return way * 0.5f * (t * t * t + 2) + from; } return t * (t * (t * (way * 0.5f))) + from;
                case 7: t = x / all; return way * (t * t * t * t * t) + from;
                case 8: t = x / all - 1; return way * (t * t * t * t * t + 1) + from;
                case 9: t = x / (all * 0.5f); if (t >= 1) { t -= 2; return way * 0.5f * (t * t * t * t * t + 2) + from; } return t * (t * (t * (t * (t * (way * 0.5f))))) + from;
                case 10: t = x / all; return (t * 2.70158f - 1.70158f) * (t * (t * way)) + from;
                case 11: t = x / all - 1; return way * (t * t * (t * 2.70158f + 1.70158f) + 1) + from;
                case 12: t = x / (all * 0.5f); if (t >= 1) { t -= 2; return way * 0.5f * (t * t * (t * 3.5949094f + 2.5949094f) + 2) + from; } return way * 0.5f * (t * t * (t * 3.5949094f - 2.5949094f)) + from;
                case 13: if (x == 0) return from; t = x / all; if (t == 1) return way + from; t -= 1; return from - (float)(Math.Pow(2, (double)t * 10) * way * Math.Sin(((double)pi + pi) * (t * all + all * 0.3f * -0.25f) / (all * 0.3f)));
                case 14: if (x == 0) return from; t = x / all; if (t == 1) return way + from; return way + (way * (float)(Math.Pow(2, (double)t * -10) * Math.Sin(((double)pi + pi) * (t * all + all * 0.3f * -0.25f) / (all * 0.3f))) + from);
                case 15:
                    if (x == 0) return from; t = x / (all * 0.5f); if (t == 2) return way + from; float wave = all * 0.3f * 1.5f; double sin = Math.Sin(((double)pi + pi) * ((t - 1) * all - wave * 0.25f) / wave);
                    return t >= 1 ? way + from + way * (float)Math.Pow(2, (double)(t - 1) * -10) * 0.5f * (float)sin : from + way * (float)Math.Pow(2, (double)(t - 1) * 10) * -0.5f * (float)sin;
                case <= 18: return 0; default: throw new ResourceLoadException("a curve of a layout has a part of an unknown kind");
            }
        }
        return current;
    }
}

/// <summary>What kinds of numbers there are tracks for. The values are the signatures in the file. The names of the numbers of a track stand with each.</summary>
public static class LayoutAnimationKinds
{
    /// <summary>"FLPA": the pane. 0 to 2 place, 3 to 5 rotation, 6 and 7 scale, 8 and 9 size.</summary>
    public const uint PaneTransform = 0x41504c46;
    /// <summary>"FLVI": 0 whether the pane is visible.</summary>
    public const uint Visibility = 0x49564c46;
    /// <summary>"FLVC": 0 to 15 the colours of the corners, 16 the alpha of the pane.</summary>
    public const uint CornerColor = 0x43564c46;
    /// <summary>"FLWN": the sizes of a window's frame: 0 above, 1 below, 2 left, 3 right.</summary>
    public const uint WindowFrame = 0x4e574c46;
    /// <summary>"FLCT": the moves of single letters: 0 where they are, 1 how long they take.</summary>
    public const uint LetterMoves = 0x54434c46;
    /// <summary>"FLMT": the matrix of a <see cref="LayoutMask"/>.</summary>
    public const uint Mask = 0x544d4c46;
    /// <summary>"FLDS": the numbers of a <see cref="LayoutDropShadow"/> from the size of the stroke on.</summary>
    public const uint DropShadow = 0x53444c46;
    /// <summary>"FLPS": the numbers of a <see cref="LayoutRoundedShape"/> from the first corner on.</summary>
    public const uint RoundedShape = 0x53504c46;
    /// <summary>"FLTS": a texture transform: 0 and 1 place, 2 rotation, 3 and 4 scale.</summary>
    public const uint TextureTransform = 0x53544c46;
    /// <summary>"FLTP": which texture, as a number in <see cref="LayoutAnimationFile.TextureNames"/>.</summary>
    public const uint TexturePattern = 0x50544c46;
    /// <summary>"FLMC": the colours of a material. 0 to 3 black, 4 to 7 white, 8 to 27 the ones of the combiner; from 0x1c on black and white again, for materials with floats.</summary>
    public const uint MaterialColor = 0x434d4c46;
    /// <summary>"FLIM": 0 rotation, 1 and 2 scale of the indirect texture.</summary>
    public const uint Indirect = 0x4d494c46;
    /// <summary>"FLAC": what alpha is compared with.</summary>
    public const uint AlphaCompare = 0x43414c46;
    /// <summary>"FLFS": the 7 bytes of a font's shadow.</summary>
    public const uint FontShadow = 0x53464c46;
    /// <summary>"FTBR", in this order in the file.</summary>
    public const uint BrickRepeat = 0x52425446;
    /// <summary>"FVGA", in this order in the file.</summary>
    public const uint VectorGraphics = 0x41475646;
    /// <summary>"FLEU": numbers of the extra data.</summary>
    public const uint ExtraData = 0x55454c46;
    /// <summary>"FSMA": events for a state machine. No menu of the game has one.</summary>
    public const uint StateMachine = 0x414d5346;
}

public sealed record LayoutAnimationTrack(uint Kind, IReadOnlyList<LayoutCurve> Curves) { /// <summary>The four letters of the kind.</summary>
    public string KindName => new([(char)(Kind & 0xff), (char)(Kind >> 8 & 0xff), (char)(Kind >> 16 & 0xff), (char)(Kind >> 24)]); }

public enum LayoutAnimationTarget : byte { Pane, Material, ExtraData, /// <summary>Handled like <see cref="Pane"/>.</summary>
    Pane2, StateMachine }

/// <summary>All that an animation does to one pane, one material or one entry of extra data.</summary>
/// <param name="Name">Of the pane or the material.</param><param name="Target">What it is for.</param><param name="ExtraDataName">Of the entry, for <see cref="LayoutAnimationTarget.ExtraData"/>.</param><param name="Tracks">What changes.</param>
public sealed record LayoutAnimationContent(string Name, LayoutAnimationTarget Target, string? ExtraDataName, IReadOnlyList<LayoutAnimationTrack> Tracks);
/// <summary>A group of panes that an animation is for.</summary>
public sealed record LayoutAnimationGroup(string Name, byte Flag);

/// <summary>"anim/[layout]_[name].bflan": one animation of a layout (nn::ui2d::AnimResource 0x71007551dc). <see cref="Layout.CreateAnimator"/> lets it loose on the panes.</summary>
public sealed class LayoutAnimationFile
{
    public const uint Signature = 0x4e414c46;
    public uint Version { get; }
    /// <summary>The part for tools ("pat1"). Of it the game reads the groups and the extra data.</summary>
    public string? Name { get; } public ushort Order { get; } public short StartFrame { get; } public short EndFrame { get; } public byte ChildBinding { get; }
    public IReadOnlyList<LayoutAnimationGroup> Groups { get; } = [];
    public IReadOnlyList<LayoutExtraData>? ExtraData { get; }
    /// <summary>Whether it starts again each time its menu opens.</summary>
    public bool ResetsAtOpen => LayoutBuilder.Find(ExtraData, "ResetAnimAtOpen") != null;
    /// <summary>How many frames it has.</summary>
    public int FrameCount { get; }
    public bool Loops { get; }
    /// <summary>The textures that its texture patterns count.</summary>
    public IReadOnlyList<string> TextureNames { get; } = [];
    public IReadOnlyList<LayoutAnimationContent> Contents { get; } = [];

    public LayoutAnimationFile(ReadOnlyMemory<byte> file)
    {
        var d = new LayoutData(file); if (d.U32(0) != Signature) throw new ResourceLoadException("this is not an animation of a layout"); Version = d.U32(8); long at = d.U16(6), tag = -1, info = -1;
        for (int i = d.U16(0x10); i > 0; i--) { uint kind = d.U32(at); if (kind == 0x31746170) tag = at; else if (kind == 0x31696170) info = at; at += d.U32(at + 4); }
        if (tag >= 0)
        {
            Order = d.U16(tag + 8); if (d.U32(tag + 0xc) is > 0 and var name) Name = d.Text(tag + name); long groups = tag + d.U32(tag + 0x10); Groups = [.. Enumerable.Range(0, d.U16(tag + 0xa)).Select(i => new LayoutAnimationGroup(d.Name(groups + 0x24 * i, 0x21), d.U8(groups + 0x24 * i + 0x21)))];
            if (d.U32(tag + 0x14) is > 0 and var extra) ExtraData = LayoutExtraData.Read(d, tag + extra); StartFrame = d.S16(tag + 0x18); EndFrame = d.S16(tag + 0x1a); ChildBinding = d.U8(tag + 0x1c);
        }
        if (info < 0) return; FrameCount = d.U16(info + 8); Loops = d.U8(info + 0xa) != 0; TextureNames = d.Names(info + 0x14, d.U16(info + 0xc)); long table = info + d.U32(info + 0x10);
        Contents = [.. Enumerable.Range(0, d.U16(info + 0xe)).Select(i =>
        {
            long c = info + d.U32(table + 4 * i); var target = (LayoutAnimationTarget)d.U8(c + 0x1d); bool named = target is LayoutAnimationTarget.ExtraData or LayoutAnimationTarget.StateMachine; long tracks = c + (named ? d.U32(c + 0x20) : 0x20); string? extra = null; if (named) { long n = c + d.U32(c + 0x24); extra = d.Text(n + d.U32(n)); }
            return new LayoutAnimationContent(d.Name(c, 28), target, extra, [.. Enumerable.Range(0, d.U8(c + 0x1c)).Select(j => { long t = c + d.U32(tracks + 4 * j); return new LayoutAnimationTrack(d.U32(t), [.. Enumerable.Range(0, d.U8(t + 4)).Select(k => new LayoutCurve(d, t + d.U32(t + 8 + 4 * k), d.U32(t)))]); })]);
        })];
    }
}

/// <summary>An animation that is bound to the panes of a layout (eui::Animator, nn::ui2d::AnimTransformBasic). <see cref="Animate()"/> sets their numbers to those of a frame.</summary>
public sealed class LayoutAnimator
{
    private readonly record struct Binding(LayoutPane? Pane, LayoutMaterial? Material, LayoutExtraData? Extra, LayoutAnimationContent Content);
    private readonly List<Binding> _bindings = [];
    public string Name { get; }
    public LayoutAnimationFile File { get; }
    public Layout Layout { get; }
    /// <summary>The frame that <see cref="Animate()"/> goes by.</summary>
    public float Frame { get; set; }
    /// <summary>Whether the game applies it each frame.</summary>
    public bool IsEnabled { get; set; }
    /// <summary>How many panes, materials and entries of extra data it changes.</summary>
    public int BindingCount => _bindings.Count;

    /// <summary>For each group of the animation, each content goes to the first pane of the group that it is for (SetupWithGroupAll 0x71007552f4, BindGroup 0x710003ba10).</summary>
    internal LayoutAnimator(Layout layout, string name, LayoutAnimationFile file, bool enabled)
    {
        Layout = layout; Name = name; File = file; IsEnabled = enabled;
        foreach (var g in file.Groups)
        {
            var group = layout.FindGroup(g.Name) ?? throw new ResourceLoadException($"the animation {name} is for a group that {layout.Name} does not have");
            foreach (var c in file.Contents)
            {
                // there is only room for as many as there are contents
                if (_bindings.Count >= file.Contents.Count) break; string cut = LayoutData.Cut(c.Name, 24);
                if (c.Target == LayoutAnimationTarget.Material) { if (group.Panes.Select(p => p.FindMaterial(c.Name)).FirstOrDefault(m => m != null) is { } m && Fits(m, c)) _bindings.Add(new(null, m, null, c)); }
                else if (c.Target <= LayoutAnimationTarget.StateMachine && group.Panes.FirstOrDefault(p => p.Name == cut) is { } pane)
                    if (c.Target != LayoutAnimationTarget.ExtraData) _bindings.Add(new(pane, null, null, c)); else if (pane.FindExtraData(c.ExtraDataName!) is { } extra) _bindings.Add(new(null, null, extra, c));
            }
        }
    }
    /// <summary>A material gets a content only if it has all that is changed (0x710003b660), and all textures of the animation are there.</summary>
    private bool Fits(LayoutMaterial m, LayoutAnimationContent c) => c.Tracks.All(t => t.Curves.All(k => m.CanAnimate(t.Kind, k.Index, k.Target, k.Kind)) && (t.Kind != LayoutAnimationKinds.TexturePattern || t.Curves.Count == 0 || File.TextureNames.Count > 0 && File.TextureNames.All(n => Layout.Builder.HasTexture(n))));

    /// <summary>Sets the frame and applies it.</summary>
    public void Animate(float frame) { Frame = frame; IsEnabled = true; Animate(); }
    /// <summary>Applies the frame (Animate 0x710003c088).</summary>
    public void Animate()
    {
        if (!IsEnabled) return;
        foreach (var b in _bindings) foreach (var t in b.Content.Tracks) foreach (var c in t.Curves)
            if (b.Material is { } m) { if (t.Kind == LayoutAnimationKinds.TexturePattern) SetTexture(m, c); else m.Animate(t.Kind, c.Index, c.Target, c.Evaluate(Frame, m.GetAnimated(t.Kind, c.Index, c.Target))); }
            else if (b.Extra is { } x) x.Animate(c.Index, c.Evaluate(Frame));
            else if (b.Content.Target != LayoutAnimationTarget.StateMachine) Apply(b.Pane!, t.Kind, c);
    }
    private void SetTexture(LayoutMaterial m, LayoutCurve c)
    {
        int i = (int)c.Evaluate(Frame); if (i >= File.TextureNames.Count) throw new ResourceLoadException("an animation shows a texture that it does not have"); if (Layout.Builder.HasTexture(File.TextureNames[i])) { m.Textures[c.Index].Texture = File.TextureNames[i]; m.Textures[c.Index].IsMissing = false; }
    }
    /// <summary>0x710003c25c</summary>
    private void Apply(LayoutPane p, uint kind, LayoutCurve c)
    {
        switch (kind)
        {
            case LayoutAnimationKinds.PaneTransform: if (c.Target >= p.Values.Length) throw new ResourceLoadException("an animation changes a number that a pane does not have"); p.Values[c.Target] = c.Evaluate(Frame, p.Values[c.Target]); p.Flags |= 0x10; break;
            case LayoutAnimationKinds.Visibility: p.Flags = (byte)(p.Flags & 0xfe | (c.Evaluate(Frame) != 0 ? 1 : 0)); break;
            case LayoutAnimationKinds.CornerColor: byte b = ToByte(c.Evaluate(Frame, c.Target == 16 ? p.Alpha : p.GetCornerColor(c.Target))); if (c.Target == 16) p.Alpha = b; else p.SetCornerColor(c.Target, b); break;
            case LayoutAnimationKinds.WindowFrame: float size = c.Evaluate(Frame); (p as LayoutWindow)?.SetFrameSize(c.Target, size); break;
            case LayoutAnimationKinds.LetterMoves: if ((p as LayoutTextPane)?.LetterMoves is not { } l) throw new ResourceLoadException("an animation moves letters that a pane does not have"); if (c.Target == 0) l.Offset = c.Evaluate(Frame, l.Offset); else if (c.Target == 1) l.Width = c.Evaluate(Frame, l.Width); break;
            case LayoutAnimationKinds.Mask: Set(p.FindSystemData<LayoutMask>(), 0x18); break;
            case LayoutAnimationKinds.DropShadow: Set(p.FindSystemData<LayoutDropShadow>(), 0x20); break;
            case LayoutAnimationKinds.RoundedShape: Set(p.FindSystemData<LayoutRoundedShape>(), 0x1c); break;
        }
        void Set(LayoutSystemData? s, int at) { if (s != null) s[at + 4 * c.Target] = c.Evaluate(Frame, s[at + 4 * c.Target]); }
    }
    /// <summary>To the nearest whole number from 0 to 255.</summary>
    internal static byte ToByte(float value) => (byte)Math.Min(Math.Max(value + 0.5f, 0), 255);
}
