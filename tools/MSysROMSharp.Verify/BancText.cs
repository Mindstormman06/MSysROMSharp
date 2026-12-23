using System.Globalization;
using System.Numerics;
using System.Text;
using MSysROMSharp.Actor;
using MSysROMSharp.Banc;
using MSysROMSharp.Byml;

static partial class BancCheck
{
    /// <summary>Everything a map says, as bancexe.py's text() writes what the exe makes of it.</summary>
    static string Text(BancFile f)
    {
        var o = new StringBuilder(); var ai = new Dictionary<BancAIGroup, int>(); for (int i = 0; i < f.AIGroups.Count; i++) ai[f.AIGroups[i]] = i;
        var groups = new Dictionary<BancActorGroup, int>(); for (int i = 0; i < f.AllGroups.Count; i++) groups[f.AllGroups[i].Group] = i;
        o.Append(f.AIGroups.Count > 0 ? "results 1 0" : "results 0").Append("\npath ").Append(f.FilePath);
        foreach (var d in f.PlacementGameData) o.Append(CultureInfo.InvariantCulture, $"\nplg {d.GroupGuid:x} {d.Hash:x8} {(int)d.Type}");
        foreach (var p in f.PlacementGroups)
        {
            o.Append(CultureInfo.InvariantCulture, $"\nplace {p.Guid:x} {p.Parent?.Index ?? -1} |"); Mat(p.Transform); o.Append(" |"); Mat(p.InverseTransform);
            if (!p.IsMoving) continue;
            o.Append(" | moving ").Append(p.IsRotateBasedMoving ? 1 : 0); Num(p.MoveSpeed); foreach (var m in p.Stops) { o.Append(" |"); Mat(m); }
        }
        foreach (var a in f.Actors)
        {
            var m = a.Transform;
            o.Append(CultureInfo.InvariantCulture, $"\nactor {a.Index} | {a.Info.Name} | {a.Name} | {a.Hash:x} {a.SRTHash:x} {a.GameDataHash:x8} {a.Presence?.Hash ?? 0:x8} |"); Num(a.CreateRadius); o.Append(" |");
            Num(m[3]); Num(m[7]); Num(m[11]); o.Append(" |"); for (int i = 0; i < 12; i++) if (i % 4 != 3) Num(m[i]); o.Append(" |"); Vec(a.Scale);
            var x = a.Info.Flags;
            uint first = 5u << 22 | (a.Presence is { IsNegation: true } ? 2u : 0) | (a.Presence is { IsCheckLazy: true } ? 4u : 0);
            uint second = Flags2(a.Info) | (a.IsInHashList ? 4u : 0) | (a.IsNewVersion ? 0x20u : 0);
            uint third = 0x10u | (x.HasFlag(ActorInfoFlags.NoUseIActorPresenceJudgeIfBanc) ? 0 : 0x40u) | (a.IsBakeable ? 0x10000000u : 0);
            uint fourth = (uint)a.RigidBodyShapeType << 1 | (a.IsShortCreateRadiusInHeavy ? 0x10u : 0) | (a.IsMiasmaSwarmCulling ? 0x20u : 0) | (a.IsLevelSensorTarget ? 0x80u : 0) | (a.IsPhysicsStable ? 0x100u : 0)
                | (a.IsTurnActorNearEnemy ? 0x200u : 0) | (a.IsInWater ? 0x400u : 0) | (a.Info.IsCopyPresence ? 0x1000u : 0) | (a.IsForceActive ? 0x2000u : 0) | (a.IsInHashList ? 0x4000u : 0);
            o.Append(CultureInfo.InvariantCulture, $" | flags {first:x} {second:x} {third:x} {fourth:x} | place {(a.PlacementGroup is { } p ? p.Guid.ToString("x") : "-")} | {It(a.Dynamic)} | {It(a.Phive)}");
            o.Append(CultureInfo.InvariantCulture, $" | in {(a.AIGroup is { } g ? ai[g] : -1)} {(a.SimultaneousGroup is { } s ? groups[s] : -1)} {(a.FarDeleteGroup is { } r ? groups[r] : -1)}");
            if (a.Links.Count > 0) o.Append(" | to ").AppendJoin(", ", a.Links.Select(l => $"{l.Target?.Index ?? -1} {l.Name}"));
            if (a.LinkedFrom.Count > 0) o.Append(" | from ").AppendJoin(", ", a.LinkedFrom.Select(l => $"{l.Source.Index} {l.Name}"));
        }
        if (f.ActorTable.Count > 0) o.Append("\ntable ").AppendJoin(' ', f.ActorTable.Select(t => $"{t.Hash:x}:{t.Index}"));
        foreach (var (g, far, kept) in f.AllGroups) if (kept) o.Append(CultureInfo.InvariantCulture, $"\n{(far ? 'F' : 'S')} {groups[g]} {(g.HasAIGroup ? 4 : 0)} {(far ? 0 : (int)(g.CreatePriority ?? ActorCreatePriority.Auto))} {g.Members.Count}");
        foreach (var r in f.Rails)
        {
            if (!r.IsValid) { o.Append(CultureInfo.InvariantCulture, $"\nrail {r.Hash:x} refused"); continue; }
            o.Append(CultureInfo.InvariantCulture, $"\nrail {r.Hash:x} {r.Name} {(r.IsClosed ? 1 : 0)} {It(r.Iter)} {It(r.Dynamic)}");
            foreach (var p in r.Points) { o.Append(CultureInfo.InvariantCulture, $"\n {p.Hash:x} {p.Name}"); Vec(p.Translate); Vec(p.Control1); o.Append(CultureInfo.InvariantCulture, $" {It(p.Iter)} {It(p.Dynamic)}"); }
        }
        if (f.RailTable.Count > 0) o.Append("\nrails ").AppendJoin(' ', f.RailTable.Select(t => $"{t.Hash:x}:{t.Index}"));
        foreach (var (h, l) in f.ActorRails) o.Append(CultureInfo.InvariantCulture, $"\non rails {h:x} ").AppendJoin(' ', l.Select(r => r?.Index ?? -1));
        foreach (var g in f.AIGroups)
        {
            o.Append(CultureInfo.InvariantCulture, $"\nai {ai[g]} {g.Hash:x} {g.MetaAIPath ?? "-"} | {g.BlackboardInfo?.ResourcePath ?? "-"}"); foreach (var t in g.BlackboardTables) o.Append(' ').Append(t.Document?.ResourcePath);
            foreach (var l in g.LogicFiles) o.Append(CultureInfo.InvariantCulture, $"\n {l.Source}|{l.InstanceName}|{l.Name}|{l.ParentDirectory}|{l.Directory}|{l.DirectoryHash:x}");
            if (g.References.Count > 0) o.Append("\n refs ").AppendJoin(' ', g.References.Select(r => $"{r.Hash:x}:{r.Actor?.Index ?? -1}"));
        }
        foreach (var g in f.AIGroups) foreach (var l in g.LogicFiles) o.Append("\nload ").Append(l.Path);
        return o.ToString();

        void Num(float v) { uint b = BitConverter.SingleToUInt32Bits(v); o.Append(CultureInfo.InvariantCulture, $" {(float.IsNaN(v) ? 0x7fc00000 : b):x8}"); }
        void Vec(Vector3 v) { Num(v.X); Num(v.Y); Num(v.Z); }
        void Mat(Matrix34 m) { for (int i = 0; i < 12; i++) Num(m[i]); }
        static string It(ByamlIter i) => i.IsValid ? $"{i.Offset:x}:{i.Type:x}" : "-";
    }
}
