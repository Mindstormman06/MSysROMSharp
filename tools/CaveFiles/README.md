# CaveFiles: the check of the cave and .vsts readers against the exe

`src/MSysROMSharp/Caves` reads the caves (`Cave/`, `CaveBounding/`), `src/MSysROMSharp/Stats` what the game knows of the ground and the space of a scene (`GrassStats/`, `VolumeStats/`).

| file | class | what it is |
|---|---|---|
| `Cave/cave017/<name>/C.crbin` | `CaveFile` | the tree of a cave's cells: `CaveChunks` for caves, `CaveQuads` for the Depths (`MinusField/Full`) |
| `C.crbin.<hash>/000000.chunk`, `.quad` | `CavePage` | the meshes, in pages that are loaded one by one |
| `CaveBounding/MainField/<hash>.vsts` | `CaveBounding` | boxes that the inside of a cave is in. The hash is that of the cave's actor in its map |
| `GrassStats/<scene>/…` | `GrassStatsScene`, `GrassStatsUnit` | where grass can grow, and what else grows there |
| `VolumeStats/<scene>/…` | `VolumeStatsWorld`, `VolumeStatsUnit`, `VolumeStatsArea` | an octree of voxels: what is inside of a cave or indoors, how far the way out is, how dense the forest is |

`ResourceSystem` has a method for each: `LoadCave`, `LoadCaveChunk`, `LoadCaveQuad`, `LoadCaveBounding`, `LoadGrassStats`, `LoadGrassStatsUnit`, `LoadVolumeStats`,
`LoadVolumeStatsUnit`, `LoadVolumeStatsPartials`. `RuntimePath.Cave` makes the path of a cave's file from the one its actor has.

| script | what it does |
|---|---|
| `cave.py` | the exe's cave module, grass numbers and `game::vstats`, for the other scripts |
| `caveexe.py` | loads every file with the exe, and writes down what comes out |
| `cavecases.py` | makes up files by chance, for what the game's own files do not have, and does the same with them |

`main121` and `sdk121.bin` are as in `../TextureFiles`. Needs `pip install unicorn zstandard`. Each of the 6 processes takes 1.6 GB of memory, so run one script at a time.

```
python caveexe.py main121 sdk121.bin "<dump>/romfs" ../MSysROMSharp.Verify/CaveReference-1.2.1.bin
python cavecases.py main121 sdk121.bin "<dump>/romfs" ../MSysROMSharp.Verify/CaveCases-1.2.1.bin.gz 100
```
The first takes about four minutes. Then:

| mode | what it compares |
|---|---|
| `--caves "<dump>/romfs"` | all files. With a part of a path behind it, it only prints what is compared. `caveexe.py main121 sdk121.bin "<dump>/romfs" - <part of a path>` prints the exe's side |
| `--cave-cases` | the made-up files |

What the exe itself runs in the check:
- `game::cave::ResourceHandle::setResource` (0x7101376ab4) and the check of a file (0x7101376c70)
- `ChunkedMeshMgr::updateDynamicData` (0x71008f9934) and `SetupQuadStreams` (0x7100900120), which make what is drawn of every node: its transform, pages, indices
- the names of the pages' folder, and `tera::ImageResourceMgr::loadResource` (0x7100c235a4) with the three ways a page is unpacked
- `game::component::CaveEnvironment::postInitialize` (0x71015911a4)
- the grass numbers (0x7100b82f08, 0x7100a80ff4, 0x7100a80c8c): every cell of every unit
- `game::vstats`: worlds, units (`loadResource`, 0x7100bdd0f8), `Area::query` (0x7100a32ec4) at 24 places in each area, `Unit::query` (0x7100a32d1c)
- `game::resource::FixResourcePath` (0x71008104e0)

What the scripts stand in for: the loading of the file's bytes, the memory managers, the parameters of the surface's changes, and handing the meshes to the graphics chip.

## Caves

- A page is as large as the list of pages says. What the packed data leaves open at its end is 0 in the library; the game has there what was in memory before.
- The vertices of a page are seven words each, which only the shader takes apart (`CaveVertex`). The game's code never looks into them, so what they mean isn't known from it.
- Which nodes to draw, and which pages to load, depends on the camera and is not part of reading the files. `Children`, `ChildPages` and `GetOctant` have what it is decided by.
- `Cave/Data/<folders>/x` stands for `Cave/cave017/<folders>/C.crbin`; `MinusField_` in the path of an actor becomes `MinusField/`.
- The exe can read a third kind of mesh, behind the header of a cave without pages of its own. No cave of the game has one, and the library does not read it.

## Grass and volumes

- The places, sizes and counts of the units come from `context.vsts`. The exe has them itself for the surface, and for grass in the Depths, too.
- The surface has units that are exchanged when something in the story has happened. Which are on is in the save data: hand the changes that have happened to `LoadVolumeStatsUnit`.
- 12 files, `GrassStats/MainField/X13_Z9__…` with a third or fourth part, are outside of what the game asks for.
- Members called `Value…` are read into memory by the exe, but the code that was looked at doesn't say what they are for.

## What the game does with files it does not have

- Where a file makes the exe read outside of its memory, the library throws. It also throws if a volume file is cut off in a place that the exe would only read later. Such cases are left
  out of the made-up files.
