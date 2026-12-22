using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using MSysROMSharp.Compression.MeshCodec;
using MSysROMSharp.IO;

namespace MSysROMSharp.Compression;

/// <summary>
/// The dictionary set of <c>sead::ParallelZstdDecompressor</c>, in the exe's own data structures: the decompressor
/// object with its tree of dictionaries, and one ZSTD_DDict per dictionary. The code that fills and reads them is
/// translated from the exe (see <see cref="McMachine"/>).
///
/// <c>addZsDic</c> (0x7101126c84) keys each dictionary by the id stored at +4 when the buffer
/// starts with the zstd dictionary magic 0xEC30A437 (id 0 otherwise) and replaces any existing
/// entry with the same id. The tree holds 32 ids; further ones are ignored.
/// <c>ares::System::loadZsDicFromArchive</c> (0x71011269c4) loads
/// every file of the "ZsDic" archive (Pack/ZsDic.pack.zs in TotK) without decompression and
/// registers each one.
///
/// At load time <c>tryDecompFromDevice</c> (0x7100a6863c) reads the frame header and picks
/// the dictionary by the frame's dictionary id. Id 0 means no dictionary. File extensions play
/// no part in the choice.
/// </summary>
public sealed unsafe class ZstdDictionaryTable
{
    public const uint DictionaryMagic = 0xEC30A437;
    private const int StackSize = 0x10000;

    private readonly byte* _self;                       // the decompressor object; decoding works on a copy
    private readonly List<nint> _memory = [];           // freed with this object: a decode may still use a replaced dictionary
    private readonly Dictionary<uint, string> _names = [];
    private readonly ReaderWriterLockSlim _lock = new();

    public ZstdDictionaryTable()
    {
        _self = Alloc(McMachine.DecompressorSize);
        McMachine.InitDecompressor(_self);
    }

    ~ZstdDictionaryTable()
    {
        foreach (nint p in _memory) NativeMemory.AlignedFree((void*)p);
    }

    public IReadOnlyCollection<uint> Ids
    {
        get { _lock.EnterReadLock(); try { return _names.Keys.ToArray(); } finally { _lock.ExitReadLock(); } }
    }

    /// <summary>Dictionary id exactly as addZsDic computes it.</summary>
    public static uint GetDictionaryId(ReadOnlySpan<byte> dict) =>
        dict.Length >= 8 && Endian.U32LE(dict, 0) == DictionaryMagic ? Endian.U32LE(dict, 4) : 0u;

    /// <summary>
    /// Registers a dictionary file. A file with the dictionary magic but corrupt tables gives sead::ZstdResource no
    /// ZSTD_DDict; the engine then registers "nothing" under id 0, which no frame can ask for, and so does this.
    /// </summary>
    public uint Add(byte[] dictionary, string name = "")
    {
        _lock.EnterWriteLock();
        try
        {
            byte* data = Alloc(dictionary.Length + 0x20);
            dictionary.CopyTo(new Span<byte>(data, dictionary.Length));
            byte* ddict = Alloc(McMachine.DictionaryObjectSize);
            using var work = Workspace.Rent();
            bool ok = McMachine.CreateDictionary(ddict, data, (uint)dictionary.Length, work.StackTop);
            uint id = ok ? GetDictionaryId(dictionary) : 0;
            McMachine.AddDictionary(_self, ok ? ddict : null, work.StackTop);
            if (McMachine.FindDictionary(_self, id, out byte* now) && now == (ok ? ddict : null)) _names[id] = name;
            return id;
        }
        finally { _lock.ExitWriteLock(); }
    }

    public bool Contains(uint id) { _lock.EnterReadLock(); try { return _names.ContainsKey(id); } finally { _lock.ExitReadLock(); } }

    public string? GetName(uint id) { _lock.EnterReadLock(); try { return _names.GetValueOrDefault(id); } finally { _lock.ExitReadLock(); } }

    /// <summary>tryDecompFromDevice from its first read on. Returns the first frame's content size in bytes.</summary>
    internal byte[] Decompress(ReadOnlySpan<byte> src, uint maxSize, uint alignment, out McMachine.FrameHeader header, out int bufferSize)
    {
        ulong* registers = stackalloc ulong[McMachine.RegisterCount];
        byte* self = stackalloc byte[McMachine.DecompressorSize];
        using var work = Workspace.Rent();
        fixed (byte* file = src)
        {
            _lock.EnterReadLock();
            McMachine.ZsJob job;
            try
            {
                Buffer.MemoryCopy(_self, self, McMachine.DecompressorSize, McMachine.DecompressorSize);
                job = new McMachine.ZsJob(registers, self, file, src.Length, work.Work, work.StackTop);
                if (job.Open(maxSize, alignment) != McMachine.ZsResult.Ok) throw Refusal(src, maxSize);
            }
            finally { _lock.ExitReadLock(); }
            if (job.BufferSize > (uint)Array.MaxLength || job.Size > job.BufferSize)
                throw new ResourceLoadException($"zstd content size 0x{job.Size:X} is too large");
            header = job.Header;
            bufferSize = (int)job.BufferSize;
            // the engine's buffer, padding included: the one-shot decoder is given all of it. Never null, like the engine's.
            var buffer = new byte[Math.Max(bufferSize, 1)];
            fixed (byte* output = buffer)
                if (job.Decode(output) != McMachine.ZsResult.Ok)
                    throw new ResourceLoadException(job.Error == 0 ? "zstd data ends early" : $"zstd data is corrupt (engine result {job.Error})");
            GC.KeepAlive(this);
            return job.Size == (uint)buffer.Length ? buffer : buffer.AsSpan(0, (int)job.Size).ToArray();
        }
    }

    private static ResourceLoadException Refusal(ReadOnlySpan<byte> src, uint maxSize)
    {
        ulong size;
        fixed (byte* p = src) size = McMachine.GetContentSize(p, Math.Min((ulong)src.Length, McMachine.ZsChunkSize));
        return new ResourceLoadException(size switch
        {
            ulong.MaxValue => "zstd frame has no content size; the engine refuses such files",
            ulong.MaxValue - 1 => "not a zstd frame",
            _ => $"decompressed size 0x{size:X} exceeds load buffer limit 0x{maxSize:X}",
        });
    }

    private byte* Alloc(int size)
    {
        byte* p = (byte*)NativeMemory.AlignedAlloc((nuint)size, 0x20);
        NativeMemory.Clear(p, (nuint)size);
        _memory.Add((nint)p);
        return p;
    }

    /// <summary>
    /// A decompressor's work buffer and some stack. Like the engine's they are reused as they are: the result does not depend on what
    /// an earlier file left there (tested with garbage).
    /// </summary>
    internal readonly struct Workspace : IDisposable
    {
        private static readonly ConcurrentBag<nint> Free = [];
        public readonly byte* Work;
        public byte* StackTop => Work + McMachine.ZsWorkSize + StackSize;

        private Workspace(byte* p) => Work = p;

        public static Workspace Rent()
        {
            if (Free.TryTake(out nint p)) return new((byte*)p);
            byte* q = (byte*)NativeMemory.AlignedAlloc(McMachine.ZsWorkSize + StackSize, 0x1000);
            NativeMemory.Clear(q, McMachine.ZsWorkSize + StackSize);
            return new(q);
        }

        public void Dispose() => Free.Add((nint)Work);
    }
}
