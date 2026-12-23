namespace MSysROMSharp.Textures;

/// <summary>What a texture is to the driver (NVNtextureTarget).</summary>
public enum TextureTarget { Line = 0, Plane = 1, Volume = 2, Lines = 3, Planes = 4, PlaneSamples = 5, PlanesSamples = 6, Rectangle = 7, Cube = 8, Cubes = 9 }

/// <summary>Where a channel of a texture comes from when a shader reads it (nn::gfx::ChannelMapping).</summary>
public enum TextureChannel : byte { Zero = 0, One = 1, Red = 2, Green = 3, Blue = 4, Alpha = 5 }

/// <summary>
/// A texture as the game hands it to the graphics chip: the values that the driver gets, and the memory of the texture. The texels are still in the chip's own
/// order and in their packed format, which the chip itself unpacks when it draws; <see cref="ReadTexels"/> undoes the order.
/// </summary>
public sealed class Texture
{
    /// <summary>The name the game keeps it by (its CRC32). In a .bntx it is written in the file.</summary>
    public string Name { get; }
    public TextureFormat Format { get; }
    public TextureFormatInfo FormatInfo { get; }
    /// <summary>What the memory is.</summary>
    public TextureTarget Target { get; }
    /// <summary>What shaders see it as. A cube is stored as six planes.</summary>
    public TextureTarget ViewTarget { get; }
    /// <summary>1, 2 or 3 (nn::gfx::ImageStorageDimension).</summary>
    public int Dimension { get; }
    /// <summary>The kind of view as in the file (nn::gfx::ImageDimension), which <see cref="ViewTarget"/> comes from.</summary>
    public int ViewDimension { get; }
    public int Width { get; }
    public int Height { get; }
    /// <summary>More than 1 only for <see cref="TextureTarget.Volume"/>.</summary>
    public int Depth { get; }
    public int LayerCount { get; }
    /// <summary>Sizes, each half of the one before.</summary>
    public int LevelCount { get; }
    /// <summary>nn::gfx::GpuAccess: 0x20 is a texture, 1 a buffer to read from.</summary>
    public uint GpuAccess { get; }
    /// <summary>What a shader gets as red, green, blue and alpha.</summary>
    public IReadOnlyList<TextureChannel> Channels { get; }
    /// <summary>The size of the memory blocks that a .bntx asks for: the height (as a power of two) in the lowest four bits, the depth in the next. Without it the driver chooses.</summary>
    public int? PackedLayout { get; }
    /// <summary>Where the memory has to start.</summary>
    public int Alignment { get; }
    /// <summary>The whole memory of the texture, as the chip reads it.</summary>
    public ReadOnlyMemory<byte> Memory { get; }
    /// <summary>
    /// False if a part of a .txtg could not be unpacked. The game does not look at that: it uses the texture with what was unpacked until then, and whatever was in the
    /// memory before. Here the rest is 0.
    /// </summary>
    public bool IsComplete { get; internal init; } = true;

    private readonly TextureLayout _layout;
    /// <summary>Bytes from one layer to the next.</summary>
    public long LayerSize { get; }

    internal Texture(string name, TextureFormat format, int dimension, int viewDimension, int width, int height, int depth, int layers, int levels, uint access, TextureChannel[] channels, int? packed, int alignment, Func<Texture, ReadOnlyMemory<byte>> memory)
    {
        (Name, Format, Dimension, ViewDimension, Width, Height, Depth, LayerCount, LevelCount, GpuAccess, Channels, PackedLayout, Alignment) = (name, format, dimension, viewDimension, width, height, depth, layers, levels, access, channels, packed, alignment);
        FormatInfo = TextureFormatInfo.Get(format);
        // 0x7100030410 and the table at 0x7103802648
        Target = dimension switch { 3 => TextureTarget.Volume, 2 => layers > 1 ? TextureTarget.Planes : TextureTarget.Plane, 1 => layers > 1 ? TextureTarget.Lines : TextureTarget.Line, _ => throw new ResourceLoadException($"Texture '{name}' has {dimension} dimensions") };
        ReadOnlySpan<byte> targets = [0, 1, 2, 8, 3, 4, 5, 6, 9, 7];
        ViewTarget = viewDimension < targets.Length ? (TextureTarget)targets[viewDimension] : throw new ResourceLoadException($"Texture '{name}' has the unknown kind {viewDimension}");
        if (FormatInfo.Nvn == 0) throw new ResourceLoadException($"Texture '{name}' has the unknown format 0x{(int)format:x}");
        if (width < 1 || height < 1 || depth < 1 || layers < 0 || levels < 0) throw new ResourceLoadException($"Texture '{name}' has the size {width}x{height}x{depth}");
        _layout = new(FormatInfo, width, Dimension == 1 ? 1 : height, Dimension == 3 ? depth : 0, packed);
        LayerSize = _layout.LayerSize(levels, layers > 1); Memory = memory(this);
    }

    internal long StorageSize(int levels) => _layout.LayerSize(levels, LayerCount > 1) * Math.Max(LayerCount, 1);

    /// <summary>Where an image is (nvnTextureGetViewOffset), and its size.</summary>
    public TextureSurface GetSurface(int layer = 0, int level = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(layer); ArgumentOutOfRangeException.ThrowIfNegative(level);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(layer, Math.Max(LayerCount, 1)); ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(level, Math.Max(LevelCount, 1));
        var s = _layout.Level(level); return s with { Offset = s.Offset + layer * LayerSize };
    }

    /// <summary>An image in the usual order, row after row without filling, still in the packed format (nvnTextureReadTexels).</summary>
    public byte[] ReadTexels(int layer = 0, int level = 0)
    {
        var s = GetSurface(layer, level); if (s.Offset + s.Size > Memory.Length) throw new ResourceLoadException($"Texture '{Name}': its memory ends before layer {layer}, level {level}");
        var texels = new byte[(long)s.RowSize * s.RowCount * s.Depth];
        TextureLayout.Copy(s, System.Runtime.InteropServices.MemoryMarshal.AsMemory(Memory).Span.Slice((int)s.Offset, (int)s.Size), texels, false);
        return texels;
    }

    public override string ToString() => $"{Name}: {Format} {Width}x{Height}{(Depth > 1 ? $"x{Depth}" : "")}{(LayerCount > 1 ? $", {LayerCount} layers" : "")}, {LevelCount} levels";
}
