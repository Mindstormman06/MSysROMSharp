using MSysROMSharp.IO;
using ZstdSharp;

namespace MSysROMSharp.Compression;

/// <summary>
/// The dictionary set of <c>sead::ParallelZstdDecompressor</c>.
///
/// <c>addZsDic</c> (0x7101126c84) keys each dictionary by the id stored at +4 when the buffer
/// starts with the zstd dictionary magic 0xEC30A437 (id 0 otherwise) and replaces any existing
/// entry with the same id. <c>ares::System::loadZsDicFromArchive</c> (0x71011269c4) loads
/// every file of the "ZsDic" archive (Pack/ZsDic.pack.zs in TotK) without decompression and
/// registers each one.
///
/// At load time <c>tryDecompFromDevice</c> (0x7100a6863c) reads the frame header and picks
/// the dictionary by the frame's dictionary id. Id 0 means no dictionary. File extensions play
/// no part in the choice.
/// </summary>
public sealed class ZstdDictionaryTable
{
    public const uint DictionaryMagic = 0xEC30A437;

    private readonly Dictionary<uint, Entry> _byId = new();
    private readonly object _lock = new();

    private sealed class Entry
    {
        public required byte[] Data;
        public required string Name;
        public readonly object Sync = new();
        public Decompressor? Decompressor;
    }

    public IReadOnlyCollection<uint> Ids { get { lock (_lock) return _byId.Keys.ToArray(); } }

    /// <summary>Dictionary id exactly as addZsDic computes it.</summary>
    public static uint GetDictionaryId(ReadOnlySpan<byte> dict) =>
        dict.Length >= 8 && Endian.U32LE(dict, 0) == DictionaryMagic ? Endian.U32LE(dict, 4) : 0u;

    public uint Add(byte[] dictionary, string name = "")
    {
        uint id = GetDictionaryId(dictionary);
        lock (_lock)
            _byId[id] = new Entry { Data = dictionary, Name = name };
        return id;
    }

    public bool Contains(uint id) { lock (_lock) return _byId.ContainsKey(id); }

    public string? GetName(uint id) { lock (_lock) return _byId.TryGetValue(id, out var e) ? e.Name : null; }

    internal void Decompress(uint id, ReadOnlySpan<byte> src, Span<byte> dst, out int written)
    {
        Entry e;
        lock (_lock)
        {
            if (!_byId.TryGetValue(id, out e!))
                throw new ResourceLoadException($"zstd frame wants dictionary id 0x{id:X8}, which is not registered");
        }
        lock (e.Sync)
        {
            if (e.Decompressor == null)
            {
                var d = new Decompressor();
                d.LoadDictionary(e.Data);
                e.Decompressor = d;
            }
            written = e.Decompressor.Unwrap(src, dst);
        }
    }
}
