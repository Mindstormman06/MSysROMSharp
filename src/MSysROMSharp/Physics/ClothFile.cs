using MSysROMSharp.Param;

namespace MSysROMSharp.Physics;

/// <summary>Settings for a mesh of a cloth.</summary>
public sealed record ClothMesh(string Name, string Preset, string BaseBone, string WindPreset, bool BoneCorrection, string BoneCorrectionAxisOrder, bool Twist, string TwistSwingAxis, float TwistAngleCoef, float TwistMaxAngle);

/// <summary>Settings for something that a cloth collides with.</summary>
public sealed record ClothCollidable(string Name, bool ForReplace);

/// <summary>Clothes, hair and the like (.bphcl), as phive::ClothResource::doCreate_ (0x7101038610) loads them.</summary>
public sealed class ClothFile
{
    public HavokFile? Havok { get; }
    /// <summary>The clothes: a hclClothContainer. Null if there is none.</summary>
    public HavokValue? Container { get; }
    /// <summary>The cloths of the <see cref="Container"/>: hclClothData.</summary>
    public IReadOnlyList<HavokValue> Cloths { get; } = [];
    public IReadOnlyList<ClothMesh> Meshes { get; } = [];
    public IReadOnlyList<ClothCollidable> Collidables { get; } = [];
    /// <summary>Why there is no <see cref="Container"/>.</summary>
    public string? Error { get; }

    /// <exception cref="ResourceLoadException">The file ends early.</exception>
    public ClothFile(ReadOnlyMemory<byte> data)
    {
        // a file without the header is all Havok
        var h = new PhiveHeader(data); bool whole = !h.IsVersion1;
        Havok = HavokFile.TryLoad(whole ? data : h.Havok(h.U32(0xc), h.U32(0x18)), out string? error);
        if (Havok?.RootAs("hkRootLevelContainer") == null) Error = error ?? $"{Havok?.Root?.Type.ToString() ?? "Nothing"} is no hkRootLevelContainer";
        else if ((Container = Havok.Variant("hclClothContainer")) is not { } c) Error = "There is no hclClothContainer";
        else Cloths = [.. c["clothDatas"].Elements.Select(x => x.Target ?? throw new ResourceLoadException("A cloth container has an empty place"))];
        if (whole) return;

        uint at = h.U32(0x10); var root = new AglParameterArchive(at <= data.Length ? data[(int)at..] : throw new ResourceLoadException("A cloth file ends early")).Root;
        Meshes = [.. Read(root, "cloth_mesh", () => [AglObject.S("Name", ""), AglObject.S("Preset", ""), AglObject.S("BaseBone", ""), AglObject.S("WindPreset", ""), AglObject.B("BoneCorrection", true),
                AglObject.S("BoneCorrectionAxisOrder", "xyz"), AglObject.B("Twist", false), AglObject.S("TwistSwingAxis", "y"), AglObject.F("TwistAngleCoef", 0), AglObject.F("TwistMaxAngle", 180)])
            .Select(o => new ClothMesh(o.Text("Name"), o.Text("Preset"), o.Text("BaseBone"), o.Text("WindPreset"), o.Bool("BoneCorrection"), o.Text("BoneCorrectionAxisOrder"), o.Bool("Twist"), o.Text("TwistSwingAxis"),
                o.Float("TwistAngleCoef"), o.Float("TwistMaxAngle")))];
        Collidables = [.. Read(root, "collidable", () => [AglObject.S("Name", ""), AglObject.B("ForReplace", false)]).Select(o => new ClothCollidable(o.Text("Name"), o.Bool("ForReplace")))];
    }

    /// <summary>All that the game has after reading, by list. For checks.</summary>
    internal List<(string Name, List<AglObject> Objects)> Lists { get; } = [];

    /// <summary>The first list of the name: as many objects as it has, by number and not by their order.</summary>
    private List<AglObject> Read(AglParameterList root, string kind, Func<IEnumerable<AglObject.Field>> fields)
    {
        if (root.List(kind + "_list") is not { } list) return [];
        var mine = list.Objects.Select((_, i) => new AglObject($"{kind}_{i}", fields())).ToList(); if (mine.Count == 0) return [];
        foreach (var o in list.Objects) mine.Find(x => x.NameHash == o.NameHash)?.Apply(o);
        Lists.Add((kind + "_list", mine)); return mine;
    }
}
