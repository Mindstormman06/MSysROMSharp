using MSysROMSharp.Actor;
using MSysROMSharp.Byml;
using MSysROMSharp.FileSystem;

namespace MSysROMSharp.Events;

/// <summary>What plays an event: the "EventFileType" of its setting.</summary>
public enum EventFileType { Flowchart, Timeline, Movie }

/// <summary>
/// What the game knows about an event before it loads its files: its row in the table EventSetting (engine::rsdb::EventSettingTable, 0x71008f3b54), and the
/// flowcharts it calls from the table GameAnalyzedEventInfo (game::GameAnalyzedEventInfoTable, 0x710075a6dc).
/// </summary>
public sealed class EventSetting
{
    internal EventSetting(string name, ByamlIter row, ByamlIter? analyzed) { Name = name; Row = row; AnalyzedRow = analyzed; }

    public string Name { get; }
    /// <summary>The row itself, for what is not listed here.</summary>
    public ByamlIter Row { get; }
    /// <summary>The row in GameAnalyzedEventInfo, if there is one.</summary>
    public ByamlIter? AnalyzedRow { get; }

    private string Text(string key, string missing = "") => Row.TryGetStringByKey(key, out var s) ? s : missing;
    // sead::Path::getBaseFileName (0x71007787b0) into a buffer for 64 bytes
    private static string FileName(string path) => RuntimePath.Cut(RuntimePath.Stem(path), 63);
    private static IEnumerable<string> List(ByamlIter? row, string key) => row is { } r && r.TryGetIterByKey(key, out var l) && l.IsContainerNode ? l.Elements().Select(e => e.TryGetString(out var s) ? s : "") : [];

    public EventFileType FileType => Text("EventFileType") switch { "Timeline" => EventFileType.Timeline, "Movie" => EventFileType.Movie, _ => EventFileType.Flowchart };
    /// <summary>The flowchart of the event ("FlowchartFileName"). A timeline can have one too: the game does not play it.</summary>
    public string FlowchartName => FileName(Text("FlowchartFileName"));
    /// <summary>The entry point of the flowchart.</summary>
    public string EntryPointName => RuntimePath.Cut(Text("EntryPointName", "EntryPoint0"), 127);
    /// <summary>
    /// The flowcharts that are called ("SubFlowList"). Without an <see cref="AnalyzedRow"/> it throws, as the game stops there: the exe reads the row without a look
    /// whether there is one (0x7100d00dcc). That is so for one event, 946522066_247791726_398577564_D_T. No list would help it, as its flowchart does not have its entry point.
    /// </summary>
    public IReadOnlyList<string> SubFlowchartNames => AnalyzedRow == null ? throw new ResourceLoadException($"The event {Name} has no row in GameAnalyzedEventInfo, without which the game cannot load its flowcharts") : [.. List(AnalyzedRow, "SubFlowList")];
    /// <summary>All flowcharts of the event, as engine::event::Flowchart::loadResources (0x7100d00b74) loads them: its own first.</summary>
    public IReadOnlyList<string> FlowchartNames => [FlowchartName, .. SubFlowchartNames];
    public string TimelineName => FileName(Text("TimelineFileName"));
    /// <summary>The timelines that go along with it.</summary>
    public IReadOnlyList<string> SubTimelineNames => [.. List(Row, "SubTimelineNames").Select(FileName)];
    /// <summary>All timelines of the event, as engine::event::Timeline::loadResources (0x7100d04474) loads them: its own first.</summary>
    public IReadOnlyList<string> TimelineNames => [TimelineName, .. SubTimelineNames];
    /// <summary>The timeline that goes along with the movie.</summary>
    public string MovieTimelineName => FileName(Text("TimelineFileNameSyncMovie"));
    public string MovieName => Text("MovieFileName");
    /// <summary>The path of the <see cref="CutInfoFile"/>, or null (game::event::GameEventResource::loadResource 0x710127c9b4).</summary>
    public string? CutInfoPath => Text("CutInfo") is { Length: > 0 } p ? RuntimePath.Cut(RuntimePath.Cut(RuntimePath.Format(p), 127).Replace(".cutinfob", ".cutinfo", StringComparison.Ordinal), 127) : null;
}

/// <summary>The settings of all events, and which version of an event flow file counts.</summary>
public sealed class EventTable
{
    /// <summary>engine::event::EventFlowFileEntryMgr::prepareEventFlowFileEntry (0x710118ce4c).</summary>
    public const string FileEntryPath = "Event/EventFlow/EventFlowFileEntry.Product.byml";
    private readonly Dictionary<string, EventSetting> _events = new(StringComparer.Ordinal);
    private readonly List<EventSetting> _list = [];
    private readonly ByamlIter? _versions;

    internal EventTable(ResourceSystem sys)
    {
        var analyzed = new Dictionary<string, ByamlIter>(StringComparer.Ordinal);
        foreach (var row in Rows("RSDB/GameAnalyzedEventInfo.Product.rstbl.byml")) if (row.TryGetStringByKey("__RowId", out var id)) analyzed.TryAdd(id, row);
        foreach (var row in Rows("RSDB/EventSetting.Product.rstbl.byml"))
            if (row.TryGetStringByKey("__RowId", out var id) && new EventSetting(id, row, analyzed.TryGetValue(id, out var a) ? a : null) is var e && _events.TryAdd(id, e)) _list.Add(e);
        if (Document(FileEntryPath) is { } entry && entry.Root.TryGetIterByKey("Versions", out var v)) _versions = v;

        ByamlDocument? Document(string path) { path = sys.LookupAddress(path); return sys.IsResident(path) || sys.Exists(path) ? sys.LoadByml(path) : null; }
        IEnumerable<ByamlIter> Rows(string path) => Document(path)?.Root.Elements() ?? [];
    }

    /// <summary>In the order of the table.</summary>
    public IReadOnlyList<EventSetting> Events => _list;
    /// <summary>The setting of an event, or null.</summary>
    public EventSetting? Find(string name) => _events.GetValueOrDefault(name);

    /// <summary>
    /// The path of a flowchart or a timeline (0x7100d00b74, 0x7100d04474): "Event/EventFlow/&lt;name&gt;.&lt;version&gt;.bfevfl" with the version that the table
    /// EventFlowFileEntry has for it, else without one.
    /// </summary>
    public string GetFilePath(string name) => RuntimePath.Cut(_versions is { } v && v.TryGetStringByKey(name, out var version) && version.Length > 0 ? $"Event/EventFlow/{name}.{version}.bfevfl" : $"Event/EventFlow/{name}.bfevfl", 255);
}
