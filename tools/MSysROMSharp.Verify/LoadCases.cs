using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;
using MSysROMSharp.Archive;
using MSysROMSharp.Compression;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Hashing;
using MSysROMSharp.Resource;

/// <summary>--load-cases: which file a request reads and the memory set aside for it, against what the exe did (tools/LoadCases).</summary>
static class LoadCases
{
    const int Bare = 0x123, Full = 0x456, Stored = 0x99;

    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);

    /// <summary>The exe's own device stand-in only knew names and sizes; here the headers have to give the same sizes.</summary>
    sealed class Files(string name) : IFileDevice
    {
        public readonly SortedDictionary<string, byte[]> All = new(StringComparer.Ordinal);
        public string Name => name;
        public bool Exists(string path) => All.ContainsKey(path);
        public bool TryRead(string path, out ReadOnlyMemory<byte> data) { bool ok = All.TryGetValue(path, out var d); data = d; return ok; }
        public IEnumerable<string> Enumerate(string directory, string searchPattern = "*", bool recursive = false) => All.Keys;
    }

    static byte[] Compressed(CompressionCodec codec)
    {
        var b = new byte[Stored];
        switch (codec)
        {
            case CompressionCodec.Zstd: BinaryPrimitives.WriteUInt32LittleEndian(b, 0xFD2FB528); b[4] = 0xA0; BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(5), Full); break;
            case CompressionCodec.Szs: "Yaz0"u8.CopyTo(b); BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(4), Full); break;
            case CompressionCodec.MeshCodec: "MCPK"u8.CopyTo(b); BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), Full << 5); break;
        }
        return b;
    }

    public static SarcArchive Sarc(IReadOnlyDictionary<string, byte[]> files)
    {
        var entries = files.Select(f => (Name: Encoding.UTF8.GetBytes(f.Key), Data: f.Value)).Select(f => (Hash: SarcArchive.Hash(f.Name, 0x65), f.Name, f.Data)).OrderBy(f => f.Hash).ToList();
        var nodes = new MemoryStream(); var names = new MemoryStream(); var data = new MemoryStream();
        void U32(Stream s, uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, v); s.Write(b); }
        void Pad(Stream s, int n) { while (s.Length % n != 0) s.WriteByte(0); }
        foreach (var (hash, name, bytes) in entries)
        {
            Pad(data, 16); Pad(names, 4);
            U32(nodes, hash); U32(nodes, 0x01000000 | (uint)(names.Length / 4)); U32(nodes, (uint)data.Length); data.Write(bytes); U32(nodes, (uint)data.Length);
            names.Write(name); names.WriteByte(0);
        }
        Pad(names, 16);
        int start = (0x14 + 0xC + (int)nodes.Length + 8 + (int)names.Length + 15) & ~15;
        var o = new MemoryStream();
        o.Write("SARC"u8); U32(o, 0xFEFF0014); U32(o, (uint)(start + data.Length)); U32(o, (uint)start); U32(o, 0x100);
        o.Write("SFAT"u8); U32(o, 0xC | (uint)entries.Count << 16); U32(o, 0x65); nodes.WriteTo(o);
        o.Write("SFNT"u8); U32(o, 8); names.WriteTo(o); Pad(o, 16); data.WriteTo(o);
        return new SarcArchive(o.ToArray());
    }

    public static int Run(string[] a)
    {
        int n = 0, bad = 0;
        foreach (var line in File.ReadLines(a.Length > 1 ? a[1] : Here("LoadCases-1.2.1.txt")).Where(l => l[0] != '#'))
        {
            var f = line.Split('\t'); string path = f[0], there = f[4]; n++;
            var romfs = new Files("romfs"); var pack = new Files("archive");
            var sys = new ResourceSystem(romfs);
            var codec = sys.Types.GetCodec(path);
            if (there[0] == '1') pack.All[path + codec.FileExtension()] = Compressed(codec);
            if (there[1] == '1') pack.All[path] = new byte[Bare];
            if (there[2] == '1') romfs.All[path + codec.FileExtension()] = Compressed(codec);
            if (there[3] == '1') romfs.All[path] = new byte[Bare];
            if (f[3] != "0")
            {
                var t = new byte[8]; BinaryPrimitives.WriteUInt32LittleEndian(t, Crc32.Compute(Encoding.UTF8.GetBytes(path))); BinaryPrimitives.WriteInt32LittleEndian(t.AsSpan(4), int.Parse(f[3]));
                sys.SizeTables.Add(new ResourceSizeTable(t));
            }
            var used = f[1] == "1" ? codec : CompressionCodec.None;
            var missing = sys.Resolve(path, new LoadOptions { UseCompression = f[1] == "1" }, f[2] == "1" ? Sarc(pack.All) : null, "archive", ResourceFactoryTable.AresDefault, 8, ref used, out var device, out var size);
            string file = path + used.FileExtension();
            string got = missing != null || !device.Exists(file) ? "-" : $"{device.Name} {file} {size.Reserved}";
            if (got != f[5] && bad++ < 20) Console.WriteLine($"  FAIL {line}: here {got}");
        }
        Console.WriteLine($"== load cases: {n - bad}/{n} as in the exe");
        return bad == 0 ? 0 : 1;
    }
}
