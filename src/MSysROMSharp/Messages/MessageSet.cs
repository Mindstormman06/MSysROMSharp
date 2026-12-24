using System.Text;

namespace MSysROMSharp.Messages;

/// <summary>
/// A file with texts (.msbt, "MsgStdBn"; eui::MessageSet), as LMS_InitMessage (0x7100ca6050) and eui::MessageString::tryFindMessage (0x7100d2d8ac) read it.
/// Neither looks at the first letters of the file, its byte order, its version or its size.
/// </summary>
public sealed class MessageSet
{
    private readonly MessageData _d;
    private readonly long _labels = -1, _texts = -1; private readonly uint _textSize;

    /// <param name="data">The file. In an archive the game knows no end of it.</param>
    /// <param name="id">See <see cref="Id"/>.</param>
    public MessageSet(ReadOnlyMemory<byte> data, uint id = uint.MaxValue)
    {
        var d = _d = new(data); Id = id; Encoding = (sbyte)d.U8(0xc); int blocks = d.U16(0xe); long at = 0x20;
        d.U32(0x12); for (int i = 0; i < blocks; i++)
        {
            uint kind = d.U32(at), size = d.U32(at + 4); d.U16(at + 8);      // two more values are read and not used
            if (kind == 0x314c424c && _labels < 0) _labels = at + 0x10;                               // "LBL1"; the first of a kind counts
            else if (kind == 0x32545854 && _texts < 0) { _texts = at + 0x10; _textSize = size; }      // "TXT2"
            at = at + size + 0x1f & ~0xfL;
        }
        IsOpen = _texts >= 0 && d.S32(_texts) >= 0; if (IsOpen) Count = d.S32(_texts);
    }

    // a file of another kind
    internal MessageSet(uint id) { _d = new(default); Id = id; }

    /// <summary>
    /// Which file of the texts that are loaded this is: the number of its archive in the upper 8 bits, and its own number in the archive.
    /// </summary>
    public uint Id { get; internal set; }
    /// <summary>1 in all files of the game: characters of 16 bits. The game reads the characters like that whatever this says, it only changes their number.</summary>
    public int Encoding { get; }
    /// <summary>False if there are no texts in the file. The game stops when it looks for one in it.</summary>
    public bool IsOpen { get; }
    /// <summary>How many texts it has.</summary>
    public int Count { get; }

    /// <summary>Text number <paramref name="index"/>.</summary>
    public MessageText this[int index]
    {
        get
        {
            // a number past the last one: a label that is there, but without text
            if ((uint)index >= (uint)Count) return index < 0 ? new(null, 0, 0, -1, uint.MaxValue) : new(null, 0, 0, index, Id);
            uint start = _d.U32(_texts + 4 + 4L * index); int length = -1;
            if (Encoding is >= 0 and < 3)
            {
                // cEncodingTerminatorTrimAmount: without the zero at the end
                uint end = index + 1 < Count ? _d.U32(_texts + 8 + 4L * index) : _textSize; length = (int)(end - start + (uint)(Encoding switch { 0 => -1, 1 => -2, _ => -4 })) >> 1;
            }
            return new(_d, _texts + start, length, index, Id);
        }
    }

    /// <summary>The number of the text with a label; -1 if there is none.</summary>
    public int IndexOf(string label) => IndexOf(System.Text.Encoding.UTF8.GetBytes(label));

    /// <inheritdoc cref="IndexOf(string)"/>
    public int IndexOf(ReadOnlySpan<byte> label)
    {
        if (!IsOpen) throw new ResourceLoadException("the message file has no texts"); if (_labels < 0) return -1;
        int zero = label.IndexOf((byte)0); if (zero >= 0) label = label[..zero];
        uint hash = 0, buckets = _d.U32(_labels); foreach (byte b in label) hash = hash * 0x492 + b;
        int bucket = (int)(buckets == 0 ? hash : hash % buckets); uint count = _d.U32(_labels + 4L * (bucket * 2 | 1)), at = count == 0 ? 0 : _d.U32(_labels + 4L * (bucket * 2 + 2));
        for (uint i = 0; i < count; i++)
        {
            byte length = _d.U8(_labels + at); if (length == label.Length && _d.Has(_labels + at + 1, label)) return Math.Max(_d.S32(_labels + at + 1 + length), -1);
            at += length + 5u;
        }
        return -1;
    }

    /// <summary>The text with a label. Without one <see cref="MessageText.Exists"/> is false.</summary>
    public MessageText Find(string label) => IndexOf(label) is var i and >= 0 ? this[i] : new(null, 0, 0, -1, uint.MaxValue);

    /// <summary>All labels with the numbers of their texts, in the order of the file. The game never goes through them.</summary>
    public IEnumerable<(string Label, int Index)> Labels
    {
        get
        {
            if (_labels < 0) yield break;
            uint buckets = _d.U32(_labels);
            for (uint b = 0; b < buckets; b++)
            {
                uint count = _d.U32(_labels + 4 + 8L * b), at = _d.U32(_labels + 8 + 8L * b);
                for (uint i = 0; i < count; i++) { byte length = _d.U8(_labels + at); yield return (System.Text.Encoding.UTF8.GetString(_d.Bytes(_labels + at + 1, length).Span), _d.S32(_labels + at + 1 + length)); at += length + 5u; }
            }
        }
    }
}
