# MSysROMSharp

A C# (.NET 10) library that reads Module System romfs files accurately to the actual engine.

## Layout

| Folder | What it does |
|---|---|
| `Resource/` | `ResourceTypeTable` (extension → codec), `ResourceFactoryTable` (registered factories and fallback sizes), `ResourceSizeTable` (RSTB/RESTBL), `CompressionCodec` |
| `Compression/` | `ZstdResource` + `ZstdDictionaryTable` (`.zs` files and their dictionaries, chosen by frame dictId, decoded with the exe's own code), `Yaz0` (`.szs`, likewise), `MeshCodecPackage` (MCPK), `MeshCodec/` (the exe's `.mc`, `.zs` and `.szs` decoders, translated instruction by instruction; see `tools/McLift`) |
| `Archive/` | `SarcArchive` (sead::SharcArchiveRes, with the engine's own lookup) |
| `Byml/` | `ByamlDocument`, `ByamlIter` (port of byaml::ByamlIter), `ByamlNode` tree |
| `Param/` | `GeneralFormatPath` (Work/ → .bgyml, `$parent` resolution), `GeneralFormatDocument` (`Merged`: the parent chain; `MergedWithDefaults`: also the game's built-in default for every member no file sets), `ParamSchema` (the 1,751 parameter classes of 1.2.1, read out of the exe by `tools/ParamSchema`: members, value types, defaults, and how each list and map inherits) |
| `Actor/` | `ActorLoader` (puts an actor together from its pack: components in their slots, their documents, blackboard tables, game parameters, initialization order, and every further file that their parameters name), `ActorComponentTable` and `ActorFileTable` (the 167 component slots of 1.2.1 and the members that name files, read out of the exe by `tools/ActorSchema`), `RuntimePath` (engine::util::FormatRuntimePath) |
| `AI/` | `AIFile` (`.ainb`: nodes, values, connections, transitions, blackboard, modules), `AIExpressions` (the expressions in them); see `tools/AIFiles` |
| `Animation/` | `ASFile` (`.asb`, animation sequences: commands, nodes, states, transitions, bone groups), `AnimationEventFile` (`.baev`, the events of animations and of sequence nodes); see `tools/AnimationFiles` |
| `Audio/` | `AudioArchive` (`.bars`), its metadata and the sound files in it, without decoding the samples; see `tools/AudioFiles` |
| `Models/` | `ModelFile` (`.bfres`): models (bones, shapes, vertices, materials), their animations with the values at any frame, and cameras; see `tools/ModelFiles` |
| `FileSystem/` | `ResourceSystem` (the load pipeline, checked against the exe by `tools/LoadCases`; also the address tables and the pack of global AI files), `RomfsDevice` (layered romfs), `ArchiveDevice`, `LoadedResource` |
| `tools/MSysROMSharp.Verify` | Checks the library against a real romfs (`--dump`, `--find`, `--members`, `--nested-parents`, `--meshcodec`, `--meshcodec-cases`, `--meshcodec-poison`, `--package-cases`, `--zs`, `--zs-cases`, `--szs-cases`, `--params`, `--param-cases`, `--load-cases`, `--actors`, `--actor-cases`, `--actor-text`, `--actor-files`, `--actor-file-cases`, `--actor-files-text`, `--ai`, `--ai-text`, `--as`, `--as-text`, `--aev`, `--aev-text`, `--audio`, `--audio-text`, `--model`, `--model-cases`, `--model-text`, `--model-dump` modes too) |

The library has no package dependencies.

## Usage

```csharp
var sys = ResourceSystem.OpenRomfs(@"C:\...\romfs" /*, mod romfs overlays... */);
// At boot this registers the Pack/ZsDic.pack dictionaries, loads the RSTB, and preloads Pack/ResidentCommon.pack into the resident cache.

var res  = sys.Load("Pack/Actor/Dm_TBox_Field_Iron.pack");   // resource path, no ".zs"
// res.ReservedSize = the heap size ares::System::prepareSize would reserve (RSTB or fallback)
var pack = new SarcArchive(res.Data);                            // or sys.OpenArchive(...)
var docs = new GeneralFormatCache();                             // pp::GeneralFormatMgr's document map; share it across loads
var ap   = sys.LoadGeneralFormat("Actor/Dm_TBox_Field_Iron.engine__actor__ActorParam.bgyml", pack, docs);
var root = ap.Merged;                                            // every $parent applied, by the rules the game's class sets for each member
var full = ap.MergedWithDefaults;                                // the same with the game's built-in default for every member no file sets
// ap.Warnings lists what the game ignores in the file: undeclared keys, values of the wrong type, parents it drops

var byml = sys.LoadByml("Banc/BossVehicle/Craft_AutoCar_Koga_Spike_2_Static.bcett.byml");
byml.Root["Actors"][0].TryGetStringByKey("Gyaml", out var gyaml);   // engine getter rules

var actor = new ActorLoader(sys).Load("Enemy_Bokoblin_Junior");
var life  = actor.Find("LifeRef")!.Document!.MergedWithDefaults;     // a component's final values
foreach (var f in actor.Find("BSARef")!.Files) Console.WriteLine(f);   // what its parameters name: .Document, .AI, .Model or .AnimationEvents has the content
var sequence = actor.Find("ASRef")!.AS;                              // the animation sequence
var file     = actor.Find("ModelInfoRef")!.Files[0].Model!;           // the actor's model, or sys.LoadModel("Model/Enemy_Bokoblin.Bokoblin_Red.bfres")
var shape    = file.Models[0].Shapes[0];
var vertices = file.Models[0].Vertices[shape.VertexIndex];
var p        = vertices.Find("_p0")!;                                 // the positions
float[] positions = vertices.Read(p);                                // p.Components numbers for each vertex; shape.Meshes[0].ReadIndices() has the triangles
// actor.Slots, .InitializeSteps, .BlackboardTables; actor.Refusals says why the game would not make it, if its files show that
```

## Where a file is looked up

As in `ares::ResourceUnit::prepareResourceLoad`: files that are always loaded first (`Pack/ResidentCommon.pack`), then the archive of
the request (an actor's own pack) under the compressed name, then under the bare name, then the romfs. This also goes for a `$parent`
that is not in the pack. `LoadOptions.ArchiveFallback = false` stops at the archive.

AI files come from the pack of global AI files first (`ResourceSystem.GlobalAI`), if they are in it.

## What it does not read

Textures (`.txtg`), shaders (`.bfsha`), physics files (`.bphsh`, `.bphcl`, …) and effect and sound links (`.belnk`) are found and loaded, with the size the
game reserves for them, but what is in them is not read. The limits of each part are in the README of its folder in `tools/`.
