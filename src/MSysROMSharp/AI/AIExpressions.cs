using System.Buffers.Binary;
using System.Text;

namespace MSysROMSharp.AI;

/// <summary>
/// One instruction of an expression, for expr::evaluateExpression (0x7100ab3550). OpCode: 1 end, 2 store, 4 not, 5 add, 6 subtract, 7 multiply,
/// 10 one more, 11 one less, 12 multiply a vector by a number, 0x1B call the function <see cref="AIExpressions.Signatures"/>[<see cref="Call"/>],
/// 0x1C jump to instruction <see cref="Source"/> of the expression if false, 0x1D jump to it. Type: 2 bool, 3 int, 4 float,
/// 5 string, 6 vector. Places: 0 the number itself, 2 working memory, 3 constants, 5 the output, 6 the input, 7 and 8 storage that stays (32 and
/// 64 bit), 9 and 10 the blackboard.
/// </summary>
public readonly record struct AIInstruction(byte OpCode, byte Type, byte DestinationPlace, byte SourcePlace, ushort Destination, ushort Source)
{
    public int Call => Destination | Source << 16;
}

/// <param name="Setup">Instructions that run once, before the first evaluation. May be empty.</param>
/// <param name="Main">Instructions of every evaluation.</param>
/// <param name="Storage32">How much 32-bit storage it keeps.</param>
/// <param name="Storage64">How much 64-bit storage it keeps.</param>
/// <param name="InputType">As <see cref="AIInstruction.Type"/>: the type of the output it takes, if it is on a connection.</param>
public sealed record AIExpression(IReadOnlyList<AIInstruction> Setup, IReadOnlyList<AIInstruction> Main, int Storage32, int Storage64, int InputType);

/// <summary>The expressions of an AI file (expr::ResExpressions::getExpressionInfo 0x71022d2858).</summary>
public sealed class AIExpressions
{
    private const int InstanceSize = 0x1C, InstructionSize = 8;

    /// <summary>2. With another number the exe finds none of the functions.</summary>
    public int Version { get; }
    public IReadOnlyList<AIExpression> All { get; }
    /// <summary>The functions the expressions call.</summary>
    public IReadOnlyList<string> Signatures { get; }
    /// <summary>The constants, by byte offset.</summary>
    public ReadOnlyMemory<byte> Constants { get; }

    internal AIExpressions(ReadOnlyMemory<byte> data)
    {
        int I(int at) => BinaryPrimitives.ReadInt32LittleEndian(data.Span[at..]);
        ushort U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(data.Span[at..]);
        string Text(int offset) { var s = data.Span[(I(0x28) + offset)..]; return Encoding.UTF8.GetString(s[..s.IndexOf((byte)0)]); }

        Version = I(4);
        int instances = I(0x18), code = I(0x1C), total = I(code), signatures = I(0x20);
        List<AIInstruction> Code(int first, int count) => first < 0 || first >= total ? [] : Enumerable.Range(first, count).Select(i =>
        {
            int at = code + 4 + i * InstructionSize; var b = data.Span;
            return new AIInstruction(b[at], b[at + 1], b[at + 2], b[at + 3], U16(at + 4), U16(at + 6));
        }).ToList();

        All = Enumerable.Range(0, I(instances)).Select(i =>
        {
            int e = instances + 4 + i * InstanceSize;
            return new AIExpression(Code(I(e), I(e + 4)), Code(I(e + 8), I(e + 12)), U16(e + 0x14), U16(e + 0x16), U16(e + 0x1A));
        }).ToList();
        Signatures = Enumerable.Range(0, I(signatures)).Select(i => Text(I(signatures + 4 + 4 * i))).ToList();
        Constants = data[I(0x24)..I(0x28)];
    }
}
