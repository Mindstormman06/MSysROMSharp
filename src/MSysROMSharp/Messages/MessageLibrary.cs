using System.Text;
using MSysROMSharp.Archive;

namespace MSysROMSharp.Messages;

/// <summary>An archive with the texts of a language (eui::MessageMgr::Archive).</summary>
public sealed class MessageArchive
{
    private readonly MessageSet?[] _sets; private int _number;

    /// <summary>All files with ".msbt" in their name (eui::MessageMgr::Archive::load 0x7100ca5ddc).</summary>
    public MessageArchive(SarcArchive archive)
    {
        Archive = archive; _sets = new MessageSet?[archive.Count];
        foreach (var e in archive.Entries) if (archive.ListedName(e) is var n && n[..Math.Min(n.Length, 255)].IndexOf(".msbt"u8) >= 0) _sets[e.Index] = new(archive.From(e));
    }

    public SarcArchive Archive { get; }
    /// <summary>The texts by the number of their file in the archive; null for a file of another kind.</summary>
    public IReadOnlyList<MessageSet?> Sets => _sets;

    internal void Renumber(int number) { _number = number; for (int i = 0; i < _sets.Length; i++) if (_sets[i] is { } s) s.Id = (uint)number << 24 | (uint)i; }

    /// <summary>The texts of a file by its path without ".msbt". Null: the archive does not have it.</summary>
    internal MessageSet? Find(byte[] path)
    {
        int i = Archive.ConvertPathToEntryId(path); if (i < 0 || _sets.Length == 0) return null;
        // a search that runs into the end of the archive gives the number after the last one, for which the game takes the first file, texts or not
        if (i >= _sets.Length) i = 0; return _sets[i] ?? new((uint)_number << 24 | (uint)i);
    }
}

/// <summary>What came of the search for a text.</summary>
public enum MessageResult
{
    Found = 0,
    /// <summary>It is there, but has no characters. The game shows "EmptyMessage".</summary>
    Empty = 1,
    /// <summary>The file has no such label. The game shows "LabelNotFound".</summary>
    LabelNotFound = 2,
    /// <summary>No archive has the file. The game shows "MstxtNotFound".</summary>
    FileNotFound = 3,
}

/// <summary>
/// The texts that are loaded (eui::MessageMgr). The path of a file has neither ".msbt" nor the language: "EventFlowMsg/Npc_TripMaster_13".
/// </summary>
public sealed class MessageLibrary
{
    private readonly List<MessageArchive> _archives = [];

    /// <summary>The archives in the order in which the game looks through them: the last one that was loaded comes first.</summary>
    public IReadOnlyList<MessageArchive> Archives => _archives;

    /// <summary>loadArchive (0x71011e3000).</summary>
    public MessageArchive Load(SarcArchive archive)
    {
        var a = new MessageArchive(archive); a.Renumber(_archives.Count); _archives.Insert(0, a); return a;
    }

    /// <summary>unloadArchive (0x71022addb4). All others get new numbers, from the oldest one on.</summary>
    public bool Unload(MessageArchive archive)
    {
        if (!_archives.Remove(archive)) return false;
        for (int i = 0; i < _archives.Count; i++) _archives[i].Renumber(_archives.Count - 1 - i);
        return true;
    }

    /// <summary>findMessageSet (0x7101a87e10): the texts of a file; null if no archive has it.</summary>
    public MessageSet? FindSet(string path) => Find([], Encoding.UTF8.GetBytes(path), 255);
    /// <summary>getLayoutMessageSet (0x7100f102d4): the texts of a menu, by its name.</summary>
    public MessageSet? FindLayoutSet(string name) => Find("LayoutMsg/"u8, Encoding.UTF8.GetBytes(name), 245);

    private MessageSet? Find(ReadOnlySpan<byte> folder, byte[] name, int most)
    {
        // the game puts the path together in 256 bytes
        byte[] path = [.. folder, .. name.AsSpan(0, Math.Min(name.Length, most)), .. ".msbt"u8]; if (path.Length > 255) path = path[..255];
        foreach (var a in _archives) if (a.Find(path) is { } s) return s;
        return null;
    }

    /// <summary>findMessage (0x7100d7af44).</summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="label">The label of the text.</param>
    /// <param name="text">The text, or what the game shows in its place.</param>
    public MessageResult Find(string path, string label, out MessageText text) => Find(path, Encoding.UTF8.GetBytes(label), out text);

    /// <summary>The same with the bytes of the label.</summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="label">The label of the text.</param>
    /// <param name="text">The text, or what the game shows in its place.</param>
    public MessageResult Find(string path, ReadOnlySpan<byte> label, out MessageText text)
    {
        if (FindSet(path) is not { } set) { text = new("MstxtNotFound\0"); return MessageResult.FileNotFound; }
        int at = set.IndexOf(label); text = at < 0 ? default : set[at]; if (!text.Exists) { text = new("LabelNotFound\0"); return MessageResult.LabelNotFound; }
        if (text.Length < 1) { text = new("EmptyMessage\0"); return MessageResult.Empty; }
        return MessageResult.Found;
    }

    /// <summary>
    /// "EventFlowMsg/Npc_TripMaster_13:Talk01", as events name a text, taken apart at the first colon (QuerySplitMessageIDToMstxtAndLabel 0x710210d7d8).
    /// Without a colon both parts are the whole.
    /// </summary>
    public static (string Path, string Label) SplitId(string id)
    {
        int at = id.IndexOf(':'); return at < 0 ? (id, id) : (id[..at], id[(at + 1)..]);
    }
}
