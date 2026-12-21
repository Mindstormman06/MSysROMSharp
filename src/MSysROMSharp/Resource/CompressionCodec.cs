namespace MSysROMSharp.Resource;

/// <summary>
/// ares compression codec ids, as stored at ResourceTypeMgr entry +0x20 and consumed by
/// <c>ares::AppendCompressionExtension</c> (1.2.1: table at 0x71045c7e48 = {".szs", ".zs", ".mc"},
/// indexed by codec - 1).
/// </summary>
public enum CompressionCodec
{
    /// <summary>Loaded as-is.</summary>
    None = 0,
    /// <summary>Yaz0 (".szs"). Engine default list is a single placeholder entry ("dummy").</summary>
    Szs = 1,
    /// <summary>Zstandard (".zs"), dictionary chosen by the frame's dictionary id.</summary>
    Zstd = 2,
    /// <summary>nn::mc MeshCodec (".mc"), used for "bfres" only.</summary>
    MeshCodec = 3,
}

public static class CompressionCodecExtensions
{
    /// <summary>The extension ares appends for this codec (empty for <see cref="CompressionCodec.None"/>).</summary>
    public static string FileExtension(this CompressionCodec codec) => codec switch
    {
        CompressionCodec.Szs => ".szs",
        CompressionCodec.Zstd => ".zs",
        CompressionCodec.MeshCodec => ".mc",
        _ => "",
    };
}
