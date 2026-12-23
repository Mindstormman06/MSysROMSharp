# TextureFiles: the check of the texture reader against the exe

`src/MSysROMSharp/Textures` reads the textures of the game and hands over what the game gives the graphics chip: the size, the format, the memory, and how
it is looked at (which channel goes where).

| file | class | what it is |
|---|---|---|
| `.txtg` | `TextureFile` | the textures of models and effects (`TexToGo/`), packed image by image |
| `.bntx` | `TextureArchive` | the pictures of menus and maps (`UI/`), some of `TexToGo/`, and `timg/__Combined.bntx` in the layout archives, with many in one file |

Both make a `Texture`. `Texture.Memory` is in the order of the chip. `ReadTexels(layer, level)` gives one image row by row, still in its format (BC, ASTC, …).
Unpacking those to colours is the chip's job, not the game's, so it is not done here.

| script | what it does |
|---|---|
| `nvn.py` | the exe together with the console's own graphics driver (NVN, in the `sdk`), for the other scripts |
| `texexe.py` | loads every texture with the exe and the driver, and writes down what comes out |
| `texcases.py` | makes up files by chance, for what the game's own files do not have, and does the same with them |

`main121` is the unpacked `main` (`../McLift/nso2bin.py`). `sdk121.bin` is the `sdk` of the same dump, unpacked the same way. Needs `pip install unicorn zstandard`.

```
python texexe.py main121 sdk121.bin "<dump>/romfs" ../MSysROMSharp.Verify/TextureReference-1.2.1.bin
python texcases.py main121 sdk121.bin "<dump>/romfs" ../MSysROMSharp.Verify/TextureCases-1.2.1.bin.gz 2000
```
The run over all files takes two and a half minutes with 12 processes, the made-up ones half a minute with 6. A process takes 2 GB of memory. Then:

| mode | what it compares |
|---|---|
| `--textures "<dump>/romfs"` | all 45,479 textures of the 44,023 files. With a part of a path behind it, it only prints what is compared. `texexe.py main121 sdk121.bin "<dump>/romfs" - …` prints the exe's side |
| `--texture-cases` | the made-up files |

What the exe itself runs in the check:
- `game::gfx::TexToGoMgr::loadTexture` (0x7100865d84), with the library txtg that it calls: `Extractor::initializeResource` (0x71026812d4) and `loadResource`
  (0x7102681660), the unpacking, and the function that brings rows into the order of the chip (0x7102683290)
- `shaft::texture::TextureResourceMgr::loadBntxTexture` (0x71008b2e30), with nn::gfx's setup of the texture and its view
- the driver's code that lays a texture out in memory, and its copy from there to rows, which gives the images to compare

What is compared: every value that the game and the driver keep of a texture and its view, all of its memory, and all images of all layers and levels. With the
made-up files also which files the exe asks for, one after the other, and whether it got through the file.

What the scripts stand in for: the loading of the file's bytes (checked on its own with `--zs`), the memory manager, and the console's answers about its chip.

## Which file is loaded

`ResourceSystem.LoadTexture(name)` does what the game does for a name:
1. `TexToGo/<name>.txtg`
2. if that is not there, `TexToGo/<name>.bntx`
3. if the `.txtg` is there but its header is broken or its format unknown, `Tex/<name>.bntx`. The game has no such folder, so nothing comes of it

With nothing found the result is null. What the game then shows (nothing, or a stand-in texture) is up to the part that asked.

If an image in a `.txtg` turns out broken, the game keeps the texture with what it has so far, and so does the library; `Texture.IsComplete` is false then.

## Limits

- An image that is too large or too small for its place makes the exe write or read past the end of memory, and what it gets there is chance. The library throws.
- A `.bntx` with its texture in plain rows, or with several samples per pixel, is refused. No file of the game is like that, and it was not looked into.
- The table that says how the ground uses a texture (`System/GameGraphics/TextureUserData/<name>.game__gfx__TextureUserData.bgyml`) is a parameter file, read
  with `LoadGeneralFormat`.
- `UI/Map/HeightMap/*.bhtmp` are not textures but tables of heights, and are not read.
