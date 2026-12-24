# EffectFiles: the check of the effects against the exe

`src/MSysROMSharp/Effects` reads the particle effects (nn::vfx2 and shaft::effect in the game) and the ways of weapons.

| file | class | what it is |
|---|---|---|
| `Effect/EffectFileInfo.….byml` | `EffectFileList` | which file has an effect, and which files are always loaded |
| `Effect/….esetb.byml` | `EffectFile` | effects with the names of their textures and models |
| `PtclBin` in it ("VFXB") | `ParticleFile` | the effects themselves (`EmitterSet`, `Emitter`), shapes, models and shaders |
| `Effect/Blur/….wbr` | `SwordBlurFile` | where a weapon is in each attack of an actor, 10 times for each frame, for the trail of light behind it |

What the exe does that is easy to miss:
- When a file is loaded, the game works out a good part of an emitter's numbers from others. `Emitter` has the numbers as they are afterwards.
- An emitter whose shape comes from a shape of the file starts one particle for each of its corners; if the shape is not there, one.
- A model for the particles is only used if the emitter has no plugin, or the plugin "AreaLoop".
- Shaders are mostly not in the file itself. It has keys, and the game looks for the same key in the last of the files that are always loaded (`ResourceSystem.ResidentEffects`, `ParticleShaders.Find`).
- Curves with keys at the same time, or out of order, give what the exe's search gives. A table of 8 keys with none in use gives its first place, or what is in front of it.
- An arc of a weapon is taken if the name of the animation is the same and the frame is in it, or up to one frame outside of it.

The library does not move or draw particles, and gives shaders out as they are.

| script | what it does |
|---|---|
| `effects.py` | the exe's effect code for the other scripts |
| `effectexe.py` | lets the exe load all 1,592 files, and writes down each number it works out, all curves at five times, shapes, models and shaders |
| `effectcases.py` | changes 45 small files that together have all kinds of blocks, mostly to something that could be, partly to something broken, and does the same with them |
| `blurexe.py` | lets the exe read all 382 blur files |

`main121` is as in `../TextureFiles`. Needs `pip install unicorn zstandard`. They take less than half a minute each, with 12 processes.

```
python effectexe.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/EffectReference-1.2.1.bin
python effectcases.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/EffectCases-1.2.1.bin.gz 1000 7
python blurexe.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/BlurReference-1.2.1.bin
```

| mode | what it compares |
|---|---|
| `--effects "<dump>/romfs"` | all effect files. With a name behind it (`BombFruit`), it prints what the library makes of that one; `effectexe.py main121 "<dump>/romfs" - BombFruit` prints what the exe does |
| `--effect-cases "<dump>/romfs"` | the changed files. With a name behind it (`"made up 7000056"`), it prints both sides |
| `--blur "<dump>/romfs"` | all blur files, with the search for an arc |

What the scripts stand in for: the memory of the graphics chip, samplers, shaders and render states, and the reading of models (`ModelFile` does that, see `../ModelFiles`).

Where the library differs on purpose: with broken files the exe does not check where it reads or writes. If that is still inside of its memory, it goes on with what it finds there, while the library stops. `--effect-cases` counts these apart.

One compute shader that two shipped effects name (`Animal_Crow_A`, `MainRipple_Color_01`) is in no file. The game takes one that shows nothing, and the library returns null.
