# AnimationFiles: the checks of the animation sequence and event readers against the exe

| file | what it does |
|---|---|
| `asexe.py` | runs `as::Extractor`, the nodes, `as::Handle` and `as::Context::parseParameter` of the TotK 1.2.1 `main` on `.asb` files; the check is `--as` |
| `aevexe.py` | runs `nn::aev` on `.baev` files: the search by name, the events, their values, and which of them happen between two frames; the check is `--aev` |

```
python ../McLift/nso2bin.py "<dump>/exefs/main" main121
python asexe.py main121 "<dump>/romfs" --layout
python asexe.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/ASReference-1.2.1.bin
python asexe.py main121 "<dump>/romfs" --cases ../MSysROMSharp.Verify/ASCases-1.2.1.txt.gz
python aevexe.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/AnimationEventReference-1.2.1.bin
dotnet run --project ../MSysROMSharp.Verify -c Release -- --as "<dump>/romfs"
dotnet run --project ../MSysROMSharp.Verify -c Release -- --aev "<dump>/romfs"
```
Needs `pip install unicorn zstandard`. Each takes about half a minute.

All 1,035 `.asb` files, 3,000 small ones with a few words changed, and all 896 `.baev` files match.

Limits:
- Nothing is played: the animations themselves are in the models (`.bfres`), which the library does not read.
- A few parameters of the sequences are called Unknown: the exe reads them, but what for was not found out. No reader was found for the
  number at +8 of a command.
- Event parameters of the types 2 and 4 are refused. No file has one.
- The `.baev` files were only checked as they are, apart from the version and the name in the header. No altered ones were made. The name in the
  header is empty in all of them, so that it goes in front of what is searched for is only read from the code.
