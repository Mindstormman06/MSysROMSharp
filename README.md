# MSysROMSharp

A C# (.NET 10) library that reads Module System romfs files accurately to the actual engine.

## Layout

| Folder | What it does |
|---|---|
| `Resource/` | `ResourceTypeTable` (extension → codec), `ResourceFactoryTable` (registered factories and fallback sizes), `ResourceSizeTable` (RSTB/RESTBL), `CompressionCodec` |
| `Compression/` | `ZstdResource` + `ZstdDictionaryTable` (`.zs` files and their dictionaries, chosen by frame dictId, decoded with the exe's own code), `Yaz0`, `MeshCodecPackage` (MCPK), `MeshCodec/` (the exe's `.mc` and `.zs` decoders, translated instruction by instruction; see `tools/McLift`) |
| `Archive/` | `SarcArchive` (sead::SharcArchiveRes, with the engine's own lookup) |
| `Byml/` | `ByamlDocument`, `ByamlIter` (port of byaml::ByamlIter), `ByamlNode` tree |
| `Param/` | `GeneralFormatPath` (Work/ → .bgyml, `$parent` resolution), `GeneralFormatDocument` (merged parent chain) |
| `FileSystem/` | `ResourceSystem` (the load pipeline), `RomfsDevice` (layered romfs), `ArchiveDevice`, `LoadedResource` |
| `tools/MSysROMSharp.Verify` | Checks the library against a real romfs (`--dump`, `--find`, `--members`, `--nested-parents`, `--meshcodec`, `--meshcodec-cases`, `--meshcodec-poison`, `--package-cases`, `--zs`, `--zs-cases` modes too) |

The library has no package dependencies.

## Usage

```csharp
var sys = ResourceSystem.OpenRomfs(@"C:\...\romfs" /*, mod romfs overlays... */);
// At boot this registers the Pack/ZsDic.pack dictionaries, loads the RSTB, and preloads Pack/ResidentCommon.pack into the resident cache.

var res  = sys.Load("Pack/Actor/DgnObj_Small_TBox_A_01.pack");   // resource path, no ".zs"
// res.ReservedSize = the heap size ares::System::prepareSize would reserve (RSTB or fallback)
var pack = new SarcArchive(res.Data);                            // or sys.OpenArchive(...)
var docs = new GeneralFormatCache();                             // pp::GeneralFormatMgr's document map; share it across loads
var ap   = sys.LoadGeneralFormat("Actor/DgnObj_Small_TBox_A_01.engine__actor__ActorParam.bgyml", pack, docs);
var root = ap.Merged;                                            // every $parent applied (root, nested, array elements)

var byml = sys.LoadByml("Banc/BossVehicle/Craft_AutoCar_Koga_Spike_2_Static.bcett.byml");
byml.Root["Actors"][0].TryGetStringByKey("Gyaml", out var gyaml);   // engine getter rules
```