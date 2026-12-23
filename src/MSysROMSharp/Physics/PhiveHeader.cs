using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace MSysROMSharp.Physics;

/// <summary>What the files of the physics library (phive) have around the Havok data: a header of offsets and sizes.</summary>
internal readonly struct PhiveHeader(ReadOnlyMemory<byte> file)
{
    public ReadOnlyMemory<byte> File => file;

    /// <summary>"Phive", a version of 1 with two bytes, as the cloth and the nav mesh resources want it. The other resources do not look.</summary>
    public bool IsVersion1 => file.Span.StartsWith("Phive\0\x01\0"u8);
    public bool IsLittleEndian => file.Length >= 10 && file.Span[8] == 0xff && file.Span[9] == 0xfe;

    public uint U32(int at) => (uint)at <= (uint)(file.Length - 4) ? BinaryPrimitives.ReadUInt32LittleEndian(file.Span[at..]) : throw Short();
    public ReadOnlyMemory<byte> Bytes(uint at, long size) => size >= 0 && at + size <= file.Length ? file.Slice((int)at, (int)size) : throw Short();

    /// <summary>A Havok file inside. The size may go past the end of the file, as Havok only looks at its own.</summary>
    public ReadOnlyMemory<byte> Havok(uint at, uint size) => at <= file.Length ? file.Slice((int)at, (int)Math.Min(size, (uint)(file.Length - at))) : throw Short();

    /// <summary>Entries one after the other. The structures are as they are in the file.</summary>
    public T[] Table<T>(uint at, int count) where T : unmanaged => count <= 0 ? [] : MemoryMarshal.Cast<byte, T>(Bytes(at, (long)count * Marshal.SizeOf<T>()).Span).ToArray();

    private static ResourceLoadException Short() => new("A physics file ends early");
}
