using MSysROMSharp.Archive;
using MSysROMSharp.Models;
using MSysROMSharp.Param;
using MSysROMSharp.Textures;

namespace MSysROMSharp.Scenes;

/// <summary>What a kind of file of a <see cref="SceneEnvironmentFile"/> is.</summary>
public enum SceneFileType
{
    /// <summary>A kind that the scene adds itself: <see cref="SkyTextures"/>.</summary>
    User = 0,
    /// <summary>An <see cref="AglParameterArchive"/>.</summary>
    Parameters = 1,
    /// <summary>A texture in a model file.</summary>
    Texture = 2,
    /// <summary>An occlusion effect (.bofx), a model file.</summary>
    OcclusionEffect = 4,
}

/// <summary>A kind of file that the light of a scene is made of (the table at 0x71045c27e8).</summary>
/// <param name="Id">Its number. The files of a set are put to use in the order of these.</param>
/// <param name="Type">What is in the file.</param>
/// <param name="SourceExtension">The extension of the file that the developers worked with.</param>
/// <param name="Extension">The extension of the file.</param>
/// <param name="Signature">Tells apart kinds with the same extension. A reference has the same text.</param>
/// <param name="Alignment">Of the file in memory. Below zero: from the end of the memory on.</param>
/// <param name="Category">The name of its group.</param>
public sealed record SceneFileKind(int Id, SceneFileType Type, string SourceExtension, string Extension, string Signature, int Alignment, string Category);

/// <summary>A file of a <see cref="SceneEnvironmentFile"/>, or one thing in a file that has several.</summary>
/// <param name="FileName">The name of the file in the archive.</param>
/// <param name="ObjectName">The name of the texture or of the cube map. Empty for files with only one thing.</param>
/// <param name="Index">Which one in the file it is.</param>
/// <param name="Data">The file.</param>
public sealed record SceneFileEntry(string FileName, string ObjectName, int Index, ReadOnlyMemory<byte> Data)
{
    /// <summary>The file as parameters, for the kinds with <see cref="SceneFileType.Parameters"/>.</summary>
    public AglParameterArchive ReadParameters() => new(Data);
    /// <summary>The file as a model file, for <see cref="SceneFileType.OcclusionEffect"/> and <see cref="SceneFileType.Texture"/>.</summary>
    public ModelFile ReadModelFile() => new(Data);
    /// <summary>The file as sky textures, for the kind with the extension "skybin".</summary>
    public SkyTextures ReadSkyTextures() => new(Data);
}

/// <summary>What a set asks for.</summary>
/// <param name="FileName">The name of a file.</param>
/// <param name="ObjectName">The name of a texture or cube map in it, or empty.</param>
/// <param name="Signature">Which kind it is for, if there are several with the same extension.</param>
public sealed record SceneFileReference(string FileName, string ObjectName, string Signature);

/// <summary>A set of files that make up the light, the fog, the sky and the picture effects of a scene.</summary>
/// <param name="Name">Its name: "Master_Field" is that of the open world, "UI" that of the menus.</param>
/// <param name="References">What it asks for, as in the file.</param>
/// <param name="Files">What it gets: by <see cref="SceneFileKind.Id"/> the file for it. The game puts them to use in this order (0x7101159a68).</param>
public sealed record SceneEnvironmentSet(string Name, IReadOnlyList<SceneFileReference> References, IReadOnlyDictionary<int, SceneFileEntry> Files);

/// <summary>
/// The light of the scenes (Env/GameScene.Nin_NX_NVN.genvb), as gsys::ModelSceneEnv::loadBinaryImpl (0x7100e2faf8) reads it: an archive with files of many kinds, and
/// sets that name which ones belong together.
/// </summary>
public sealed class SceneEnvironmentFile
{
    // the table at 0x71045c27e8 in the order that 0x7100e38444 goes through it; it leaves three kinds out: 40, 47 and 48
    private static SceneFileKind P(int id, string name, string category, string signature = "") => new(id, SceneFileType.Parameters, name, "b" + name, signature, 8, category);
    private static SceneFileKind T(int id, string signature, string category) => new(id, SceneFileType.Texture, "ftx", "genvres", signature, -0x2000, category);

    /// <summary>All kinds that the game has here, in its order. The last one is only there for the scene of the world, which adds it itself (0x7100c77b98).</summary>
    public static IReadOnlyList<SceneFileKind> Kinds { get; } =
    [
        P(0, "aglblm", "blm"), P(1, "agldof", "dof"), T(39, "doftex", "dof"), P(2, "aglccr", "ccr"), .. Enumerable.Range(3, 24).Select(i => P(i, "aglenv", "envobj")), P(27, "aglenvset", "envset"), P(28, "agllmap", "lmap"), P(29, "gsdw", "sdw"),
        P(30, "aglshpp", "sdw"), P(31, "glght", "lght"), P(32, "pref", "pref"), P(35, "aglcube", "envmap"), T(36, "envmap", "envmap"), T(37, "prjshd", "prjshd"), T(38, "prjshd2", "prjshd"), P(41, "aglenv", "snap", "snap"), T(42, "snapenvmap", "snap"),
        new(43, SceneFileType.OcclusionEffect, "ofx", "bofx", "", -0x2000, "ofx"), P(44, "aglsky", "aglsky"), P(45, "aglclwd", "aglclwd"), P(46, "aglvolm", "aglvolm"), P(33, "aglfila", "aa"), P(34, "aglatex", "aex"),
        new(49, SceneFileType.User, "skybin", "skybin", "user_binA", 4, ""),
    ];
    private const int CubeMaps = 35, MaxSets = 64;

    private readonly Dictionary<int, List<SceneFileEntry>> _entries = [];

    /// <summary>The sets, in the order of the file.</summary>
    public IReadOnlyList<SceneEnvironmentSet> Sets { get; }
    /// <summary>What the sets ask for that is not there.</summary>
    public IReadOnlyList<SceneFileReference> Missing { get; }
    /// <summary>The settings that the sets are in (.bgenv), with notes of the tool that made the archive. Null if there are none.</summary>
    public AglParameterArchive? Settings { get; }
    /// <summary>The archive with all files.</summary>
    public SarcArchive Archive { get; }

    /// <param name="archive">The archive.</param>
    /// <param name="cubeMapCount">How many cube maps the scene has: cube_map_max_tex_num in the configuration of the scene (gsys.bgmsconf).</param>
    /// <param name="sky">Whether the scene takes sky textures. The one of the world does, the one of the menus doesn't.</param>
    public SceneEnvironmentFile(SarcArchive archive, int cubeMapCount = 2, bool sky = true)
    {
        Archive = archive; ReadOnlyMemory<byte> settings = default; bool found = false; var cubes = new (string Name, bool Enabled)[cubeMapCount]; Array.Fill(cubes, ("", false));
        foreach (var k in Kinds) if (sky || k.Type != SceneFileType.User) _entries[k.Id] = [];
        for (int i = 0; i < archive.Count; i++)
        {
            string name = archive.Entries[i].Name ?? ""; if (!archive.TryGetFile(i, out var data)) continue; string extension = Lower(After(name, '.'));
            if (extension == "bgenv") { if (!found && After(name, '.') == "bgenv") (settings, found) = (data, true); continue; }
            // things of the same file are the same for all kinds that take it
            var made = new Dictionary<SceneFileType, SceneFileEntry[]>();
            foreach (var k in Kinds)
            {
                if (k.Extension != extension || !_entries.TryGetValue(k.Id, out var list)) continue;
                if (!made.TryGetValue(k.Type, out var things)) made[k.Type] = things = [.. (k.Type == SceneFileType.Texture ? TextureNames(data) : k.Id == CubeMaps ? ApplyCubeMaps(cubes, new(data)) : [""]).Select((n, j) => new SceneFileEntry(name, n, j, data))];
                list.AddRange(things);
            }
        }
        // 0x7100cedb64: by name, byte by byte, those with the same name as they came
        foreach (var list in _entries.Values) { var sorted = list.OrderBy(e => e.FileName, StringComparer.Ordinal).ToList(); list.Clear(); list.AddRange(sorted); }
        // the choice to go on with the cube map of before (0x7102a45758)
        _entries[CubeMaps].Insert(0, new("***.baglcube", "(continue)", -1, default));
        var sets = new List<SceneEnvironmentSet>(); var missing = new List<SceneFileReference>(); Sets = sets; Missing = missing; if (!found) return;
        Settings = new(settings); if (Settings.Root.List("set_array") is not { } array) return;
        foreach (var set in array.Lists)
        {
            // 0x7100e317a0: the first parameter of the first object is the name, and the first list has the references
            string name = set.Objects.First().Parameters.First().Text; if (name.Length == 0) continue; if (sets.Count == MaxSets) throw new ResourceLoadException("More sets than the game has room for");
            var files = new SortedDictionary<int, SceneFileEntry>(); var references = new List<SceneFileReference>();
            foreach (var o in set.Lists.First().Objects)
            {
                string Text(string n) => o.Parameters.Where(p => p.NameHash == Hashing.Crc32.Compute(n)).Select(p => p.Text).LastOrDefault("");
                var r = new SceneFileReference(Text("file"), Text("name"), Text("signature")); references.Add(r); if (r.FileName.Length == 0 || Place(files, r)) continue;
                if (r.ObjectName == r.FileName) r = r with { ObjectName = "" }; if (!missing.Any(m => m.FileName == r.FileName && (m.ObjectName.Length == 0 || m.ObjectName == r.ObjectName))) missing.Add(r);
            }
            sets.Add(new(name, references, files));
        }
    }

    /// <summary>The first set with a name (gsys::ModelSceneEnv::findEnvSetByName 0x7100eda2f8), null if there is none.</summary>
    public SceneEnvironmentSet? FindSet(string name) => Sets.FirstOrDefault(s => s.Name == name);

    /// <summary>All files of a kind, in the order of their names.</summary>
    public IReadOnlyList<SceneFileEntry> GetFiles(SceneFileKind kind) => _entries.TryGetValue(kind.Id, out var l) ? l : [];

    // 0x7100e319bc: the first kind that takes it and has nothing yet; when it has, only kinds with higher numbers are left
    private bool Place(SortedDictionary<int, SceneFileEntry> files, SceneFileReference r)
    {
        // agl::detail::ReplaceDirectoryDelimiter (0x7100e32650). The names in the archive are not changed, so a file with a capital letter is never found
        string file = Lower(r.FileName.Replace('\\', '/')); if (file.Length > 0x103) file = file[..0x103]; string extension = file.Contains('.') ? After(file, '.') : ""; int least = 0;
        while (true)
        {
            int taken = -1;
            foreach (var k in Kinds)
            {
                if (k.Id < least || k.Extension != extension || k.Signature != r.Signature || !_entries.TryGetValue(k.Id, out var list)) continue;
                if (list.FirstOrDefault(e => e.FileName == file && (e.ObjectName.Length == 0 || e.ObjectName == r.ObjectName)) is not { } entry) continue;
                if (files.TryAdd(k.Id, entry)) return true; taken = k.Id; break;
            }
            if (taken < 0) return false; least = taken + 1;
        }
    }

    // 0x71022288d0
    private static IEnumerable<string> TextureNames(ReadOnlyMemory<byte> file) => new ModelFile(file).FindEmbeddedFile("textures.bntx") is { } f ? new TextureArchive(f.Data).Textures.Select(t => t.Name) : [];

    /// <summary>Puts a file on the cube maps of the scene, which keep what they have from the files before (0x7102228a24), and gives the names of those that are on.</summary>
    private static List<string> ApplyCubeMaps((string Name, bool Enabled)[] cubes, AglParameterArchive file)
    {
        for (int i = 0; i < cubes.Length; i++)
        {
            if (file.Root.List($"cubemap_unit_{i}")?.Object("cubemap_unit") is not { } o) continue;
            if (o.Parameter("name") is { } n) cubes[i].Name = n.Text; if (o.Parameter("enable") is { } e) cubes[i].Enabled = e.Flag;
        }
        return [.. cubes.Where(c => c.Enabled).Select(c => c.Name)];
    }

    private static string After(string s, char c) => s[(s.LastIndexOf(c) + 1)..];
    private static string Lower(string s) => string.Create(s.Length, s, static (d, t) => { for (int i = 0; i < d.Length; i++) d[i] = t[i] is >= 'A' and <= 'Z' ? (char)(t[i] + 32) : t[i]; });
}

/// <summary>
/// The worked out scattering of light in the sky (.skybin): three textures right behind each other, as they are in the memory of the graphics chip (0x71010865ec, 0x71011a54a8).
/// The exe has no names for them. Without this file the game works them out itself when it starts, from the .baglsky of the set.
/// </summary>
public sealed class SkyTextures
{
    /// <summary>256 x 64 texels.</summary>
    public Texture First { get; }
    /// <summary>256 x 32 x 16 texels.</summary>
    public Texture Volume { get; }
    /// <summary>64 x 64 texels.</summary>
    public Texture Last { get; }

    /// <exception cref="ResourceLoadException">The file has another size. The game doesn't take it then.</exception>
    public SkyTextures(ReadOnlyMemory<byte> data)
    {
        // the sizes are from 0x7100c77b98, the format from 0x7100c95464 and 0x7100c95994
        long at = 0; Texture Next(string name, int width, int height, int depth) => new(name, TextureFormat.R16_G16_B16_A16_float, depth > 1 ? 3 : 2, depth > 1 ? 2 : 1, width, height, depth, 1, 1, 0x21,
            [TextureChannel.Red, TextureChannel.Green, TextureChannel.Blue, TextureChannel.Alpha], null, 0x200, t => at + t.LayerSize <= data.Length ? data.Slice((int)at, (int)t.LayerSize) : throw new ResourceLoadException("The sky textures end early"));
        First = Next("First", 256, 64, 1); at += First.LayerSize; Volume = Next("Volume", 256, 32, 16); at += Volume.LayerSize; Last = Next("Last", 64, 64, 1); at += Last.LayerSize;
        if (at != data.Length) throw new ResourceLoadException("The sky textures have the wrong size");
    }
}
