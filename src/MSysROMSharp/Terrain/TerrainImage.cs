using System.Runtime.InteropServices;
using System.Text;
using MSysROMSharp.Archive;
using MSysROMSharp.Compression;
using MSysROMSharp.Compression.MeshCodec;

namespace MSysROMSharp.Terrain;

/// <summary>The highest and the lowest of a part of an image.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct TerrainBounds(ushort Max, ushort Min);

/// <summary>An image of an area of the ground, ready for use: what the game has in memory after tera::ImageResourceMgr::loadResource (0x7100c235a4).</summary>
public sealed class TerrainImage
{
    public TerrainArea Area { get; }
    public TerrainImageInfo Info { get; }
    /// <summary>The texels, then the bounds.</summary>
    public ReadOnlyMemory<byte> Data { get; }
    /// <summary>
    /// Row after row, level after level, with the margin (<see cref="TerrainImageInfo.FullWidth"/>).
    /// Heights: 16 bits (<see cref="TerrainScene.GetHeight"/>).
    /// Materials: the numbers of two materials, bit 7 of the second set for a hole, how much of the second there is, and a last byte.
    /// </summary>
    public ReadOnlyMemory<byte> Texels => Data[..Math.Min(Info.TexelsSize, Data.Length)];

    private TerrainImage(TerrainArea area, TerrainImageInfo info, ReadOnlyMemory<byte> data) => (Area, Info, Data) = (area, info, data);

    /// <summary>
    /// For heights and water, the bounds of the parts of the image without its margin. Level 0 has half as many a side as the image has texels, each other half as
    /// many as the one before. Empty for other kinds, and after the last level.
    /// </summary>
    public ReadOnlySpan<TerrainBounds> GetBounds(int level)
    {
        if (Info.BoundsSize == 0 || level < 0) return default; int o = Info.BoundsOffset, side = Info.Width >> 1;
        for (; level > 0 && side > 0; level--) { o += side * side * 4; side >>= 1; }
        return MemoryMarshal.Cast<byte, TerrainBounds>(Data.Span.Slice(o, side * side * 4));
    }

    /// <summary>
    /// The file an image is in, or null if the area does not have it or the kind has no files (tera::ImageLoadRequest::setup, 0x7100c261f8, and
    /// tera::FormatTerrainArchivePath, 0x7100c27398).
    /// </summary>
    public static string? GetPath(TerrainScene scene, TerrainArea area, TerrainImageInfo info)
    {
        if (!info.HasFiles || !area.Has(info)) return null;
        // an area that is in the file twice has the images of both, but only the list of the last
        if (System.Numerics.BitOperations.PopCount(area.ImageMask & (1u << info.Index) - 1) >= area.Images.Count) throw new ResourceLoadException($"Broken terrain scene: area '{area.Name}' has no entry for its image '{info.Name}'");
        return info.ArchiveLevel == 0 ? $"{scene.Path}/{area.Name}.{info.Extension}" : $"{scene.Path}/{area.Depth:X}{area.Path & uint.MaxValue << 2 * info.ArchiveLevel:X8}.{info.Extension}.ta.zs";
    }

    /// <summary>The images of a file (<see cref="GetPath"/>).</summary>
    public static IReadOnlyList<TerrainImage> Read(TerrainArea area, TerrainImageInfo info, ReadOnlyMemory<byte> file)
    {
        if (info.IsCompressed)
        {
            if (ZstdResource.ReadDecompressedSize(file.Span[..Math.Min(file.Length, 0x12)]) is not { } size) throw new ResourceLoadException("Terrain images: the file has no zstd size");
            // 0x7100c25af8 takes the address of the image's header, not of its data, and so breaks it. The game has no such files
            if (info.ArchiveLevel == 0) throw new ResourceLoadException($"Terrain image '{area.Name}.{info.Extension}': the exe can't use a packed file that is not an archive");
            var data = new byte[(uint)size]; using var work = new McMachine.TxtgMemory();
            if (!McMachine.DecodeImage(file.Span, data, work)) throw new ResourceLoadException("Terrain images: the zstd data is broken"); file = data;
        }
        if (info.ArchiveLevel == 0) return [new(area, info, Copy(info, file.Span, file.Length))];        // these are not put right
        // the areas it can be for: those with the same ancestor
        var top = area; for (int i = Math.Min(info.ArchiveLevel, area.Depth); i > 0; i--) top = top.Parent!;
        var areas = new Dictionary<string, TerrainArea>(); Collect(top);
        void Collect(TerrainArea a)
        {
            if (a.Depth == area.Depth) { if (a.Has(info)) areas.TryAdd(a.Name, a); return; }
            foreach (var c in a.ChildList) if (c != null) Collect(c);
        }
        var images = new List<TerrainImage>(); SarcArchive archive;
        try { archive = new(file); }
        catch (SarcArchive.NamesException e) when (!e.Nameless.Any(h => areas.ContainsKey(h.ToString("x8")))) { return images; }        // no name is then that of an area
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException) { throw new ResourceLoadException("Broken terrain archive: it ends early"); }
        foreach (var e in archive.Entries)
        {
            // only the name up to the first dot counts
            var listed = archive.ListedName(e); int dot = listed.IndexOf((byte)'.'); if (dot >= 0) listed = listed[..dot]; string name = Encoding.UTF8.GetString(listed[..Math.Min(listed.Length, 10)]);
            if (!areas.TryGetValue(name, out var a)) continue;
            // the game does not look at the size of the entry: it takes as much as an image has
            images.Add(new(a, info, Unpack(info, archive.From(e), info.DataSize)));
        }
        return images;
    }

    /// <summary>Puts an image right (parseResource of its class), or copies it.</summary>
    private static byte[] Unpack(TerrainImageInfo info, ReadOnlyMemory<byte> source, int size)
    {
        ResourceLoadException Bad(string why) => new($"Terrain image '{info.Name}': {why}"); var s = source.Span;
        if (info.IsRearranged && info.Resource is TerrainImageResource.HeightMapResource or TerrainImageResource.MaterialMapResource or TerrainImageResource.NormalMapResource)
        {
            int n = info.FullWidth, all = n * n, need = info.Resource switch { TerrainImageResource.HeightMapResource => 2 * all, TerrainImageResource.MaterialMapResource => 4 * all, _ => size & ~3 };
            var d = new byte[info.DataSize];
            if (info.Resource == TerrainImageResource.NormalMapResource)
            {
                if (info.FormatNumber - 0x2f is < 0 or > 0x29) { if (s.Length < need || d.Length < need) throw Bad("the file ends early"); Normals(s, d, size); return d; }
            }
            else
            {
                if (s.Length < need) throw Bad("the file ends early"); if (d.Length < need + 2) Array.Resize(ref d, need + 2);        // what the format has no room for goes into the memory after
                if (info.Resource == TerrainImageResource.MaterialMapResource) Materials(n, s, d);
                else try { Heights(info, s, d); } catch (IndexOutOfRangeException) { throw Bad("the exe goes past the memory with this width"); }
                return d.Length == info.DataSize ? d : d[..info.DataSize];
            }
        }
        return Copy(info, s, size);
    }

    private static byte[] Copy(TerrainImageInfo info, ReadOnlySpan<byte> s, int size)
    {
        if (s.Length < size) throw new ResourceLoadException($"Terrain image '{info.Name}': the file ends early");
        var d = new byte[info.DataSize]; s[..Math.Min(size, d.Length)].CopyTo(d); return d;
    }

    /// <summary>tera::MaterialMapResource::parseResource, 0x7102ad10f0: four planes of differences to the texel before.</summary>
    private static void Materials(int n, ReadOnlySpan<byte> s, Span<byte> d)
    {
        int all = n * n;
        for (int plane = 0; plane < 4; plane++)
            for (int y = 0; y < n; y++)
            {
                byte v = 0; var row = s.Slice(plane * all + y * n, n); var to = d[((y * n) * 4 + plane)..];
                for (int x = 0; x < row.Length; x++) to[4 * x] = v = unchecked((byte)(v + row[x]));
            }
    }

    /// <summary>
    /// tera::HeightMapResource::parseResource, 0x7102ad09a4: differences to the texel before, 0x78 being none, their lowest four bits in the first quarter of the
    /// data, the next four in the second, and the upper eight in the rest. Then the bounds.
    /// </summary>
    private static void Heights(TerrainImageInfo info, ReadOnlySpan<byte> s, Span<byte> d)
    {
        int n = info.FullWidth, all = n * n; var h = MemoryMarshal.Cast<byte, ushort>(d);
        // with an odd width, the last of each row is one too many, which the next one then overwrites
        for (int y = 0; y < n; y++)
        {
            ushort v = 0;
            for (int i = y * n, end = i + n; i < end; i += 2)
            {
                byte l = s[i >> 1], m = s[(all >> 1) + (i >> 1)];
                h[i] = v = unchecked((ushort)(v + (s[all + i] << 8 | m & 0xf0 | l >> 4) - 0x78)); h[i + 1] = v = unchecked((ushort)(v + (s[all + i + 1] << 8 | (m & 0xf) << 4 | l & 0xf) - 0x78));
            }
        }
        if (info.BoundsSize == 0) return;
        var b = MemoryMarshal.Cast<byte, TerrainBounds>(d[info.BoundsOffset..]); int side = info.Width >> 1;
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                // one texel more than the part, as the ground between two parts belongs to both. Without a margin that goes into the next row, or into the bounds
                ushort max = 0, min = ushort.MaxValue; int at = (info.Margin + 2 * y) * n + info.Margin + 2 * x;
                for (int row = 0; row < 3; row++, at += n) for (int i = at; i < at + 3; i++) { ushort v = h[i]; if (v > max) max = v; if (v < min) min = v; }
                b[y * side + x] = new(max, min);
            }
        for (int before = side; (side = before >> 1) > 0; before = side)
        {
            var from = b; b = b[(before * before)..];
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    int at = 2 * y * before + 2 * x; TerrainBounds p = from[at], q = from[at + 1], r = from[at + before], t = from[at + before + 1];
                    b[y * side + x] = new(Math.Max(Math.Max(p.Max, q.Max), Math.Max(r.Max, t.Max)), Math.Min(Math.Min(p.Min, q.Min), Math.Min(r.Min, t.Min)));
                }
        }
    }

    /// <summary>tera::NormalMapResource::parseResource, 0x7102ad1318: as the heights, for two bytes a texel, 8 being no difference, and without rows. The game has no such files.</summary>
    private static void Normals(ReadOnlySpan<byte> s, Span<byte> d, int size)
    {
        int part = size >> 2; byte x = 0, y = 0;
        for (int i = 0, o = 0; o < size >> 1; i++, o += 2)
        {
            byte a = s[i], b = s[part + i], c = s[2 * part + i], e = s[3 * part + i];
            d[2 * o] = x = unchecked((byte)(x + (a >> 4) + (c & 0xf0) - 8)); d[2 * o + 1] = y = unchecked((byte)(y + (b >> 4) + (e & 0xf0) - 8));
            d[2 * o + 2] = x = unchecked((byte)(x + (a & 0xf | (c & 0xf) << 4) - 8)); d[2 * o + 3] = y = unchecked((byte)(y + (b & 0xf | (e & 0xf) << 4) - 8));
        }
    }

    public override string ToString() => $"{Area.Name}.{Info.Extension}";
}
