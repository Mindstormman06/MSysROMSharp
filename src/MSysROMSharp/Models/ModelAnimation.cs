using System.Numerics;

namespace MSysROMSharp.Models;

/// <summary>What all animations have.</summary>
public abstract class ModelAnimation
{
    public string Name { get; }
    public uint Flags { get; }
    /// <summary>What says whether it starts again at its end. For cameras, the game does not look at it.</summary>
    private protected bool Loops => (Flags & 4) != 0;
    /// <summary>The last frame.</summary>
    public int FrameCount { get; }

    private protected ModelAnimation(ModelBinary f, int o, int frames) { Name = f.Text(o + 8); Flags = f.U(o + 4); FrameCount = f.I(o + frames); }
    private protected static List<AnimationCurve> ReadCurves(ModelBinary f, int at, int count) => f.List(f.At(at), count, 0x30, c => new AnimationCurve(f, c));
    public override string ToString() => $"{Name}: {FrameCount} frames";
}

/// <summary>Where a bone is relative to its parent (nn::g3d2::BoneAnimResult). Rotation: as in the animation, a quaternion or angles.</summary>
public readonly record struct BoneTransform(uint Flags, Vector3 Scale, Vector3 Translation, Vector4 Rotation);

/// <summary>What an animation does with a bone (nn::g3d2::ResBoneAnim).</summary>
public sealed class BoneAnimation
{
    public string Name { get; }
    public uint Flags { get; }
    /// <summary>What it starts from. Null: the scale of the bone.</summary>
    public Vector3? Scale { get; }
    public Vector4? Rotation { get; }
    public Vector3? Translation { get; }
    /// <summary><see cref="AnimationCurve.Target"/>: 4, 8, 12 the scale, 16, 20, 24 the translation, 32 to 44 the rotation.</summary>
    public IReadOnlyList<AnimationCurve> Curves { get; }

    internal BoneAnimation(ModelBinary f, int o, List<AnimationCurve> curves)
    {
        Name = f.Text(o); Flags = f.U(o + 0x28); Curves = curves;
        int p = f.At(o + 0x10);
        if ((Flags & 8) != 0) { Scale = f.V3(p); p += 12; }
        if ((Flags & 0x10) != 0) { Rotation = new(f.V3(p), f.F(p + 12)); p += 16; }
        if ((Flags & 0x20) != 0) Translation = f.V3(p);
    }

    /// <summary>The bone at a frame (nn::g3d2::ResBoneAnim::Initialize 0x7100c01a40, Evaluate 0x7100074fcc).</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="bone">The bone it is for, which has the values that the animation leaves out. Null: scale 1, no rotation, no translation.</param>
    public BoneTransform Evaluate(float frame, Bone? bone = null)
    {
        Vector3 scale = Scale ?? bone?.Scale ?? Vector3.One, move = Translation ?? bone?.Translation ?? default; Vector4 turn = Rotation ?? bone?.Rotation ?? new(0, 0, 0, 1);
        foreach (var c in Curves)
        {
            float v = c.Evaluate(frame); int i = c.Target >> 2;
            if ((c.Target & 3) != 0) i = -1;
            if (i is >= 1 and < 4) scale[i - 1] = v; else if (i is >= 4 and < 7) move[i - 4] = v; else if (i is >= 8 and < 12) turn[i - 8] = v;
            else throw new ResourceLoadException($"Broken animation: a bone curve for the byte {c.Target}");
        }
        return new(Flags & 0xf800000 | (bone?.Flags & 0x7000 ?? 0), scale, move, turn);
    }
    public override string ToString() => Name;
}

/// <summary>An animation of bones (nn::g3d2::ResSkeletalAnim).</summary>
public sealed class SkeletalAnimation : ModelAnimation
{
    /// <summary>Whether it starts again at its end.</summary>
    public bool IsLooping => Loops;
    public IReadOnlyList<BoneAnimation> Bones { get; }
    public IReadOnlyList<ModelUserData> UserData { get; }

    internal SkeletalAnimation(ModelBinary f, int o) : base(f, o, 0x40)
    {
        Bones = f.List(f.At(o + 0x28), f.U16(o + 0x4c), 0x38, b => new BoneAnimation(f, b, ReadCurves(f, b + 8, f.B(b + 0x2e))));
        UserData = ModelUserData.List(f, o + 0x30, f.U16(o + 0x4e));
    }
}

/// <summary>What the game makes of the end of an animation's name (gsys::G3dResAnimationEx::getMaterialAnmTypeBySuffix 0x71007600d4).</summary>
public enum MaterialAnimationKind { ShaderParameter, Color, TextureTransform, TexturePattern, BoneVisibility, MaterialVisibility }

/// <summary>
/// What an animation does with a shader parameter of a material. <see cref="AnimationCurve.Target"/> is the byte of the parameter.
/// Constants: values that stay the same, the byte of the parameter and four bytes to put there.
/// </summary>
public sealed record ParameterAnimation(string Name, IReadOnlyList<AnimationCurve> IntCurves, IReadOnlyList<AnimationCurve> FloatCurves, IReadOnlyList<(int Target, uint Value)> Constants)
{
    /// <summary>Puts the values of a frame into those of a parameter (0x7100072b44, nn::g3d2::MaterialAnimObj::ApplyTo).</summary>
    public void Apply(float frame, Span<byte> parameter)
    {
        try
        {
            foreach (var c in IntCurves) BitConverter.TryWriteBytes(parameter.Slice(c.Target, 4), c.EvaluateInt(frame));
            foreach (var c in FloatCurves) BitConverter.TryWriteBytes(parameter.Slice(c.Target, 4), c.Evaluate(frame));
            foreach (var (at, v) in Constants) BitConverter.TryWriteBytes(parameter.Slice(at, 4), v);
        }
        catch (ArgumentException e) { throw new ResourceLoadException("Broken animation: it changes something outside of a shader parameter", e); }
    }
}

/// <summary>Which texture an animation gives to a sampler: that of the curve, or always the same.</summary>
public sealed record TextureAnimation(string SamplerName, AnimationCurve? Curve, int Constant);

/// <summary>What an animation does with a material (nn::g3d2::ResPerMaterialAnim).</summary>
public sealed class MaterialAnimationTarget
{
    public string Name { get; }
    public IReadOnlyList<ParameterAnimation> Parameters { get; }
    public IReadOnlyList<TextureAnimation> Textures { get; }
    public AnimationCurve? VisibilityCurve { get; }
    public bool? VisibilityConstant { get; }

    internal MaterialAnimationTarget(ModelBinary f, int o, List<AnimationCurve> curves)
    {
        Name = f.Text(o);
        int fixedValues = f.At(o + 0x20);
        Parameters = f.List(f.At(o + 8), f.U16(o + 0x32), 0x18, p =>
        {
            int first = f.U16(p + 8), floats = f.U16(p + 10), ints = f.U16(p + 12);
            return new ParameterAnimation(f.External(p), curves.GetRange(first, ints), curves.GetRange(first + ints, floats), f.List(fixedValues + 8 * f.U16(p + 14), f.U16(p + 16), 8, c => (f.I(c), f.U(c + 4))));
        });
        Textures = f.List(f.At(o + 0x10), f.U16(o + 0x34), 0x10, t => f.U16(t + 8) is not 0xffff and var c ? new TextureAnimation(f.Text(t), curves[c], 0) : new(f.Text(t), null, f.I(fixedValues + 8 * f.U16(t + 10) + 4)));
        if (f.U16(o + 0x2e) is not 0xffff and var v) VisibilityCurve = curves[v];
        else if (f.U16(o + 0x30) is not 0xffff and var k) VisibilityConstant = f.I(fixedValues + 8 * k + 4) != 0;
    }

    /// <summary>Whether the material is seen at a frame. Null: the animation leaves it as it is.</summary>
    public bool? IsVisible(float frame) => VisibilityCurve != null ? VisibilityCurve.EvaluateInt(frame) != 0 : VisibilityConstant;
    public override string ToString() => Name;
}

/// <summary>An animation of materials (nn::g3d2::ResMaterialAnim).</summary>
public sealed class MaterialAnimation : ModelAnimation
{
    /// <summary>Whether it starts again at its end.</summary>
    public bool IsLooping => Loops;
    public IReadOnlyList<MaterialAnimationTarget> Materials { get; }
    public IReadOnlyList<string> TextureNames { get; }

    internal MaterialAnimation(ModelBinary f, int o) : base(f, o, 0x58)
    {
        Materials = f.List(f.At(o + 0x28), f.U16(o + 0x62), 0x40, m => new MaterialAnimationTarget(f, m, ReadCurves(f, m + 0x18, f.U16(m + 0x38))));
        TextureNames = f.List(f.At(o + 0x38), f.U16(o + 0x6c), 8, f.Text);
    }

    /// <summary>The texture at a frame (0x7100080388). Null if the animation has none.</summary>
    public string? GetTexture(TextureAnimation texture, float frame)
    {
        int i = texture.Curve == null ? texture.Constant : Math.Max(0, Math.Min(texture.Curve.EvaluateInt(frame), TextureNames.Count - 1));
        return i >= 0 && i < TextureNames.Count ? TextureNames[i] : null;
    }

    /// <summary>The kind by the end of the name, e.g. "_fts", or null. The game uses it for files where it is told to.</summary>
    /// <param name="name">The name of the animation.</param>
    /// <param name="rest">The name without that end.</param>
    public static MaterialAnimationKind? GetKind(string name, out string rest)
    {
        rest = name; if (name.Length < 3) return null;
        MaterialAnimationKind? kind = name[^3..] switch { "fsp" => MaterialAnimationKind.ShaderParameter, "fcl" => MaterialAnimationKind.Color, "fts" => MaterialAnimationKind.TextureTransform,
            "ftp" => MaterialAnimationKind.TexturePattern, "fvb" => MaterialAnimationKind.BoneVisibility, "fvm" => MaterialAnimationKind.MaterialVisibility, _ => null };
        if (kind != null) rest = name[..^(name.Length > 3 && name[^4] is '_' or '.' ? 4 : 3)];
        return kind;
    }
}

/// <summary>An animation that shows and hides bones (nn::g3d2::ResBoneVisibilityAnim).</summary>
public sealed class BoneVisibilityAnimation : ModelAnimation
{
    /// <summary>Whether it starts again at its end.</summary>
    public bool IsLooping => Loops;
    public IReadOnlyList<string> BoneNames { get; }
    /// <summary>Which bones are seen, except where a curve says otherwise.</summary>
    public IReadOnlyList<bool> Base { get; }
    /// <summary><see cref="AnimationCurve.Target"/> is the bone.</summary>
    public IReadOnlyList<AnimationCurve> Curves { get; }

    internal BoneVisibilityAnimation(ModelBinary f, int o) : base(f, o, 0x50)
    {
        int n = f.U16(o + 0x58), bits = f.At(o + 0x30);
        BoneNames = f.List(f.At(o + 0x38), n, 8, f.Text);
        Base = Enumerable.Range(0, n).Select(i => (f.U(bits + (i >> 5) * 4) >> (i & 31) & 1) != 0).ToArray();
        Curves = ReadCurves(f, o + 0x28, f.U16(o + 0x5a));
    }

    /// <summary>Which bones are seen at a frame (nn::g3d2::BoneVisibilityAnimObj::Calculate 0x710007f338).</summary>
    public bool[] Evaluate(float frame)
    {
        var r = Base.ToArray();
        foreach (var c in Curves) r[(uint)c.Target < (uint)r.Length ? c.Target : throw new ResourceLoadException($"Broken animation: a curve for the bone {c.Target}")] = c.EvaluateInt(frame) != 0;
        return r;
    }
}

/// <summary>
/// A camera at a time. Target: what it looks at, or its angles, see <see cref="CameraAnimation.HasAngles"/>.
/// Twist: how far it is turned about the direction it looks in, not used with angles.
/// </summary>
public readonly record struct CameraState(float Near, float Far, float Aspect, float FieldOfView, Vector3 Position, Vector3 Target, float Twist);

/// <summary>An animation of a camera (nn::g3d2::ResCameraAnim).</summary>
public sealed class CameraAnimation : ModelAnimation
{
    public bool HasAngles => (Flags & 0x100) != 0;
    public CameraState Base { get; }
    /// <summary><see cref="AnimationCurve.Target"/>: the byte in <see cref="CameraState"/>.</summary>
    public IReadOnlyList<AnimationCurve> Curves { get; }

    internal CameraAnimation(ModelBinary f, int o) : base(f, o, 0x30)
    {
        int p = f.At(o + 0x18);
        Base = new(f.F(p), f.F(p + 4), f.F(p + 8), f.F(p + 12), f.V3(p + 16), f.V3(p + 28), f.F(p + 40));
        Curves = ReadCurves(f, o + 0x10, f.B(o + 0x3a));
    }

    /// <summary>0x7100f28434, without the place the game puts the whole camera to afterwards.</summary>
    public CameraState Evaluate(float frame)
    {
        var s = Base; Vector3 at = s.Position, to = s.Target;
        foreach (var c in Curves)
        {
            float v = c.Evaluate(frame);
            switch (c.Target)
            {
                case 0: s = s with { Near = v }; break; case 4: s = s with { Far = v }; break; case 8: s = s with { Aspect = v }; break; case 12: s = s with { FieldOfView = v }; break;
                case 16 or 20 or 24: at[(c.Target - 16) / 4] = v; break; case 28 or 32 or 36: to[(c.Target - 28) / 4] = v; break; case 40: s = s with { Twist = v }; break;
                default: throw new ResourceLoadException($"Broken animation: a camera curve for the byte {c.Target}");
            }
        }
        return s with { Position = at, Target = to };
    }
}

/// <summary>A scene (nn::g3d2::ResSceneAnim), of which the game only uses the cameras (0x71011f11b0).</summary>
public sealed class SceneAnimation
{
    public string Name { get; }
    public IReadOnlyList<CameraAnimation> Cameras { get; }
    internal SceneAnimation(ModelBinary f, int o) { Name = f.Text(o + 8); Cameras = f.List(f.At(o + 0x18), f.U16(o + 0x5a), 0x40, c => new CameraAnimation(f, c)); }
    public override string ToString() => $"{Name}: {Cameras.Count} cameras";
}
