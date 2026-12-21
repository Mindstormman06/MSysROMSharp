using MSysROMSharp.Resource;

namespace MSysROMSharp.FileSystem;

/// <summary>The result of one engine-style load.</summary>
public sealed class LoadedResource
{
    /// <summary>Resource path as requested (no compression extension), e.g. "Pack/Actor/Foo.pack".</summary>
    public required string ResourcePath { get; init; }
    /// <summary>The file name actually read from the device (resource path + codec extension).</summary>
    public required string FilePath { get; init; }
    /// <summary>Device it came from ("romfs", an archive name, or a resident archive name).</summary>
    public required string DeviceName { get; init; }
    /// <summary>True when the load was served from the resident cache (ResidentCommon members).</summary>
    public bool FromResidentCache { get; init; }
    /// <summary>Extension as <c>ares::GetExtension</c> returns it.</summary>
    public required string Extension { get; init; }
    /// <summary>Codec used for the load (None when the request had compression off).</summary>
    public required CompressionCodec Codec { get; init; }
    /// <summary>True if the bytes were decoded.</summary>
    public required bool WasDecompressed { get; init; }
    /// <summary>Decoded bytes.</summary>
    public required ReadOnlyMemory<byte> Data { get; init; }
    /// <summary>Size of the bytes on the device.</summary>
    public required int StoredSize { get; init; }
    /// <summary>zstd dictionary id used (0 = none / not zstd).</summary>
    public uint ZstdDictionaryId { get; init; }
    /// <summary>For MeshCodec loads: the still-encoded FMSH vertex/index block.</summary>
    public ReadOnlyMemory<byte> MeshCodecBlock { get; init; }

    /// <summary>Factory the load resolves to (ares::ResourceFactoryMgr::findResourceFactoryByPath, or the explicit one).</summary>
    public required ResourceFactoryInfo Factory { get; init; }
    /// <summary>Request alignment (load arg +0x28): explicit, else the factory's +0x7c, else 8.</summary>
    public required int Alignment { get; init; }
    /// <summary>prepareSize alignment term (<see cref="ResourceSizeTable.AlignTerm"/>).</summary>
    public required int AlignTerm { get; init; }
    /// <summary>RSTB value for the lookup key (0 = no entry).</summary>
    public required int ResourceSizeTableSize { get; init; }
    /// <summary>
    /// The heap size <c>ares::System::prepareSize</c> computes for this load: <c>alignTerm + rstb + 8</c>
    /// on an RSTB hit (0 if a "byml"/"sarc" path fails the device size check), otherwise
    /// <c>ares::CalculateFallbackSize</c>.
    /// </summary>
    public required int ReservedSize { get; init; }
    /// <summary>True if <see cref="ReservedSize"/> came from the RSTB, false if from CalculateFallbackSize.</summary>
    public required bool ReservedSizeFromTable { get; init; }

    public ReadOnlySpan<byte> Span => Data.Span;

    public override string ToString() =>
        $"{ResourcePath} ({DeviceName}:{FilePath}, {Codec}, {StoredSize} -> {Data.Length} bytes, rstb {ResourceSizeTableSize}, reserve 0x{ReservedSize:X})";
}
