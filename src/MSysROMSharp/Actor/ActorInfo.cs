using MSysROMSharp.Byml;
using MSysROMSharp.Param;

namespace MSysROMSharp.Actor;

/// <summary>When in a frame the actor is calculated.</summary>
public enum ActorCalcPriority { Before = 2, Default = 3, After = 4 }

/// <summary>
/// What the game knows about an actor before it is made (engine::actor::ActorInfo, initialize 0x7100abbb84): from its row in
/// the ActorInfo table (loadActorInfo, 0x7100abc1c0), or without one from its ActorParam (loadActorParam, 0x7100abf20c).
/// </summary>
public sealed class ActorInfo
{
    private const int MaxNameLength = 63;

    /// <summary>The name the actor is requested by. Its pack and its ActorParam have this name.</summary>
    public string Name { get; }
    /// <summary>The name the actor goes by once it is made. Several actors can share one, e.g. "Dm_Npc_Raul".</summary>
    public string ActorName { get; }
    /// <summary>Only "GameActor" is registered. The game cannot make an actor of another class.</summary>
    public string ClassName { get; }
    public ActorCalcPriority CalcPriority { get; }
    /// <summary>The row of the ActorInfo table with everything else it says, or null.</summary>
    public ByamlNode? Row { get; }

    internal ActorInfo(string name, ByamlNode row)
    {
        Name = RuntimePath.Cut(name, MaxNameLength); Row = row;
        ActorName = Stem(Text("ActorName", ""), Name);
        ClassName = Text("ClassName", "ActorBase");
        CalcPriority = Text("CalcPriority", "") switch { "Before" => ActorCalcPriority.Before, "After" => ActorCalcPriority.After, _ => ActorCalcPriority.Default };
        string Text(string key, string other) => row[key]?.Value as string ?? other;
    }

    internal ActorInfo(string name, Func<string, string> reference, Func<string, GeneralFormatDocument?> load)
    {
        Name = RuntimePath.Cut(name, MaxNameLength);
        ActorName = Stem(reference("ActorNameRef"), Name);
        ClassName = "ActorBase"; CalcPriority = ActorCalcPriority.Default;
        if (load(reference("SystemSetting")) is not { } d || !d.Type.IsDerivedFrom(ParamSchema.Default.Find("engine__actor__ActorSystemSetting")!)) return;
        ClassName = (string)d.Root.Read("ClassName").Value!;
        CalcPriority = Enum.Parse<ActorCalcPriority>((string)d.Root.Read("CalcPriority").Value!);
    }

    /// <summary>The file name up to its first '.', or the actor's own name if there is none.</summary>
    private static string Stem(string path, string name)
    {
        string s = RuntimePath.BaseName(path);
        return s.Length == 0 ? name : RuntimePath.Cut(s, MaxNameLength);
    }

    public override string ToString() => Name;
}
