# SmallFiles: the check of the smaller kinds of files against the exe

| file | class | what it is |
|---|---|---|
| `Cull/….bcul` | `Culling/CullFile`, `CullAreas` | which actors can be seen from each place |
| `Forest/…/TreeInfo.blwp` | `Forest/TreeInfoFile` | the kinds of trees |
| `Forest/…/Default.blwp`, `Rito….blwp` | `Forest/TreePlacementFile` | where the trees are |
| `Forest/…/Tree….blwp` | `Forest/TreeModelFile` | how each kind looks from far away |
| `UI/Map/HeightMap/….bhtmp` | `Layouts/MapHeightFile` | heights of the ground for the map screen |
| `Ecosystem/FieldMapArea/….beco` | `Ecosystem/FieldMapAreaFile` | the area that each place belongs to |
| `WorldMgr/AreaHeight/MainField.beco` (boot pack) | `Ecosystem/AreaHeightFile` | where the sky begins |
| `Game/DestructiblePiece/….dpi` | `Physics/DestructiblePieceFile` | which pieces of something hold on to which |
| `Game/BluePrint/CombinedActorInfo/….cai` | `Actor/CombinedActorInfo` | blueprints for Autobuild |
| `Preload/….bstar` | `Resource/PreloadList` | what is loaded ahead of time |

What the exe does that is easy to miss:
- A visibility file doesn't tell how many layers it has. That goes by where it is for (`CullArea.LayerCount`).
- The search in it ends at the first level that has cells, but not the one asked for. In the Depths one more number is added, and some actors are left out in some places.
- The first square of the surface has the number 0, which also stands for "nothing is loaded yet". If it is the very first place, the exe does not load its file. The library does.
- The number of trees at the start of the placement files is 0; the exe adds up the cells.
- `AreaHeightFile.GetSecondHeight` reads past the edge of its grid in the east and south, as the exe does.

| script | what it does |
|---|---|
| `small.py` | the exe's code for each of them |
| `smallexe.py` | runs it over all files, and at many places for those that are asked about places. `MSysROMSharp.Verify --small <romfs>` compares |

For the blueprints, the exe's test of the head is run. The other fields were read from the code of `loadCombinedActorInfo`, and not run.

`main121` and `sdk121.bin` next to it are as in `../TextureFiles`. Needs `pip install unicorn zstandard`. It takes about a minute with 10 processes.
