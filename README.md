# MSysROMSharp

A C# (.NET 10) library that reads Module System romfs files accurately to the actual engine.

## Layout

| Folder | What it does |
|---|---|
| `Resource/` | `ResourceTypeTable` (extension → codec), `ResourceFactoryTable` (registered factories and fallback sizes), `ResourceSizeTable` (RSTB/RESTBL), `CompressionCodec` |
| `Compression/` | `ZstdResource` + `ZstdDictionaryTable` (`.zs` files and their dictionaries, chosen by frame dictId, decoded with the exe's own code), `Yaz0` (`.szs`, likewise), `MeshCodecPackage` (MCPK), `MeshCodec/` (the exe's `.mc`, `.zs` and `.szs` decoders, translated instruction by instruction; see `tools/McLift`) |
| `Archive/` | `SarcArchive` (sead::SharcArchiveRes, with the engine's own lookup) |
| `Byml/` | `ByamlDocument`, `ByamlIter` (port of byaml::ByamlIter), `ByamlNode` tree |
| `Param/` | `AglParameterArchive` (AAMP, the small parameter archives in physics files), `GeneralFormatPath` (Work/ → .bgyml, `$parent` resolution), `GeneralFormatDocument` (`Merged`: the parent chain; `MergedWithDefaults`: also the game's built-in default for every member no file sets), `ParamSchema` (the 1,751 parameter classes of 1.2.1, read out of the exe by `tools/ParamSchema`: members, value types, defaults, and how each list and map inherits) |
| `Actor/` | `ActorLoader` (puts an actor together from its pack: components in their slots, their documents, blackboard tables, game parameters, initialization order, and every further file that their parameters name), `ActorComponentTable` and `ActorFileTable` (the 167 component slots of 1.2.1 and the members that name files, read out of the exe by `tools/ActorSchema`), `RuntimePath` (engine::util::FormatRuntimePath) |
| `AI/` | `AIFile` (`.ainb`: nodes, values, connections, transitions, blackboard, modules), `AIExpressions` (the expressions in them); see `tools/AIFiles` |
| `Animation/` | `ASFile` (`.asb`, animation sequences: commands, nodes, states, transitions, bone groups), `AnimationEventFile` (`.baev`, the events of animations and of sequence nodes); see `tools/AnimationFiles` |
| `Audio/` | `AudioArchive` (`.bars`), its metadata and the sound files in it; see `tools/AudioFiles`; `Waveform` (`.bwav`: the samples, or the packets of an Opus sound), `SoundGroupFile` (`.bagst`) and `AttenuationFile` (`.baatarc`), see `tools/SoundFiles` |
| `Models/` | `ModelFile` (`.bfres`): models (bones, shapes, vertices, materials), their animations with the values at any frame, and cameras; see `tools/ModelFiles`. `BakeFile` (`.bkres`): where the baked light of scenes and models is in its textures; see `tools/BakeFiles` |
| `Banc/` | `BancFile` (`.bcett.byml`, a map: its actors with their places, links, rails, AI groups and what they stand on, as the game has them after loading), `BancScene` (which map files a scene loads, at the start and around a position), `BancPath`; see `tools/BancFiles` |
| `Physics/` | `ShapeFile` (`.bphsh`, collision meshes with their triangles), `StaticCompoundFile` (`.bphsc`, the baked ground of a map, with the shapes and the bodies that the game makes of it and its water), `NavMeshFile` (`.bphnm`), `ClothFile` (`.bphcl`), `HelperBoneFile` (`.bphhb`), and `HavokFile` (the Havok data in them: every object and member, by the types that the exe has); see `tools/PhysicsFiles` |
| `Textures/` | `TextureFile` (`.txtg`), `TextureArchive` (`.bntx`), `Texture` (size, format and memory as the game gives them to the graphics chip, and each image row by row); see `tools/TextureFiles` |
| `Terrain/` | `TerrainScene` (`.tscb`: the ground of a place as a tree of areas, its materials and kinds of image), `TerrainImage` (`.ta`: heights, materials, water, grass and baked light of an area, ready for use, with the bounds of heights); see `tools/TerrainFiles` |
| `Caves/` | `CaveFile` (`.crbin`: the tree of a cave's cells, and of the Depths), `CavePage` (`.chunk`, `.quad`: their meshes), `CaveBounding` (the boxes that a cave is in); see `tools/CaveFiles` |
| `Stats/` | `GrassStatsScene` and `GrassStatsUnit` (where grass can grow), `VolumeStatsWorld` and `VolumeStatsUnit` (what is in a cave, indoors or in a forest, voxel by voxel); see `tools/CaveFiles` |
| `FileSystem/` | `ResourceSystem` (the load pipeline, checked against the exe by `tools/LoadCases`; also the address tables and the pack of global AI files), `RomfsDevice` (layered romfs), `ArchiveDevice`, `LoadedResource` |
| `Events/` | `EventFlowFile` (`.bfevfl`: a `Flowchart` or a `Timeline`), `EventTable` (all events and their files), `FlowchartSet` (what an event needs before it runs), `EventArguments` (what an action gets), `CutInfoFile` (`.cutinfo`); see `tools/EventFiles` |
| `Messages/` | `MessageLibrary` (all texts of a language, `Mals/`), `MessageSet` (`.msbt`), `MessageText` and `MessageTag` (letters, and what stands between them), `MessageGrammar`, `RegionLanguageMask`; see `tools/TextFiles` |
| `Fonts/` | `FontArchive` (`.bfarc`: font files, unscrambled), `ComplexFont` (`.bfcpx`: which font file is used for which characters); see `tools/TextFiles` |
| `Links/` | `LinkFile` (`.belnk`, `.bslnk`: which effects and sounds an actor has, and when they start), `LinkUser`, `LinkPropertyTables`, `LinkInstance` (which of them the game takes, and with what numbers); see `tools/LinkFiles` |
| `Layouts/` | `LayoutArchive` (`.blarc`), `LayoutBuilder` (builds a menu as the game does when it opens), `Layout` and `LayoutPane` (its panes, texts, pictures and materials), `LayoutAnimator` (its animations at any frame); see `tools/LayoutFiles` |
| `Effects/` | `EffectFile` (`.esetb.byml`: particle effects), `ParticleFile`, `EmitterSet`, `Emitter` (all numbers of an emitter by name, and its curves), `EffectFileList`, `SwordBlurFile` (`.wbr`: the way of a weapon in each attack); see `tools/EffectFiles` |
| `Shaders/` | `ShaderArchive` (`.bfsha`: the shaders of models), `ShadingModel` and `ShaderSelection` (which program a material gets), `ShaderFile` (the programs, with the code for the graphics chip as it is), `AglShaderArchive` (`.sharcb`: the shaders of the engine), `ApplicationPackage`; see `tools/ShaderFiles` |
| `Culling/` | `CullAreas` and `CullFile` (`.bcul`: which actors can be seen from each place); see `tools/SmallFiles` |
| `Rumble/` | `VibrationFile` (`.bnvib`: how the controllers shake), `RumbleLibrary`; see `tools/RumbleFiles` |
| `Scenes/` | `SceneEnvironmentFile` (`.genvb`: light, fog, sky and picture effects of the world and the menus, in sets), `SkyTextures` (`.skybin`); see `tools/SceneFiles` |
| `Forest/` | `TreePlacementFile`, `TreeInfoFile` and `TreeModelFile` (`.blwp`: the trees that are far away); see `tools/SmallFiles` |
| `Ecosystem/` | `FieldMapAreaFile` (`.beco`: the area of each place) and `AreaHeightFile` (where the sky begins); see `tools/SmallFiles` |
| `tools/MSysROMSharp.Verify` | Checks the library against a real romfs (`--dump`, `--find`, `--members`, `--nested-parents`, `--meshcodec`, `--meshcodec-cases`, `--meshcodec-poison`, `--package-cases`, `--zs`, `--zs-cases`, `--szs-cases`, `--params`, `--param-cases`, `--load-cases`, `--actors`, `--actor-cases`, `--actor-text`, `--actor-files`, `--actor-file-cases`, `--actor-files-text`, `--ai`, `--ai-text`, `--as`, `--as-text`, `--aev`, `--aev-text`, `--audio`, `--audio-text`, `--model`, `--model-cases`, `--model-text`, `--model-dump`, `--actor-info`, `--banc`, `--banc-cases`, `--banc-scenes`, `--banc-functions`, `--banc-text`, `--physics`, `--physics-cases`, `--physics-text`, `--physics-dump`, `--textures`, `--texture-cases`, `--terrain`, `--terrain-cases`, `--caves`, `--cave-cases`, `--events`, `--event-cases`, `--text`, `--text-cases`, `--links`, `--link-cases`, `--layouts`, `--layout-cases`, `--small`, `--bake`, `--bake-cases`, `--scenes`, `--rumble`, `--sound`, `--waves`, `--effects`, `--effect-cases`, `--blur`, `--shaders`, `--shader-cases`, `--materials` modes too) |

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

var scene = sys.LoadBancScene("Banc/GameBancParam/MainField.game__banc__GameBancParam.bgyml");
foreach (var f in scene.StartFiles())                                // what the game loads first; .StaticFile(x, z), .DynamicFile(x, z) and .Around(position) for the rest
{
    var map = sys.LoadBanc(f.ResourcePath);
    foreach (var a in map.Actors) Console.WriteLine($"{a.Info.Name} {a.Translate}");   // also .Links, .Rails, .AIGroup, .Presence (the save flag it depends on), .Dynamic
}

var ground = sys.LoadStaticCompound("Phive/StaticCompoundBody/MainField/MainField_A-1_X0_Z1.Nin_NX_NVN.bphsc");   // also .LoadShape, .LoadNavMesh, .LoadCloth, .LoadHelperBones
foreach (var m in ground.ExternalMeshes)
    if (m.Shape != null) foreach (var t in m.Shape.Triangles()) Console.WriteLine($"{t.A} {t.B} {t.C} {m.Shape.Materials[t.Tag].Material}");
foreach (var b in ground.RigidBodies) Console.WriteLine($"{b.Name} {b.Kind} {b.Index} {b.Transform.Translation}");   // the bodies the game makes: b.Index counts in ground.Bodies, .WaterBoxShapes, …
var nav   = sys.LoadNavMesh("Phive/NavMesh/Dungeon121.Nin_NX_NVN.bphnm");
var faces = nav.NavMesh!.Value["faces"];                              // Havok objects by member name: .Count, [i], .Elements, .Target for a pointer, .Span<T>() for plain data

var texture = sys.LoadTexture("Armor_116_Belt_B_Alb");                // by name, as a material asks for it; sys.LoadTextures("UI/….bntx") for the pictures of menus
var chip    = texture!.Memory;                                        // as the graphics chip reads it, in texture.Format
var image   = texture.ReadTexels(layer: 0, level: 0);                 // one image row by row, still in that format

var field   = sys.LoadTerrainScene("TerrainArc/MainField.tscb");
var heights = field.ImageInfos.First(i => i.Name == "height");
foreach (var part in sys.LoadTerrainImages(field, field.Areas[^1], heights))   // the area's image, and those of the areas that share its file
    Console.WriteLine($"{part.Area.Name} {field.GetHeight(MemoryMarshal.Cast<byte, ushort>(part.Texels.Span)[0])}");

var cave   = sys.LoadCave("Cave/cave017/Cave_Akkala_0000/C.crbin");
var chunks = cave.Chunks!;                                            // cave.Quads for the Depths
foreach (var mesh in chunks.GetSubmeshes(0))                          // of the first node; chunks.GetTransform(chunks.Nodes[0]) places it
{
    var page = sys.LoadCaveChunk(cave, chunks.Pages[mesh.Page]);
    Console.WriteLine($"{CaveChunks.GetIndices(page, mesh).Length} indices, {CaveChunks.GetVertices(page)[0]}");
}
var volumes = VolumeStatsWorld.MainField;                             // sys.LoadVolumeStats("Dungeon000") for others
var place   = new Vector3(100, 50, 200);
var (ux, uz) = volumes.GetUnitAt(place);
Console.WriteLine(sys.LoadVolumeStatsUnit(volumes, ux, uz)?.Query(place).IsInCave);

var talk  = sys.Events.Find("008_Talk1")!;                            // every event of the game: which files it needs, and where in them it starts
var flows = sys.LoadEventFlowcharts(talk);
Console.WriteLine(flows.Build(talk.FlowchartName, talk.EntryPointName, out var needed).Type);   // needed: the actors, and what is asked of them
var flow  = flows.Find(talk.FlowchartName)!;
var step  = new EventStep(flow, flow.FindEntryPoint(talk.EntryPointName)!.Event);
while (flow.Events[step.Event] is var e && (e.Type != FlowEventType.Action || e.Parameters == null)) step = new EventStep(flow, e.Next);   // calls are entered with step.Enter(flows, out _)
foreach (var a in new EventArguments(step).Read(out bool? waits)) Console.WriteLine($"{a.Name} = {a.Value}");   // as the action gets them
var scene = sys.LoadEventTimelines(sys.Events.Find("Dm_GA_0016")!)[0];
foreach (var t in scene.Triggers.Take(3)) Console.WriteLine($"{t.Type} {scene.Actors[scene.Clips[t.Clip].Actor].Name}");

var texts = sys.LoadMessages(RegionLanguage.USen);
if (texts.Find("ActorMsg/PouchContent", "Weapon_Sword_070_Name", out var text) == MessageResult.Found) Console.WriteLine(text.ToPlainText());   // "Master Sword"
foreach (var x in text.Elements) Console.WriteLine(x.Tag is { } tag ? $"[{tag.Group} {tag.Type} {tag.GameData?.Name}]" : x.Letters);              // tags and letters, as they follow each other
var fonts = sys.LoadFonts(RegionLanguage.USen);
foreach (var part in fonts.Find("Normal_00.fcpx")!.Fonts) Console.WriteLine($"{part.Name} {fonts.LoadFontFile(part.Name)?.Data.Length}");            // null for a font of the console

var sounds = sys.LoadSoundLinks();                        // LoadEffectLinks for the effects
var sword  = sounds.FindUser("Weapon_Sword_070")!;
var now    = new LinkInstance(new LinkResource(sounds, sword, []), new uint[sounds.GlobalProperties!.Properties.Count]);   // [] : the properties of the actor; their values go into now.Values
foreach (var (entry, share) in now.Choose(sword.FindEntry("SetUp_Sharp")!, new LinkSystem(1))) Console.WriteLine($"{entry.Name} {now.GetAssetName(entry)} {share}");   // one of several, by chance
foreach (var t in sword.ActionTriggers.Take(3)) Console.WriteLine($"{t.Target} from frame {t.StartFrame}");

var menus = sys.LoadLayoutArchive("Common");              // "Title" and "Boot" are the others
var over  = new LayoutBuilder(RegionLanguage.USen, menus).Build("GameOver_00");
foreach (var pane in over.Panes.OfType<LayoutTextPane>())                                                      // T_GameOver_00: "Game Over"
    if (pane.MessageLabel is { } label) Console.WriteLine($"{pane.Name}: {texts.FindLayoutSet(over.Name)?.Find(label).ToPlainText()}");
over.In?.Animate(over.In.File.FrameCount);                // the end of the animation that opens the menu
foreach (var pane in over.Panes.OfType<LayoutPicture>()) Console.WriteLine($"{pane.Name} {pane.IsVisible} {pane.Alpha} {pane.Size} {pane.Material.Textures.FirstOrDefault()?.Texture}");   // menus.Textures!.Find(…) has the texture

var file = sys.LoadEffects("BombFruit");          // EffectFiles.Names has all names
foreach (var set in file.Particles.EmitterSets)
    foreach (var e in set.AllEmitters)                    // with those that other particles let out
        Console.WriteLine($"{set.Name}: {e.Name}, {e.MaxEmissionRate} at a time, {string.Join(", ", e.Textures.Where(t => t.Id != null).Select(t => file.GetTextureName(t.Id!.Value)))}");

var skin    = sys.LoadModel("Model/Enemy_Bokoblin.Bokoblin_Red.bfres").Models[0].Materials[0];
var shading = sys.LoadShaders(skin.ShaderArchive).Find(skin)!;
var choice  = new ShaderSelection(shading, skin);         // the options of the material, and those that the game makes of its render state
Console.WriteLine($"{skin}: {skin.RenderState.Mode}, {choice.FindPrograms().Count()} programs");   // one for each pass and number of bones

var place = new Vector3(120, 50, -1700);
var areas = sys.LoadCullAreas();
var area  = areas.Find(place);                            // give it the cave that the player is in, if there is one
var seen  = areas.GetVisible(area, sys.LoadCull(area)!, place);   // the instance hashes of all that can be seen from there
```

## Where a file is looked up

As in `ares::ResourceUnit::prepareResourceLoad`: files that are always loaded first (`Pack/ResidentCommon.pack`), then the archive of
the request (an actor's own pack) under the compressed name, then under the bare name, then the romfs. This also goes for a `$parent`
that is not in the pack. `LoadOptions.ArchiveFallback = false` stops at the archive.

AI files come from the pack of global AI files first (`ResourceSystem.GlobalAI`), if they are in it.

## What it does not read

These files are found and loaded, with the size the game reserves for them, but what is in them is not read:

| What | Files |
|---|---|
| Text | the outlines in the font files, which are ordinary `.ttf` and `.otf` once they are unscrambled |
| Sound | Opus sounds are given packet by packet, as the game gives them to the console's Opus decoder; the library has no such decoder |

Files that the game itself does not read, or only for its makers: `Sound/Debug/SendPlayReportAssetList.blal` (`SoundNameList` reads it), the two `.gsh` files of `Lib/gsys` (shaders for the Wii U), `arrow.raw` of `Lib/agl` (the mouse pointer of a debug menu: 32×32 pixels of 4 bytes), and `GameData/GameDataList.*.revision.txt` (a number).

Films and pictures in common formats (`.webm`, `.png`, `.jpg`) are for other libraries. The limits of each part are in the README of its folder in `tools/`.
