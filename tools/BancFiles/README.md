# BancFiles: the check of the map reader against the exe

`src/MSysROMSharp/Banc` reads the maps (`Banc/….bcett.byml`), and works out from the `GameBancParam` of a scene which map files belong to it.
`src/MSysROMSharp/Actor/ActorInfoTable.cs` reads the tables about actors (`RSDB/`) that this needs.

| file | what it does |
|---|---|
| `infoexe.py` | runs the TotK 1.2.1 exe's own code on the actor tables; `bancexe.py` needs its output |
| `bancexe.py` | runs the exe's map loading on every map, and writes down what it makes of it |
| `banccases.py` | makes up maps by chance, for what the game's own maps do not have; used by `bancexe.py --cases` |
| `sceneexe.py` | runs the exe's code that chooses the map files of a scene, for every `GameBancParam` |
| `funcexe.py` | runs single functions: the names of the files of a map, and the sines and cosines of its rotations |
| `romfs.py` | reads the files of the dump for these scripts |

`main121` is the unpacked `main` (`../McLift/nso2bin.py`), and `sdk121.bin` the `sdk` of the same dump, unpacked the same way. `documents.pkl` comes from
`../ParamSchema/collect.py`. Needs `pip install unicorn zstandard`.

```
python infoexe.py main121 "<dump>/romfs" infos.pickle ../MSysROMSharp.Verify/ActorInfoReference-1.2.1.bin
python bancexe.py main121 sdk121.bin infos.pickle "<dump>/romfs" ../MSysROMSharp.Verify/BancReference-1.2.1.bin
python bancexe.py main121 sdk121.bin infos.pickle "<dump>/romfs" --cases ../MSysROMSharp.Verify/BancCases-1.2.1.bin.gz
python sceneexe.py main121 documents.pkl ../MSysROMSharp.Verify/BancSceneReference-1.2.1.bin
python funcexe.py main121 sdk121.bin infos.pickle "<dump>/romfs" ../MSysROMSharp.Verify/BancFunctions-1.2.1.txt.gz
```
The run over all maps takes three minutes with 12 processes, the others less than one. Then, with `dotnet run --project ../MSysROMSharp.Verify -c Release --`:

| mode | what it compares |
|---|---|
| `--actor-info "<dump>/romfs"` | the tables about actors |
| `--banc "<dump>/romfs"` | every map of the game |
| `--banc-cases "<dump>/romfs"` | the made-up maps |
| `--banc-scenes "<dump>/romfs"` | the files of every scene |
| `--banc-functions` | the names of files, sines and cosines |
| `--banc-text "<dump>/romfs" …` | nothing; it prints what the library reads |

What the exe itself runs in the check:
- `engine::banc::BancEntity::initializePlacementGroups` (0x7100b85974) and `initializeMapUnits` (0x7100b85d98) as a whole, with all that they call:
  actors, links, rails, AI groups, placement groups, groups of actors, and the game's own part, `game::banc::InitPreActorMapData` (0x7100770cf0) and
  `PlgGdTable::initialize` (0x7100fa530c)
- `engine::actor::ActorInfo::initialize` (0x7100abbb84) and the tables it reads
- `game::scene::component::BancLoadMgr`: `setup` (0x7100ed3214), `loadBanc` (0x7100b12aa0) and `loadDynamicBancEntitiesByPos` (0x7100b1cf84), the last for
  a walk over the map
- `sinf` and `cosf` of the console's own library, which round some angles differently than other libraries

What is not run by the exe there: the allocator, locks and other parts of the console, which the scripts stand in for. A script stops at a function of the
console that it does not know.

Equal hashes: the game sorts with a heap sort that does not keep their order, and searches the table of rails over its full size, which is 4,000 for the static
maps (`game::module::ModuleMgr::getModuleCreateArg`, 0x71012b79c4). The library does the same, so it finds the same one. No map of the game has two rails
with the same hash.

Limits:
- Nothing is decided that depends on the save data or on where the player is, except for `BancScene`'s questions about a position. `BancActor.Presence` has
  the flag that an actor depends on, and `CreateRadius` the distance; whether it exists now is for the user of the library.
- A map only knows its own rails. In the game all static maps share one table, so a mod could name a rail of another map. No map of the game does.
- A dynamic map would get one of three smaller tables for its rails (50, 50 and 100), depending on what else is loaded. The library takes 4,000 there too. That
  could only matter for equal hashes, or for more rails than fit, and no dynamic map of the game has any rails.
- `Dynamic` and `Phive` of an actor are handed over as the file has them. The components of the actor read them later.
- The files beside a map (static compounds for physics, resources of areas, …) are not read.
