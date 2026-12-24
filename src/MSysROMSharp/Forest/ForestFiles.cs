using System.Numerics;
using MSysROMSharp.IO;

namespace MSysROMSharp.Forest;

/// <summary>The maps with forests (the exe's table 0x7103814364).</summary>
public enum ForestMap { MainField, MinusField, AncientField }

/// <summary>A piece of a tree model for the distance: one of the units in "Tree&lt;kind&gt;.blwp".</summary>
/// <param name="File">Which file: its place in <see cref="ForestFile.GetModelNames"/>. -1: none.</param>
/// <param name="Unit">Which unit in it.</param>
public readonly record struct TreeUnitReference(short File, short Unit);

/// <summary>A kind of tree.</summary>
/// <param name="Model">The first model that stands for it.</param>
/// <param name="SecondModel">The other one, of a file of the other shape.</param>
/// <param name="IsLarge">Set for the kinds that can be seen from far away.</param>
/// <param name="Distance">125 to 1000 metres, more for the large ones.</param>
/// <param name="Name">The name of the actor that stands there from close up.</param>
public sealed record TreeKind(TreeUnitReference Model, TreeUnitReference SecondModel, bool IsLarge, short Distance, string Name);

/// <summary>
/// "Forest/MainField/TreeInfo.blwp": the kinds of trees (game::forest::Scene::initialize 0x71012795dc).
/// </summary>
public sealed class TreeInfoFile
{
    public TreeInfoFile(ReadOnlyMemory<byte> data)
    {
        var d = ForestFile.Open(data); var l = new TreeKind[ForestFile.Count(d, 8, 0x98)];
        for (int i = 0; i < l.Length; i++) { long at = 8 + 0x98L * i; l[i] = new(new(d.I16(at), d.I16(at + 2)), new(d.I16(at + 4), d.I16(at + 6)), d.I16(at + 8) != 0, d.I16(at + 10), d.Text(at + 0x18, 0x80)); }
        Kinds = l;
    }
    public IReadOnlyList<TreeKind> Kinds { get; }
}

/// <summary>What the exe looks at in every forest file.</summary>
public static class ForestFile
{
    /// <summary>The game refuses all others. "MinusField/Tree5.blwp" has 0x66: the game never asks for it.</summary>
    public const ushort Version = 0x67;
    internal static FileData Open(ReadOnlyMemory<byte> data)
    {
        var d = new FileData(data, "forest file"); if (d.U16(0) != Version) throw d.Broken($"version 0x{d.U16(0):x}, but the game only takes 0x67"); return d;
    }
    internal static int Count(FileData d, long at, int size) { uint n = d.U32(4); return at + n * (long)size <= d.Length ? (int)n : throw d.Broken(); }
    /// <summary>The names of the files with trees. More than one: which of them are there depends on how far the story has got.</summary>
    public static IReadOnlyList<string> GetPlacementNames(ForestMap map) => map == ForestMap.MainField ? ["Default", "RitoSnow", "RitoNotSnow"] : ["Default"];
    /// <summary>The names of the files with the models, by <see cref="TreeUnitReference.File"/>.</summary>
    public static IReadOnlyList<string> GetModelNames(ForestMap map) => map switch
    {
        ForestMap.MinusField => ["Tree4", "Tree5_0", "Tree5_1", "Tree5_2", "Tree5_3", "Tree5_4", "Tree5_5", "Tree5_6", "Tree5_7"], _ => ["Tree0", "Tree1", "Tree2", "Tree3"]
    };
    public static string GetPath(ForestMap map, string name) => $"Forest/{map}/{name}.blwp";
}
