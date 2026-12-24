# LinkFiles: the check of the effect and sound links against the exe

`src/MSysROMSharp/Links` reads which effects and sounds each actor has, when they start and with what numbers (xlink2 in the game).

| file | class | what it is |
|---|---|---|
| `ELink2/elink2.Product.<version>.belnk.zs` | `LinkFile` | the links of all effects |
| `SLink2/slink2.Product.<version>.bslnk.zs` | `LinkFile` | the links of all sounds |
| `RSDB/XLinkPropertyTable….byml`, `XLinkPropertyTableList….byml` | `LinkPropertyTables` | the properties that they go by, such as speed or weather |
| `LinkEnums-1.2.1.txt` (from the exe) | `LinkPropertyTable.FindBuiltIn` | the enums of the program that such properties use |

- `LinkUser`: what one actor has. Its `Entries` are effects or sounds, or containers that choose from others: by a value (`Switch`), by chance, all together, one after another, mixed (`Blend`), on a grid, or
  with a jump. Triggers start them: always, with an action, or with a property.
- `LinkResource`: a user together with the properties of an actor, as the game joins them when it loads the actor.
- `LinkInstance`: the same with values. `Choose` says what a container starts, `IsTriggered` whether a trigger fits, `GetFloat` gives a number with its curve or its chance, `GetAssetName` the name of the effect or sound.
- `LinkSystem`: the random numbers of the game, and what sounds took last. Give all sounds the same one.

The library does not play anything, does not count frames and does not know the values: what uses it has to put them in.

What the exe does that is easy to miss:
- "Not the same twice" is remembered by each user for effects. For sounds it is shared by the whole game, in 2,048 places by the hash of the entry's name, so two entries can share a place.
- In `Blend` the upper bound does not belong to the range any more.
- Of several records for the same property, only the last one counts.
- An actor that does nothing in a slot has the action 0 there, which a condition can ask for.

| script | what it does |
|---|---|
| `links.py` | the exe's link code for the other scripts. Run by itself, it writes `src/MSysROMSharp/Links/LinkEnums-1.2.1.txt` |
| `linkexe.py` | lets the exe load both files with all users, choose from the containers and try the triggers of properties, and writes down what comes out |
| `linkcases.py` | makes files that the game does not have, mostly right and partly broken, and does the same with them |

`main121` is as in `../TextureFiles`, `sdk.bin` is the console's library (`nnSdk`) as in there. Needs `pip install unicorn zstandard`. Both take about half a minute, with 10 processes.

```
python links.py main121 ../../src/MSysROMSharp/Links/LinkEnums-1.2.1.txt
python linkexe.py main121 sdk.bin "<dump>/romfs" ../MSysROMSharp.Verify/LinkReference-1.2.1.bin
python linkcases.py main121 sdk.bin "<dump>/romfs" ../MSysROMSharp.Verify/LinkCases-1.2.1.bin.gz 130 1
```

| mode | what it compares |
|---|---|
| `--links "<dump>/romfs"` | both files, all lists and tables of properties, and all 3,390 users. With a name behind it, it prints both sides. `linkexe.py main121 sdk.bin "<dump>/romfs" - <name>` prints the exe's side |
| `--link-cases "<dump>/romfs"` | the made-up files. With a name behind it, it prints both sides |

A name is `E <hash>` or `S <hash>` for a user of effects or sounds (the CRC32 of its name), and `E 1000062` or `Ebroken 1000032` for a made-up file.

What the scripts stand in for: the loading of the files' bytes, the memory manager, the actor with its values (made up here), and the effects and sounds themselves: what would be started is written down.

Where the library differs on purpose, only with broken files: the exe does not check where it reads. If that is still inside of the file, it goes on with what it finds there, while the library stops. `--link-cases` counts
these apart. Cases are left out if the exe writes into the file itself at a wrong place, or if what comes out depends on where the file lies in the memory.

What was only read in the exe, not run: when an action starts its triggers (`LinkAction.IsPrefix`, `LinkActionTrigger.Flags` and the frames; what is in the tables is compared), the going on of
`Sequence` to its next entry, and the fading.

Whether an effect or a sound goes on for ever is not in these files, but in those of the particles and in the sound banks.
