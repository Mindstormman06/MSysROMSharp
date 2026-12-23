using System.Numerics;
using MSysROMSharp.Banc;

namespace MSysROMSharp.Physics;

/// <summary>What a <see cref="StaticCompoundRigidBody"/> is a body of, and with it the list that its <see cref="StaticCompoundRigidBody.Index"/> counts in.</summary>
public enum StaticCompoundRigidBodyKind
{
    /// <summary><see cref="StaticCompoundFallShapes.Top"/> in <see cref="StaticCompoundFile.WaterFallShapes"/></summary>
    WaterFallTop,
    /// <summary><see cref="StaticCompoundFallShapes.Edge"/> in <see cref="StaticCompoundFile.WaterFallShapes"/></summary>
    WaterFallStart,
    /// <summary><see cref="StaticCompoundFallShapes.Fall"/> in <see cref="StaticCompoundFile.WaterFallShapes"/></summary>
    WaterFall,
    /// <summary><see cref="StaticCompoundFile.WaterBoxShapes"/></summary>
    WaterBox,
    /// <summary><see cref="StaticCompoundFile.WaterCylinderShapes"/></summary>
    WaterCylinder,
    /// <summary><see cref="StaticCompoundFile.ExternalMeshes"/></summary>
    ExternalMesh,
    /// <summary>A ball with a radius of 0.1 that hits nothing. The game makes it if there is no other ground.</summary>
    Dummy,
    /// <summary><see cref="StaticCompoundFile.Bodies"/>. An entity is set up not to hit the layer Water (7).</summary>
    Ground,
    /// <summary><see cref="StaticCompoundFile.WaterField"/>: goes from half its height below the place to half its height above.</summary>
    TeraWater,
}

/// <summary>
/// A body that the game asks its physics for (phive::CreateRigidBodyEntity, or CreateRigidBodySensor for a sensor) when it loads the ground. What is the same for all
/// of a kind is told there; the bodies start without speed.
/// <para>Index: The number of its shape, see <see cref="StaticCompoundRigidBodyKind"/>.</para>
/// <para>Layer: The number of the layer: of entities, or of sensors.</para>
/// <para>SubLayer: The number of the sub-layer. Null: the one with the name "Waterfall" in the Phive/Config of the game; 0 if there is none.</para>
/// <para>IsKeyframed: Moved by the game, not by the physics. The others are static.</para>
/// <para>IsFixed: No placement group moves it.</para>
/// <para>IgnoresForceField: As IsIgnoreForceField of a RigidBodyEntityParam: water of the materials "Sand" and "Snow".</para>
/// </summary>
public sealed record StaticCompoundRigidBody(string Name, StaticCompoundRigidBodyKind Kind, int Index, bool IsSensor, int Layer, uint? SubLayer, bool IsKeyframed, bool IsFixed, bool IgnoresForceField, Matrix34 Transform);

/// <summary>
/// Water that moves along with a group.
/// <para>Hash: The hash of the object of the map, or 0.</para>
/// <para>Body: The number of the body in <see cref="StaticCompoundFile.RigidBodies"/>. -1: the place for a body of <see cref="StaticCompoundFallShapes.Lava"/>, or a place that stays free.</para>
/// <para>Transform: Where the body is, seen from the group.</para>
/// </summary>
public readonly record struct StaticCompoundGroupWater(ulong Hash, int Body, Matrix34 Transform);

/// <summary>phive::StaticCompoundBody::initialize (0x7100991438) and StaticCompoundResource::initializeExternalRigidBodies (0x7100992dc0)</summary>
internal static class StaticCompoundRigidBodies
{
    private const int Water = 7, NoHit = 16;
    // the names of the layers (0x71046312a8, 0x7104638fa8)
    private static readonly string[] Entities = ["Object", "SmallObject", "GroundObject", "Player", "Friendly", "Character", "HugeCharacter", "Water", "GroundHighRes", "GroundHighResSmooth", "GroundHighResRough", "GroundStaticTree",
        "HitOnlyGround", "CharacterSight", "CameraSight", "CameraBody", "NoHit", "CustomReceiver", "Fluid", "UltraHandBlocker", "Smoke", "Gas", "Tar", "LowTree", "IK", "RiddenRaumiGolem"];
    private static readonly string[] Sensors = ["Object", "SmallObject", "Player", "Enemy", "EnemyZonau", "NPC", "Friendly", "Animal", "TgtHitAll", "PlayerAttack", "EnemyAttack", "EnemyZonauAttack", "NPCAttack", "FriendlyAttack", "AttackAll",
        "ChemicalObject", "ChemicalElement", "InDoor", "StaticGeneralArea", "QueryOnly", "Tree", "Camera", "NoHit", "CustomReceiver", "PerceptionSensor", "PerceptionEmitter", "Miasma", "Fluid", "ForbidAutoPlacementArea", "SpecialChemical",
        "GeneralArea", "Tar"];

    public static List<StaticCompoundRigidBody> Create(StaticCompoundFile f, out StaticCompoundGroupWater[][] water)
    {
        var made = new List<StaticCompoundRigidBody>(); var used = new ushort[f.Groups.Count];
        var links = water = [.. f.Groups.Select(g => Enumerable.Repeat(new StaticCompoundGroupWater(0, -1, Matrix34.Identity), g.BoxCount + g.FallCount * 4 + g.CylinderCount).ToArray())];
        int Add(string name, StaticCompoundRigidBodyKind kind, int index, int layer, in Matrix34 at, bool isFixed = true, uint? sub = 0, bool keyframed = false, bool ignores = false, bool sensor = false)
        { made.Add(new($"{f.Name}_{name}", kind, index, sensor, layer, sub, keyframed, isFixed, ignores, at)); return made.Count - 1; }
        void Link(ushort id, bool full, ulong hash, params ReadOnlySpan<int> bodies)
        {
            for (int g = 0; g < f.Groups.Count; g++)
            {
                if (f.Groups[g].Id != id || !full && used[g] >= links[g].Length) continue;
                Matrix34.FromRotateTranslate(f.Groups[g].Rotation, f.Groups[g].Translation).TryInvert(out var inverse);
                // the game takes the first place once all are full
                foreach (int b in bodies) { int i = used[g]++; if (links[g].Length == 0) break; ref var l = ref links[g][i < links[g].Length ? i : 0]; l = new(hash, b, b < 0 ? l.Transform : Matrix34.MultiplyFused(inverse, made[b].Transform)); }
                return;
            }
        }

        for (int i = 0; i < f.WaterFalls.Count; i++)
        {
            var w = f.WaterFalls[i]; bool still = w.PlacementGroup == 0; var at = Matrix34.FromRotateTranslate(w.Rotation, w.Translation); GameFloat edge = StaticCompoundWater.EdgeLength(w), z = edge + w.Size.Z, no = z * 0 * 0.5f;
            int top = Add($"WaterFallTop_{i:000}", StaticCompoundRigidBodyKind.WaterFallTop, i, Water, at, still);
            int start = Add($"WaterFallStart_{i:000}", StaticCompoundRigidBodyKind.WaterFallStart, i, Water, Matrix34.MultiplyFused(at, Matrix34.Make(1, 0, 0, no, 0, 1, 0, no, 0, 0, 1, z * 0.5f)), still);
            // the falling water hangs from the edge and turns around it
            GameFloat angle = (GameFloat)w.Angle + -1.5707963705062866f /* bfc90fdb */, y = (GameFloat)w.FallHeight * -0.5f, away = edge + (GameFloat)w.Thickness * -0.5f, zero = 0; float side = angle * 0;
            var m = Matrix34.FromRotateTranslate(new(angle, side, side), default);
            m[3] = (GameFloat)m[0] * 0 + y * m[1] + away * m[2] + zero;
            m[7] = away * m[6] + ((GameFloat)m[4] * 0 + y * m[5]) + zero - edge;
            m[11] = (GameFloat)w.Size.Z * 0.5f + (away * m[10] + (y * m[9] - -(GameFloat)m[8] * 0) + zero);
            int fall = Add($"WaterFall_{i:000}", StaticCompoundRigidBodyKind.WaterFall, i, Water, Matrix34.MultiplyFused(at, m), still, null, true);
            Link(w.GroupId, true, w.Hash, top, start, -1, fall);
        }
        for (int i = 0; i < f.WaterBoxes.Count; i++)
        {
            var w = f.WaterBoxes[i];
            Link(w.GroupId, false, w.Hash, Add($"WaterBox_{i:000}", StaticCompoundRigidBodyKind.WaterBox, i, Water, Matrix34.FromRotateTranslate(w.Rotation, w.Translation), w.PlacementGroup == 0, ignores: StaticCompoundWater.IgnoresForceField(w.Material)));
        }
        for (int i = 0; i < f.WaterCylinders.Count; i++)
        {
            var w = f.WaterCylinders[i];
            Link(w.GroupId, true, w.Hash, Add($"WaterCylinder_{i:000}", StaticCompoundRigidBodyKind.WaterCylinder, i, Water, Matrix34.FromRotateTranslate(w.Rotation, w.Translation), w.PlacementGroup == 0, ignores: StaticCompoundWater.IgnoresForceField(w.Material)));
        }
        for (int i = 0; i < f.ExternalMeshes.Count; i++)
        {
            var p = f.ExternalMeshes[i].Place; Add($"ExternalMesh_{i:000}", StaticCompoundRigidBodyKind.ExternalMesh, i, p.Layer, Matrix34.FromRotateTranslate(p.Rotation, p.Translation), sub: p.SubLayer);
        }
        if (f.Bodies.Count == 0 && f.Error == null) Add("Dummy", StaticCompoundRigidBodyKind.Dummy, 0, NoHit, Matrix34.Identity);
        for (int i = 0; i < f.Bodies.Count; i++)
        {
            var b = f.Bodies[i]; int n = b.Group < f.Groups.Count ? b.Group : 0; var g = f.Groups[n];
            Add($"{(b.IsSensor ? "Sensor" : "Entity")}_{(b.IsSensor ? Sensors : Entities)[b.Layer]}_{b.Group}", StaticCompoundRigidBodyKind.Ground, i, b.Layer, Matrix34.FromRotateTranslate(g.Rotation, g.Translation), g.Hash == 0, sensor: b.IsSensor);
        }
        if (f.WaterField is { } t) Add("TeraWater", StaticCompoundRigidBodyKind.TeraWater, 0, Water, Matrix34.Make(1, 0, 0, t.Translation.X, 0, 1, 0, t.Translation.Y, 0, 0, 1, t.Translation.Z), false);
        return made;
    }
}
