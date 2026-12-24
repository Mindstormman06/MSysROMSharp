namespace MSysROMSharp.Layouts;

/// <summary>What the game makes a pane into. It goes by the kind of the block and by the names in its extra data (eui::LayoutEx::buildPaneObjImpl_ 0x7100aa3df0).</summary>
public enum LayoutPaneKind
{
    /// <summary>The pane that holds all others of a layout.</summary>
    Root, /// <summary>Only holds other panes.</summary>
    Null, Picture, Window, Text, Parts, /// <summary>An area, for touches mostly.</summary>
    Bounding, /// <summary>Puts its children in a row.</summary>
    Align, /// <summary>Cuts its children off at its borders.</summary>
    Scissor,
    /// <summary>A text with a shadow, glow or stroke, which is drawn into a picture first.</summary>
    ShadowText,
    /// <summary>"CaptureOn": its children are drawn into a picture.</summary>
    Capture, /// <summary>"DynamicCaptureOn": its children are drawn into a picture whenever they change.</summary>
    DynamicCapture,
    /// <summary>"DynamicCaptureUseName": shows the picture of a <see cref="DynamicCapture"/>.</summary>
    DynamicCapturePicture, DynamicCaptureWindow,
    /// <summary>"FrameBufferUse": shows what is behind it, through a filter.</summary>
    FilterPicture, FilterWindow,
    /// <summary>"MassDrawOn"</summary>
    MassDraw, VectorGraphics,
}

/// <summary>One pane of a built layout (nn::ui2d::Pane, Initialize 0x710004620c), with what animations change.</summary>
public class LayoutPane
{
    private readonly List<LayoutPane> _children = [];
    internal LayoutBlock Block { get; }
    public LayoutPaneKind Kind { get; }
    /// <summary>The layout that it stands in. For a parts pane the one that holds it, not the one that it shows.</summary>
    public Layout Layout { get; }
    public string Name { get; internal set; }
    /// <summary>A short text for the programmer.</summary>
    public string UserData { get; }
    public LayoutPane? Parent { get; private set; }
    public IReadOnlyList<LayoutPane> Children => _children;
    /// <summary>Bit 0: visible. Bit 4 (0x10) is always set by the game.</summary>
    public byte Flags { get; internal set; }
    public bool IsVisible => (Flags & 1) != 0;
    /// <summary>Which point of it lies at its place, and which one of the parent it counts from. Bits 0 and 1: 0 centre, 1 left, 2 right. 2 and 3: 0 centre, 1 top, 2 bottom. The same again for the parent in 4 to 7.</summary>
    public byte BasePosition { get; }
    /// <summary>Bit 0: its size does not change with that of the parts pane around. Bit 1: its borders keep their distance. Bit 2: it has extra data of its own that may change.</summary>
    public byte PartsFlags { get; }
    public byte Alpha { get; internal set; }
    /// <summary>Its place, its rotation (degrees around x, y and z), scale and size, in the numbers that animations have for them: 0, 3, 6 and 8 on.</summary>
    internal readonly float[] Values = new float[10];
    public LayoutVector3 Translate => new(Values[0], Values[1], Values[2]);
    public LayoutVector3 Rotate => new(Values[3], Values[4], Values[5]);
    public LayoutVector2 Scale => new(Values[6], Values[7]);
    public LayoutVector2 Size => new(Values[8], Values[9]);
    /// <summary>Its extra data. Null if it has none.</summary>
    public IReadOnlyList<LayoutExtraData>? ExtraData { get; }
    /// <summary>The system data that the game goes by. Of a kind that is there twice it takes the last.</summary>
    public IReadOnlyList<LayoutSystemData> SystemData { get; }
    public T? FindSystemData<T>() where T : LayoutSystemData => SystemData.OfType<T>().LastOrDefault();
    /// <summary>An entry of the extra data by its name (FindExtUserDataByName 0x71007ce95c).</summary>
    public LayoutExtraData? FindExtraData(string name) => LayoutBuilder.Find(ExtraData, name);
    /// <summary>Its materials, in the order in which the game counts them.</summary>
    public virtual IReadOnlyList<LayoutMaterial> Materials => [];

    internal LayoutPane(LayoutPaneKind kind, LayoutBlock own, LayoutBuildArguments a)
    {
        Block = own; Kind = kind; Layout = a.Layout; var d = own.File.Data; long p = own.At; int usage = a.BasicUsage; var b = a.Basic; Name = d.Name(p + 0xc, 24); BasePosition = d.U8(p + 9);
        long From(int bit, int basic, int block) => b is { } at && (usage & bit) != 0 ? at.At + basic : p + block; LayoutData Of(int bit) => b is { } at && (usage & bit) != 0 ? at.Data : d;
        UserData = Of(4).Name(From(4, 0, 0x24), 8); ExtraData = a.ExtraData is { } extra ? [.. extra.Select(e => e.Copy())] : null; byte parts = d.U8(p + 0xb); PartsFlags = ExtraData != null ? parts : (byte)(parts & 0xfb);
        Of(8).Floats(From(8, 8, 0x2c), 3).CopyTo(Values, 0); Of(0x40).Floats(From(0x40, 0x14, 0x38), 3).CopyTo(Values, 3); Of(0x20).Floats(From(0x20, 0x20, 0x44), 2).CopyTo(Values, 6); var size = Of(0x10).Floats(From(0x10, 0x28, 0x4c), 2);
        if (a.IsParts && (a.Magnify.X != 1 || a.Magnify.Y != 1) && (parts & 1) == 0)
            if ((parts & 2) == 0) { size[0] = (GameFloat)a.Magnify.X * size[0]; size[1] = (GameFloat)size[1] * a.Magnify.Y; }
            else
            {
                // its borders move as far as those of the parts pane do (CalculateScaleFromPartsRoot 0x710004685c)
                GameFloat x = (BasePosition & 3) != 0 ? 0.5f : 1, y = (BasePosition & 0xc) != 0 ? 0.5f : 1, w = 1, h = 1; for (var q = a.Parent; q != null && q is not LayoutPartsPane; q = q.Parent) { w *= q.Values[6]; h *= q.Values[7]; }
                GameFloat width = a.Layout.PartsSize.X, height = a.Layout.PartsSize.Y; size[0] += x * (width * a.Magnify.X - width) / (w * Values[6]); size[1] += y * (height * a.Magnify.Y - height) / (h * Values[7]);
            }
        size.CopyTo(Values, 8); Alpha = Of(0x80).U8(From(0x80, 0x30, 0xa)); Flags = d.U8(p + 8); if (a.IsParts && (usage & 1) != 0) Flags = (byte)(Flags & 0xfe | usage >> 1 & 1); Flags |= 0x10;
        List<LayoutSystemData> system = ExtraData is [{ Kind: LayoutExtraKind.System } first, ..] ? [.. first.SystemData] : [];
        // a parts pane may have another shape for one of the panes in it (0x7100046954)
        if (a.SystemData is [{ Kind: LayoutExtraKind.System } over, ..]) foreach (var s in over.SystemData.OfType<LayoutRoundedShape>()) { int i = system.FindLastIndex(o => o is LayoutRoundedShape); if (i >= 0) system[i] = s.Copy(); else system.Add(s.Copy()); }
        SystemData = system;
    }

    internal void Append(LayoutPane child) { _children.Add(child); child.Parent = this; }
    internal void Remove(LayoutPane child) { _children.Remove(child); child.Parent = null; }
    /// <summary>The first pane of that name, this one or one below it. What parts show is left out, unless it is asked of the parts pane itself (FindPaneByName 0x71007545e0).</summary>
    public LayoutPane? FindPane(string name) => FindCut(LayoutData.Cut(name, 24));
    private LayoutPane? FindCut(string name) { if (Name == name) return this; foreach (var c in _children) if (c is LayoutPartsPane) { if (c.Name == name) return c; } else if (c.FindCut(name) is { } p) return p; return null; }
    /// <summary>The first material of that name of this pane.</summary>
    public LayoutMaterial? FindMaterial(string name) { string cut = LayoutData.Cut(name, 28); return Materials.FirstOrDefault(m => m.Name == cut); }
    /// <summary>This pane and all below it, with those that parts panes show.</summary>
    public IEnumerable<LayoutPane> All() { yield return this; foreach (var c in _children) foreach (var p in c.All()) yield return p; }

    /// <summary>The colour of a corner as animations number them: 4 for each corner, first the left and right one above, then the two below. 16 is the alpha of the pane.</summary>
    internal virtual void SetCornerColor(int element, byte value) { }
    internal virtual byte GetCornerColor(int element) => 255;
    private protected const string NoColor = "an animation changes a colour that a pane does not have";
}

/// <summary>A picture (nn::ui2d::Picture 0x71007e0f84).</summary>
public sealed class LayoutPicture : LayoutPane
{
    private readonly LayoutMaterial[] _material; internal readonly byte[] Corners;
    /// <summary>The colours of the corners: left above, right above, left below, right below.</summary>
    public IReadOnlyList<LayoutColor> CornerColors => LayoutBuilder.Colors(Corners);
    /// <summary>Up to 3 sets of texture coordinates, each for the four corners.</summary>
    public IReadOnlyList<LayoutVector2[]> TextureCoordinates { get; }
    public LayoutMaterial Material => _material[0];
    public override IReadOnlyList<LayoutMaterial> Materials => _material;
    internal LayoutPicture(LayoutPaneKind kind, LayoutBlock own, LayoutBlock? other, LayoutBuildArguments a) : base(kind, own, a)
    {
        var v = other != null && a.MaterialUsage == 0 ? other : own; var d = v.File.Data; long p = v.At; int count = Math.Min((int)d.U8(p + 0x66), 3); if ((d.U8(p + 0x67) & 1) != 0) throw new ResourceLoadException("a picture has a shape that is not known");
        Corners = d.Bytes(p + 0x54, 16).ToArray(); TextureCoordinates = LayoutBuilder.Coordinates(d, p + 0x68, count); _material = [LayoutBuilder.Material(own, own.At + 0x64, other, 0x64, a)];
    }
    internal override void SetCornerColor(int element, byte value) { if (element >= 16) throw new ResourceLoadException(NoColor); Corners[element] = value; }
    internal override byte GetCornerColor(int element) => element < 16 ? Corners[element] : (byte)255;
}

public enum LayoutWindowKind : byte { /// <summary>A frame all around.</summary>
    Around, /// <summary>Only a left and a right end. It is as high as its frame.</summary>
    Horizontal, /// <summary>The same without anything in between.</summary>
    HorizontalNoContent }
/// <summary>A side or corner of a window, and how its texture is turned.</summary>
public sealed record LayoutWindowFrame(byte Flip, LayoutMaterial Material);
public record struct LayoutBorders<T>(T Left, T Right, T Top, T Bottom);

/// <summary>A frame with a picture in it (nn::ui2d::Window 0x7100ca81b8).</summary>
public sealed class LayoutWindow : LayoutPane
{
    private readonly LayoutMaterial[] _materials; internal readonly byte[] Corners; internal readonly ushort[] FrameSizes;
    public LayoutWindowKind WindowKind { get; }
    /// <summary>Bit 0: one material for the whole frame. Bit 1: the colours of the corners count for the frame too. Bit 2: only the frame is drawn. Bit 3: the content is larger or smaller than the frame leaves.</summary>
    public byte WindowFlags { get; }
    /// <summary>How far the content goes beyond the frame, in 1/16.</summary>
    public LayoutBorders<short> ContentInflation { get; }
    public LayoutBorders<ushort> FrameSize => new(FrameSizes[0], FrameSizes[1], FrameSizes[2], FrameSizes[3]);
    public IReadOnlyList<LayoutColor> CornerColors => LayoutBuilder.Colors(Corners);
    public IReadOnlyList<LayoutVector2[]> TextureCoordinates { get; }
    public LayoutMaterial ContentMaterial => _materials[0];
    public IReadOnlyList<LayoutWindowFrame> Frames { get; }
    public override IReadOnlyList<LayoutMaterial> Materials => _materials;
    internal LayoutWindow(LayoutPaneKind kind, LayoutBlock own, LayoutBlock? other, LayoutBuildArguments a) : base(kind, own, a)
    {
        var v = other != null && a.MaterialUsage == 0 ? other : own; var d = v.File.Data; long p = v.At; byte bits = d.U8(p + 0x65); WindowKind = (LayoutWindowKind)(bits >> 2 & 3); ContentInflation = new(d.S16(p + 0x54), d.S16(p + 0x56), d.S16(p + 0x58), d.S16(p + 0x5a));
        WindowFlags = (byte)(bits >> 1 & 1 | bits << 1 & 2 | bits >> 2 & 4 | (ContentInflation != default ? 8 : 0)); FrameSizes = [d.U16(p + 0x5c), d.U16(p + 0x5e), d.U16(p + 0x60), d.U16(p + 0x62)];
        if (WindowKind is LayoutWindowKind.Horizontal or LayoutWindowKind.HorizontalNoContent) { if (WindowKind == LayoutWindowKind.HorizontalNoContent) FrameSizes[0] = (ushort)((int)Values[8] - FrameSizes[1]); Values[9] = FrameSizes[2]; }
        long content = p + d.U32(p + 0x68), ownContent = own.At + own.File.Data.U32(own.At + 0x68); Corners = d.Bytes(content, 16).ToArray(); TextureCoordinates = LayoutBuilder.Coordinates(d, content + 0x14, Math.Min((int)d.U8(content + 0x12), 3));
        int count = d.U8(p + 0x64); long table = p + d.U32(p + 0x6c); var frames = new LayoutWindowFrame[count]; Frames = frames; _materials = new LayoutMaterial[1 + count]; _materials[0] = LayoutBuilder.Material(own, ownContent + 0x10, other, other != null ? (int)other.File.Data.U32(other.At + 0x68) + 0x10 : 0, a);
        for (int i = 0; i < count; i++)
        {
            var o = own.File.Data; long? ownFrame = i < o.U8(own.At + 0x64) ? own.At + o.U32(own.At + o.U32(own.At + 0x6c) + 4 * i) : null; int otherFrame = other != null ? (int)other.File.Data.U32(other.At + other.File.Data.U32(other.At + 0x6c) + 4 * i) : 0;
            frames[i] = new(d.U8(p + d.U32(table + 4 * i) + 2), _materials[1 + i] = LayoutBuilder.Material(own, ownFrame, other, otherFrame, a));
        }
    }
    internal override void SetCornerColor(int element, byte value) { if (element >= 16) throw new ResourceLoadException(NoColor); Corners[element] = value; }
    internal override byte GetCornerColor(int element) => element < 16 ? Corners[element] : (byte)255;
    /// <summary>The sizes of the frame as animations number them: above, below, left, right (0x710003c25c). There is nothing below 0.</summary>
    internal void SetFrameSize(int target, float value) { if (target < 4) FrameSizes[target switch { 0 => 2, 1 => 3, 2 => 0, _ => 1 }] = (ushort)Math.Max(float.IsNaN(value) ? 0 : (int)value, 0); }
}

/// <summary>Moves of the single letters of a text: a delay between them and how long one takes, and up to 10 curves.</summary>
public sealed class LayoutLetterMoves
{
    /// <summary>The part of the animation where the text is now, and how many frames it takes. Animations change them.</summary>
    public float Offset { get; internal set; } public float Width { get; internal set; }
    public byte LoopKind { get; internal init; } public byte VerticalOrigin { get; internal init; }
    /// <summary>In files of version 8 on.</summary>
    public LayoutVector2 Origin { get; internal init; } public byte FixedSpace { get; internal init; }
    public IReadOnlyList<LayoutCurve> Curves { get; internal init; } = [];
    internal byte[] Head = [];
}

/// <summary>A text (nn::ui2d::TextBox 0x7100aa4c60, eui::TextBoxEx).</summary>
public sealed class LayoutTextPane : LayoutPane
{
    private readonly LayoutMaterial[] _material; internal readonly byte[] Colors;
    /// <summary>The text that stands in the layout. It is shown if there is no message for <see cref="MessageLabel"/>.</summary>
    public string Text { get; }
    /// <summary>The name of the message as it stands in the file. By its first letter it says how <see cref="MessageLabel"/> is found.</summary>
    public string? TextId { get; }
    /// <summary>
    /// The label of its message in the messages of the menu, or null if the program sets the text (eui::CreateLayoutItemUniqueName 0x7100d2d7e0). Without an id, or with "*…", it is the way to the pane
    /// through the parts panes with "-" between the names. "=…" is a way to another pane, "%…" the label itself. All others ("@…") have none.
    /// </summary>
    public string? MessageLabel { get; }
    public LayoutColor TopColor => new(Colors[0], Colors[1], Colors[2], Colors[3]); public LayoutColor BottomColor => new(Colors[4], Colors[5], Colors[6], Colors[7]);
    /// <summary>The name of the font in the file. The game asks its table of fonts for it (<see cref="Fonts"/>).</summary>
    public string FontName { get; }
    /// <summary>The size of the letters. If <see cref="IsFontSizeRelative"/> it is a multiple of the font's own size.</summary>
    public LayoutVector2 FontSize { get; } public bool IsFontSizeRelative { get; }
    public float LineSpace { get; } public float CharacterSpace { get; }
    /// <summary>The settings as the game keeps them. Bits 0 and 1: how lines lie to each other. 3: has a shadow. Then some of <see cref="FileFlags"/> in other places.</summary>
    public ushort TextFlags { get; }
    public ushort FileFlags { get; }
    public bool HasShadow => (TextFlags & 8) != 0;
    /// <summary>How the lines lie to each other: 0 by the position, 1 left, 2 centre, 3 right.</summary>
    public int LineAlignment => TextFlags & 3;
    /// <summary>Where the text is in the pane, in the bits of <see cref="LayoutPane.BasePosition"/>.</summary>
    public byte TextPosition { get; }
    public float Italic { get; }
    public LayoutVector2 ShadowOffset { get; } public LayoutVector2 ShadowScale { get; } public LayoutColor ShadowTopColor { get; } public LayoutColor ShadowBottomColor { get; } public float ShadowItalic { get; }
    /// <summary>For up to 16 lines how far each is moved and how much wider it may be. Null if it has none.</summary>
    public IReadOnlyList<float>? LineOffsets { get; } public IReadOnlyList<float>? LineWidths { get; }
    public LayoutLetterMoves? LetterMoves { get; }
    public LayoutMaterial Material => _material[0];
    public override IReadOnlyList<LayoutMaterial> Materials => _material;

    internal LayoutTextPane(LayoutPaneKind kind, LayoutBlock own, LayoutBlock? other, LayoutBuildArguments a) : base(kind, own, a)
    {
        // the text, the position and the shadow may come from another block than the rest
        LayoutBlock all = own, text = own, place = own, shade = own; int usage = a.PaneUsage; if (other != null) if (usage == 0 && a.MaterialUsage == 0) all = text = place = shade = other; else { if ((usage & 1) != 0) text = other; if ((usage & 2) != 0) place = other; if ((usage & 4) != 0) shade = other; }
        var d = all.File.Data; long p = all.At; var s = shade.File.Data; long q = shade.At; var t = text.File.Data; ushort f = d.U16(p + 0x5e); FileFlags = f; Colors = d.Bytes(p + 0x68, 8).ToArray(); TextPosition = place.File.Data.U8(place.At + 0x5c); CharacterSpace = d.F32(p + 0x78); LineSpace = d.F32(p + 0x7c); Italic = d.F32(p + 0x60);
        TextFlags = (ushort)(place.File.Data.U8(place.At + 0x5d) & 3 | (s.U16(q + 0x5e) & 1) << 3 | (f & 4) << 2 | (f & 8) << 2 | (f & 0x10) << 3 | (f & 0x20) << 3 | (f & 0x100) << 1 | (f & 0x200) << 1 | (f & 0x400) << 1 | (f & 0x800) << 1 | f & 0x2000 | (f & 0x4000) << 1);
        ShadowOffset = s.Vector2(q + 0x84); ShadowScale = s.Vector2(q + 0x8c); ShadowTopColor = s.Color(q + 0x94); ShadowBottomColor = s.Color(q + 0x98); ShadowItalic = s.F32(q + 0x9c);
        if ((f & 0x40) != 0 && d.U32(p + 0xa0) is > 0 and var lines) { int n = Math.Min((int)d.U8(p + lines), 16); long at = p + lines + 1; LineOffsets = [.. d.Floats(at, n), .. new float[16 - n]]; LineWidths = [.. d.Floats(at + 4 * n, n), .. new float[16 - n]]; }
        if ((f & 0x10) != 0 && d.U32(p + 0xa4) is > 0 and var moves) LetterMoves = ReadMoves(d, p + moves, a.Layout.File.Version);
        FontName = all.File.FontName(d.U16(p + 0x5a)); FontSize = d.Vector2(p + 0x70); IsFontSizeRelative = (f & 0x1000) != 0; _material = [LayoutBuilder.Material(own, own.At + 0x58, other, 0x58, a)];
        if (t.U32(text.At + 0x80) is > 0 and var id) TextId = t.Text(text.At + id); int length = Math.Max(t.U16(text.At + 0x56) / 2 - 1, 0); Text = new(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, char>(t.Bytes(text.At + t.U32(text.At + 0x64), 2 * length))); if (Text is ['\0', ..]) Text = "";
        MessageLabel = LayoutBuilder.MessageLabel(TextId, this);
    }
    private static LayoutLetterMoves ReadMoves(LayoutData d, long p, uint version)
    {
        bool extended = version >> 16 > 0x800; long at = p + (extended ? 0x20 : 0xc); int count = d.U8(p + 10) == 0 ? 0 : d.U8(at + 4);
        return new() { Offset = d.F32(p), Width = d.F32(p + 4), LoopKind = d.U8(p + 8), VerticalOrigin = d.U8(p + 9), Origin = extended ? d.Vector2(p + 0xc) : default, FixedSpace = extended ? d.U8(p + 0x14) : (byte)0, Curves = [.. Enumerable.Range(0, count).Select(i => new LayoutCurve(d, at + d.U32(at + 8 + 4 * i), LayoutAnimationKinds.PaneTransform))] };
    }
    internal override void SetCornerColor(int element, byte value) { if (element >= 16) throw new ResourceLoadException(NoColor); Colors[(element >> 3) * 4 + element % 4] = value; }
    internal override byte GetCornerColor(int element) => element < 16 ? Colors[(element >> 3) * 4 + element % 4] : (byte)255;
}

/// <summary>Shows another layout in this one (nn::ui2d::Parts 0x7100aa4938). The panes of the other layout are its children, it stands in for their root.</summary>
public sealed class LayoutPartsPane : LayoutPane
{
    /// <summary>The layout that it shows.</summary>
    public Layout? Inner { get; internal set; }
    internal LayoutPartsPane(LayoutBlock own, LayoutBuildArguments a) : base(LayoutPaneKind.Parts, own, a) { }
}

public enum LayoutAlignment : byte { Center, /// <summary>Left or top.</summary>
    Start, /// <summary>Right or bottom.</summary>
    End, /// <summary>The one in the middle takes the space that is left.</summary>
    ExtendMiddle }

/// <summary>Puts its children in a row (eui::AlignPane 0x7100aa4b3c for a block of its own, 0x71022a93d8 for "AlignOn").</summary>
public sealed class LayoutAlignPane : LayoutPane
{
    public LayoutAlignment Alignment { get; }
    /// <summary>Bit 0: from above to below. 1: made from a block of its own. 2: "AlignCapture". 4: the ones at the edges are extended.</summary>
    public byte AlignFlags { get; }
    public bool IsVertical => (AlignFlags & 1) != 0; public bool ExtendsEdge => (AlignFlags & 0x10) != 0;
    /// <summary>The space between two of them.</summary>
    public float Margin { get; }
    internal LayoutAlignPane(LayoutBlock own, LayoutBuildArguments a) : base(LayoutPaneKind.Align, own, a)
    {
        var d = own.File.Data; int flags = 0;
        if (own.Kind == LayoutBlockKind.Align)
        {
            Margin = d.F32(own.At + 0x58); flags = d.U8(own.At + 0x5c) << 4 | d.U8(own.At + 0x5d) & 1 | 2; Alignment = d.U32(own.At + 0x54) switch { 0 => LayoutAlignment.Start, 2 => LayoutAlignment.End, _ => LayoutAlignment.Center };
            if (FindExtraData("AlignExtendMiddle") != null) Alignment = LayoutAlignment.ExtendMiddle;
        }
        else
        {
            if (FindExtraData("AlignOn") is { } h) Alignment = h.Text switch { "Left" => LayoutAlignment.Start, "Right" => LayoutAlignment.End, _ => LayoutAlignment.Center };
            else if (FindExtraData("VerticalAlignOn") is { } v) { flags = 1; Alignment = v.Text switch { "Top" => LayoutAlignment.Start, "Bottom" => LayoutAlignment.End, _ => LayoutAlignment.Center }; }
            if (FindExtraData("AlignExtendEdge") != null) flags |= 0x10; if (FindExtraData("AlignDefaultMargin") is { } m) Margin = m.Data.Length >= 4 ? m.GetFloat(0) : 0;
        }
        if (FindExtraData("AlignCapture") != null) flags |= 4; AlignFlags = (byte)flags;
    }
}
