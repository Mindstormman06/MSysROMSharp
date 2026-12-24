# LayoutFiles: the check of the menus against the exe

`src/MSysROMSharp/Layouts` reads the menus and builds them as the game does when one opens (nn::ui2d and eui in the game).

| file | class | what it is |
|---|---|---|
| `UI/LayoutArchive/….blarc.zs` | `LayoutArchive` | menus with all that belongs to them: `Common`, `Title` and `Boot` |
| `blyt/….bflyt` in it | `LayoutFile` | one menu, or a part that menus share: a button, for instance |
| `anim/….bflan` in it | `LayoutAnimationFile` | one animation of such a layout |
| `timg/__Combined.bntx` in it | `TextureArchive` | all textures |
| `bgsh/…` in it | `SarcArchive` | shaders, which are given out as they are |

- `LayoutBuilder` makes a `Layout` in a language: the tree of its panes, with the parts put in and what each menu changes in them, the panes that are only there in some languages, the groups and the controls.
- `LayoutPane` and the classes made from it: place, size, colours, pictures, texts, windows, and the `LayoutMaterial` that each is drawn with.
- `LayoutAnimator`: an animation bound to the panes. `Animate(frame)` sets their numbers to those of the frame.

The library does not draw anything, does not count frames, does not break lines and does not choose shaders.

What the exe does that is easy to miss:
- The first pane of a part is never made. The pane that shows the part takes its place.
- If a part is larger than it was made, panes in it grow along, or keep the distance of their borders, or stay as they are, by two bits of each pane.
- A material can take its colours from one file and its textures from another.
- "Loop" is not used if there is a "LoopRandom". "StopRandom", "RegionType", "RegionLanguageType" and "Variation" set themselves when the menu is built.
- An animation that asks for more than a material has is left out for that material, as a whole.
- What the text of a pane is called in `LayoutMsg/<menu>` is made from the names of the parts on the way to it (`LayoutTextPane.MessageLabel`).

| script | what it does |
|---|---|
| `layouts.py` | the exe's menu code for the other scripts |
| `layoutexe.py` | lets the exe build all 373 layouts in all 16 languages, and run all 1,778 animations at three frames each, and writes down what comes out |
| `layoutcases.py` | changes the files, mostly to something that could be, partly to something broken, and does the same with them |

`main121` is as in `../TextureFiles`. Needs `pip install unicorn zstandard`. They take three minutes and one, with 12 processes.

```
python layoutexe.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/LayoutReference-1.2.1.bin
python layoutcases.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/LayoutCases-1.2.1.bin.gz 500 1
```

| mode | what it compares |
|---|---|
| `--layouts "<dump>/romfs"` | all menus. With a name behind it (`"Title/Title_00 USen"`), it prints what the library makes of that one; `layoutexe.py main121 "<dump>/romfs" - "Title/Title_00 USen"` prints what the exe does |
| `--layout-cases "<dump>/romfs"` | the changed files. With a name behind it (`"made up 1000056"`), it prints both sides |

What the scripts stand in for: textures and fonts (all fonts are 10 by 20 here), the shaders, the pictures that panes are drawn into, and the program that uses the controls.

Where the library differs on purpose:
- With broken files the exe does not check where it reads. If that is still inside of its memory, it goes on with what it finds there, while the library stops. `--layout-cases` counts these apart.
- Panes whose extra data is not marked as their own share it in the game, so that an animation of one also changes the others. Here each has its own. For the game's files that makes no difference.

What was only read in the exe, not run, as no menu of the game has it: vector graphics (`LayoutMaterial.VectorGraphics`), repeated bricks (`BrickRepeats`), and "MassDrawOn".

How much room a text gets, and how it is broken into lines, goes by the fonts while the game runs, and is not in these files.
