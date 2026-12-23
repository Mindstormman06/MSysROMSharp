namespace MSysROMSharp.Textures;

/// <summary>One image of a texture: a level of a layer (of all depths, if the texture has depth).</summary>
/// <param name="Offset">Where it starts in <see cref="Texture.Memory"/>.</param>
/// <param name="Size">The bytes it takes there, those that only fill up its last blocks included.</param>
/// <param name="Width">In texels.</param>
/// <param name="Height">In texels.</param>
/// <param name="Depth">In texels.</param>
/// <param name="RowSize">Bytes of one row of format blocks, without filling.</param>
/// <param name="RowCount">Rows of format blocks of one depth.</param>
/// <param name="GobColumns">The width in the memory, in units of 64 bytes ("GOBs", of 8 rows).</param>
/// <param name="BlockHeightLog2">GOBs on top of each other in a memory block, as a power of two.</param>
/// <param name="BlockDepthLog2">GOBs behind each other in a memory block, as a power of two.</param>
public readonly record struct TextureSurface(long Offset, long Size, int Width, int Height, int Depth, int RowSize, int RowCount, int GobColumns, int BlockHeightLog2, int BlockDepthLog2);

/// <summary>
/// Where the graphics driver puts the images of a texture in its memory (sdk 15.3.1: 0x442920, 0x442de4 and 0x442edc, which nvnTextureBuilderGetStorageSize and
/// nvnTextureGetViewOffset end in). Only what textures from files need: one sample, block-linear.
/// </summary>
internal readonly struct TextureLayout
{
    private readonly TextureFormatInfo _format;
    private readonly int _width, _height, _depth, _blockHeight, _blockDepth;

    /// <summary>With <paramref name="depth"/> 0 for a texture without. <paramref name="packed"/> is the memory block's size out of a .bntx
    /// (nvnTextureBuilderSetPackagedTextureLayout); without it, the driver chooses.</summary>
    public TextureLayout(TextureFormatInfo format, int width, int height, int depth, int? packed)
    {
        (_format, _width, _height, _depth) = (format, width, height, depth);
        if (packed is { } p) { _blockHeight = p & 15; _blockDepth = p >> 4 & 15; return; }
        // 0x48f990
        if (depth > 0) { int d = depth + (depth >> 1); _blockDepth = d > 15 ? 4 : d > 7 ? 3 : d > 3 ? 2 : d > 1 ? 1 : 0; }
        else { int h = Rows(height); h += h >> 1; _blockHeight = h > 127 ? 4 : h > 63 ? 3 : h > 31 ? 2 : h > 15 ? 1 : 0; }
    }

    /// <summary>
    /// How the driver lays out an image that is to be small (the flag MINIMAL_LAYOUT of nvnTextureBuilderSetFlags, 0x442af0): in memory blocks one unit high,
    /// but as always if that takes no more.
    /// </summary>
    public static TextureLayout Smallest(TextureFormatInfo format, int width, int height, int levels, out long size, out int blockHeight)
    {
        TextureLayout usual = new(format, width, height, 0, null), low = new(format, width, height, 0, 0); size = low.LayerSize(levels, false);
        var best = usual.LayerSize(levels, false) == size ? usual : low; blockHeight = best._blockHeight; return best;
    }

    private int Rows(int height) => (int)(((long)height + _format.BlockHeight - 1) / _format.BlockHeight);

    /// <summary>A memory block no larger than the image needs: halved while half of it is enough.</summary>
    private static int Shrink(int log2, int unit, long size)
    {
        while (log2 > 0 && (long)unit << (log2 - 1) >= size) log2--;
        return log2;
    }

    /// <summary>An image, counted from the start of its layer.</summary>
    public TextureSurface Level(int level)
    {
        long offset = 0;
        for (int i = 0; ; i++)
        {
            int w = Math.Max(1, i < 32 ? _width >> i : 0), h = Math.Max(1, i < 32 ? _height >> i : 0), d = Math.Max(1, i < 32 ? _depth >> i : 0);
            int row = (int)(((long)w + _format.BlockWidth - 1) / _format.BlockWidth) * _format.BlockSize, rows = Rows(h);
            int bh = Shrink(_blockHeight, 8, rows), bd = Shrink(_blockDepth, 1, d);
            int columns = (row + 63) >> 6; long down = ((rows + 7) >> 3) + (1 << bh) - 1 >> bh, back = d + (1 << bd) - 1 >> bd;
            long size = columns * down * back << 9 + bh + bd;
            if (i == level) return new(offset, size, w, h, d, row, rows, columns, bh, bd);
            offset += size;
        }
    }

    /// <summary>Bytes of one layer: its levels, and if there are more layers, filled up to whole memory blocks of the first level (0x48f710).</summary>
    public long LayerSize(int levels, bool layers)
    {
        var last = Level(Math.Max(levels, 1) - 1); long size = last.Offset + last.Size; if (!layers) return size;
        long unit = 512L << Shrink(_blockHeight, 8, Rows(_height)) + Shrink(_blockDepth, 1, Math.Max(_depth, 1));
        return (size + unit - 1) / unit * unit;
    }

    /// <summary>
    /// Takes an image out of the order of the chip, or puts it in: row after row without filling, as nvnTextureReadTexels does. In a GOB of 64 bytes by 8 rows,
    /// the 16 bytes at x, y start at x5 y2 y1 x4 y0.
    /// </summary>
    public static void Copy(in TextureSurface s, Span<byte> memory, Span<byte> texels, bool toMemory)
    {
        long gobRow = (long)s.GobColumns << 9 + s.BlockHeightLog2 + s.BlockDepthLog2; int inBlock = (1 << s.BlockHeightLog2) - 1, inDepth = (1 << s.BlockDepthLog2) - 1, at = 0;
        long blockRows = ((s.RowCount + 7) >> 3) + inBlock >> s.BlockHeightLog2;
        for (int z = 0; z < s.Depth; z++)
        for (int y = 0; y < s.RowCount; y++)
        {
            long line = ((z >> s.BlockDepthLog2) * blockRows + (y >> 3 + s.BlockHeightLog2)) * gobRow + ((long)((z & inDepth) << s.BlockHeightLog2 | y >> 3 & inBlock) << 9) + ((y & 6) << 5 | (y & 1) << 4);
            for (int x = 0; x < s.RowSize; x += 16)
            {
                int n = Math.Min(16, s.RowSize - x); var there = memory.Slice((int)(line + ((long)(x >> 6) << 9 + s.BlockHeightLog2 + s.BlockDepthLog2) + ((x & 32) << 3 | (x & 16) << 1)), n); var here = texels.Slice(at + x, n);
                if (toMemory) here.CopyTo(there); else there.CopyTo(here);
            }
            at += s.RowSize;
        }
    }
}
