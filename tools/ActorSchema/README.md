# ActorSchema: the game's actor components, and the check against the exe

`src/MSysROMSharp/Actor/ActorComponents-1.2.1.txt` says what each of the 167 component slots of a `GameActor` is: the reference that
names its file, when and as what class the file is loaded, what happens without it, which slots it fills, and the initialization order.
It is read out of the TotK 1.2.1 `main` by running its code under Unicorn.

| file | what it does |
|---|---|
| `actorexe.py` | shared: has the exe put an actor together (`ActorBase::initializeActor_`), with documents the exe itself loads and links |
| `extract.py` | writes the component table (a few seconds). The rules the test cannot see were read in the code; they are listed at its top |
| `reference.py` | every actor of the romfs, as a hash per actor (about 2 minutes); with `--text` the text of single ones |
| `files.py` | the files that a component's parameters name: `--table` writes `ActorFiles-1.2.1.txt`, `--cases` made-up documents, otherwise every actor of the romfs (3 to 6 minutes) |
| `cases.py` | made-up actors and paths: missing files, wrong classes, slot conflicts, chains of parents, too many blackboard tables (about 40 s) |

```
python ../McLift/nso2bin.py "<dump>/exefs/main" main121
python extract.py main121 ../../src/MSysROMSharp/Param/ParamSchema-1.2.1.txt ../../src/MSysROMSharp/Actor/ActorComponents-1.2.1.txt
python reference.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/ActorReference-1.2.1.bin
python files.py main121 --table ../../src/MSysROMSharp/Actor/ActorFiles-1.2.1.txt
python files.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/ActorFilesReference-1.2.1.bin
python files.py main121 --cases ../MSysROMSharp.Verify/ActorFileCases-1.2.1.txt.gz 9000
python cases.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/ActorCases-1.2.1.txt.gz
dotnet run --project ../MSysROMSharp.Verify -c Release -- --actors "<dump>/romfs"
dotnet run --project ../MSysROMSharp.Verify -c Release -- --actor-cases "<dump>/romfs"
dotnet run --project ../MSysROMSharp.Verify -c Release -- --actor-files "<dump>/romfs"
dotnet run --project ../MSysROMSharp.Verify -c Release -- --actor-file-cases
```
Needs `pip install unicorn zstandard`.

What is compared, for each actor: what is in every slot, the order and the steps of the initialization, the blackboard tables, every
file that is asked for, and the game parameters (`--actors`); and the files that the parameters name, with those that these name in turn,
and whether the component refuses them (`--actor-files`). All 15,062 actors with a pack match, and so do 6,200 made-up actors and 9,000
made-up sets of component files.

Limits:
- Each component runs alone in `files.py`. What it needs from the rest of the running game is not there. For the components whose
  initialization does not get to its end that way, only the files asked for up to there are known. For 23, 32, 34, 42, 54, 58, 62-66,
  74, 86, 88, 104, 107, 110, 111, 123, 130, 132-135, 144, 146, 147, 161 and 166 no real file ran through to the end.
- A made-up actor the exe refuses is only checked for being refused in the library too, not for the reason.
- Not followed: the models of UMii (slot 156), which the running game puts together, the files of Cave and CaveEnvironment (46, 47),
  which depend on the scene, and what a Shooter creates for a weapon made from the pouch (`IsAttachInitAllCreate`).
- That a second entry for a `BrainVerb` (43) loads nothing is read in the code (0x7100d8f6d0). The made-up cases check it.
- The model component (2) runs without its `postInitialize`: that it refuses a missing model is read in the code (0x7102474994). It also refuses a
  file without a model of the name it asks for. The loader does not open the model to look for that, but `--actor-files` does: all have it.
- Not followed: the models that `GameGraphicsModule::getActorSubModels` (0x7100e3db78) adds for weapons and shields with something fused to them.
- The names of physics files are followed, but these files are not opened.
