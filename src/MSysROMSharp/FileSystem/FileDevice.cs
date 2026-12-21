using MSysROMSharp.Archive;

namespace MSysROMSharp.FileSystem;

/// <summary>A source of raw files, like a sead::FileDevice. Paths use '/' and have no leading slash.</summary>
public interface IFileDevice
{
    string Name { get; }
    bool Exists(string path);
    bool TryRead(string path, out ReadOnlyMemory<byte> data);
    IEnumerable<string> Enumerate(string directory, string searchPattern = "*", bool recursive = false);
}

/// <summary>
/// One or more romfs directories stacked on top of each other (first = highest priority), the way
/// an emulator's layered romfs (mods over base) presents them to the game.
/// </summary>
public sealed class RomfsDevice : IFileDevice
{
    private readonly List<string> _roots = new();

    public string Name => "romfs";
    public IReadOnlyList<string> Roots => _roots;

    public RomfsDevice(string baseRoot)
    {
        if (!Directory.Exists(baseRoot)) throw new DirectoryNotFoundException(baseRoot);
        _roots.Add(Path.GetFullPath(baseRoot));
    }

    /// <summary>Adds a layer above all existing ones (e.g. a mod's romfs folder).</summary>
    public void AddOverlay(string root)
    {
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        _roots.Insert(0, Path.GetFullPath(root));
    }

    public string? Resolve(string path)
    {
        string rel = path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
        foreach (var r in _roots)
        {
            string full = Path.Combine(r, rel);
            if (File.Exists(full)) return full;
        }
        return null;
    }

    public bool Exists(string path) => Resolve(path) != null;

    public bool TryRead(string path, out ReadOnlyMemory<byte> data)
    {
        var full = Resolve(path);
        if (full == null) { data = default; return false; }
        data = File.ReadAllBytes(full);
        return true;
    }

    public IEnumerable<string> Enumerate(string directory, string searchPattern = "*", bool recursive = false)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string rel = directory.Trim('/').Replace('/', Path.DirectorySeparatorChar);
        foreach (var r in _roots)
        {
            string dir = Path.Combine(r, rel);
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.EnumerateFiles(dir, searchPattern, recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly))
            {
                string p = Path.GetRelativePath(r, f).Replace(Path.DirectorySeparatorChar, '/');
                if (seen.Add(p)) yield return p;
            }
        }
    }
}

/// <summary>A SARC archive exposed as a file device (sead::ArchiveFileDevice).</summary>
public sealed class ArchiveDevice : IFileDevice
{
    public SarcArchive Archive { get; }
    public string Name { get; }

    public ArchiveDevice(SarcArchive archive, string name)
    {
        Archive = archive;
        Name = name;
    }

    public bool Exists(string path) => Archive.Contains(path);
    public bool TryRead(string path, out ReadOnlyMemory<byte> data) => Archive.TryGetFile(path, out data);

    public IEnumerable<string> Enumerate(string directory, string searchPattern = "*", bool recursive = false)
    {
        string prefix = directory.Trim('/');
        if (prefix.Length > 0) prefix += "/";
        foreach (var e in Archive.Entries)
        {
            if (e.Name == null || !e.Name.StartsWith(prefix, StringComparison.Ordinal)) continue;
            string rest = e.Name[prefix.Length..];
            if (!recursive && rest.Contains('/')) continue;
            if (searchPattern != "*" && !System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(searchPattern, rest.AsSpan(rest.LastIndexOf('/') + 1)))
                continue;
            yield return e.Name;
        }
    }
}
