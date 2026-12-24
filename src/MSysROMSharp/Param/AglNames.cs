using MSysROMSharp.Hashing;

namespace MSysROMSharp.Param;

/// <summary>
/// The names behind the hashes in an <see cref="AglParameterArchive"/>. The files have only the CRC32 of a name. The names here are all from the exe: from its text,
/// or from the code that works out the hash of a name letter by letter. A hash without a name here belongs to a parameter that the game doesn't look for.
/// </summary>
public static class AglNames
{
    private static readonly Lazy<Dictionary<uint, string>> _names = new(() =>
    {
        using var r = new StreamReader(typeof(AglNames).Assembly.GetManifestResourceStream("MSysROMSharp.AglNames-1.2.1.txt")!); var names = new Dictionary<uint, string>();
        while (r.ReadLine() is { } name) names[Crc32.Compute(name)] = name; return names;
    });

    /// <summary>The name of a hash, null if it is not known.</summary>
    public static string? Find(uint hash) => _names.Value.GetValueOrDefault(hash);
}
