using System.Runtime.InteropServices;
using System.Text;

namespace MSysROMSharp.Messages;

/// <summary>A part of a text: either a tag or letters up to the next tag.</summary>
/// <param name="Tag">The tag; null if these are letters.</param>
/// <param name="Offset">Where it starts, in bytes from the start of the text.</param>
/// <param name="Letters">The letters. A line break is '\n'.</param>
public readonly record struct MessageElement(MessageTag? Tag, int Offset, string Letters);

/// <summary>A text of the game (eui::MessageString): letters of 16 bits and tags.</summary>
public readonly struct MessageText
{
    private readonly MessageData? _d; private readonly long _at;
    internal MessageText(MessageData? d, long at, int length, int index, uint set) { _d = d; _at = at; Length = length; Index = index; SetId = set; }

    /// <summary>A text that does not come from a file, for example with what was filled in.</summary>
    public MessageText(string text) : this(new(MemoryMarshal.AsBytes(text.AsSpan()).ToArray()), 0, text.Length, -1, uint.MaxValue) { }

    /// <summary>How many characters it has, tags included. Less than 1: the game takes it for an empty text.</summary>
    public int Length { get; }
    /// <summary>Its number in the file; -1 if it is from none.</summary>
    public int Index { get; }
    /// <summary>The <see cref="MessageSet.Id"/> of its file; 0xffffffff if it is from none.</summary>
    public uint SetId { get; }
    /// <summary>The file has a place for it. Without one the game takes it for a label that is not there.</summary>
    public bool Exists => _d != null;

    /// <summary>All characters with the tags in between, as they are in the file.</summary>
    public ReadOnlySpan<char> Characters => _d == null ? default : MemoryMarshal.Cast<byte, char>(_d.Bytes(_at, 2L * Length).Span);

    /// <summary>The letters and tags one after the other.</summary>
    public IEnumerable<MessageElement> Elements
    {
        get
        {
            if (_d is not { } d) yield break;
            long at = _at, end = _at + 2L * Length; var letters = new StringBuilder(); long start = at;
            while (at < end)
            {
                char c = (char)d.U16(at); if (c is not ('\x0e' or '\x0f')) { letters.Append(c); at += 2; continue; }
                if (letters.Length != 0) { yield return new(null, (int)(start - _at), letters.ToString()); letters.Clear(); }
                var tag = new MessageTag(d, at, end); yield return new(tag, (int)(at - _at), ""); start = at += tag.Size;
            }
            if (letters.Length != 0) yield return new(null, (int)(start - _at), letters.ToString());
        }
    }

    /// <summary>The text without its tags (eui::MessageString::tryMakeTagStrippedString 0x71006c3408).</summary>
    public string ToPlainText() => string.Concat(Elements.Select(e => e.Letters));

    /// <summary>The first tag with the attributes of a word (eui::Grammar::findWordAttrTag 0x7101a88c20): what the articles and forms around a name go by.</summary>
    public MessageWordAttributes? FindWordAttributes() => Find((int)GrammarTagType.WordAttributes)?.WordAttributes;
    /// <summary>The first tag with a case (eui::Grammar::findNounCaseTag 0x7101a88fa0).</summary>
    public int? FindNounCase() => Find((int)GrammarTagType.NounCase)?.NounCase;
    // the exe takes a closing tag of that kind too
    private MessageTag? Find(int type) => Elements.FirstOrDefault(e => e.Tag is { Group: MessageTagGroup.Grammar } t && t.Type == type).Tag;

    public override string ToString() => ToPlainText();
}
