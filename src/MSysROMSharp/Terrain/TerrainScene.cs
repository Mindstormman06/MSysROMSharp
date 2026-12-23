using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using MSysROMSharp.Compression;
using MSysROMSharp.Hashing;
using F = MSysROMSharp.GameFloat;

namespace MSysROMSharp.Terrain;

/// <summary>
/// The ground of a place (.tscb), as tera::Scene::loadBinaryTerrainScene (0x7100dcd690) reads it: which kinds of image there are, the materials, and a tree of
/// square areas. The images are in other files, which the game loads one by one as the player comes near: <see cref="FileSystem.ResourceSystem.LoadTerrainImages"/>.
/// </summary>
public sealed class TerrainScene
{
    /// <summary>Path without the extension: where the images are.</summary>
    public string Path { get; }
    /// <summary>world_scale: what x and z of the file count in the world.</summary>
    public float WorldScale { get; }
    /// <summary>height_scale: between the lowest and the highest height there can be.</summary>
    public float HeightScale { get; }
    /// <summary>knot_level</summary>
    public int KnotLevel { get; }
    /// <summary>The middle of the root area, before <see cref="WorldScale"/>.</summary>
    public float CenterX { get; private set; }
    public float CenterZ { get; private set; }
    /// <summary>A side of the root area, before <see cref="WorldScale"/>.</summary>
    public float Size { get; private set; }
    /// <summary>The height that a texel of 0 stands for.</summary>
    public float MinHeight { get; }
    /// <summary>The height that a texel of 65535 stands for.</summary>
    public float MaxHeight { get; }
    public IReadOnlyList<TerrainImageInfo> ImageInfos => _infos;
    public IReadOnlyList<TerrainMaterial> Materials { get; }
    public TerrainArea? Root { get; private set; }
    /// <summary>All areas: level after level, and in each of them those of a parent together.</summary>
    public IReadOnlyList<TerrainArea> Areas { get; }
    /// <summary>For every level, how many areas there are up to it.</summary>
    public IReadOnlyList<int> AreaCounts { get; }

    private readonly List<TerrainImageInfo> _infos = []; private readonly ReadOnlyMemory<byte> _file; private int _serial;
    private const int MostInfos = 8, MostMaterials = 128, NameLength = 10;

    public TerrainScene(string path, ReadOnlyMemory<byte> file)
    {
        int dot = path.LastIndexOf('.'); Path = dot < 0 ? path : path[..dot];
        ResourceLoadException Bad(string why) => new($"Terrain scene '{path}': {why}");
        try
        {
            if (!file.Span.StartsWith("TSC"u8)) throw Bad("not a .tscb file");
            if (file.Span[3] == 'Z')
            {
                file = ZstdResource.Decompress(file.Span[0x10..], null, out _, out _);       // 0x710243c478
                if (!file.Span.StartsWith("TSC"u8)) throw Bad("not a .tscb file");
            }
            if (file.Span[3] != 'B' || file.Span[4] != 0xc || file.Span[5] >= 8) throw Bad("the game does not know the version");
            if (U32(file, 8) != 1) file = Turn(file);
            _file = file; int minor = file.Span[5];

            (WorldScale, HeightScale, KnotLevel) = (Float(0x10), Float(0x14), (byte)U32(0x3c));
            float x = Float(0x50), z = Float(0x54); (CenterX, CenterZ, Size) = (x, z, Float(0x58));
            // tera::Scene::setScale (0x710243b870) does nothing if both are 1, which they are before; the highest is then still 0
            if ((F)WorldScale != 1f || (F)HeightScale != 1f) MaxHeight = (F)0f + HeightScale;

            for (int i = 0, list = At(0x70); i < Count(0x30); i++) ReadInfo(Entry(list, i));
            CalculateOffsets();
            int materials = Count(0x34); if (materials > MostMaterials) throw Bad($"{materials} materials, more than the game has room for");
            var all = new TerrainMaterial[materials]; Materials = all;
            for (int i = 0, list = At(0x74); i < materials; i++)
            {
                int o = Entry(list, i); all[i] = new(i, (int)U32(o), Float(o + 0x10), Float(o + 0x14), Float(o + 0x20), Float(o + 0x24), Float(o + 0x2c), new(Float(o + 0x30), Float(o + 0x34), Float(o + 0x38)));
            }
            bool sort = Update(minor); int areas = Count(0x38); if (sort && areas == 0) throw Bad("an old scene without areas, which the game can't load");
            for (int i = 0, list = At(0x78); i < areas; i++)
            {
                int o = Entry(list, i); F scale = WorldScale, u = (F)Float(o) * scale + (F)CenterX * scale + 0f, v = (F)Float(o + 4) * scale + (F)CenterZ * scale + 0f;
                var area = GetArea(Float(o + 8), u, v) ?? throw Bad("an area is larger than the ground"); (CenterX, CenterZ) = (x, z);
                area.Name = Text(At(o + 0x60), NameLength); area.IsVisible = (U32(o + 0x40) & 1) != 0; ReadImages(area, At(o + 0x64), Count(o + 0x20));
            }
            if (sort) SortImages(Root!);
            (Areas, AreaCounts) = Number();
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException) { throw new ResourceLoadException($"Terrain scene '{path}' is broken: a part goes outside of it", e); }
    }

    private static uint U32(ReadOnlyMemory<byte> f, int o) => BinaryPrimitives.ReadUInt32LittleEndian(f.Span[o..]);
    private uint U32(int o) => U32(_file, o);
    private float Float(int o) => BinaryPrimitives.ReadSingleLittleEndian(_file.Span[o..]);
    private int Count(int o) => U32(o) is var n && n <= _file.Length ? (int)n : throw new ArgumentOutOfRangeException(nameof(o));
    /// <summary>What a place points to, counted from itself. 0: nothing.</summary>
    private int At(int o) => U32(o) is 0 ? 0 : checked(o + (int)U32(o));
    private int Entry(int list, int i) => list != 0 && At(list + 4 * i) is var o and not 0 ? o : throw new ArgumentOutOfRangeException(nameof(list));
    private string Text(int o, int most)
    {
        if (o == 0) return ""; var s = _file.Span[o..]; int end = s.IndexOf((byte)0); if (end < 0) throw new ArgumentOutOfRangeException(nameof(o));
        return Encoding.UTF8.GetString(s[..Math.Min(end, most)]);
    }

    /// <summary>tera::ResTerrainScene::reverseEndianInplace: the whole file four bytes at a time, but for the first two words.</summary>
    private static ReadOnlyMemory<byte> Turn(ReadOnlyMemory<byte> file)
    {
        var d = file.ToArray(); uint size = BinaryPrimitives.ReverseEndianness(U32(file, 0xc)); if (size > d.Length - 0x10) throw new ArgumentOutOfRangeException(nameof(file));
        for (int o = 8; o < 0x10 + (int)size; o += 4) d.AsSpan(o, 4).Reverse();
        return d;
    }

    private static TerrainImageType Kind(uint value) => (TerrainImageType)(value >> 8 & 0x1f | value >> 8 & 0xe0);

    private void ReadInfo(int o)
    {
        var type = Kind(U32(o)); if (type == TerrainImageType.None) return;
        var info = Find(type); if (info == null) { if (_infos.Count == MostInfos) throw new ResourceLoadException("Broken terrain scene: more kinds of images than the game has room for"); _infos.Add(info = new(type, _infos.Count)); }
        info.FormatNumber = (byte)U32(o + 0x1c); info.SetSize((int)U32(o + 0x10), (int)U32(o + 0x14), (int)U32(o + 0x18));
        info.ArchiveLevel = (int)U32(o + 0x20) & 3; info.IsNearest = (U32(o + 0x24) & 1) != 0;
        uint f = U32(o + 0x50); bool Is(int bit) => (f >> bit & 1) != 0;
        (info.IsCompressed, info.IsRearranged, info.HasFiles, info.IsRolledOut, info.IsSizePreferential) = (Is(0), Is(1), Is(2), Is(3), Is(4));
        (info.IsResidential, info.IsAttachedToTmb, info.AffectsVertexPositions, info.IsEditable, info.IsReadByVertexShader, info.IsReadByFragmentShader) = (Is(5), Is(6), Is(7), Is(8), Is(9), Is(10));
        int count = Count(o + 0x30); if (count > 3) throw new ResourceLoadException("Broken terrain scene: a kind of image is made from more others than the game has room for");
        var from = new TerrainImageType[count]; for (int i = 0; i < count; i++) from[i] = Kind(U32(o + 0x34 + 4 * i)); info.Dependencies = from;
        info.ClearColor = new(Float(o + 0x40), Float(o + 0x44), Float(o + 0x48), Float(o + 0x4c));
        info.Name = Text(At(o + 0x60), 15); info.Extension = Text(At(o + 0x64), 15); int wide = At(o + 0x68), n = 0;
        if (wide != 0) while (BinaryPrimitives.ReadUInt16LittleEndian(_file.Span[(wide + 2 * n)..]) != 0) n++;
        info.DisplayName = Encoding.Unicode.GetString(_file.Span.Slice(wide, 2 * Math.Min(n, 15)));
        if (At(o + 0x6c) is var c and not 0) info.Resource = Enum.GetValues<TerrainImageResource>().Cast<TerrainImageResource?>().FirstOrDefault(r => r.ToString() == Text(c, int.MaxValue));
    }

    /// <summary>The kind of image, or null.</summary>
    public TerrainImageInfo? Find(TerrainImageType type) => _infos.Find(i => i.Type == type);

    /// <summary>tera::SceneImageInfo::calcOffsets, 0x7100fc15f4.</summary>
    private void CalculateOffsets() { foreach (var i in _infos) { i.CalculateOffsets(); i.DependencyIndices = i.Dependencies.Select(t => _infos.FindIndex(x => x.Type == t)).ToArray(); } }

    /// <summary>tera::Scene::initializeImageResources, 0x710243b8cc: what scenes of older versions do not say. False if there is nothing to do; the scenes of the game are all of the latest, 7.</summary>
    private bool Update(int minor)
    {
        if (minor >= 7) return false;
        TerrainImageInfo Need(TerrainImageType t) => Find(t) ?? throw new ResourceLoadException("Broken terrain scene: one of an old version has to have heights, materials and normals");
        if (minor == 0) foreach (var i in _infos) i.IsNearest = i.Type == TerrainImageType.Material;
        if (minor < 2) foreach (var i in (TerrainImageInfo[])[Need(TerrainImageType.Height), Need(TerrainImageType.Material), Need(TerrainImageType.Normal)]) i.IsResidential = i.IsAttachedToTmb = true;
        if (minor < 3 && Find(TerrainImageType.Water) is { } water) water.Resource = TerrainImageResource.WaterMapResource;
        if (minor < 4) foreach (var i in _infos) if (i.Type is TerrainImageType.Height or TerrainImageType.Water) i.AffectsVertexPositions = true;
        if (minor < 5) foreach (var i in _infos) { i.IsEditable = i.Type != TerrainImageType.Normal; if (i.Type == TerrainImageType.Water) i.ClearColor = new(0, 0.5f, 0.5f, 0); }
        if (minor < 6) foreach (var i in _infos) { i.IsReadByVertexShader = i.Type is TerrainImageType.Height or TerrainImageType.Water; i.IsReadByFragmentShader = true; }
        CalculateOffsets(); return true;
    }

    /// <summary>The offsets of cTileOffsetArray (0x71038791bc), by child. The last is for none.</summary>
    private static ReadOnlySpan<float> OffsetX => [-0.5f, 0.5f, -0.5f, 0.5f, 0];
    private static ReadOnlySpan<float> OffsetZ => [-0.5f, -0.5f, 0.5f, 0.5f, 0];

    /// <summary>
    /// The area of a size at a place, made with all it needs above it if it is not there yet: tera::Scene::createAreaTiles, 0x7100dce2dc. The first area is the
    /// root; a place outside of it puts a larger root around.
    /// </summary>
    private TerrainArea? GetArea(F size, F x, F z)
    {
        F scale = WorldScale, cx = CenterX, cz = CenterZ, one = (F)1f / scale; x = one * (x - (scale * cx + 0f)); z = one * (z - (scale * cz + 0f));
        if (Root == null)
        {
            Size = size; Root = Make(null, 4, 0);
            static F Middle(F size, F at) { F t = (F)MathF.Abs(at) <= 1.9073486e-06f ? 0f : at; t /= size; int n = (int)(float)t; if (t < 0f && t != (float)n) n = unchecked(n - 1); return size * 0.5f + (F)(float)n * size; }
            (CenterX, CenterZ) = (Middle(size, x), Middle(size, z)); return Root;
        }
        bool Inside(F cx, F cz, F half) => cx - half <= x && x < cx + half && cz - half <= z && z < cz + half;
        var a = Root; int steps = 0;
        for (; ; steps++)
        {
            F half = (F)Size * 0.5f; if (Inside(cx, cz, half)) break;
            if (steps == 300) throw new ResourceLoadException("Broken terrain scene: an area is nowhere");       // it would go on until the memory is full
            F left = cx - half, top = cz - half; int child = (x < left ? 1 : 0) | (z < top ? 2 : 0);
            CenterX = cx + (left <= x ? half : -half); CenterZ = cz + (top <= z ? half : -half); Size = (F)Size + Size;
            var above = Make(null, 4, 0); a.Parent = above; a.ChildIndex = child; above.ChildList[child] = a; a = above; (cx, cz) = (CenterX, CenterZ);
        }
        Root = a; F side = Size, px = cx, pz = cz, wide = side;
        for (int left = 0xffff; left != 0; left--)
        {
            int child = (px <= x ? 1 : 0) | (pz <= z ? 2 : 0); if (a.ChildList[child] is not { } next) break;
            wide *= 0.5f; pz += wide * OffsetZ[child]; px += wide * OffsetX[child]; a = next;
        }
        int depth = a.Depth; side /= (float)(1 << depth);
        if (side <= size) { do { side += side; if (size < side) return a; a = a.Parent; } while (a != null); return null; }
        if (a.Parent is { } parent)
        {
            cz = side * OffsetZ[a.ChildIndex] + CenterZ; cx = side * OffsetX[a.ChildIndex] + CenterX; F larger = side;
            for (var p = parent; p.Parent != null; p = p.Parent) { larger += larger; cz += larger * OffsetZ[p.ChildIndex]; cx += larger * OffsetX[p.ChildIndex]; }
        }
        int Child(F half) => Inside(cx, cz, half) ? (cx <= x ? 1 : 0) | (cz <= z ? 2 : 0) : 4;
        for (steps = 0; size + size < side; steps++)
        {
            if (steps == 300) throw new ResourceLoadException("Broken terrain scene: an area has no size");
            side *= 0.5f; int child = Child(side); a = Make(a, child, ++depth); cx += side * OffsetX[child]; cz += side * OffsetZ[child];
        }
        return Make(a, Child(side * 0.5f), depth + 1);
    }

    /// <summary>A new area with the name it has if the file gives none: tera::Area::setNameAndHash, 0x7100dceb54. If the parent has that child, it is outside of the tree.</summary>
    private TerrainArea Make(TerrainArea? parent, int child, int depth)
    {
        int serial = _serial++, whole = (int)Size; var a = new TerrainArea();
        if (parent != null) { if (child == 4 || parent.ChildList[child] != null) return a; a.Parent = parent; a.ChildIndex = child; parent.ChildList[child] = a; }
        a.Serial = serial; a.Depth = depth & 15; uint path = (uint)a.ChildIndex & 3; int above = 0;
        for (var p = a.Parent; p != null; p = p.Parent) path |= ((uint)p.ChildIndex & 3) << (2 * ++above & 31);
        string name = $"{BitOperations.PopCount(unchecked((uint)((-whole & whole) - 1))) & 0x3f:X}{above:X}{path:X8}"; a.Name = name[..Math.Min(name.Length, NameLength)]; return a;
    }

    /// <summary>0x710243c854 and tera::Area's list of images, 0x7100dce170.</summary>
    private void ReadImages(TerrainArea area, int list, int count)
    {
        var images = new TerrainAreaImage[count];
        for (int i = 0; i < count; i++)
        {
            int o = Entry(list, i); var info = Find(Kind(U32(o))); short low = 0, high = 0;
            if (info?.HasBounds == true) { F min = (F)Float(o + 0x20) * 16384f, max = (F)Float(o + 0x24) * 16384f; low = Short(min, min < 0f ? -1 : 0); high = Short(max, max >= 0f ? 1 : 0); }
            images[i] = new() { Info = info, IsEdited = (U32(o + 4) >> 16 & 1) != 0, RawMin = low, RawMax = high }; area.ImageMask |= 1u << ((info?.Index ?? -1) & 31);
        }
        area.ImageList = images;
        // 0x7102ad0f34: away from the middle of the image, to whole steps
        static short Short(F v, int away) { int n = (int)(float)v; if (v != (float)n) n = unchecked(n + away); return (short)Math.Clamp(n, short.MinValue, short.MaxValue); }
    }

    /// <summary>tera::Area::setImageResources, 0x7101196334: the images in the order of the kinds.</summary>
    private static void SortImages(TerrainArea area)
    {
        var last = new TerrainAreaImage?[MostInfos]; uint mask = 0; int n = 0;
        foreach (var i in area.ImageList) { if (i.Info == null) throw new ResourceLoadException("Broken terrain scene: one of an old version has an image of an unknown kind"); last[i.Info.Index] = i; mask |= 1u << i.Info.Index; }
        area.ImageMask = mask; foreach (var i in last) if (i != null) area.ImageList[n++] = i;
        foreach (var c in area.ChildList) if (c != null) SortImages(c);
    }

    /// <summary>tera::Scene::initializeAreas_, 0x7100dcf614.</summary>
    private (TerrainArea[], int[]) Number()
    {
        if (Root == null) return ([], new int[16]);
        int levels = 0, count = 0; Levels(Root, 0); var counts = new int[16]; var all = new List<TerrainArea>();
        for (int i = 0; i < 16; i++) { if (i <= levels) Level(Root, i); counts[i] = (ushort)count; }
        return (all.ToArray(), counts);
        void Levels(TerrainArea a, uint path)
        {
            a.Depth = a.Parent == null ? 0 : a.Parent.Depth + 1 & 15; levels = Math.Max(levels, a.Depth); a.Path = path | (uint)a.ChildIndex & 3;
            foreach (var c in a.ChildList) if (c != null) Levels(c, a.Path << 2);
        }
        void Level(TerrainArea a, int level)
        {
            if (a.Depth == level) { a.Index = (ushort)count++; all.Add(a); return; }
            foreach (var c in a.ChildList) if (c != null) Level(c, level);
        }
    }

    /// <summary>The height, before the world's, that a texel of an image of heights stands for (game::terrain::SceneResourceAccessor::getHeightMapData, 0x7101667cc0).</summary>
    public float GetHeight(ushort texel) => (F)MinHeight + ((F)MaxHeight - MinHeight) * ((F)(float)texel / 65535f);
    public override string ToString() => $"{Path}: {Areas.Count} areas";
}
