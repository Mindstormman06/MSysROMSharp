using System.Numerics;
using MSysROMSharp.Banc;

namespace MSysROMSharp.Physics;

/// <summary>
/// The surface of a water: a field of heights around the middle, <see cref="CountX"/> * <see cref="CountZ"/> places that are spread evenly from -HalfX to HalfX
/// and from -HalfZ to HalfZ. The place x, z has the number x + z * CountX.
/// </summary>
public abstract record StaticCompoundSurface
{
    public required float HalfX { get; init; }
    public required float HalfZ { get; init; }
    /// <summary>The height that a <see cref="HeightFieldPlace.Height"/> of 0 stands for.</summary>
    public required float Bottom { get; init; }
    /// <summary>The height that a <see cref="HeightFieldPlace.Height"/> of 65535 stands for.</summary>
    public required float Top { get; init; }
    public required int CountX { get; init; }
    public required int CountZ { get; init; }
    public required ReadOnlyMemory<HeightFieldPlace> Places { get; init; }
    /// <summary>How far down the water goes at every place, as <see cref="HeightFieldPlace.Height"/>. Empty: to the bottom of the field.</summary>
    public ReadOnlyMemory<ushort> Bottoms { get; init; }
    /// <summary>See <see cref="ShapeMaterial.Material"/>.</summary>
    public required uint Material { get; init; }
    /// <summary>The number of the sub-material: 0x2a (Whirlpool) or 0x2b (Quicksand) for a <see cref="StaticCompoundRoundSurface"/> that turns or pulls, otherwise 0.</summary>
    public uint SubMaterial { get; init; }
}

/// <summary>
/// Flat water (phive::ShapeHeightFieldBox).
/// <para>SpeedFactor: Straight water gets faster over the last 5 metres along Z, up to this many times, but not faster than 10 (0x710231a6dc). 4.5 above a fall, otherwise 1.</para>
/// </summary>
public sealed record StaticCompoundFlatSurface(StaticCompoundFlow Flow, float Speed, float SpeedFactor) : StaticCompoundSurface;

/// <summary>Water that bends down over the edge of a fall, a quarter of a circle (phive::ShapeHeightFieldQuadrant).</summary>
public sealed record StaticCompoundEdgeSurface(float Speed) : StaticCompoundSurface;

/// <summary>
/// Round water (phive::ShapeHeightFieldCylinder). The speeds go evenly from the ones in the middle to the ones at the edge.
/// <para>RadialSpeed: Away from the middle, at the edge.</para>
/// <para>CenterRadialSpeed: The same in the middle: 3 times as much for water.</para>
/// <para>SwirlSpeed: Around the middle, at the edge.</para>
/// <para>CenterSwirlSpeed: The same in the middle: 1.5 times as much for water.</para>
/// </summary>
public sealed record StaticCompoundRoundSurface(float RadialSpeed, float CenterRadialSpeed, float SwirlSpeed, float CenterSwirlSpeed) : StaticCompoundSurface;

/// <summary>A box around the middle, with rounded edges (phive::ShapeBox).</summary>
public sealed record StaticCompoundWaterBlock(Vector3 HalfSize, float Radius, uint Material);

/// <summary>
/// The shapes of a <see cref="StaticCompoundWaterFall"/>.
/// <para>Fall: The falling water.</para>
/// <para>Edge: Where the water starts to fall.</para>
/// <para>Top: The water above.</para>
/// <para>Lava: Only of lava that is thick and wide enough: a box a little smaller than the fall. The game makes no body of it when it loads the ground.</para>
/// </summary>
public sealed record StaticCompoundFallShapes(StaticCompoundWaterBlock Fall, StaticCompoundEdgeSurface Edge, StaticCompoundFlatSurface Top, StaticCompoundWaterBlock? Lava);

/// <summary>What phive::StaticCompoundResource::doCreate_ makes of the water in the file.</summary>
internal static class StaticCompoundWater
{
    private const int Round = 0x21;
    private const uint Lava = 0x29, Whirlpool = 0x2a, Quicksand = 0x2b;
    private const float Least = 0.001f, Limit = 1.0606060028076172f /* 3f87c1f0 */;
    /// <summary>The convex radius that the game sets the physics up with (game::module::ModuleMgr::getModuleCreateArg).</summary>
    private const float ConvexRadius = 0.05f;

    // by the names of the materials (0x71046349b8): what has "Water" in it, and what has "Sand"
    private static bool IsWater(uint material) => material is 0x26 or 0x27 or 0x28 or 0x2b or 0x34;
    private static bool IsSand(uint material) => material is 3 or 4;
    private static uint Known(uint material) => material < 0x37 ? material : 0;
    /// <summary>"Sand" and "Snow".</summary>
    internal static bool IgnoresForceField(uint material) => material is 3 or 5;

    private static ushort Unit(GameFloat v) => v >= 0 ? (ushort)(float)((v > 1 ? 1 : v) * (GameFloat)65535f) : (ushort)0;
    /// <summary>-1 to 1, or 0 to 1.</summary>
    private static GameFloat Along(int i) => (GameFloat)i * 0.03125f;
    private static GameFloat Across(int i) { var v = Along(i); return v + v + -1; }

    // the tables of phive::PhiveConfig: flat, a quarter of a circle (0x7102345218), and a circle (0x7102345310)
    private static readonly HeightFieldPlace[] FlatPlaces = [.. Enumerable.Repeat(new HeightFieldPlace(0xffff, 0, 0, 0, 0), 4)];
    private static readonly HeightFieldPlace[] EdgePlaces = [.. Enumerable.Range(0, 2 * Round).Select(i => new HeightFieldPlace(Unit(GameFloat.Sqrt(1 - Along(i / 2) * Along(i / 2))), 0, 0, 0, 0))];
    private static readonly HeightFieldPlace[] RoundPlaces = [.. Enumerable.Range(0, Round * Round).Select(i => Across(i / Round) * Across(i / Round) + Across(i % Round) * Across(i % Round) < Limit
        ? new HeightFieldPlace(0xffff, 0, 0, 0, 0) : new HeightFieldPlace(0, 0, 0, 0x80, 0))];

    /// <summary>phive::CreateShapeHeightFieldBox (0x7100fbcad0)</summary>
    private static StaticCompoundFlatSurface Flat(GameFloat x, GameFloat z, GameFloat bottom, uint material, StaticCompoundFlow flow, float speed, float factor)
    {
        GameFloat top = 0;
        if (x < Least) x = Least;
        if (z < Least) z = Least;
        if (top - bottom < Least)
        {
            var low = bottom <= top ? bottom : top; if (top <= bottom) top = bottom;
            bottom = top - low >= Least ? low : top + -Least;
        }
        return new(flow, speed, factor) { HalfX = x, HalfZ = z, Bottom = bottom, Top = top, CountX = 2, CountZ = 2, Places = FlatPlaces, Material = Known(material) };
    }

    /// <summary>phive::CreateShapeBox (0x71008727b4)</summary>
    private static StaticCompoundWaterBlock Block(GameFloat x, GameFloat y, GameFloat z, float radius, uint material)
    {
        GameFloat least = (GameFloat)radius + Least;
        if (x < least || y < least || z < least) { if (x < least) x = least; if (!(least <= y)) y = least; if (!(least <= z)) z = least; }
        return new(new(x, y, z), radius, Known(material));
    }

    public static StaticCompoundFlatSurface Box(in StaticCompoundWaterBox w) => Flat((GameFloat)w.Size.X * 0.5f, (GameFloat)w.Size.Z * 0.5f, -w.Size.Y, w.Material, w.Flow, w.FlowSpeed, 1);

    /// <summary>How far the edge of a fall reaches.</summary>
    internal static GameFloat EdgeLength(in StaticCompoundWaterFall w) => (GameFloat)w.EdgeLength <= 0.1f ? 0.1f : w.EdgeLength;

    public static StaticCompoundFallShapes Fall(in StaticCompoundWaterFall w)
    {
        GameFloat x = (GameFloat)w.Size.X * 0.5f, edge = EdgeLength(w), thick = (GameFloat)w.Thickness * 0.5f, high = (GameFloat)w.FallHeight * 0.5f, half = edge * 0.5f;
        float speed = (GameFloat)w.FlowSpeed <= 0.5f ? 0.5f : w.FlowSpeed;
        var top = Flat(x, (GameFloat)w.Size.Z * 0.5f, -w.Size.Y, w.Material, StaticCompoundFlow.Straight, speed, 4.5f);
        // a long edge has a hollow of its own under the water, except for lava
        var start = new StaticCompoundEdgeSurface(speed)
        {
            HalfX = x, HalfZ = half, Bottom = -(float)edge, Top = 0, CountX = 2, CountZ = Round, Places = EdgePlaces, Material = Known(w.Material), Bottoms = edge >= 13 && w.Material != Lava ? Hollow(w.Thickness, half) : null,
        };
        bool wide = x > 15 && thick > 3.5f;
        var fall = Block(wide ? x + 2.5f : x, high, thick, wide ? 3.5f : ConvexRadius, w.Material);
        GameFloat x2 = x + -0.1f, thick2 = thick + -0.1f;
        return new(fall, start, top, w.Material == Lava && x2 > 0.1f && thick2 > 0.1f ? Block(x2, high, thick2, ConvexRadius, w.Material) : null);
    }

    // 0x710231a96c
    private static ushort[] Hollow(GameFloat thickness, GameFloat half)
    {
        GameFloat t = thickness / (half + half), s = t < 0 ? 1 : 1 - (t > 1 ? 1 : t); var r = new ushort[2 * Round];
        for (int i = 0; i < Round; i++) { var v = s * s - Along(i) * Along(i); r[2 * i] = r[2 * i + 1] = Unit(GameFloat.Sqrt(v <= 0 ? 0 : v)); }
        return r;
    }

    public static StaticCompoundRoundSurface Cylinder(in StaticCompoundWaterCylinder w)
    {
        uint m = Known(w.Material); GameFloat bottom = -w.Size.Y, top = 0, radial = w.RadialSpeed, swirl = w.SwirlSpeed; bool water = IsWater(m);

        return new(w.RadialSpeed, water ? radial * 3 : radial, w.SwirlSpeed, water ? swirl * 1.5f : swirl)
        {
            HalfX = (GameFloat)w.Size.X * 0.5f, HalfZ = (GameFloat)w.Size.Z * 0.5f, Bottom = bottom, Top = top, CountX = Round, CountZ = Round, Material = m, SubMaterial = swirl != 0 ? Whirlpool : radial < 0 ? Quicksand : 0,
            Places = (GameFloat)w.CenterHeight == 0 || top == bottom ? RoundPlaces : Bowl(m, w.CenterHeight, bottom, top),
        };
    }

    // 0x710231ad1c
    private static HeightFieldPlace[] Bowl(uint material, GameFloat center, GameFloat bottom, GameFloat top)
    {
        bool water = IsWater(material), sand = IsSand(material); float power = sand ? 1.75f : water ? 3.9f : 1, middle = SdkMath.Pow(0.9375f, power);
        GameFloat k = -center / (top - bottom), limit = sand ? 0.2651515007019043f /* 3e87c1f0 */ : Limit; var r = new HeightFieldPlace[Round * Round];
        for (int z = 0; z < Round; z++) for (int x = 0; x < Round; x++)
        {
            var d = Across(z) * Across(z) + Across(x) * Across(x);
            if (limit <= d) continue;
            GameFloat p = middle;
            if (!water || Math.Abs(16 - x) > 1 || Math.Abs(16 - z) > 1) { var s = GameFloat.Sqrt(d); p = SdkMath.Pow(1 - (s > 1 ? 1 : s), power); }
            r[z * Round + x] = new(Unit(1 - k + k * (1 - p)), 0, 0, 0, 0);
        }
        return r;
    }
}
