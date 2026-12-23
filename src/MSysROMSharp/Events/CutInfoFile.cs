using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace MSysROMSharp.Events;

/// <summary>Where the parts of an actor's cloth are at the start of a cut.</summary>
/// <param name="Name">The name of the actor.</param>
/// <param name="InstanceName">Which one of the actors of that name.</param>
/// <param name="Positions">The place of every particle of the cloth.</param>
public readonly record struct CutInfoActor(string Name, string InstanceName, ReadOnlyMemory<byte> Positions)
{
    /// <summary>The places as numbers.</summary>
    public ReadOnlySpan<Vector3> Points => MemoryMarshal.Cast<byte, Vector3>(Positions.Span);
}

/// <summary>A cut.</summary>
/// <param name="Frame">When it starts. The exe takes one that is at most 2 frames away from the time it looks for.</param>
/// <param name="Actors">The actors whose cloth is put in place.</param>
public sealed record CutInfoCut(float Frame, IReadOnlyList<CutInfoActor> Actors);

/// <summary>
/// "Event/CutInfo/&lt;name&gt;.cutinfo" ("GECR", game::event::CutInfoResource): how cloth lies as a cut starts, so that it doesn't jump.
/// As game::event::EventContext::onCutEnd (0x710124a3c8) and CutInfoResource::applyToActor (0x710124a7d0) read it.
/// </summary>
public sealed class CutInfoFile
{
    private readonly ReadOnlyMemory<byte> _data;
    public IReadOnlyList<CutInfoCut> Cuts { get; }

    /// <summary>A file of another version than 0x1002 has no cuts for the game (CutInfoResource::setResource 0x71013e7a04).</summary>
    public CutInfoFile(ReadOnlyMemory<byte> data)
    {
        _data = data;
        var cuts = new List<CutInfoCut>(); Cuts = cuts; if (I(4) != 0x1002) return;
        int count = I(8);
        for (int i = 0; i < count; i++)
        {
            long cut = 0x10L + I(0x10 + i * 4L), names = 0x10L + I(0xc); int n = I(cut + 4); var actors = new List<CutInfoActor>(); long a = cut + 8;
            for (int k = 0; k < n; k++)
            {
                int size = I(a + 8), points = unchecked((int)((ulong)(long)size / 12));
                actors.Add(new(Text(names + I(a)), Text(names + I(a + 4)), points > 0 ? _data.Slice(At(a + 12, points * 12L), points * 12) : default));
                a += size + 12L;
            }
            cuts.Add(new(BitConverter.Int32BitsToSingle(I(cut)), actors));
        }
    }

    private int At(long o, long size) => o >= 0 && o <= _data.Length - size ? (int)o : throw new ResourceLoadException("Broken cut info: something in it lies outside of the file");
    private int I(long o) => BinaryPrimitives.ReadInt32LittleEndian(_data.Span[At(o, 4)..]);
    private string Text(long o) { var s = _data.Span[At(o, 1)..]; int n = s.IndexOf((byte)0); return n < 0 ? throw new ResourceLoadException("Broken cut info: a text without an end") : Encoding.UTF8.GetString(s[..n]); }
}
