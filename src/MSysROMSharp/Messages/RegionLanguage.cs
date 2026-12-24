using System.Text;

namespace MSysROMSharp.Messages;

/// <summary>Where the game was sold (sead::EnvUtil::getRegion).</summary>
public enum SystemRegion { Japan, America, Europe, Korea, China, Taiwan }

/// <summary>What the player speaks (sead::EnvUtil::getLanguage).</summary>
public enum SystemLanguage { Japanese, English, Spanish, French, German, Italian, Portuguese, Dutch, Russian, Korean, Chinese }

/// <summary>A language as it is spoken in a region (sead::RegionLanguageID). Files of a language have these names.</summary>
public enum RegionLanguage { JPja, USen, USes, USfr, USpt, EUen, EUes, EUfr, EUde, EUit, EUpt, EUnl, EUru, KRko, CNzh, TWzh }

/// <summary>
/// The languages that the game may use, out of "System/RegionLangMask.txt" (sead::RegionLanguageMgr, 0x7100e7bd34).
/// </summary>
public sealed class RegionLanguageMask
{
    // 0x71037fb918
    private static readonly byte[] Pairs = [0, 0, 1, 1, 1, 2, 1, 3, 1, 6, 2, 1, 2, 2, 2, 3, 2, 4, 2, 5, 2, 6, 2, 7, 2, 8, 3, 9, 4, 10, 5, 10];

    // what RegionLanguageMgr::create (0x7100e7af50) goes by if there is no file, or its first line is wrong
    private const string BuiltIn = "JPja USen USes USfr EUen EUes EUfr EUde EUit";

    /// <summary>All that are allowed, in the order of the file.</summary>
    public IReadOnlyList<RegionLanguage> Allowed { get; private set; } = Parse(BuiltIn)!;
    /// <summary>The second line of the file: "Normal".</summary>
    public string Name { get; } = "";
    /// <summary>The third line of the file: the version of the game, "121".</summary>
    public string Version { get; } = "";
    /// <summary>The fourth line of the file.</summary>
    public string Hash { get; } = "";

    /// <summary>Without a file nine languages are allowed.</summary>
    public RegionLanguageMask() { }

    /// <summary>loadMask_ (0x71012d3e30). Lines that start with "#" or "\n" do not count; "\r" and "\n" both end a line.</summary>
    public RegionLanguageMask(ReadOnlySpan<byte> file)
    {
        int zero = file.IndexOf((byte)0); if (zero >= 0) file = file[..zero];
        int number = 0;
        while (file.Length != 0 && number < 4)
        {
            int end = file.IndexOfAny("\r\n"u8); if (end < 0) end = file.Length; var line = file[..Math.Min(end, 255)]; bool counts = file[0] is not ((byte)'\n' or (byte)'#'); file = file[Math.Min(end + 1, file.Length)..];
            if (!counts) continue;
            string text = Encoding.UTF8.GetString(line);
            switch (number++) { case 0: Allowed = Parse(text) ?? Allowed; break; case 1: Name = text; break; case 2: Version = text; break; case 3: Hash = text; break; }
        }
    }

    // parseRegionLanguageMaskStr_ (0x7100e7dbe4): names with one space in between. One that is wrong, and the whole line does not count
    private static RegionLanguage[]? Parse(string line)
    {
        var names = line.Split(' '); var all = new RegionLanguage[names.Length];
        for (int i = 0; i < all.Length; i++) if (Array.IndexOf(Enum.GetNames<RegionLanguage>(), names[i]) is var n and >= 0) all[i] = (RegionLanguage)n; else return null;
        return all.Length > 16 ? all[..16] : all;
    }

    /// <summary>
    /// What the game uses on a console (setRegionLanguageWithCheckMask_ 0x7100e7be64): the language, or if it is not allowed the first one of the region, or the first of all.
    /// </summary>
    public RegionLanguage Choose(SystemRegion region, SystemLanguage language)
    {
        for (int i = 0; i < 16; i++) if (Pairs[2 * i] == (byte)region && Pairs[2 * i + 1] == (byte)language && Allowed.Contains((RegionLanguage)i)) return (RegionLanguage)i;
        foreach (var a in Allowed) if (a.GetRegion() == region) return a;
        return Allowed[0];
    }

    internal static SystemRegion RegionOf(RegionLanguage l) => (SystemRegion)Pairs[2 * (int)l];
    internal static SystemLanguage LanguageOf(RegionLanguage l) => (SystemLanguage)Pairs[2 * (int)l + 1];
}

public static class RegionLanguageExtensions
{
    public static SystemRegion GetRegion(this RegionLanguage l) => RegionLanguageMask.RegionOf(l);
    public static SystemLanguage GetLanguage(this RegionLanguage l) => RegionLanguageMask.LanguageOf(l);
    /// <summary>The fonts of the language (engine::ui::UIModule::preloadPrepare_ 0x71024bc5d8): Korean and both kinds of Chinese have their own.</summary>
    public static string GetFontPath(this RegionLanguage l) => l is RegionLanguage.KRko or RegionLanguage.CNzh or RegionLanguage.TWzh ? $"Font/Font_{l}.Nin_NX_NVN.bfarc" : "Font/Font.Nin_NX_NVN.bfarc";
}
