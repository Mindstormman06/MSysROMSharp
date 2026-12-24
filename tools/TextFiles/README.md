# TextFiles: the check of the texts and fonts against the exe

`src/MSysROMSharp/Messages` reads the texts of the game, `src/MSysROMSharp/Fonts` the fonts that they are shown in.

| file | class | what it is |
|---|---|---|
| `Mals/<language>.Product.<version>.sarc.zs` | `MessageLibrary`, `MessageArchive` | all texts of a language |
| `<name>.msbt` in it | `MessageSet` | a file with texts by label |
| a text | `MessageText`, `MessageTag` | letters, and tags between them: colour, size, pauses, names that the game fills in, grammar |
| `Font/Font….Nin_NX_NVN.bfarc` | `FontArchive` | font files (`scft/`) and fonts made of several of them (`fcpx/`) |
| `<name>.bfcpx` in it | `ComplexFont` | which font file is used for which characters, and how |
| `System/RegionLangMask.txt` | `RegionLanguageMask` | which languages this copy of the game allows, and which one it takes on a console |

`ResourceSystem` has `LoadMessages`, `LoadFonts` and `RegionLanguages`. `MessageGrammar` has the plural forms of the languages and the Korean rule for endings.

The library does not show texts and does not fill anything in: `MessageTag.GameData` says which value of the game a tag asks for, and what shows the text puts it there. Font files come out as
ordinary `.ttf` and `.otf`; the outlines in them are for other libraries.

| script | what it does |
|---|---|
| `texts.py` | the exe's text and font code, and `Decode` out of the console's library, for the other scripts |
| `textexe.py` | lets the exe look for every text, take apart every tag and read all fonts, and writes down what comes out |
| `textcases.py` | makes files and tags that the game does not have, mostly right and partly broken, and does the same with them |

`main121` is as in `../TextureFiles`, `sdk.bin` is the console's library (`nnSdk`) as in there. Needs `pip install unicorn zstandard`. Both take half a minute, with 10 processes.

```
python textexe.py main121 sdk.bin "<dump>/romfs" ../MSysROMSharp.Verify/TextReference-1.2.1.bin
python textcases.py main121 sdk.bin "<dump>/romfs" ../MSysROMSharp.Verify/TextCases-1.2.1.bin.gz 600
```

| mode | what it compares |
|---|---|
| `--text "<dump>/romfs"` | all 667,198 texts of the 14 languages, all 12,137 different tags, fonts, languages and rules of grammar. With a name behind it, it only prints what is compared. `textexe.py main121 sdk.bin "<dump>/romfs" - <name>` prints the exe's side |
| `--text-cases` | the made-up files |

A name is `USen ActorMsg/Boss.msbt`, `tag <bytes>`, `Font/<archive>`, `layout USen`, `languages`, `plural <language>` or `patchim <first letter>`.

What the exe itself runs in the check:
- `eui::MessageMgr`: `loadArchive` (0x71011e3000), `unloadArchive` (0x71022addb4), `findMessage` (0x7100d7af44), `findMessageSet` (0x7101a87e10), `getLayoutMessageSet` (0x7100f102d4), and with
  them `LMS_InitMessage` (0x7100ca6050) and `eui::MessageString::tryFindMessage` (0x7100d2d8ac)
- the removal of the tags from a text, the search for word attributes and the case
- the processor of tags that the game adds to the engine's (`game::ui`), up to the place where it asks the game for a value
- `eui::ScalableFontMgr::setupTextureCacheArg` (0x71011c5070), the list of the font names (0x71011c4b00), and `nn::fontll::ScalableFontEngineHelper::Decode` of the console
- the reading of `RegionLangMask.txt` and the choice of the language, the plural forms, and which Korean letters have a final consonant

What the scripts stand in for: the loading of the files' bytes, the memory managers, the values of the game and who speaks.

What was only read in the exe, not run: the drawing itself, so what the tags for ruby, size, colour and font do to it; how pauses and speeds are counted (`LetterAnimControl::update`, 0x71022a7958);
the putting in of the form that a grammar tag chooses, and with it `MessageGrammar.EndsWithPatchim`; the lookup of a font by its number (0x710122bc7c).

## What is easy to get wrong

- An archive that is loaded later is looked through first. All archives are numbered from the oldest on, and get new numbers when one is taken away (`MessageSet.Id`).
- A path has room for 255 bytes with ".msbt"; what is longer is cut.
- A label without text is found, but the game shows "EmptyMessage". For a label or a file that is not there it shows "LabelNotFound" and "MstxtNotFound". `MessageResult` tells them apart.
- The length of a text comes from where the next one starts. That one zero ends the text is only assumed.
- A number that is filled in gets its thousands set apart if its tag says so. The types 19, 20 and 34 never do, the other types besides 16 always.
- `Name` in a tag is hashed after the letters are cut to 8 bits and to 127 of them.

## Broken files

The game's own files are sound. These are what the exe does with others, and `--text-cases` has all of them:

| what is broken | the exe | the library |
|---|---|---|
| the file does not start with "MsgStdBn", or its byte order or size is wrong | does not look at that | the same |
| there is no `TXT2` | stops when it looks for a text | throws then |
| a label has a number past the last text | shows "LabelNotFound" | the same |
| the size of the characters is unknown | shows "EmptyMessage" for every text | the same |
| something points past the end of the file | reads what lies there | throws |
| a file in the text archive that is not a `.msbt` gets asked for by a path with the same hash as the last one | takes the first file, and stops if it is none with texts | gives a `MessageSet` with `IsOpen` false, which throws |
| a scrambled font file has the wrong key | there is no font | `Unscramble` gives null |
