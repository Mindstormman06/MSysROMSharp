using MSysROMSharp.Messages;
using MSysROMSharp.Textures;

namespace MSysROMSharp.Layouts;

/// <summary>Panes that belong together, mostly for animations.</summary>
public sealed record LayoutGroup(string Name, IReadOnlyList<LayoutPane> Panes);

/// <summary>
/// What the program should see in a layout: a button, for instance ("cnt1", nn::ui2d::ControlSrc 0x71000456f0). The program that makes it (<paramref name="Kind"/>) asks for its panes and animations
/// by names of its own, and this says what they are called in the layout. An animation may be called "", then there is none.
/// </summary>
public sealed record LayoutControl(Layout Layout, string Name, string Kind, IReadOnlyList<(string Name, string Pane)> Panes, IReadOnlyList<(string Name, string Animation)> Animations, IReadOnlyList<LayoutExtraData>? ExtraData);

/// <summary>A built menu or part of one (nn::ui2d::Layout, eui::LayoutEx): the tree of its panes, as the game has it when the menu opens. Made by <see cref="LayoutBuilder"/>.</summary>
public sealed class Layout
{
    internal readonly LayoutBuilder Builder; internal readonly List<LayoutAnimator> AnimatorList = [];
    internal Layout(LayoutBuilder builder, LayoutFile file, LayoutPartsPane? parts) { Builder = builder; File = file; PartsPane = parts; }
    public LayoutFile File { get; }
    /// <summary>The name that stands in the file. Its animations go by it.</summary>
    public string Name { get; internal set; } = "";
    public LayoutVector2 Size { get; internal set; }
    /// <summary>The size that it has as a part of another one. From how much larger the parts pane is follows how the panes in it grow.</summary>
    public LayoutVector2 PartsSize { get; internal set; }
    public IReadOnlyList<LayoutExtraData>? ExtraData { get; internal set; }
    /// <summary>The pane that shows this layout in another one. Null for a menu itself.</summary>
    public LayoutPartsPane? PartsPane { get; }
    /// <summary>The first pane, or <see cref="PartsPane"/>, if this is within another layout.</summary>
    public LayoutPane Root { get; internal set; } = null!;
    /// <summary>Null if the file has no groups at all.</summary>
    public IReadOnlyList<LayoutGroup>? Groups { get; internal set; }
    /// <summary>The controls of this layout and of all that it shows, in the order in which the game asks for them.</summary>
    public IReadOnlyList<LayoutControl> Controls { get; internal set; } = [];
    /// <summary>All animations that were made so far.</summary>
    public IReadOnlyList<LayoutAnimator> Animators => AnimatorList;
    /// <summary>
    /// The animations that each menu gets by itself, if it has them (doInitializeDefalutAnimator_ 0x710092311c). "In" is switched on, the others wait for the program. "LoopRandom" stands in for "Loop".
    /// </summary>
    public LayoutAnimator? In { get; private set; } public LayoutAnimator? Out { get; private set; } public LayoutAnimator? Loop { get; private set; } public LayoutAnimator? Wait { get; private set; }
    public bool LoopsAtRandomFrame { get; private set; }
    /// <summary>"StopRandom" was set to a random frame, and is again each time the menu opens.</summary>
    public bool StopsAtRandomFrame { get; private set; }
    public bool OpensWithScreen { get; private set; }
    public bool ResetsAnimationAtOpen => AnimatorList.Any(a => a.File.ResetsAtOpen);

    public LayoutGroup? FindGroup(string name) { string cut = LayoutData.Cut(name, 0x21); return Groups?.FirstOrDefault(g => LayoutData.Cut(g.Name, 0x21) == cut); }
    public LayoutPane? FindPane(string name) => Root.FindPane(name);
    /// <summary>All panes, with those of the parts.</summary>
    public IEnumerable<LayoutPane> Panes => Root.All();
    /// <summary>The names of its animations: what stands behind "[layout]_" in the archives.</summary>
    public LayoutAnimationFile? FindAnimation(string name) => Builder.FindAnimation(Name + "_" + name);
    /// <summary>Binds an animation to the panes. Null if there is none of that name, or if it is for no group (tryCreateAnimatorAuto 0x7100755024).</summary>
    public LayoutAnimator? CreateAnimator(string name, bool enabled = true)
    {
        if (FindAnimation(name) is not { Groups.Count: > 0 } file) return null; var a = new LayoutAnimator(this, name, file, enabled); AnimatorList.Add(a); return a;
    }
    internal void Finish()
    {
        In = CreateAnimator("In"); Out = CreateAnimator("Out", false); if (FindAnimation("LoopRandom") != null) { Loop = CreateAnimator("LoopRandom", false); LoopsAtRandomFrame = true; } else Loop = CreateAnimator("Loop", false);
        if (CreateAnimator("StopRandom") is { } stop) { stop.Frame = (uint)((stop.File.FrameCount + 1L) * Builder.Random() >> 32); StopsAtRandomFrame = LayoutBuilder.Find(ExtraData, "StopRandomInitializeOnly") == null; }
        Wait = CreateAnimator("Wait", false); if (FindAnimation("RegionType") != null) CreateAnimator("RegionType")?.Animate((int)Builder.Language.GetRegion()); else CreateAnimator("RegionLanguageType")?.Animate((int)Builder.Language);
        if (Root.FindExtraData("PartsVariationFrame") is { Kind: LayoutExtraKind.Int } frame && CreateAnimator("Variation") is { } variation) variation.Frame = frame.GetInt(0);
        OpensWithScreen = Root.FindExtraData("OpenWithScreen") != null;
    }

    internal static bool IsPane(LayoutBlockKind k) => k is LayoutBlockKind.Pane or LayoutBlockKind.Picture or LayoutBlockKind.Window or LayoutBlockKind.Bounding or LayoutBlockKind.Align or LayoutBlockKind.Scissor or LayoutBlockKind.Parts or LayoutBlockKind.Text;
}

/// <summary>What a pane is made with (nn::ui2d::BuildArgSet).</summary>
internal sealed class LayoutBuildArguments
{
    public required Layout Layout; public LayoutPane? Parent; public LayoutVector2 Magnify = new(1, 1);
    /// <summary>Whether the layout is shown by a parts pane. Then the pane may be overridden.</summary>
    public bool IsParts; public int PaneUsage, BasicUsage, MaterialUsage; public (LayoutData Data, long At)? Basic; public IReadOnlyList<LayoutExtraData>? ExtraData, SystemData;
}

/// <summary>
/// Makes menus out of the layouts of one or more archives. A screen has the archives that it asked for, and of a name that is there twice the archive that was added last counts
/// (eui::MultiArcResourceAccessor::FindResourceByName 0x71022ab818).
/// </summary>
public sealed class LayoutBuilder(RegionLanguage language, params LayoutArchive[] archives)
{
    /// <summary>The game goes on until its memory is full. Here a layout that shows itself is refused at this depth.</summary>
    private const int MaxDepth = 32;
    public RegionLanguage Language { get; } = language;
    public IReadOnlyList<LayoutArchive> Archives { get; } = archives;
    /// <summary>Makes a random number of 32 bits, for "StopRandom".</summary>
    public Func<uint> Random { get; init; } = () => (uint)System.Random.Shared.NextInt64(1L << 32);
    private T? Find<T>(Func<LayoutArchive, T?> f) where T : class { for (int i = Archives.Count - 1; i >= 0; i--) if (f(Archives[i]) is { } r) return r; return null; }
    public LayoutFile? FindLayout(string name) => Find(a => a.FindLayout(name));
    public LayoutAnimationFile? FindAnimation(string name) => Find(a => a.FindAnimation(name));
    public Texture? FindTexture(string name) => Find(a => a.Textures?.Find(name));
    internal bool HasTexture(string name) => FindTexture(name) != null;

    public Layout Build(string name) => Build(FindLayout(name) ?? throw new ResourceLoadException($"there is no layout {name}"));
    public Layout Build(LayoutFile file) { var controls = new List<LayoutControl>(); var l = Build(file, null, controls, 0); l.Controls = controls; return l; }

    /// <summary>What a parts pane changes in the layout that it shows: the block that has the list, and by how much it is larger.</summary>
    private readonly record struct PartsInfo(LayoutPartsPane Pane, LayoutBlock Block, LayoutVector2 Magnify);

    private Layout Build(LayoutFile file, PartsInfo? parts, List<LayoutControl> controls, int depth)
    {
        if (depth > MaxDepth) throw new ResourceLoadException("a layout shows itself"); var layout = new Layout(this, file, parts?.Pane); var d = file.Data; LayoutPane? parent = null, last = null; int groups = 0, first = controls.Count;
        foreach (var b in file.Blocks)
            switch (b.Kind)
            {
                case LayoutBlockKind.Layout: layout.Size = d.Vector2(b.At + 0xc); layout.PartsSize = d.Vector2(b.At + 0x14); layout.Name = d.Text(b.At + 0x1c); layout.ExtraData = b.ExtraData; break;
                case LayoutBlockKind.ChildrenStart: parent = last; break;
                case LayoutBlockKind.ChildrenEnd: last = parent; parent = parent?.Parent; break;
                case LayoutBlockKind.GroupStart: groups++; break;
                case LayoutBlockKind.GroupEnd: groups--; break;
                // the first group is the one around all others, it is not kept
                case LayoutBlockKind.Group: if (layout.Groups is not List<LayoutGroup> list) layout.Groups = new List<LayoutGroup>(); else if (groups == 1) list.Add(ReadGroup(layout, b)); break;
                case LayoutBlockKind.Control: controls.Add(ReadControl(layout, b)); break;
                default: if (Layout.IsPane(b.Kind)) last = BuildPane(layout, b, parts, parent, controls, depth) ?? last; break;
            }
        if (layout.Root == null) throw new ResourceLoadException("a layout has no panes"); if (parts is { } info) info.Pane.Inner = layout; layout.Finish(); if (depth > 0) layout.Controls = controls.GetRange(first, controls.Count - first); return layout;
    }

    /// <summary>nn::ui2d::Layout::BuildPartsImpl 0x710003eb50</summary>
    private LayoutPane? BuildPane(Layout layout, LayoutBlock own, PartsInfo? parts, LayoutPane? parent, List<LayoutControl> controls, int depth)
    {
        // the first pane of a layout within another one is not made, the parts pane takes its place
        LayoutPane? pane; LayoutBlock? other = null;
        if (parts is { } info && layout.Root == null) { layout.Root = pane = info.Pane; if (own.Kind != LayoutBlockKind.Parts) return pane; }
        else
        {
            var a = new LayoutBuildArguments { Layout = layout, Parent = parent, IsParts = parts != null, ExtraData = own.ExtraData }; if (parts is { } p) { a.Magnify = p.Magnify; other = Override(p.Block, own, a); }
            pane = MakePane(own, other, a); if (pane == null) return null; layout.Root ??= pane; parent?.Append(pane);
        }
        if (own.Kind != LayoutBlockKind.Parts || pane is not LayoutPartsPane shown) return pane; var b = other ?? own; var d = b.File.Data; var o = own.File.Data;
        string name = d.Text(b.At + 0x60 + 0x28L * d.U32(b.At + 0x54)); var original = o.Vector2(own.At + 0x4c); var by = d.Vector2(b.At + 0x58); var file = FindLayout(LayoutData.Cut(name, 65)) ?? throw new ResourceLoadException($"there is no layout {name}");
        Build(file, new PartsInfo(shown, b, new((GameFloat)shown.Size.X / original.X * by.X, (GameFloat)shown.Size.Y / original.Y * by.Y)), controls, depth + 1); return pane;
    }

    /// <summary>What a parts pane has for a pane of the layout that it shows: the first entry of its name.</summary>
    private static LayoutBlock? Override(LayoutBlock parts, LayoutBlock own, LayoutBuildArguments a)
    {
        var d = parts.File.Data; string name = own.PaneName!; int count = (int)Math.Min(d.U32(parts.At + 0x54), int.MaxValue);
        for (int i = 0; i < count; i++)
        {
            long e = parts.At + 0x60 + 0x28L * i; if (d.Name(e, 24) != name) continue; a.PaneUsage = d.U8(e + 0x18); a.BasicUsage = d.U8(e + 0x19); a.MaterialUsage = d.U8(e + 0x1a); byte system = d.U8(e + 0x1b);
            uint block = d.U32(e + 0x1c), extra = d.U32(e + 0x20), basic = d.U32(e + 0x24); if (basic != 0) a.Basic = (d, parts.At + basic);
            if (system != 0 && extra <= 1) throw new ResourceLoadException("a parts pane has no extra data where it says so"); var data = extra > 1 ? LayoutExtraData.Read(d, parts.At + extra) : null; if (extra != 0 && (extra == 1 || system != 1)) a.ExtraData = extra == 1 || system == 2 ? null : data; if (system != 0) a.SystemData = data;
            return block != 0 ? new(parts.File, parts.At + block, 8) : null;
        }
        return null;
    }

    /// <summary>eui::LayoutEx::BuildPaneObj 0x7100fa49c8: panes that are only there in some languages, and those that stand in for another one.</summary>
    private LayoutPane? MakePane(LayoutBlock own, LayoutBlock? other, LayoutBuildArguments a)
    {
        LayoutExtraData? on = null; string? name = null; string[]? materials = null;
        if (Find(a.ExtraData, "LocalizeReplaceTarget") is { } target)
        {
            if (!IsFor(target.Text, Language.ToString())) return null; on = Find(a.ExtraData, "LocalizeReplaceOn");
            if (on == null && a.Parent != null) throw new ResourceLoadException("a pane for some languages does not say which one it replaces");
            if (on != null) { name = LayoutData.Cut(on.Text, 24); if (a.Parent is { } parent && parent.FindPane(name) is { } old) { materials = [.. old.Materials.Select(m => m.Name)]; old.Parent?.Remove(old); } }
        }
        var pane = Make(own, other, a); if (name == null) return pane; pane.Name = name;
        if (materials != null) { if (materials.Length > pane.Materials.Count) throw new ResourceLoadException("a pane for a language has fewer materials than the one that it replaces"); for (int i = 0; i < materials.Length; i++) pane.Materials[i].Name = materials[i]; }
        return pane;
    }
    /// <summary>A line of the list may be only the start of a language's name: "US" is for all of America.</summary>
    private static bool IsFor(string list, string language) => list.Length > 0 && (list[0] is '\n' or '\r' || list.Split('\n', '\r').Any(l => l.Length > 0 && language.StartsWith(l, StringComparison.Ordinal)));

    /// <summary>eui::LayoutEx::buildPaneObjImpl_ 0x7100aa3df0</summary>
    private static LayoutPane Make(LayoutBlock own, LayoutBlock? other, LayoutBuildArguments a)
    {
        bool Has(string name) => Find(a.ExtraData, name) != null;
        switch (own.Kind)
        {
            case LayoutBlockKind.Picture:
                var m = (other ?? own).File.GetMaterial((other ?? own).File.Data.U16((other ?? own).At + 0x64));
                return new LayoutPicture(Has("FrameBufferUse") ? LayoutPaneKind.FilterPicture : Has("DynamicCaptureUseName") ? LayoutPaneKind.DynamicCapturePicture : Has("MassDrawOn") ? LayoutPaneKind.MassDraw : (m.Flags >> 22 & 3) != 0 ? LayoutPaneKind.VectorGraphics : LayoutPaneKind.Picture, own, other, a);
            case LayoutBlockKind.Window: return new LayoutWindow(Has("FrameBufferUse") ? LayoutPaneKind.FilterWindow : Has("DynamicCaptureUseName") ? LayoutPaneKind.DynamicCaptureWindow : LayoutPaneKind.Window, own, other, a);
            case LayoutBlockKind.Text: return new LayoutTextPane(a.ExtraData is [{ Kind: LayoutExtraKind.System } s, ..] && s.SystemData.Any(x => x is LayoutDropShadow) ? LayoutPaneKind.ShadowText : LayoutPaneKind.Text, own, other, a);
            case LayoutBlockKind.Parts: return new LayoutPartsPane(own, a);
            case LayoutBlockKind.Align: return new LayoutAlignPane(own, a);
            case LayoutBlockKind.Bounding: return new LayoutPane(LayoutPaneKind.Bounding, own, a);
            case LayoutBlockKind.Scissor: return new LayoutPane(LayoutPaneKind.Scissor, own, a);
            default:
                if (Has("CaptureOn")) return new(LayoutPaneKind.Capture, own, a); if (Has("DynamicCaptureOn")) return new(LayoutPaneKind.DynamicCapture, own, a); if (Has("ScissorOn")) return new(LayoutPaneKind.Scissor, own, a);
                return Has("AlignOn") || Has("VerticalAlignOn") ? new LayoutAlignPane(own, a) : new LayoutPane(a.Parent == null ? LayoutPaneKind.Root : LayoutPaneKind.Null, own, a);
        }
    }

    private static LayoutGroup ReadGroup(Layout layout, LayoutBlock b)
    {
        var d = b.File.Data; var panes = new List<LayoutPane>(); for (int i = 0, n = d.U16(b.At + 0x2a); i < n; i++) if (layout.Root?.FindPane(d.Name(b.At + 0x2c + 24 * i, 24)) is { } p) panes.Add(p); return new(d.Text(b.At + 8), panes);
    }
    private static LayoutControl ReadControl(Layout layout, LayoutBlock b)
    {
        var d = b.File.Data; long p = b.At, names = p + d.U32(p + 0xc); int panes = d.U16(p + 0x10), animations = d.U16(p + 0x12); var paneKeys = d.Names(p + d.U32(p + 0x14), panes); var animationKeys = d.Names(p + d.U32(p + 0x18), animations); var animationNames = d.Names(names + 24 * panes, animations);
        return new(layout, d.Text(p + 0x1c), d.Text(p + d.U32(p + 8)), [.. paneKeys.Select((k, i) => (k, d.Name(names + 24 * i, 24)))], [.. animationKeys.Select((k, i) => (k, animationNames[i]))], b.ExtraData);
    }

    internal static LayoutExtraData? Find(IReadOnlyList<LayoutExtraData>? data, string name) => data?.FirstOrDefault(e => e.Name == name);
    internal static LayoutColor[] Colors(byte[] b) => [.. Enumerable.Range(0, 4).Select(i => new LayoutColor(b[4 * i], b[4 * i + 1], b[4 * i + 2], b[4 * i + 3]))];
    internal static LayoutVector2[][] Coordinates(LayoutData d, long at, int count) => [.. Enumerable.Range(0, count).Select(i => Enumerable.Range(0, 4).Select(j => d.Vector2(at + 32 * i + 8 * j)).ToArray())];
    /// <summary>The material of a pane. <c>ownIndex</c> is where its number stands (null if the pane has none), <c>otherIndex</c> the same for the block that overrides it, counted from its start.</summary>
    internal static LayoutMaterial Material(LayoutBlock own, long? ownIndex, LayoutBlock? other, int otherIndex, LayoutBuildArguments a) =>
        new(a.Layout.Builder, ownIndex is { } i ? own.File.GetMaterial(own.File.Data.U16(i)) : null, other?.File.GetMaterial(other.File.Data.U16(other.At + otherIndex)), a.PaneUsage, a.MaterialUsage);

    /// <summary>eui::CreateLayoutItemUniqueName 0x7100d2d7e0, eui::CreateLayoutItemUniqueNameByPath 0x7100d2da90</summary>
    internal static string? MessageLabel(string? id, LayoutPane pane)
    {
        const int size = 255; if (id is null or ['*', ..]) return LayoutData.Cut(Way(pane.Layout, pane.FindExtraData("LocalizeReplaceOn") is { Kind: LayoutExtraKind.Text } r ? r.Text : pane.Name), size); if (id is ['%', ..]) return LayoutData.Cut(id[1..], size); if (id is not ['=', ..]) return null;
        string path = id[1..]; if (path.Length == 0) return ""; if (path[0] == '/') return LayoutData.Cut(path[1..].Replace('/', '-'), size); var parts = path.Split('/'); int i = 0; var layout = pane.Layout;
        while (parts[i] == "..") { if (layout.PartsPane == null || i + 1 == parts.Length) return ""; layout = layout.PartsPane.Layout; i++; }
        return LayoutData.Cut(string.Join('-', [Way(layout, parts[i]), .. parts[(i + 1)..]]), size);
    }
    /// <summary>The names of up to 6 parts panes on the way to a pane, then its own (eui::AppendLayoutItemUniqueName 0x7100bb1bd0).</summary>
    private static string Way(Layout layout, string name) { for (int i = 0; i < 6 && layout.PartsPane is { } p; i++) { name = p.Name + "-" + name; layout = p.Layout; } return name; }
}
