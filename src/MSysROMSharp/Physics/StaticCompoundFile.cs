using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace MSysROMSharp.Physics;

/// <summary>
/// A body of the ground: a hknpCompoundShape, on a layer, in a group. Sensors only notice things.
/// <para>Layer: The number of the layer: of entities, or of sensors.</para>
/// </summary>
public readonly record struct StaticCompoundBody(HavokValue Shape, bool IsSensor, byte Group, int Layer);

/// <summary>
/// Bodies that move together, and where they start. Angles in radians, around X first, then Y, then Z.
/// <para>Id: Water names a group by it.</para>
/// <para>Hash: The GroupGUID of the placement group (see /PhiveHeader/PlacementGroups of a map) that moves the bodies, 0 if they are fixed.</para>
/// <para>BoxCount, FallCount, CylinderCount: how many boxes, falls and cylinders of water are in the group.</para>
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct StaticCompoundGroup(Vector3 Translation, Vector3 Rotation, ushort Id, ushort BoxCount, ushort FallCount, ushort CylinderCount, ulong Hash);

/// <summary>
/// The part of the ground that belongs to an object of the map.
/// <para>FirstInstance: The first of its <see cref="StaticCompoundFile.Instances"/>, -1 if it has none.</para>
/// <para>Hash: The hash of the object.</para>
/// <para>SRTHash: The SRTHash that the object had in the map when the ground was baked. The game does not look at it.</para>
/// <para>GroupId: The <see cref="StaticCompoundGroup.Id"/> of the group; the game takes the low 16 bits (0x710063d3b0).</para>
/// <para>Group: The number of the group in <see cref="StaticCompoundFile.Groups"/>.</para>
/// <para>IsLinked: Not 0: the game sets the instances up along with the object (0x7100751610).</para>
/// <para>Reserved1A, Padding: always 0, and not read.</para>
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct StaticCompoundActor(int FirstInstance, int LastInstance, ulong Hash, uint SRTHash, int GroupId, ushort Group, byte Reserved1A, byte IsLinked, uint Padding);

/// <summary>
/// A part of a <see cref="StaticCompoundBody"/>.
/// <para>Index: Its own number, which is also the shape tag of the child in the hknpCompoundShape.</para>
/// <para>EnableThreshold: The game turns an instance on while the level that its object asks for is below this (0x710075170c).</para>
/// <para>Actor: The number of its <see cref="StaticCompoundActor"/>.</para>
/// <para>ShapeInstance: The number of the instance in the hknpCompoundShape.</para>
/// <para>FirstMaterial, MaterialCount: Its part of <see cref="StaticCompoundFile.Materials"/> and <see cref="StaticCompoundFile.HitMasks"/>. The shape tag of the child counts from the first.</para>
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 2)]
public readonly record struct StaticCompoundInstance(int Index, byte IsSensor, sbyte Layer, byte SubLayer, byte EnableThreshold, ushort Actor, ushort ShapeInstance, int FirstMaterial, int MaterialCount);

/// <summary>Which way the water in a box flows (0x710231a6dc).</summary>
public enum StaticCompoundFlow : ushort
{
    /// <summary>Along Z.</summary>
    Straight,
    /// <summary>Round a bend: along Z where it comes in, then more and more along X.</summary>
    TurnToX,
    /// <summary>Round a bend: along Z where it comes in, then more and more against X.</summary>
    TurnFromX,
}

/// <summary>
/// Water in a box. It is around the middle, but its top is at the height of the translation.
/// <para>FlowSpeed: How fast it flows.</para>
/// <para>Material: See <see cref="ShapeMaterial.Material"/>. From 0x37 on: none.</para>
/// <para>Hash: The hash of an object of the map, or 0.</para>
/// <para>PlacementGroup: The GroupGUID of the placement group that moves the water, 0 if it is fixed.</para>
/// <para>Reserved08: always 1 in the game's files. Padding34: always 0. The game does not look at them.</para>
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct StaticCompoundWaterBox(ushort GroupId, StaticCompoundFlow Flow, float FlowSpeed, float Reserved08, Vector3 Size, Vector3 Rotation, Vector3 Translation, uint Material, uint Padding34, ulong Hash, ulong PlacementGroup);

/// <summary>
/// Water in a cylinder, as wide as X and Z of the size say. The first part is as in <see cref="StaticCompoundWaterBox"/>, but the game does not look at
/// the flow in it (always 0).
/// <para>CenterHeight: How high the surface is in the middle, against the edge: below 0 it is a funnel.</para>
/// <para>RadialSpeed: How fast it flows away from the middle; below 0 towards it.</para>
/// <para>SwirlSpeed: How fast it flows around the middle, clockwise as seen from above.</para>
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct StaticCompoundWaterCylinder(ushort GroupId, StaticCompoundFlow Flow, float FlowSpeed, float Reserved08, Vector3 Size, Vector3 Rotation, Vector3 Translation, uint Material, uint Padding34, ulong Hash, ulong PlacementGroup,
    float CenterHeight, float RadialSpeed, float SwirlSpeed, uint Padding54);

/// <summary>
/// Falling water. The game makes three to four shapes of one, see <see cref="StaticCompoundFallShapes"/>. The first part is as in
/// <see cref="StaticCompoundWaterBox"/>, for the water above the fall; the game does not look at Flow, and takes a FlowSpeed of at least 0.5.
/// <para>FallHeight: How far the water falls.</para>
/// <para>EdgeLength: How far the edge reaches, at least 0.1.</para>
/// <para>Thickness: How thick the falling water is.</para>
/// <para>Angle: How far the fall is tilted.</para>
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct StaticCompoundWaterFall(ushort GroupId, StaticCompoundFlow Flow, float FlowSpeed, float Reserved08, Vector3 Size, Vector3 Rotation, Vector3 Translation, uint Material, uint Padding34, ulong Hash, ulong PlacementGroup,
    float FallHeight, float EdgeLength, float Thickness, float Angle);

/// <summary>
/// A place of a field of heights (phive::ExtShapeHeightField, 0x71023ee404).
/// <para>Height: From 0, the bottom of the field, to 65535, its top.</para>
/// <para>FlowX, FlowZ: The flow, from 0 (-1) to 65535 (1).</para>
/// <para>Flags: 0x80: there is nothing at this place. The game does not look at the others.</para>
/// <para>Material: The number of the material in the list of the field.</para>
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 2)]
public readonly record struct HeightFieldPlace(ushort Height, ushort FlowX, ushort FlowZ, byte Flags, byte Material)
{
    public bool IsHole => (Flags & 0x80) != 0;
}

/// <summary>
/// A field for the wide water of the map ("TeraWater"): Width * Height places in X and Z, spread over the size, around the translation. The place x, z has the
/// number x + z * Width.
/// </summary>
public sealed record StaticCompoundWaterField(Vector3 Size, Vector3 Translation, int Width, int Height, ReadOnlyMemory<byte> PlaceData, ReadOnlyMemory<byte>? BottomData, ReadOnlyMemory<byte>? MaterialData)
{
    public ReadOnlySpan<HeightFieldPlace> Places => MemoryMarshal.Cast<byte, HeightFieldPlace>(PlaceData.Span);
    /// <summary>The height of the ground under the water at every place, as <see cref="HeightFieldPlace.Height"/>. Empty: the water goes down to the bottom of the field.</summary>
    public ReadOnlySpan<ushort> Bottoms => BottomData is { } b ? MemoryMarshal.Cast<byte, ushort>(b.Span) : [];
    public ReadOnlySpan<ShapeMaterial> Materials => MaterialData is { } m ? MemoryMarshal.Cast<byte, ShapeMaterial>(m.Span) : [];
}

/// <summary>Where a <see cref="StaticCompoundExternalMesh"/> is, its layer and sub-layer (of entities). Angles in radians, around X first, then Y, then Z.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct StaticCompoundExternalMeshPlace(Vector3 Scale, Vector3 Rotation, Vector3 Translation, int Layer, uint SubLayer);

/// <summary>A mesh of its own that comes along with the ground. The shape is null if the file has none for it.</summary>
public sealed record StaticCompoundExternalMesh(string Name, StaticCompoundExternalMeshPlace Place, ShapeFile? Shape);

/// <summary>
/// The baked ground of a part of a map (.bphsc): what objects that never move add to the collision, in a few big shapes. As
/// phive::StaticCompoundResource::doCreate_ (0x7100fbb374) loads it.
/// </summary>
public sealed class StaticCompoundFile
{
    private const int Slots = 0x60, MaxGroups = 0x40;

    public string Name { get; }
    public IReadOnlyList<StaticCompoundBody> Bodies { get; } = [];
    /// <summary>All 64, by number. One that is not used has 0xffff as its <see cref="StaticCompoundGroup.Id"/>.</summary>
    public IReadOnlyList<StaticCompoundGroup> Groups { get; }
    public IReadOnlyList<StaticCompoundActor> Actors { get; } = [];
    public IReadOnlyList<StaticCompoundInstance> Instances { get; } = [];
    /// <summary>The materials of all instances, see <see cref="StaticCompoundInstance.FirstMaterial"/>.</summary>
    public IReadOnlyList<ShapeMaterial> Materials { get; } = [];
    public IReadOnlyList<ShapeHitMask> HitMasks { get; } = [];
    public StaticCompoundWaterField? WaterField { get; }
    public IReadOnlyList<StaticCompoundWaterBox> WaterBoxes { get; } = [];
    public IReadOnlyList<StaticCompoundWaterCylinder> WaterCylinders { get; } = [];
    public IReadOnlyList<StaticCompoundWaterFall> WaterFalls { get; } = [];
    public IReadOnlyList<StaticCompoundExternalMesh> ExternalMeshes { get; } = [];
    /// <summary>What the game makes of the <see cref="WaterFalls"/>, by the same numbers.</summary>
    public IReadOnlyList<StaticCompoundFallShapes> WaterFallShapes { get; } = [];
    /// <summary>What the game makes of the <see cref="WaterBoxes"/>, by the same numbers.</summary>
    public IReadOnlyList<StaticCompoundFlatSurface> WaterBoxShapes { get; } = [];
    /// <summary>What the game makes of the <see cref="WaterCylinders"/>, by the same numbers.</summary>
    public IReadOnlyList<StaticCompoundRoundSurface> WaterCylinderShapes { get; } = [];
    /// <summary>The bodies that the game makes of all that is in the file (phive::CreateStaticCompoundBody, 0x7100990b64), in its order.</summary>
    public IReadOnlyList<StaticCompoundRigidBody> RigidBodies { get; } = [];
    /// <summary>The water of each of the <see cref="Groups"/>, by the number of the group. Empty if there is an <see cref="Error"/>.</summary>
    public IReadOnlyList<IReadOnlyList<StaticCompoundGroupWater>> GroupWater { get; } = [];
    /// <summary>The hashes of the water that is in one of the <see cref="Groups"/>, in order, each once.</summary>
    public IReadOnlyList<ulong> WaterHashes { get; } = [];
    /// <summary>Set if the game stops at a shape it cannot load. Then all that comes after it (the water, the external meshes) is missing; it still makes bodies of what came before.</summary>
    public string? Error { get; }

    // the table that the game looks actors up by: 0 is a free place
    private readonly ulong[] _keys = []; private readonly ushort[] _values = [];

    /// <exception cref="ResourceLoadException">The file ends early.</exception>
    public StaticCompoundFile(ReadOnlyMemory<byte> data)
    {
        // the game looks at nothing in the header but the version, the offsets and the sizes
        var h = new PhiveHeader(data); byte version = h.Bytes(6, 1).Span[0]; int sizes = version < 2 ? 0x13c : 0x18c;
        uint Part(int i) => h.U32(0xc + 4 * (i < Slots ? i : 0));
        uint Size(int i) => h.U32(sizes + 4 * (i < Slots ? i : 0));
        uint head = Part(0); int Count(int at) => (int)h.U32(checked((int)head + at));

        var name = h.Bytes(head + 0x4a20, 0x80).Span; int end = name.IndexOf((byte)0); Name = Encoding.UTF8.GetString(end < 0 ? name : name[..end]);
        Groups = h.Table<StaticCompoundGroup>(head + 0x4020, MaxGroups);
        int actors = Count(0x4010), k = 2;
        if (actors > 0) Actors = h.Table<StaticCompoundActor>(Part(1), actors);
        if (version >= 2)
        {
            if (actors > 0) { _keys = h.Table<ulong>(Part(2), checked(actors * 2)); _values = h.Table<ushort>(Part(3), actors * 2); }
            k = 4;
        }
        Instances = h.Table<StaticCompoundInstance>(Part(k), Count(0x4014)); Materials = h.Table<ShapeMaterial>(Part(k + 1), Count(0x4018)); HitMasks = h.Table<ShapeHitMask>(Part(k + 2), Count(0x401c));
        WaterField = Field(h, Part(k + 3), Part(k + 4), Part(k + 5), Part(k + 6));

        int entities = Count(0x4008), sensors = Count(0x400c), all = unchecked(entities + sensors); k += 7; var bodies = new List<StaticCompoundBody>(); Bodies = bodies;
        for (int i = 0; i < all; i++, k++)
        {
            if (k == Slots) { Error = "There are more shapes than places for them"; break; }
            var file = HavokFile.TryLoad(h.Havok(Part(k), Size(k)), out string? error);
            if (file?.RootAs("hknpCompoundShape") is not { } shape) { Error = $"Shape {i}: {error ?? $"{file?.Root?.Type.ToString() ?? "Nothing"} is no hknpCompoundShape"}"; break; }
            if (MemoryMarshal.Read<int>(file.Data.Span[(shape.Offset + 0x5c)..]) < 1) { Error = $"Shape {i} has no instances"; break; }
            bool sensor = i >= entities; int e = sensor ? i - entities : i;
            var at = h.Bytes(head + (sensor ? 0x2000u : 0) + (uint)e * 4, 4).Span; int layer = (sbyte)at[3];
            bodies.Add(new(shape, sensor, at[2], Math.Clamp(layer, 0, sensor ? 0x1f : 0x19)));
        }

        if (Error != null) { RigidBodies = StaticCompoundRigidBodies.Create(this, out _); return; }

        T[] Next<T>(int count) where T : unmanaged => Count(count) > 0 ? h.Table<T>(Part(k++), Count(count)) : [];
        WaterBoxes = Next<StaticCompoundWaterBox>(0x4aa0); WaterCylinders = Next<StaticCompoundWaterCylinder>(0x4aa4); WaterFalls = Next<StaticCompoundWaterFall>(0x4aa8);
        if (version >= 2 && Count(0x4aac) is > 0 and var meshes)
        {
            var list = new List<StaticCompoundExternalMesh>(); var places = h.Table<StaticCompoundExternalMeshPlace>(Part(k++), meshes);
            // the game stays at a place that has nothing, so that no mesh after it has a shape
            for (int i = 0, number = 0; i < meshes; i++) list.Add(Size(k) == 0 ? new($"{Name}_ExternalMesh_{number:000}", places[i], null) : new($"{Name}_ExternalMesh_{number++:000}", places[i], new ShapeFile(h.Havok(Part(k), Size(k++)))));
            ExternalMeshes = list;
        }
        WaterFallShapes = [.. WaterFalls.Select(w => StaticCompoundWater.Fall(w))]; WaterBoxShapes = [.. WaterBoxes.Select(w => StaticCompoundWater.Box(w))]; WaterCylinderShapes = [.. WaterCylinders.Select(w => StaticCompoundWater.Cylinder(w))];
        RigidBodies = StaticCompoundRigidBodies.Create(this, out var water); GroupWater = water;
        if (Groups.Sum(g => g.BoxCount + g.FallCount * 4 + g.CylinderCount) == 0) return;
        var ids = Groups.Select(g => g.Id).ToHashSet();
        WaterHashes = [.. WaterFalls.Select(w => (w.GroupId, w.Hash)).Concat(WaterBoxes.Select(w => (w.GroupId, w.Hash))).Concat(WaterCylinders.Select(w => (w.GroupId, w.Hash))).Where(w => ids.Contains(w.GroupId)).Select(w => w.Hash).Distinct().Order()];
    }

    private static StaticCompoundWaterField? Field(PhiveHeader h, uint at, uint data, uint data2, uint data3)
    {
        var s = h.Bytes(at, 0x50).Span; int w = MemoryMarshal.Read<int>(s[0x18..]), l = MemoryMarshal.Read<int>(s[0x1c..]);
        ulong size = MemoryMarshal.Read<ulong>(s[0x20..]), size2 = MemoryMarshal.Read<ulong>(s[0x28..]), size3 = MemoryMarshal.Read<ulong>(s[0x30..]); uint places = unchecked((uint)(w * l));
        if (w == 0 || l == 0 || size == 0 || places == 0 || size % places != 0) return null;
        return new(MemoryMarshal.Read<Vector3>(s), MemoryMarshal.Read<Vector3>(s[0xc..]), w, l, h.Bytes(data, checked((long)size)), size2 != 0 ? h.Bytes(data2, checked((long)size2)) : (ReadOnlyMemory<byte>?)null, size3 != 0 ? h.Bytes(data3, checked((long)size3)) : (ReadOnlyMemory<byte>?)null);
    }

    /// <summary>
    /// Whether a part of a body is there when the ground has just been loaded. The game turns the parts of linked objects off, as for a level of 3
    /// (phive::StaticCompoundBody::updateActorLink, 0x7100751610), until the object asks for another.
    /// </summary>
    public bool IsOnAtStart(int instance)
    {
        var i = Instances[instance];
        return i.EnableThreshold > 3 || !Actors.Any(a => a.IsLinked != 0 && a.FirstInstance >= 0 && a.Group < MaxGroups && instance >= a.FirstInstance && instance <= a.LastInstance);
    }

    /// <summary>The part of the ground that belongs to an object of the map, by the hash of the object (phive::DynamicsFramework::findStaticCompoundBody, 0x710063d3b0). Null if there is none.</summary>
    public StaticCompoundActor? FindActor(ulong hash)
    {
        if (_keys.Length == 0) { foreach (var a in Actors) if (a.Hash == hash) return a; return null; }
        if (hash == 0) return null;
        ulong slot = hash % (ulong)_keys.Length;
        for (int i = 0; i < _keys.Length; i++, slot = (slot + 1) % (ulong)_keys.Length)
        {
            if (_keys[slot] == hash) return _values[slot] is var v && v == 0xffff ? null : Actors[v < Actors.Count ? v : 0];
            if (_keys[slot] == 0) return null;
        }
        return null;
    }
}
