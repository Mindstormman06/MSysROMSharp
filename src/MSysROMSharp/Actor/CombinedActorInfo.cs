using System.Numerics;
using MSysROMSharp.IO;
using MSysROMSharp.Banc;

namespace MSysROMSharp.Actor;

/// <summary>A part of something that was built with Ultrahand.</summary>
/// <param name="MainBody">Where its main body is.</param>
/// <param name="Body1">Where the second body is, of an actor that has more than one.</param>
/// <param name="Body2">Where the third one is.</param>
/// <param name="Scale">Its size.</param>
/// <param name="IsSwitchedOn">The Zonai device is running ("SpecialParts_IsOn").</param>
/// <param name="Name">The name of the actor.</param>
/// <param name="AttachmentName">What is fused to it, empty if nothing.</param>
public sealed record CombinedActor(Matrix34 MainBody, Matrix34 Body1, Matrix34 Body2, float Scale, bool IsSwitchedOn, string Name, string AttachmentName);

/// <summary>Two parts that are stuck together.</summary>
/// <param name="BodyA">Which body of <paramref name="ActorA"/> (its place in <see cref="CombinedActorInfo.Actors"/>).</param>
/// <param name="BodyB">Which body of <paramref name="ActorB"/>.</param>
/// <param name="ActorA">One of the two.</param>
/// <param name="ActorB">The other one.</param>
public readonly record struct CombinedActorBond(int BodyA, int BodyB, byte ActorA, byte ActorB);

/// <summary>
/// "Game/BluePrint/CombinedActorInfo/NAME.cai" ("CmbAct"): a blueprint for Autobuild, in the same form as in a save (game::component::CombinedActorInfo).
/// </summary>
public sealed class CombinedActorInfo
{
    public const int MaxActors = 21, Size = 0x1819;

    /// <summary>
    /// Refuses what CombinedActorInfo::validate (0x7100d5b90c) refuses. The game takes at most 0x3000 bytes of a file.
    /// </summary>
    public CombinedActorInfo(ReadOnlyMemory<byte> data)
    {
        var d = new FileData(data, "blueprint"); d.Span(0, Size); if (d.U32(0) != 0x41626d43 || d.U16(4) != 0x7463) throw d.Broken("it doesn't start with CmbAct");
        Version = d.U8(8); int actors = d.U8(9), bonds = d.U8(10); if (actors is 0 or > MaxActors || bonds is 0 or > MaxActors) throw d.Broken("it has no parts or too many");
        var a = new CombinedActor[actors];
        for (int i = 0; i < actors; i++) { long at = 0xc + 0x118L * i; a[i] = new(Matrix(d, at), Matrix(d, at + 0x30), Matrix(d, at + 0x60), d.F32(at + 0x90), d.U32(at + 0x94) != 0, d.Text(at + 0x98, 63), d.Text(at + 0xd8, 63)); }
        var b = new CombinedActorBond[bonds]; for (int i = 0; i < bonds; i++) { long at = 0x1704 + 12L * i; b[i] = new(d.I32(at), d.I32(at + 4), d.U8(at + 8), d.U8(at + 9)); }
        Actors = a; Bonds = b; Min = d.Vec3(0x1800); Max = d.Vec3(0x180c);
    }
    // loadCombinedActorInfo 0x7100d594d4: a matrix that starts with a "not a number" is one that isn't set
    private static Matrix34 Matrix(FileData d, long at) => float.IsNaN(d.F32(at)) ? Matrix34.Identity : Matrix34.Make(d.F32(at), d.F32(at + 4), d.F32(at + 8), d.F32(at + 12), d.F32(at + 16), d.F32(at + 20), d.F32(at + 24), d.F32(at + 28), d.F32(at + 32), d.F32(at + 36), d.F32(at + 40), d.F32(at + 44));

    /// <summary>2.</summary>
    public byte Version { get; }
    public IReadOnlyList<CombinedActor> Actors { get; }
    public IReadOnlyList<CombinedActorBond> Bonds { get; }
    /// <summary>The box around all of it.</summary>
    public Vector3 Min { get; }
    public Vector3 Max { get; }
}
