namespace MSysROMSharp.Param;

/// <summary>
/// The document map of pp::GeneralFormatMgr. loadDocumentImpl_ (0x71008942d8) keys documents by a
/// hash of name and extension only, not by archive, and returns a cached document before it loads
/// anything. So a <c>$parent</c> resolves if any earlier load put that document here, whatever
/// archive the current load uses.
///
/// Parent documents are read through GfMgrCallback::tryLoadDocument (0x710076f39c) with no archive
/// in the request, so ares::System::tryLoadSyncImpl (0x710076fecc) uses the thread's archive
/// (ThreadLocalArchiveMgr::getThreadLocalArchive, 0x710091ef54), e.g. the actor pack being
/// created, and after that the romfs. Share one instance across
/// <see cref="FileSystem.ResourceSystem.LoadGeneralFormat"/> calls to model the map.
/// </summary>
/// <param name="held">Documents that are loaded before anything else and stay loaded; found first.</param>
public sealed class GeneralFormatCache(GeneralFormatCache? held = null)
{
    private readonly Dictionary<string, GeneralFormatDocument> _docs = new(StringComparer.Ordinal);

    public int Count => _docs.Count;
    public IEnumerable<GeneralFormatDocument> Documents => _docs.Values;

    public bool TryGet(string resourcePath, out GeneralFormatDocument doc) => held != null && held.TryGet(resourcePath, out doc!) || _docs.TryGetValue(resourcePath, out doc!);

    /// <summary>Caches a document under its resource path (an existing entry is kept, as the engine does).</summary>
    public void Add(GeneralFormatDocument doc) => _docs.TryAdd(doc.ResourcePath, doc);

    public void Clear() => _docs.Clear();
}
