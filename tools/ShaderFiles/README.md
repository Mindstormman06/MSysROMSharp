# ShaderFiles: the check of the shaders against the exe

`src/MSysROMSharp/Shaders` reads the compiled shaders of the game and finds the one that the game would take.

| file | class | what it is |
|---|---|---|
| `Shader/….bfsha` ("FSHA") | `ShaderArchive`, `ShadingModel` | the shaders of models: thousands of programs, one for each set of choices that is used |
| "BNSH", in `.bfsha`, effects and menus | `ShaderFile`, `ShaderProgram`, `ShaderStageCode` | the programs themselves: the code of each stage for the graphics chip, what the driver needs besides, and in which slot it looks for a texture or buffer |
| `….sharcb` ("BAHS") in `Lib/agl/`, `Lib/gsys/`, `Lib/tera/` and `Shader/ApplicationPackage` | `AglShaderArchive`, `AglShaderProgram` | the shaders of the engine: light, shadows, fog, grass and so on, with a variation for each value of a define |
| `Shader/ApplicationPackage.….sarc` | `ApplicationPackage` | those of the game, with the list of them and some settings |
| `.bushvt` in `.blarc` | `ShaderVariationTable` | which program a material of a menu gets |

How the game goes from a material to a program:
1. The material names the archive and the shading model. With "gsys_override_shader" on, the model with "_override" behind its name comes first; the game's files have none.
2. The options of the shading model start with their defaults. Those of the material come over them, and then five that the game works out from the render infos of the material (`RenderState`).
3. All choices together are a key. The programs are sorted by it, and `ShaderSelection.FindPrograms` gives the few with the same key.
4. When the game draws, it chooses among them by the pass and the number of bones of a vertex (`SetDynamic`, `FindProgram`).

A choice that has no program gives none, here as in the game; every material of the game's files has some. The code of the terrain goes on from there: for the models `TeraTerrain`, `TeraWater`,
`TeraWaterQuickSand` and `TeraRoute` it sets the options "tera_render_type", "tera_render_normal" and so on by the shape that it draws (0x7102afcd10), which is left to whoever draws the terrain.

What is not here: the code is for the graphics chip of the console, and is given out as it is. The `.gsh` files next to the archives in `Lib/` are for the console before, and `arrow.raw` is a bare picture: the library opens them as data.

| script | what it does |
|---|---|
| `shaders.py` | the exe's shader code for the other scripts |
| `shaderexe.py` | lets the exe read all 2,309 shader files: every option, name, slot and key, the search for every program of every model, and the code of each program |
| `shadercases.py` | changes seven small files, mostly to something that could be, partly to something broken, and does the same with them. A broken file that gives something else at another address in memory is left out |
| `materialexe.py` | lets the exe choose the shader of every material of every model |

`main121` is as in `../TextureFiles`. Needs `pip install unicorn zstandard numpy capstone`. The first two take 25 seconds and 2½ minutes with 10 and 12 processes.

```
python shaderexe.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/ShaderReference-1.2.1.bin
python shadercases.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/ShaderCases-1.2.1.bin.gz 2500 2
MSysROMSharp.Verify --model-dump "<dump>/romfs" models.dat
python materialexe.py main121 "<dump>/romfs" models.dat ../MSysROMSharp.Verify/MaterialReference-1.2.1.bin
```

| mode | what it compares |
|---|---|
| `--shaders "<dump>/romfs"` | all shader files. With a name behind it (`merge_tar`, `Common/table`, `agl_resource/agl_common.sharcb`, `BombFruit/0`), it prints what the library makes of that one; `shaderexe.py main121 "<dump>/romfs" - merge_tar` prints what the exe does |
| `--shader-cases "<dump>/romfs"` | the changed files. With a name behind it (`"made up 2000056"`), it prints both sides |
| `--materials "<dump>/romfs"` | the state and the shader of all materials. With a file behind it (`Model/Enemy_Bokoblin.Bokoblin_Red.bfres`), it prints them |
