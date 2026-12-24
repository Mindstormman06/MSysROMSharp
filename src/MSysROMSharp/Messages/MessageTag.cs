using System.Buffers.Binary;
using MSysROMSharp.Hashing;

namespace MSysROMSharp.Messages;

/// <summary>What a tag is about (eui::TagProcessor::preProcess 0x7100d2ad3c and game::ui::TagProcessor share them out by this).</summary>
public enum MessageTagGroup
{
    /// <summary>How the text looks: see <see cref="SystemTagType"/>.</summary>
    System = 0,
    /// <summary>How fast the letters come up, and pictures of buttons: see <see cref="EuiTagType"/>.</summary>
    Eui = 1,
    /// <summary>A name or number of the running game goes here: see <see cref="FillInTagType"/>.</summary>
    FillIn = 2,
    /// <summary>Type 0: the look on the speaker's face, <see cref="MessageTag.Emotion"/>. Type 1, up to its closing tag: the text is 0.9 times as large, without space between letters.</summary>
    Emotion = 3,
    /// <summary>Type 0: the speaker says something, <see cref="MessageTag.Voice"/>.</summary>
    Voice = 4,
    /// <summary>The letters wait: <see cref="MessageTag.PauseFrames"/>.</summary>
    Pause = 5,
    /// <summary>The game leaves it out.</summary>
    Ignored = 7,
    /// <summary>Forms of words: see <see cref="GrammarTagType"/>.</summary>
    Grammar = 201,
}

/// <summary>Types of <see cref="MessageTagGroup.System"/>. From 0x80 on they are made while the game runs; no file has them.</summary>
public enum SystemTagType
{
    /// <summary>Small letters above the next ones: <see cref="MessageTag.Ruby"/>.</summary>
    Ruby = 0,
    /// <summary><see cref="MessageTag.Value"/>: the font, see FontArchive.GetByMessageIndex; 0xffff: the one before.</summary>
    Font = 1,
    /// <summary><see cref="MessageTag.Value"/>: the size in percent.</summary>
    Size = 2,
    /// <summary><see cref="MessageTag.Value"/>: which of the game's colours; 0xffff: the one before.</summary>
    Color = 3,
    /// <summary>The next page starts.</summary>
    PageBreak = 4,
}

/// <summary>Types of <see cref="MessageTagGroup.Eui"/>: eui::LetterAnimControl::update (0x71022a7958).</summary>
public enum EuiTagType
{
    /// <summary>The letters wait for <see cref="MessageTag.PauseFrames"/>.</summary>
    Pause = 0,
    /// <summary><see cref="MessageTag.Speed"/>: from here on the letters come this many times as fast as usual, but not slower than 1.</summary>
    Speed = 1,
    /// <summary>The rest comes up at once.</summary>
    Skip = 2,
    /// <summary><see cref="MessageTag.Value32"/>: a time in frames that starts to run here, and that whoever shows the text asks for.</summary>
    Timer = 3,
    /// <summary>A picture, mostly of a button: <see cref="MessageTag.GetPicture"/>.</summary>
    Picture = 4,
}

/// <summary>
/// Types of <see cref="MessageTagGroup.FillIn"/> (game::ui::TagProcessor::preProcessAppTag_ 0x71012eec58). Those with a value of the game's own state name it in
/// <see cref="MessageTag.GameData"/>; the others always use the same, named here. Types that are not listed do nothing.
/// </summary>
public enum FillInTagType
{
    /// <summary>The player's name: "PlayerName".</summary>
    PlayerName = 0,
    /// <summary>The value itself.</summary>
    Text = 1,
    /// <summary>A whole number.</summary>
    Number = 2,
    /// <summary>The name of the horse that is out: "Name" of "OwnedHorseList" at "OutsideOwnedHorseIndex".</summary>
    HorseName = 3,
    /// <summary>A name out of the value with the hash 0xaa1120d8.</summary>
    StoredName = 4,
    /// <summary>The item with the hash 0x58e02405, with the effect of a meal ("StaticMsg/CookEffect") before it.</summary>
    ItemWithEffect = 7,
    /// <summary>The effect of the meal: "UI_FoodEffectTypeForCookEffectTag", or if that is "None", of a "RecipeCard", with its strength out of "UI_FoodEffectLevelForCookEffectTag".</summary>
    ItemEffect = 8,
    /// <summary>A number with one place after the point.</summary>
    Decimal = 9,
    /// <summary>The name of a dungeon out of "StaticMsg/Dungeon".</summary>
    Dungeon = 10,
    /// <summary>The name of the item, creature, horse or part of the house that the value names.</summary>
    Name = 11,
    Name12 = 12,
    Number14 = 14, Number15 = 15,
    /// <summary>A whole number, whose <see cref="MessageGameData.Option"/> says if thousands are set apart.</summary>
    NumberPlain = 16,
    Number17 = 17, Number18 = 18,
    /// <summary>A number with at least two digits.</summary>
    NumberTwoDigits = 19,
    /// <summary>A number with at least four digits.</summary>
    NumberFourDigits = 20,
    NumberDirect = 21, NumberDirect22 = 22,
    /// <summary>What comes up to the closing tag is only there if the value is true, or if <see cref="MessageGameData.Option"/> is set, false.</summary>
    Condition = 23,
    /// <summary>For the name of a weapon with something on it: the words for what is on it, by "StaticMsg/AttachedEquipmentNamingRule".</summary>
    AttachmentAdjective = 24, WeaponName = 25, WeaponEssence = 26, WeaponEssenceByType = 27, AttachedWeaponName = 28,
    /// <summary>Text "HorseInn_PlayerName" and a number that comes from "HorseInnMemberPoint".</summary>
    HorseInnPlayerName = 29,
    /// <summary>"DeliciousRock_Before" or "DeliciousRock_After", by "Step_SageOfFire_VillagersSchedule".</summary>
    DeliciousRock = 30,
    Name31 = 31, Name32 = 32, Name33 = 33,
    /// <summary>A number with a space before it if it has one digit.</summary>
    NumberPadded = 34,
    /// <summary>"ZoraFencer_Before" or "ZoraFencer_After", by "Message_HaveKnownZoraFencerName".</summary>
    ZoraFencer = 35,
    Name36 = 36,
    /// <summary>The name of the item with the hash 0x58e02405 without its tags.</summary>
    PlainItemName = 37,
}

/// <summary>Types of <see cref="MessageTagGroup.Grammar"/> (game::ui::TagProcessor::preProcessGrammarTag_ 0x7101a87610).</summary>
public enum GrammarTagType
{
    /// <summary>In a name: <see cref="MessageTag.WordAttributes"/>.</summary>
    WordAttributes = 0,
    /// <summary>The article of the next filled in name: text "DefArt_%02d" of "StaticMsg/GrammarArticle".</summary>
    DefiniteArticle = 1,
    /// <summary>The same with "IndefArt_%02d".</summary>
    IndefiniteArticle = 2,
    /// <summary>What is filled in next starts with a capital letter.</summary>
    UpperCase = 3,
    /// <summary>What is filled in next starts with a small letter.</summary>
    LowerCase = 4,
    /// <summary><see cref="MessageTag.GetString"/> 0 to 2: for a masculine, feminine or neuter name.</summary>
    Gender = 5,
    /// <summary><see cref="MessageTag.GetString"/> 0 to 2: by the number that was filled in, see <see cref="MessageGrammar.GetPluralForm"/>.</summary>
    Plural = 6,
    /// <summary><see cref="MessageTag.GetString"/> 0 after a letter with a final consonant, 1 after others: <see cref="MessageGrammar.EndsWithPatchim"/>.</summary>
    Patchim = 7,
    /// <summary>The same, but the consonant ㄹ counts as none.</summary>
    PatchimRo = 8,
    /// <summary><see cref="MessageTag.NounCase"/>: the case that the filled in name gets.</summary>
    NounCase = 9,
    /// <summary><see cref="MessageTag.GetString"/> with the number of the case.</summary>
    Declension = 10,
}

/// <summary>The words that a ruby tag puts above others.</summary>
/// <param name="BaseLength">How many letters after the tag they stand above.</param>
/// <param name="Text">The words.</param>
public readonly record struct MessageRuby(int BaseLength, string Text);

/// <summary>Which value of the running game a tag wants.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Hash">Murmur3 of the name, by which the game looks it up.</param>
/// <param name="Index">Its place in a list of values. Negative: it is no list.</param>
/// <param name="IsDirect">The value is asked for as it is right now (getIntDirect and the like in place of getInt).</param>
/// <param name="Option"><see cref="FillInTagType.NumberPlain"/>: thousands are set apart. <see cref="FillInTagType.Condition"/>: turned around.</param>
public readonly record struct MessageGameData(string Name, uint Hash, short Index, bool IsDirect, bool Option);

/// <summary>What the game has to know of a name to put it into a sentence.</summary>
/// <param name="Gender">1 masculine, 2 feminine, 3 neuter.</param>
/// <param name="DefiniteArticle">The number of the article; -1 none.</param>
/// <param name="IndefiniteArticle">The number of the article; -1 none.</param>
/// <param name="Number">1 if the name is a plural.</param>
public readonly record struct MessageWordAttributes(byte Gender, sbyte DefiniteArticle, sbyte IndefiniteArticle, byte Number);

/// <summary>The look on a speaker's face.</summary>
/// <param name="Face">0 to 6; -1: none.</param>
/// <param name="IsVariant">The number in the file was 7 more.</param>
/// <param name="Voice">What they say with it, if the text has not chosen something else; null for nothing.</param>
public readonly record struct MessageEmotion(int Face, bool IsVariant, string? Voice);

/// <summary>A tag in a text: it stands in the place of a character, starts with 0x0E and has parameters, or with 0x0F and has none.</summary>
public sealed class MessageTag
{
    private static readonly string[] Voices = ["TalkPositive", "Happy", "Angry", "Sad", "SurpriseS", "Think", "TalkPositive"];
    private readonly MessageData _d; private readonly long _at;
    internal MessageTag(MessageData d, long at, long end) { _d = d; _at = at; Size = IsClosing ? 6 : 8 + d.U16(at + 6); IsCut = at + Size > end; }

    /// <summary>It ends what the tag before with the same group and type started.</summary>
    public bool IsClosing => _d.U16(_at) == 0xf;
    public MessageTagGroup Group => (MessageTagGroup)_d.U16(_at + 2);
    /// <summary>Which one of its group.</summary>
    public int Type => _d.U16(_at + 4);
    /// <summary>How many bytes it takes up in the text.</summary>
    public int Size { get; }
    /// <summary>It goes on after the end of the text. The game shows nothing from here on.</summary>
    public bool IsCut { get; }
    /// <summary>Its parameters.</summary>
    public ReadOnlyMemory<byte> Data => _d.Bytes(_at + 8, Size - 8);

    /// <summary>The parameter of <see cref="SystemTagType.Font"/>, <see cref="SystemTagType.Size"/> and <see cref="SystemTagType.Color"/>.</summary>
    public ushort Value => _d.U16(_at + 8);
    /// <summary>The parameter of <see cref="EuiTagType.Pause"/> and <see cref="EuiTagType.Timer"/>.</summary>
    public int Value32 => _d.S32(_at + 8);
    /// <summary>The parameter of <see cref="EuiTagType.Speed"/>.</summary>
    public float Speed => BitConverter.Int32BitsToSingle(Value32);
    /// <summary>The parameter of <see cref="SystemTagType.Ruby"/>.</summary>
    public MessageRuby Ruby => new(Value >> 1, _d.Sized(_at + 10));
    /// <summary>The parameter of <see cref="GrammarTagType.NounCase"/>.</summary>
    public int NounCase => _d.U8(_at + 8);
    /// <summary>The parameters of <see cref="GrammarTagType.WordAttributes"/>.</summary>
    public MessageWordAttributes WordAttributes => new(_d.U8(_at + 8), (sbyte)_d.U8(_at + 9), (sbyte)_d.U8(_at + 10), _d.U8(_at + 11));
    /// <summary>The parameter of <see cref="MessageTagGroup.Voice"/>: the name of what is said.</summary>
    public string Voice => System.Text.Encoding.UTF8.GetString(Narrow(GetString(0), 63));

    // names have room for so many bytes, and only the lower half of a letter counts
    private static byte[] Narrow(string s, int most)
    {
        int end = s.IndexOf('\0'); var name = new byte[Math.Min(end < 0 ? s.Length : end, most)]; for (int i = 0; i < name.Length; i++) name[i] = (byte)s[i];
        end = Array.IndexOf(name, (byte)0); return end < 0 ? name : name[..end];
    }

    /// <summary>How many frames the letters wait: of <see cref="MessageTagGroup.Pause"/> by its type, of <see cref="EuiTagType.Pause"/> its parameter.</summary>
    public int PauseFrames => Group == MessageTagGroup.Eui ? Value32 : Type switch { 0 => 8, 1 => 15, 2 => 30, _ => 0 };

    /// <summary>The parameters of <see cref="MessageTagGroup.Emotion"/> type 0 (0x7101afd51c).</summary>
    public MessageEmotion Emotion
    {
        get
        {
            int n = _d.U8(_at + 8), face = n < 7 ? n : n - 7; if (face > 6) return new(-1, false, null);
            return new(face, n > 6, n > 6 && _d.U8(_at + 9) == 0 ? Voices[face] : null);
        }
    }

    /// <summary>Text number <paramref name="number"/> of the parameters (setGenderInfoFromTag 0x7101a87fc0, setDeclensionInfoFromTag 0x7101a88290 and others).</summary>
    public string GetString(int number)
    {
        long at = _at + 8; for (int i = 0; i < number; i++) at += 2 + _d.U16(at);
        return _d.Sized(at);
    }

    /// <summary>The parameters of a <see cref="FillInTagType"/> that has some; null for the others.</summary>
    public MessageGameData? GameData
    {
        get
        {
            if (Group != MessageTagGroup.FillIn || IsClosing) return null;
            bool more = Type is 2 or 9 or (>= 14 and <= 20) or 23 or 34; if (!more && Type is not (1 or 11 or 12 or 21 or 22 or 31 or 32 or 33 or 36)) return null;
            string all = GetString(0); var name = Narrow(all, 127);
            long at = _at + 10 + 2 * all.Length;
            return new(System.Text.Encoding.UTF8.GetString(name), Murmur3.Hash(name), (short)_d.U16(at), Type is 21 or 22 || more && _d.U8(at + 2) != 0, Type is 16 or 23 && _d.U8(at + 3) != 0);
        }
    }

    /// <summary>
    /// The character of the font "External_00.fcpx" that a <see cref="EuiTagType.Picture"/> shows (game::ui::TagProcessor::getPictFontCodeAndFont_ 0x7101a8a2e4).
    /// 0: none.
    /// </summary>
    /// <param name="jumpButtonIsChanged">The player has chosen to jump with the other button.</param>
    public char GetPicture(bool jumpButtonIsChanged = false) => _d.U8(_at + 8) switch
    {
        0 => '\ue052', 1 => '\ue050', 2 => '\ue05a', 3 => '\ue058', 4 => '\ue05d', 5 => '\ue055', 6 => '\ue060', 7 => '\ue061', 8 => '\ue062', 9 => '\ue063', 10 or 11 => '\ue040',
        12 or 37 => jumpButtonIsChanged ? '\ue041' : '\ue042', 13 => '\ue043', 14 or 15 => '\ue046', >= 16 and <= 19 => jumpButtonIsChanged ? '\ue042' : '\ue041', 20 => '\ue044',
        21 or 42 => '\ue045', 22 => '\ue047', 23 => '\ue04b', 24 => '\ue04c', 25 => '\ue087', 26 => '\ue088', 27 => '\ue089', 28 => '\ue08a', 29 => '\ue08b', 30 => '\ue08c',
        31 => '\ue08d', 32 => '\ue08e', 33 => '\ue05e', 34 => '\ue05f', 35 => '\ue054', 36 => '\ue066', 38 or 40 => '\ue042', 39 => '\ue041', 41 => '\ue069', 43 => '\ue064', _ => '\0',
    };
}
