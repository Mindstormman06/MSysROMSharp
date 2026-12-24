using System.Numerics;
using MSysROMSharp.IO;

namespace MSysROMSharp.Forest;

/// <summary>How a tree of a model file is drawn.</summary>
public enum TreeModelShape
{
    /// <summary>It has a width and a height.</summary>
    Flat,
    /// <summary>It also has a depth.</summary>
    Box
}

/// <summary>A tree of a model file.</summary>
/// <param name="FirstTexture">The first of its pictures.</param>
/// <param name="Width">Its width in metres.</param>
/// <param name="Depth">Its depth: the same as <paramref name="Width"/> for <see cref="TreeModelShape.Flat"/>.</param>
/// <param name="Height">Its height.</param>
/// <param name="TextureCount">How many pictures it has.</param>
/// <param name="Value1">128 or 334. The exe hands it on to the shaders, like all of these.</param>
/// <param name="Value2">0 or 1. The exe hands it on to the shaders.</param>
public readonly record struct TreeModelUnit(int FirstTexture, float Width, float Depth, float Height, int TextureCount, int Value1, int Value2)
{
    /// <summary>The box around it, whichever way it is turned.</summary>
    public (Vector3 Min, Vector3 Max) Bounds => Box;
    internal (Vector3, Vector3) Box { get; init; }
}

/// <summary>"Forest/MainField/Tree0.blwp": the sizes and pictures of the trees that are drawn far away (0x7101020c14 and the functions of game::forest::ModelForestTree0 and the others).</summary>
public sealed class TreeModelFile
{
    /// <summary>The size of a unit in the file, and in what the shaders get.</summary>
    public const int UnitSize = 0x20;
    public TreeModelFile(ReadOnlyMemory<byte> data)
    {
        var d = ForestFile.Open(data); var l = new TreeModelUnit[ForestFile.Count(d, 0xc, UnitSize)]; uint shape = d.U32(8); if (shape > 1) throw d.Broken($"shape {shape}"); Shape = (TreeModelShape)shape;
        for (int i = 0; i < l.Length; i++)
        {
            long at = 0xc + (long)UnitSize * i; float w = d.F32(at + 4), h, dep, half; long rest = at + 0xc;
            if (shape == 0) { h = d.F32(at + 8); dep = w; half = w * 0.5f; } else { dep = d.F32(at + 8); h = d.F32(at + 0xc); rest += 4; half = MathF.Sqrt((GameFloat)w * w + (GameFloat)dep * dep) * 0.5f; }
            l[i] = new(d.I32(at), w, dep, h, d.I32(rest), d.I32(rest + 4), d.I32(rest + 8)) { Box = (new(-half, 0, -half), new(half, h, half)) };
        }
        Units = l; RawUnits = d.Slice(0xc, (long)UnitSize * l.Length);
    }
    /// <summary>"Tree2" and "Tree3" are boxes. The game has a class for each file, which only takes this one shape.</summary>
    public TreeModelShape Shape { get; }
    public IReadOnlyList<TreeModelUnit> Units { get; }
    public ReadOnlyMemory<byte> RawUnits { get; }
}
