using System.Buffers.Binary;
using System.Text;

namespace MSysROMSharp.Textures;

/// <summary>
/// A .bntx file (nn::gfx::ResTextureFile): one or more textures whose memory is in the file as the chip reads it. The game loads a single one by its name with
/// shaft::texture::TextureResourceMgr::loadBntxTexture (0x71008b2e30), which takes the first of the file; those of menus come many to a file, by name.
/// </summary>
public sealed class TextureArchive
{
    public IReadOnlyList<Texture> Textures { get; }
    private readonly Dictionary<string, Texture> _byName = new();

    public TextureArchive(ReadOnlyMemory<byte> file)
    {
        try
        {
            if (!file.Span.StartsWith("BNTX\0\0\0\0"u8)) throw new ResourceLoadException("Not a .bntx file");
            int count = Int(file, 0x24), list = At(file, 0x28); if (count < 0 || 8L * count > file.Length) throw new ResourceLoadException("Broken .bntx file: more textures than fit");
            var textures = new Texture[count];
            for (int i = 0; i < count; i++) { textures[i] = Read(file, At(file, list + 8 * i)); _byName.TryAdd(textures[i].Name, textures[i]); }
            Textures = textures;
        }
        catch (ArgumentOutOfRangeException e) { throw new ResourceLoadException("Broken .bntx file: a part goes outside of it", e); }
    }

    /// <summary>The texture with a name, or null.</summary>
    public Texture? Find(string name) => _byName.GetValueOrDefault(name);

    private static int Int(ReadOnlyMemory<byte> f, int o) => BinaryPrimitives.ReadInt32LittleEndian(f.Span[o..]);
    private static int U16(ReadOnlyMemory<byte> f, int o) => BinaryPrimitives.ReadUInt16LittleEndian(f.Span[o..]);
    /// <summary>What a pointer points to.</summary>
    private static int At(ReadOnlyMemory<byte> f, int o) => BinaryPrimitives.ReadUInt64LittleEndian(f.Span[o..]) is var p && p < (ulong)f.Length ? (int)p : throw new ResourceLoadException("Broken .bntx file: a pointer goes outside of it");

    /// <summary>nn::gfx::ResTexture, with what nn::gfx::detail::TextureImpl::Initialize (0x7100867bdc, 0x7100030890) and TextureViewImpl::Initialize (0x7100867cac) make of it.</summary>
    private static Texture Read(ReadOnlyMemory<byte> f, int o)
    {
        int text = At(f, o + 0x60), size = Int(f, o + 0x50); string name = Encoding.UTF8.GetString(f.Span.Slice(text + 2, U16(f, text)));
        if (U16(f, o + 0x12) == 1 || U16(f, o + 0x18) > 1) throw new ResourceLoadException($"Texture '{name}' is not in the chip's order or has several samples, which no file of the game does");
        int? packed = (f.Span[o + 0x10] & 1) != 0 ? U16(f, o + 0x34) : null; if (packed > 0xff) throw new ResourceLoadException($"Texture '{name}' has an unknown layout");
        var channels = new TextureChannel[4]; for (int i = 0; i < 4; i++) channels[i] = f.Span[o + 0x58 + i] is <= 5 and var c ? (TextureChannel)c : throw new ResourceLoadException($"Texture '{name}' has an unknown channel");
        var memory = f.Slice(At(f, At(f, o + 0x70)), size);
        return new Texture(name, (TextureFormat)Int(f, o + 0x1c), f.Span[o + 0x11], f.Span[o + 0x5c], Int(f, o + 0x24), Int(f, o + 0x28), Int(f, o + 0x2c), Int(f, o + 0x30), U16(f, o + 0x16), (uint)Int(f, o + 0x20), channels, packed, Int(f, o + 0x54), _ => memory);
    }
}
