# TerrainFiles: the check of the terrain reader against the exe

`src/MSysROMSharp/Terrain` reads the ground of a place (`TerrainArc/`) and hands over what the game's terrain library (`tera`) has in memory after loading.

| file | class | what it is |
|---|---|---|
| `<place>.tscb` | `TerrainScene` | which kinds of image there are, the materials, and a tree of square areas |
| `<place>/*.ta.zs` | `TerrainImage` | the images of up to four areas: heights, materials, water, grass, baked light |

`ResourceSystem.LoadTerrainScene(path)` gives the first, `LoadTerrainImages(scene, area, info)` the image of an area. As in the game, that also gives the images
of the other areas in the same file.

| script | what it does |
|---|---|
| `terrain.py` | the exe's terrain library, for the other scripts |
| `terexe.py` | loads every scene and every archive with the exe, and writes down what comes out |
| `tercases.py` | makes up files by chance, for what the game's own files do not have, and does the same with them |

`main121` and `sdk121.bin` are as in `../TextureFiles`. Needs `pip install unicorn zstandard`.

```
python terexe.py main121 sdk121.bin "<dump>/romfs" ../MSysROMSharp.Verify/TerrainReference-1.2.1.bin
python tercases.py main121 sdk121.bin ../MSysROMSharp.Verify/TerrainCases-1.2.1.bin.gz 1500 700
```
The run over all files takes four to five minutes with 6 processes, the made-up ones one. Then:

| mode | what it compares |
|---|---|
| `--terrain "<dump>/romfs"` | all 12 scenes and 10,670 archives. With the name of a scene behind it, it only prints what is compared, and with a part of a path after that, the images. `terexe.py main121 sdk121.bin "<dump>/romfs" - <scene> [part]` prints the exe's side |
| `--terrain-cases` | the made-up files |

What the exe itself runs in the check:
- `tera::Scene::loadBinaryTerrainScene` (0x7100dcd690) with all it calls
- `tera::ImageResourceMgr::loadTerrainImageSync` (0x7100cd0554) and `loadResource` (0x7100c235a4): which file, the unpacking, the archive, which image is whose,
  and the functions that put the bytes in order: `HeightMapResource` (0x7102ad09a4), `MaterialMapResource` (0x7102ad10f0), `NormalMapResource` (0x7102ad1318)
- the driver's code for the size of an image in the order of the chip

What is compared: every value of the scene, its kinds of image, materials and areas, the order of the areas, which file is asked for, and every byte of every image.

What the scripts stand in for: the loading of the file's bytes, the memory manager, and handing the images to the graphics chip.

## Images

- Heights: 16 bits a texel. `TerrainScene.GetHeight` makes a height of them. Water has four values of 16 bits, the first of them the height.
- `GetBounds` gives the highest and lowest of each 2x2 texels, 4x4, and so on. The files of water have them, those of heights do not: the game works them out on
  loading, and so does the library.
- Materials: four bytes a texel. What they mean (two materials, how much of the second, a hole) is decided by shaders, not by the code checked here.
- Normals have no files. The game's graphics chip makes them from the heights.
- An area without an image is filled with `TerrainImageInfo.ClearColor`. The library then returns no image.

## What the game does with files it does not have

- Scenes of the older versions 0 to 6 are read too, with what the exe sets for them.
- An archive that is not packed must be at a multiple of 0x80 in memory. The exe does not see to that, so it works by luck. The library reads it.
- A packed file with a single image (`archive_level` 0) does not work in the exe: it unpacks over the wrong memory. The library throws.
- Where a file makes the exe read or write outside of its memory, or never end, the library throws. A file of its own that is longer than its image is cut.
- Where a file leaves a part of an image open, the game has there what was in memory before. In the library it is 0.

## Limits

- Which areas to load, and how finely, depends on the camera and is not part of reading the files.
- The textures of the ground are `.bntx`/`.txtg` files (`../TextureFiles`). `TerrainMaterial.TextureIndex` is as in the file; the game sets it anew from
  `System/GameGraphics/TextureUserData/<name>.game__gfx__TextureUserData.bgyml`, which `LoadGeneralFormat` reads.
- The XML form of a scene, which the exe can still read, is not read. The game has no such file.
