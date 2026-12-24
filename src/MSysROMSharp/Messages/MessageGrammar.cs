namespace MSysROMSharp.Messages;

/// <summary>The rules by which the game chooses between the forms that a tag offers (eui::Grammar).</summary>
public static class MessageGrammar
{
    /// <summary>Which <see cref="MessageTag.GetString"/> of a <see cref="GrammarTagType.Plural"/> goes with a number (getWordAttrCount 0x7101a88380).</summary>
    public static int GetPluralForm(SystemLanguage language, int number)
    {
        if (language == SystemLanguage.Russian)
        {
            int last = number % 10, two = number % 100;
            return last == 1 && two != 11 ? 0 : last == 2 && two != 12 || last == 3 && two != 13 || last == 4 && two != 14 ? 2 : 1;
        }
        return language == SystemLanguage.French ? (uint)number + 1 > 2 ? 1 : 0 : number is not (1 or -1) ? 1 : 0;
    }

    /// <summary>A text ends with a letter that has a final consonant (isStringEndWithPatchim 0x7101a884f0). Tags, spaces and line breaks at the end do not count.</summary>
    /// <param name="text">What stands before the tag, with all that was filled in.</param>
    /// <param name="isRo">The tag is a <see cref="GrammarTagType.PatchimRo"/>.</param>
    public static bool EndsWithPatchim(MessageText text, bool isRo)
    {
        char last = '\0'; foreach (var e in text.Elements) foreach (char c in e.Letters) if (c is not ('\n' or '\r' or ' ' or '\u3000')) last = c;
        return last != 0 && HasPatchim(last, isRo);
    }

    /// <summary>The same for one letter (isPatchim 0x71022adc80): Korean ones, digits by how they are read, and any other counts as one with a consonant.</summary>
    public static bool HasPatchim(char letter, bool isRo)
    {
        if (letter is >= '\uac00' and < '\ud7a4') return (letter - 0xac00) % 28 is var final && final != 0 && !(isRo && final == 8);
        int digit = letter is >= '0' and <= '9' ? letter - '0' : letter is >= '\uff10' and <= '\uff19' ? letter - '\uff10' : -1; if (digit < 0) return true;
        return isRo ? digit is 0 or 3 or 6 : digit is not (2 or 4 or 5 or 9);
    }
}
