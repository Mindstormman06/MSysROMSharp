# ParamSchema: the game's parameter classes, and the check against the exe

How a list or map in a `.bgyml` inherits from its `$parent` depends on the class the exe loads the file into, not on the file.
`src/MSysROMSharp/Param/ParamSchema-1.2.1.txt` holds those classes, read out of the TotK 1.2.1 `main` by running its code under
Unicorn. Nothing in it is written by hand.

| file | what it does |
|---|---|
| `extract.py` | writes the schema: every registered class, its members, value types and enums, built-in defaults, inheritance modes, fixed sizes and base classes (about 20 s) |
| `ppexe.py` | shared: runs exe code, and builds BYML for it |
| `collect.py` | gathers every `.bgyml` of a romfs into one file for `ppref.py` |
| `ppref.py` | has the exe load, link and read every document, and writes a hash per document (about 40 s); `--unmarked` checks its way of reading defaults |
| `ppcases.py` | the same for made-up documents: every inheritance mode, `$type`, `?` sub-paths, refused values, wrong node types, BYML node types TotK does not use; and an empty document of every class |

```
python ../McLift/nso2bin.py "<dump>/exefs/main" main121
python extract.py main121 ../../src/MSysROMSharp/Param/ParamSchema-1.2.1.txt 12
python collect.py "<dump>/romfs" docs.pkl
python ppref.py main121 docs.pkl ../MSysROMSharp.Verify/ParamReference-1.2.1.bin 10
python ppcases.py main121 ../MSysROMSharp.Verify/ParamCases-1.2.1.txt.gz 500
dotnet run --project ../MSysROMSharp.Verify -c Release -- --params "<dump>/romfs"
dotnet run --project ../MSysROMSharp.Verify -c Release -- --param-cases
```
Needs `pip install unicorn zstandard`.

Defaults are what an empty object of the class returns from its own getters, after all of the exe's startup code
(`.init_array`, 10,673 functions) has run.

What is checked (1.2.1):
- `--params`: all 104,631 documents of the romfs, 34,985 of them with parents, read the same as in the exe, after inheritance: which
  members are set, and the value of every member, set or not. `MergedWithDefaults` is checked against the same values.
- `--param-cases`: an empty document of each of the 1,751 classes, and 500 made-up sets (1,735 documents). Another 11,499 sets
  (40,464 documents) matched too.

Limits:
- `ppcases.py` leaves out the odd set the game itself crashes on (it reads through a null pointer while linking parents). The library
  reads those without an error.
- The schema is for 1.2.1. Another version needs its own run, with the addresses in `ppexe.py` looked up again.
