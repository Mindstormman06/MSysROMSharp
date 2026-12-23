using System.Buffers.Binary;
using MSysROMSharp.Compression.MeshCodec;

namespace MSysROMSharp.Textures;

/// <summary>The game does not take a .txtg file. For a texture asked for by name it then looks for another (<see cref="FileSystem.ResourceSystem.LoadTexture"/>).</summary>
public sealed class UnusableTextureException(string message) : ResourceLoadException(message);

/// <summary>
/// The textures of TexToGo (.txtg), as game::gfx::TexToGoMgr::loadTexture (0x7100865d84) loads them with the library txtg: the header becomes a texture of the
/// driver, then every image is unpacked right into its memory.
/// </summary>
public static class TextureFile
{
    private const int HeaderSize = 0x50, AlignmentOfMemory = 0x1000;

    /// <summary>Reads a texture. The file does not say its name.</summary>
    /// <exception cref="UnusableTextureException">The game does not take the file; it then looks for another (<see cref="FileSystem.ResourceSystem.LoadTexture"/>).</exception>
    public static Texture Read(string name, ReadOnlyMemory<byte> file)
    {
        var d = file.Span; UnusableTextureException Bad(string why, int error) => new($"Texture '{name}': {why} (txtg error {error})");
        ushort U16(int o) => BinaryPrimitives.ReadUInt16LittleEndian(file.Span[o..]);
        // txtg::Extractor::initializeResource, 0x71026812d4
        if (d.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian(d[4..]) != 0x304b5036) throw Bad("not a .txtg file", -6);
        if (U16(2) is not (0x10 or 0x11)) throw Bad($"version {U16(2):x} is unknown", -14);
        if (d.Length < HeaderSize || U16(0) != HeaderSize) throw Bad("the header is broken", -7);
        int width = U16(8), height = U16(0xa), layers = U16(0xc), levels = d[0xe], images = layers * levels, at = HeaderSize + 4 * images;
        if (at > d.Length) throw Bad("the file ends early", -7);
        var parts = new (int Layer, int Level, int First, int Count)[images]; int count = 0;
        for (int i = 0; i < images; i++) { int o = HeaderSize + 4 * i; parts[i] = (U16(o), d[o + 2], count, d[o + 3]); count += d[o + 3]; }
        long data = at + 8L * count; if (data > d.Length) throw Bad("the file ends early", -7);
        var packed = new (int Offset, int Size, byte Type)[count];
        for (int i = 0; i < count; i++)
        {
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(d[(at + 8 * i)..]); if (size > d.Length - data) throw Bad("the file ends early", -7);
            packed[i] = ((int)data, (int)size, d[at + 8 * i + 4]); data += size;
        }

        var format = GetFormat(d[0x3d], d[0x44], d[0x4d]) ?? throw Bad($"format {d[0x3d]:x} is unknown", d[0x3d] == 1 ? -7 : -5);
        var channels = new TextureChannel[4];
        for (int i = 0; i < 4; i++) channels[i] = (d[0x14 + i] & 7) switch { 0 => TextureChannel.Red, 1 => TextureChannel.Green, 2 => TextureChannel.Blue, 3 => TextureChannel.Alpha, 5 => TextureChannel.One, _ => TextureChannel.Zero };       // 0x710381d8d8
        bool linear = d[0x4e] == 0, known = d[0x47] == 0, complete = known;
        // agl::TextureData::initialize_ (0x71008df88c) asks the driver for the size, with no more levels than there can be
        int most = 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)Math.Max(width, height));
        return new Texture(name, format, 2, layers > 1 ? 5 : 1, width, height, 1, layers, levels, 0x21, channels, null, AlignmentOfMemory, t =>
        {
            var memory = GC.AllocateUninitializedArray<byte>(checked((int)t.StorageSize(Math.Clamp(levels, 1, Math.Max(most, 1))))); Array.Clear(memory);
            if (known) complete = Unpack(t, file.Span, parts, packed, linear, memory);
            return memory;
        }) { IsComplete = complete };
    }

    /// <summary>txtg::Extractor::loadResource, 0x7102681660. It stops at the first part that is broken; the caller does not look at the error.</summary>
    private static bool Unpack(Texture t, ReadOnlySpan<byte> file, (int Layer, int Level, int First, int Count)[] parts, (int Offset, int Size, byte Type)[] packed, bool linear, Span<byte> memory)
    {
        if (t.LevelCount > 16) throw new ResourceLoadException($"Texture '{t.Name}' has more levels than the game has room for");
        using var work = new McMachine.TxtgMemory();
        for (int level = 0; level < t.LevelCount; level++)
            for (int layer = 0; layer < t.LayerCount; layer++)
            {
                var p = parts[level * t.LayerCount + layer]; if (p.Layer != layer || p.Level != level) return false;
                if (p.Count == 0) continue;
                var s = t.GetSurface(layer, level);
                for (int i = p.First; i < p.First + p.Count; i++)
                {
                    var frame = file.Slice(packed[i].Offset, packed[i].Size);
                    if (packed[i].Type != 6 || McMachine.GetImageSize(frame) is not { } size) return false;
                    if (linear)
                    {
                        // 0x71026828e0. No file of the game is like this.
                        if (size > (ulong)frame.Length / 3 * MostOfBlock) return false;       // no frame gets that large, so it is broken
                        var image = new byte[size]; if (!McMachine.DecodeImage(frame, image, work)) return false;
                        if (image.Length < (long)s.RowSize * s.RowCount || s.Offset + s.Size > memory.Length) throw Past(t, layer, level);
                        TextureLayout.Copy(s, memory.Slice((int)s.Offset, (int)s.Size), image, true);
                    }
                    else
                    {
                        if (s.Offset > memory.Length) throw Past(t, layer, level);
                        var room = memory[(int)s.Offset..];
                        if (size <= (ulong)room.Length) { if (!McMachine.DecodeImage(frame, room[..(int)size], work)) return false; }
                        else if (Overflows(frame, room, size, work)) throw Past(t, layer, level);
                        else return false;
                    }
                }
            }
        return true;
    }

    /// <summary>What a block of a zstd frame can unpack to.</summary>
    private const int MostOfBlock = 0x20000;

    /// <summary>
    /// For a frame that says it is larger than its place: unpacks it, and tells if anything goes past the place. If not, it is broken before that, and what there
    /// is of it stays in the place, as in the game. Done with two fillings behind the place, so that no byte written there can look like the filling.
    /// </summary>
    private static bool Overflows(ReadOnlySpan<byte> frame, Span<byte> room, ulong size, McMachine.TxtgMemory work)
    {
        var test = new byte[(int)Math.Min(size, (ulong)room.Length + 8 * MostOfBlock)];
        foreach (byte fill in (ReadOnlySpan<byte>)[0x5a, 0xa5])
        {
            room.CopyTo(test); test.AsSpan(room.Length).Fill(fill);
            if (McMachine.DecodeImage(frame, test, work) || test.AsSpan(room.Length).ContainsAnyExcept(fill)) return true;
        }
        test.AsSpan(0, room.Length).CopyTo(room); return false;
    }

    private static ResourceLoadException Past(Texture t, int layer, int level) => new($"Texture '{t.Name}': layer {layer}, level {level} does not fit its place (the exe reads or writes past the memory)");

    /// <summary>txtg::Loader::getTextureInfo (0x71026824c0) and game::gfx::TexToGoMgr::convertToNVNformat (0x7100866f30), which makes one of the two kinds of BC1.</summary>
    private static TextureFormat? GetFormat(int id, int block, int flags)
    {
        bool srgb = (flags & 2) != 0, signed = (flags & 8) != 0;
        return id switch
        {
            1 => ((block >> 4) + 1, (block & 15) + 1) switch
            {
                (4, 4) => srgb ? TextureFormat.ASTC_4x4_SRGB : TextureFormat.ASTC_4x4_uNorm,
                (5, 4) => srgb ? TextureFormat.ASTC_5x4_SRGB : TextureFormat.ASTC_5x4_uNorm,
                (5, 5) => srgb ? TextureFormat.ASTC_5x5_SRGB : TextureFormat.ASTC_5x5_uNorm,
                (6, 5) => srgb ? TextureFormat.ASTC_6x5_SRGB : TextureFormat.ASTC_6x5_uNorm,
                (6, 6) => srgb ? TextureFormat.ASTC_6x6_SRGB : TextureFormat.ASTC_6x6_uNorm,
                (8, 5) => srgb ? TextureFormat.ASTC_8x5_SRGB : TextureFormat.ASTC_8x5_uNorm,
                (8, 6) => srgb ? TextureFormat.ASTC_8x6_SRGB : TextureFormat.ASTC_8x6_uNorm,
                (8, 8) => srgb ? TextureFormat.ASTC_8x8_SRGB : TextureFormat.ASTC_8x8_uNorm,
                (10, 5) => srgb ? TextureFormat.ASTC_10x5_SRGB : TextureFormat.ASTC_10x5_uNorm,
                (10, 6) => srgb ? TextureFormat.ASTC_10x6_SRGB : TextureFormat.ASTC_10x6_uNorm,
                (10, 8) => srgb ? TextureFormat.ASTC_10x8_SRGB : TextureFormat.ASTC_10x8_uNorm,
                (10, 10) => srgb ? TextureFormat.ASTC_10x10_SRGB : TextureFormat.ASTC_10x10_uNorm,
                (12, 10) => srgb ? TextureFormat.ASTC_12x10_SRGB : TextureFormat.ASTC_12x10_uNorm,
                (12, 12) => srgb ? TextureFormat.ASTC_12x12_SRGB : TextureFormat.ASTC_12x12_uNorm,
                _ => null,
            },
            2 or 3 => srgb ? TextureFormat.BC1_SRGB : TextureFormat.BC1_uNorm,
            5 => srgb ? TextureFormat.BC3_SRGB : TextureFormat.BC3_uNorm,
            6 => signed ? TextureFormat.BC4_sNorm : TextureFormat.BC4_uNorm,
            7 => signed ? TextureFormat.BC5_sNorm : TextureFormat.BC5_uNorm,
            9 => srgb ? TextureFormat.BC7_SRGB : TextureFormat.BC7_uNorm,
            10 => srgb ? TextureFormat.R8_G8_B8_A8_SRGB : TextureFormat.R8_G8_B8_A8_uNorm,
            11 => signed ? TextureFormat.R8_G8_sNorm : TextureFormat.R8_G8_uNorm,
            12 => signed ? TextureFormat.R8_sNorm : TextureFormat.R8_uNorm,
            _ => null,
        };
    }
}
