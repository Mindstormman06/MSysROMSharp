# SceneFiles: the check of the light of the scenes against the exe

`SceneEnvironmentFile` reads `Env/GameScene.Nin_NX_NVN.genvb` (`ResourceSystem.LoadSceneEnvironment`): the light, fog, sky, shadows, cube maps and picture effects of the world and the menus. It is an archive with more than 800 files of 50 kinds, and sets that say which files belong together. The world uses the set "Master_Field", the menus the set "UI".

- `Sets` has, for each set, which file goes with which kind (`SceneFileKind.Id`). The game puts them to use in the order of the numbers. The 24 kinds with the extension `baglenv` are filled one after the other.
- `Missing` is what the sets ask for and the archive doesn't have. The game makes the names in the sets lower case, but not those in the archive.
- Nearly all files are parameters (`SceneFileEntry.ReadParameters`). The files have only hashes of the names; `AglParameter.Name` gives the name where the exe has it. For 0.1 % it has none: the game doesn't look for those.
- `SkyTextures` (`.skybin`) are the scattered light of the sky, worked out beforehand: three textures without a name in the exe.
- `ResourceSystem.LoadSceneConfig` is the configuration of a scene (`gsys.bgmsconf`). The other files in `Shader/ApplicationPackage.Nin_NX_NVN.release.sarc` are parameters too (`AglParameterArchive`), or shaders (`AglShaderArchive`).

How the parameters move from place to place and hour to hour is not in here: that is what the game does with them.

`sceneexe.py` lets the exe's own loader (gsys::ModelSceneEnv::loadBinaryImpl, 0x7100e2faf8) read the file and 400 changed copies (names, kinds and cube maps mixed up) and writes down all lists and sets. `MSysROMSharp.Verify --scenes <romfs>` compares. The textures of the sky were read from the code, not run: the exe only copies them to the graphics chip.
`aglnames.py` makes `src/MSysROMSharp/Param/AglNames-1.2.1.txt`. It also covers the 39 filters of the menus (`UI/MultiFilter.sarc`, `ResourceSystem.LoadMenuFilter`), which are parameter files of the same kind.

`main121` and `sdk121` are as in `../TextureFiles`. Needs `pip install unicorn zstandard numpy`. It takes a minute.
