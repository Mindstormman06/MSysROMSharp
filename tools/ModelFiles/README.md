# ModelFiles: the check of the model file reader against the exe

`src/MSysROMSharp/Models` reads `.bfres` files: models, their animations, and cameras. The files are those of NintendoWare G3d2 15.3.1, which
is part of the TotK 1.2.1 `main`.

| file | what it does |
|---|---|
| `modelexe.py` | runs the exe's own code on every model file, and writes down what it reads |
| `modelcases.py` | makes up files by chance, for what the game's own files do not have; used by `modelexe.py --cases` |

```
python ../McLift/nso2bin.py "<dump>/exefs/main" main121
dotnet run --project ../MSysROMSharp.Verify -c Release -- --model-dump "<dump>/romfs" models.dat
python modelexe.py main121 models.dat ../MSysROMSharp.Verify/ModelReference-1.2.1.bin
python modelexe.py main121 --cases ../MSysROMSharp.Verify/ModelCases-1.2.1.bin.gz
dotnet run --project ../MSysROMSharp.Verify -c Release -- --model "<dump>/romfs"
dotnet run --project ../MSysROMSharp.Verify -c Release -- --model-cases
```
Needs `pip install unicorn numpy`. `models.dat` takes 850 MB. The run over all files takes about a minute with 12 processes. To look at one file:
`modelexe.py main121 models.dat --text <part of the path>`, and `--model-text "<dump>/romfs" <part of the path>` for what the library reads.

All 14,067 different model files of the game and 600 made-up ones match. 240 of those are full of numbers so small that the game takes them as 0 (`GameFloat`).

What the exe itself runs in the check:
- loading (`engine::resource::ModelResource` 0x710075ba6c, 0x7100d97b5c, `agl::g3d::ResFile::Setup` 0x710075cef0): where the buffers are, and which
  further files are loaded along with it
- the names shared by all files (0x710075c474) and the search by name (0x7101258738)
- samplers (0x7100030af4), shader options (0x7100764814) and shader parameters (0x710007207c)
- all values of animations: bones (0x7100c01a40, 0x7100c019b8), materials (0x7100072b44, 0x7100072d20, 0x7100072e2c), visibility (0x710007f338),
  cameras (0x7100f28434), and the camera tracks inside of event cameras, `.recb` (0x7102461f2c)

What is only compared with a second reader, written in Python from the offsets seen in the exe, because the exe reads it in the middle of large
functions: the plain fields of bones, shapes, meshes, boxes, render infos, which attribute and sampler goes where, and the constants of material
animations. The relocation table is applied by the console's own SDK, which is not in the exe; that is written in Python as well.

The numbers of the vertices are turned into floats by the GPU, so there is no code of the game to compare with. Instead `--model` looks whether
every corner of every triangle is inside of the box that the file has for its mesh. All 185,442,723 are. 12,886,764 more belong to shapes whose
vertices follow several bones. Their boxes are in the space of a bone, so they are not looked at.

Limits:
- Nothing is posed: a bone's place is what the file has, relative to its parent. The game's animation player is not there.
- Shape animations and key shapes are not read. No file of the game has any; `ModelFile.ShapeAnimationCount` says whether a file has some.
- Textures (`.txtg`) and shaders (`.bfsha`) are not read. A material only has their names, and the options and parameters it gives to its shader.
- The place to which the game moves the whole camera after an event camera is worked out (0x7100f28180) is not applied.
