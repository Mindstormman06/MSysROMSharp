using System.Numerics;
using MSysROMSharp.Param;

namespace MSysROMSharp.Physics;

/// <summary>A curve that turns the state of a driver bone into a number. Keys: position, value and the slopes, as in the file.</summary>
public sealed record HelperBoneCurve(int DriverBone, int Attribute, IReadOnlyList<Vector4> Keys);

/// <summary>A sum of up to two curves, by number, or -1.</summary>
public sealed record HelperBoneOutput(int Connection0, int Connection1, float Minimum, float Maximum);

/// <summary>How a bone is measured. The axes are at right angles and of length 1, as the game makes them after reading.</summary>
public readonly record struct HelperBoneFrame(Vector3 BaseTranslation, Quaternion BaseRotation, Vector3 AimAxis, Vector3 UpAxis, int BaseBone)
{
    /// <summary>
    /// The rotation the other way around. The game works it out when it reads the file, but only for what the file has. For a <see cref="HelperPoseDriven"/> that the
    /// file counts and does not have, it leaves this as the memory happens to be; here it is 0.
    /// </summary>
    public Quaternion InverseBaseRotation { get; init; }
    /// <summary>The third axis: <see cref="AimAxis"/> × <see cref="UpAxis"/>. (1, 0, 0) for what the file does not have.</summary>
    public Vector3 SideAxis { get; init; }
}

/// <summary>A bone whose pose moves others.</summary>
public sealed record HelperDriverBone(int Bone, HelperBoneFrame Frame);

/// <summary>A bone that is moved. The types say in which list of the file the number is; no file of the game has any but <see cref="HelperBoneFile.PoseDriven"/>.</summary>
public sealed record HelperDrivenBone(int Bone, int TranslationType, int Translation, int RotationType, int Rotation);

/// <summary>A pose made of outputs: fixed parts, and the numbers of outputs that are added, or -1.</summary>
public sealed record HelperPoseDriven(HelperBoneFrame Frame, float Roll, float BendH, float BendV, Vector3 Translation, int RollOutput, int BendHOutput, int BendVOutput, int TranslateXOutput, int TranslateYOutput, int TranslateZOutput);

/// <summary>
/// The helper bones of a model (.bphhb): bones that follow others, like the ones that keep the volume of a bent elbow. As
/// engine::resource::HelperBoneResource::initialize_ (0x71009cfc0c) reads them.
/// </summary>
public sealed class HelperBoneFile
{
    /// <summary>The names of the bones that the file is about. All other parts name a bone by its number here.</summary>
    public IReadOnlyList<string> Bones { get; }
    public IReadOnlyList<HelperBoneCurve> Curves { get; }
    public IReadOnlyList<HelperBoneOutput> Outputs { get; }
    public IReadOnlyList<HelperDriverBone> DriverBones { get; }
    public IReadOnlyList<HelperDrivenBone> DrivenBones { get; }
    public IReadOnlyList<HelperPoseDriven> PoseDriven { get; }
    /// <summary>How many entries of the kinds that the game has no parameters for. No file of the game has one.</summary>
    public int PositionDrivenCount { get; }
    public int RotateDrivenCount { get; }
    public int AimDrivenCount { get; }

    /// <summary>All that the game has after reading, by list. For checks.</summary>
    internal List<(string Name, List<AglObject> Objects)> Lists { get; } = [];
    internal AglObject Counts { get; } = new("", new[] { "bone_num", "connection_curve_num", "output_num", "driver_bone_num", "driven_bone_num", "pose_driven_num", "position_driven_num", "rotate_driven_num", "aim_driven_num" }.Select(n => AglObject.I(n, 0)));

    public HelperBoneFile(ReadOnlyMemory<byte> data)
    {
        var root = new AglParameterArchive(data).Root;
        foreach (var o in root.Objects.Take(1)) Counts.Apply(o);
        AglParameterList? main = null; foreach (var l in root.Lists.Take(1)) main = l;
        Setup(main);
        Bones = [.. Of("bone_list").Select(o => o.Text("name"))];
        Curves = [.. Of("connection_curve_list").Select(o => new HelperBoneCurve(o.Int("driver_bone_id"), o.Int("attr"), [.. o.Fields.Skip(3).Select(f => o.Read<Vector4>(f.Name))]))];
        Outputs = [.. Of("output_list").Select(o => new HelperBoneOutput(o.Int("connection_0_id"), o.Int("connection_1_id"), o.Float("clamp_min"), o.Float("clamp_max")))];
        DriverBones = [.. Of("driver_bone_list").Select(o => new HelperDriverBone(o.Int("bone_id"), Frame(o)))];
        DrivenBones = [.. Of("driven_bone_list").Select(o => new HelperDrivenBone(o.Int("bone_id"), o.Int("translate_driven_type"), o.Int("translate_driven_id"), o.Int("rotate_driven_type"), o.Int("rotate_driven_id")))];
        PoseDriven = [.. Of("pose_driven_list").Select(o => new HelperPoseDriven(Frame(o), o.Float("roll"), o.Float("bendH"), o.Float("bendV"), new(o.Float("translateX"), o.Float("translateY"), o.Float("translateZ")),
            o.Int("roll_id"), o.Int("bendH_id"), o.Int("bendV_id"), o.Int("translateX_id"), o.Int("translateY_id"), o.Int("translateZ_id")))];
        PositionDrivenCount = Of("position_driven_list").Count; RotateDrivenCount = Of("rotate_driven_list").Count; AimDrivenCount = Of("aim_driven_list").Count;
    }

    private List<AglObject> Of(string list) => Lists.Find(l => l.Name == list).Objects ?? [];

    // The game makes room for the parts one after the other, and stops for good where one that is needed is missing.
    private void Setup(AglParameterList? file)
    {
        int N(string what) => Counts.Int(what + "_num");
        if (N("bone") > 0)
        {
            if (N("connection_curve") > 0)
            {
                var curves = Add("connection_curve", N("connection_curve"), () => [AglObject.I("driver_bone_id", -1), AglObject.I("attr", 0), AglObject.I("key_num", 0)]);
                Apply(file);
                foreach (var c in curves)
                {
                    int keys = c.Int("key_num"); if (keys == 0) return;
                    for (int k = 0; k < keys; k++) c.Add(AglObject.V($"key_{k}", AglParameterType.Vector4, 0, 0, 0, 0));
                }
            }
            Add("bone", N("bone"), () => [AglObject.S("name", "")]);
            if (N("output") > 0) Add("output", N("output"), () => [AglObject.I("connection_0_id", -1), AglObject.I("connection_1_id", -1), AglObject.F("clamp_min", float.MinValue), AglObject.F("clamp_max", float.MaxValue)]);
            if (N("driver_bone") < 1) return;
            Add("driver_bone", N("driver_bone"), () => [AglObject.I("bone_id", -1), .. FrameFields]);
            if (N("driven_bone") < 1) return;
            Add("driven_bone", N("driven_bone"), () => [AglObject.I("bone_id", -1), AglObject.I("translate_driven_type", -1), AglObject.I("translate_driven_id", -1), AglObject.I("rotate_driven_type", -1), AglObject.I("rotate_driven_id", -1)]);
            if (N("pose_driven") > 0) Add("pose_driven", N("pose_driven"), () => [.. FrameFields, .. new[] { "roll", "bendH", "bendV", "translateX", "translateY", "translateZ" }.Select(n => AglObject.F(n, 0)),
                .. new[] { "roll_id", "bendH_id", "bendV_id", "translateX_id", "translateY_id", "translateZ_id" }.Select(n => AglObject.I(n, -1))]);
            foreach (string s in new[] { "position_driven", "rotate_driven", "aim_driven" }) if (N(s) > 0) Add(s, N(s), () => []);
        }
        Apply(file);
    }

    private static AglObject.Field[] FrameFields =>
    [
        AglObject.V("base_translate", AglParameterType.Vector3, 0, 0, 0), AglObject.V("base_rotate", AglParameterType.Quaternion, 0, 0, 0, 1), AglObject.V("aim_axis", AglParameterType.Vector3, 0, 0, 1),
        AglObject.V("up_axis", AglParameterType.Vector3, 0, 1, 0), AglObject.I("base_bone_id", -1),
    ];

    private List<AglObject> Add(string kind, int count, Func<IEnumerable<AglObject.Field>> fields)
    {
        var l = new List<AglObject>(); Lists.Add((kind + "_list", l));
        for (int i = 0; i < count; i++) { AglObject? o = null; l.Add(o = new AglObject($"{kind}_{i}", fields()) { Applied = kind is "driver_bone" or "pose_driven" ? () => Finish(o!) : null }); }
        return l;
    }

    /// <summary>applyResParameterList_: goes through the file, and looks for what it has among the lists and objects there are.</summary>
    private void Apply(AglParameterList? file)
    {
        if (file is not { } f) return;
        foreach (var l in f.Lists)
        {
            var mine = Lists.Find(x => Hashing.Crc32.Compute(x.Name) == l.NameHash).Objects; if (mine == null) continue;
            foreach (var o in l.Objects) mine.Find(x => x.NameHash == o.NameHash)?.Apply(o);
        }
    }

    /// <summary>What an object has that the file says nothing of, by the constructors (0x71009d0c64, 0x71009d1490). That of a pose leaves the rotation as it finds the memory; here it is 0.</summary>
    private static (Quaternion Inverse, Vector3 Side) NoFrame(bool pose) => (pose ? default : Quaternion.Identity, Vector3.UnitX);
    internal (Quaternion Inverse, Vector3 Side) FrameOf(AglObject o) => Derived.TryGetValue(o, out var f) ? f : NoFrame(o.Fields.Exists(x => x.Name == "roll"));
    /// <summary>What <see cref="Finish"/> worked out for an object.</summary>
    private Dictionary<AglObject, (Quaternion Inverse, Vector3 Side)> Derived { get; } = [];

    private HelperBoneFrame Frame(AglObject o)
    {
        var (inverse, side) = FrameOf(o);
        return new(o.Read<Vector3>("base_translate"), o.Read<Quaternion>("base_rotate"), o.Read<Vector3>("aim_axis"), o.Read<Vector3>("up_axis"), o.Int("base_bone_id")) { InverseBaseRotation = inverse, SideAxis = side };
    }

    /// <summary>postRead_ of a driver bone (0x7102a81344) and of a pose (0x7102a81ca8): makes the axes and the rotation of length 1, and the axes stand at right angles.</summary>
    private void Finish(AglObject o)
    {
        Vector3 aim = Unit(o.Read<Vector3>("aim_axis")), up = Unit(o.Read<Vector3>("up_axis"));
        var side = Unit(new Vector3(Cross(aim.Y, up.Z, aim.Z, up.Y), Cross(aim.Z, up.X, aim.X, up.Z), Cross(aim.X, up.Y, aim.Y, up.X)));
        up = Unit(new Vector3(Cross(aim.Z, side.Y, aim.Y, side.Z), Cross(aim.X, side.Z, aim.Z, side.X), Cross(aim.Y, side.X, aim.X, side.Y)));
        var q = Unit(o.Read<Quaternion>("base_rotate"));
        GameFloat n = Squares(q.W, q.X, q.Y, q.Z), w = q.W, x = -q.X, y = -q.Y, z = -q.Z;
        if (!(n <= 1.1920929e-07f)) { var r = 1 / n; w *= r; x *= r; y *= r; z *= r; }
        o.Write("aim_axis", aim); o.Write("up_axis", up); o.Write("base_rotate", q); Derived[o] = (Unit(new Quaternion(x, y, z, w)), side);
    }

    private static GameFloat Cross(GameFloat a, GameFloat b, GameFloat c, GameFloat d) => a * b - c * d;
    private static GameFloat Squares(GameFloat a, GameFloat b, GameFloat c) => a * a + b * b + c * c;
    private static GameFloat Squares(GameFloat a, GameFloat b, GameFloat c, GameFloat d) => Squares(a, b, c) + d * d;

    private static readonly GameFloat Tiny = BitConverter.UInt32BitsToSingle(0x29cccccd), Shrink = BitConverter.UInt32BitsToSingle(0x1f13cd3b), Shrink4 = BitConverter.UInt32BitsToSingle(0x1f000000);

    private static Vector3 Unit(Vector3 v)
    {
        var l = GameFloat.Sqrt(Squares(v.X, v.Y, v.Z)); if (l <= Tiny) return Vector3.Zero;
        if (l == float.PositiveInfinity) { v = new(v.X * Shrink, v.Y * Shrink, v.Z * Shrink); l = GameFloat.Sqrt(Squares(v.X, v.Y, v.Z)); }
        var r = 1 / l; return new(v.X * r, v.Y * r, v.Z * r);
    }

    private static Quaternion Unit(Quaternion q)
    {
        var l = GameFloat.Sqrt(Squares(q.W, q.X, q.Y, q.Z)); if (l <= Tiny) return q;
        if (l == float.PositiveInfinity) { q = new(q.X * Shrink4, q.Y * Shrink4, q.Z * Shrink4, q.W * Shrink4); l = GameFloat.Sqrt(Squares(q.W, q.X, q.Y, q.Z)); }
        var r = 1 / l; return new(q.X * r, q.Y * r, q.Z * r, q.W * r);
    }
}
