# BakeFiles: the check of the baked light against the exe

`BakeFile` reads `Bake/Scene/….bkres` and `Bake/Model/….bkres`. Each is an archive with `bkdat.byaml`, which says for every material of every model where its light is in the baked textures. The textures are ordinary files (`TexToGo/RBake_….txtg`, `ResourceSystem.LoadTexture`).

- In a scene, a model is found by the instance hash of its actor and the number of the model in its model file: `BakeElement.Find(hash, number)`. The files in `Bake/Model` go by the name of the model.
- `BakeModel.GetTexcoordTable` is what the shaders get, one row for each material.
- The main field has a file for each square of 125 m and each layer (`BakeFile.GetScenePath`). Which squares are loaded around the camera, and up to which distance, is up to the user of the library; the numbers for it are in `Bake/Config/Project/SceneLayerConfig`.

`bakeexe.py` lets the exe's own loader (engine::resource::BakeResource, 0x71010c0dd0) read all 10,942 files, and writes down every number. With `cases` it changes 3,000 files and does the same. `MSysROMSharp.Verify --bake <romfs>` and `--bake-cases` compare.
Files whose offsets lead outside are refused here; the exe reads on in other memory. Textures inside of the file are possible, but no file has them, and this was not run.

`main121` is as in `../TextureFiles`. Needs `pip install unicorn zstandard`. It takes half a minute with 10 processes.
