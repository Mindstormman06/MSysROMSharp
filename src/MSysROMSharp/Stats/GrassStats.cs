using System.Buffers.Binary;
using System.Numerics;

namespace MSysROMSharp.Stats;

/// <summary>What grows on two by two cells of the ground.</summary>
/// <param name="Strength">How much, up to 255.</param>
/// <param name="KindBits">The low 6 bits: the kind; bit 6: that of a second list; bit 7: none.</param>
/// <param name="Amount">The game takes (Amount - 5) / 10.</param>
/// <param name="Value3">Nothing in the game reads it.</param>
public readonly record struct GrassPlants(byte Strength, byte KindBits, byte Amount, byte Value3)
{
    public int Kind => KindBits & 0x3f;
    public bool IsOfSecondList => (KindBits & 0x40) != 0;
    public bool IsNone => (KindBits & 0x80) != 0;
}

/// <summary>
/// Where grass can grow in a scene (GrassStats/…): its units, of 128 by 128 cells and 250 meters a side. MainField and MinusField have a fixed place, others a file context.vsts
/// (0x7100a7a470, 0x71018deaf4).
/// </summary>
public sealed class GrassStatsScene
{
    public const int CellsPerUnit = 128;
    public const float UnitSize = 250;
    public string Name { get; }
    /// <summary>How many units there are.</summary>
    public int CountX { get; }
    public int CountY => 1;
    public int CountZ { get; }
    public Vector3 Center { get; }
    /// <summary>The corner of the first unit.</summary>
    public Vector3 Origin { get; }
    /// <summary>The number of the first cell, if they are counted from the corner of the world.</summary>
    public int FirstCellX { get; }
    public int FirstCellZ { get; }

    /// <param name="name">The folder of the scene.</param>
    /// <param name="context">context.vsts, or null for MainField and MinusField.</param>
    /// <param name="worldSize">How large the world is that cells are counted in.</param>
    public GrassStatsScene(string name, ReadOnlyMemory<byte>? context, float worldSize = 10000)
    {
        Name = name; GameFloat half = (GameFloat)worldSize * 0.5f;
        if (!HasContext(name))
        {
            (CountX, CountZ, Origin) = (40, 32, new(-5000, -4000, -4000)); FirstCellX = Cell((half + -5000f) / 250f); FirstCellZ = Cell((half + -4000f) / 250f); return;
        }
        if (context is not { Length: >= 0x24 } c) throw new ResourceLoadException($"Grass of '{name}': no context, or it is cut off");
        Center = new(F(8), F(0xc), F(0x10)); CountX = I(0x18) * 2; CountZ = I(0x20) * 2; GameFloat x = Center.X, z = Center.Z, ox = x - (GameFloat)CountX * 250f * 0.5f, oz = z - (GameFloat)CountZ * 250f * 0.5f;
        Origin = new(ox, -4000, oz); FirstCellX = Cell((ox - (x - half)) / 250f); FirstCellZ = Cell((oz - (z - half)) / 250f);
        float F(int at) => BinaryPrimitives.ReadSingleLittleEndian(c.Span[at..]); int I(int at) => BinaryPrimitives.ReadInt32LittleEndian(c.Span[at..]);
        static int Cell(GameFloat f) => (int)(float)f << 7;
    }

    /// <summary>False for MainField and MinusField.</summary>
    public static bool HasContext(string name) => name is not ("MainField" or "MinusField");
    public static string GetContextPath(string name) => $"GrassStats/{name}/context.vsts";
    public bool IsInGrid(int x, int z) => x >= 0 && x < CountX && z >= 0 && z < CountZ;
    /// <summary>The file of a unit: four units, two by two, share the first part of the name.</summary>
    public string GetUnitPath(int x, int z) => $"GrassStats/{Name}/X{x / 2}_Z{z / 2}__{x % 2}_{z & 1}.vsts";
}

/// <summary>A unit of <see cref="GrassStatsScene"/> ("GSTS", 0x7100b82f08).</summary>
public sealed class GrassStatsUnit
{
    private readonly ReadOnlyMemory<byte> _d;
    /// <summary>4 is the latest. 3 has no plants, and lower ones have nothing.</summary>
    public int Format { get; }
    /// <summary>What the file says. The game doesn't use it to read.</summary>
    public int DataSize { get; }

    public GrassStatsUnit(ReadOnlyMemory<byte> data)
    {
        _d = data; if (data.Length < 0xc) throw new ResourceLoadException("Broken grass unit: cut off");
        if (data.Span[4] != 0) throw new ResourceLoadException($"Grass unit: version {data.Span[4]} is not known to the game"); Format = data.Span[6]; DataSize = BinaryPrimitives.ReadInt32LittleEndian(data.Span[8..]);
        if (data.Length - 0xc < (Format >= 4 ? 0xc000 : Format == 3 ? 0x8000 : 0)) throw new ResourceLoadException("Broken grass unit: cut off");
    }

    /// <summary>
    /// What a cell says about grass (0x7100a80ff4). Bits 0 to 3: a quarter of it each. Bits 10 and 11: how high it is. The game tests bits 6 to 9 and 12 to 14, too.
    /// </summary>
    /// <param name="x">From 0 to 127.</param>
    /// <param name="z">From 0 to 127.</param>
    public ushort GetFlags(int x, int z)
    {
        Check(x, z); int i = Interleave(x) | Interleave(z) << 1;
        return Format < 3 ? (ushort)0 : BinaryPrimitives.ReadUInt16LittleEndian(_d.Span[(0xc + (Format == 3 ? i * 2 : (i >> 2) * 12 + (i & 3) * 2))..]);
    }

    /// <summary>What grows there (0x7100a80c8c). All four cells of a block of two by two have the same. All 0 below format 4.</summary>
    public GrassPlants GetPlants(int x, int z)
    {
        Check(x, z); if (Format < 4) return default; int i = Interleave(x) | Interleave(z) << 1;
        var b = _d.Span.Slice(0xc + (i >> 2) * 12 + 8, 4); return new(b[0], b[1], b[2], b[3]);
    }

    private static void Check(int x, int z) { ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)x, 127u); ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)z, 127u); }
    /// <summary>Puts a 0 after each bit.</summary>
    private static int Interleave(int v) { v = (v | v << 4) & 0x0f0f; v = (v | v << 2) & 0x3333; return (v | v << 1) & 0x5555; }
}
