using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace MSysROMSharp.Shaders;

/// <summary>
/// "bgsh/__ArchiveShader.bushvt" of a menu archive: which program of "bgsh/__ArchiveShader.bnsh" is for what. An entry has a kind ("NORM", "DTCB", …, as a number) and further numbers.
/// </summary>
public sealed class ShaderVariationTable
{
    /// <summary>The programs of an entry are this many: one for each way to draw a pane, which 0x710006cde4 of the exe adds to what <see cref="Find"/> gives.</summary>
    public const int ProgramsPerEntry = 3;

    public ShaderVariationTable(ReadOnlyMemory<byte> data)
    {
        var b = data.Span; if (b.Length < 4) throw new ResourceLoadException("Broken shader table: it ends early");
        int n = BinaryPrimitives.ReadInt32LittleEndian(b), at = 4; if (n < 0 || n > b.Length / 8) throw new ResourceLoadException("Broken shader table: a count is larger than the file");
        var l = new List<(uint, uint[])>(n);
        for (int i = 0; i < n; i++)
        {
            if (b.Length - at < 8) throw new ResourceLoadException("Broken shader table: it ends early");
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(b[(at + 4)..]); if (size > (uint)(b.Length - at - 8) / 4) throw new ResourceLoadException("Broken shader table: it ends early");
            l.Add((BinaryPrimitives.ReadUInt32LittleEndian(b[at..]), MemoryMarshal.Cast<byte, uint>(b.Slice(at + 8, (int)size * 4)).ToArray())); at += 8 + (int)size * 4;
        }
        Entries = l;
    }
    public IReadOnlyList<(uint Kind, uint[] Values)> Entries { get; }
    /// <summary>The first program of an entry, or -1 (nn::ui2d::SearchShaderVariationIndexFromTable 0x7100789ea0).</summary>
    public int Find(uint kind, ReadOnlySpan<uint> values)
    {
        for (int i = 0; i < Entries.Count; i++) if (Entries[i].Kind == kind && values.SequenceEqual(Entries[i].Values)) return ProgramsPerEntry * i; return -1;
    }
}
