# PhysicsFiles: the check of the physics files reader against the exe

`src/MSysROMSharp/Physics` reads the files of the physics library (phive), and the Havok files inside of them:

| file | class | what it is |
|---|---|---|
| `.bphsh` | `ShapeFile` | a collision mesh, with its materials and what it collides with |
| `.bphsc` | `StaticCompoundFile` | the baked ground of a part of a map: shapes, the objects they come from, water, meshes that come along |
| `.bphnm` | `NavMeshFile` | where characters can walk |
| `.bphcl` | `ClothFile` | clothes and hair |
| `.bphhb` | `HelperBoneFile` | bones that follow others |
| inside | `HavokFile` | any Havok tagfile: all objects by the types and the members that the exe has for them |

| script | what it does |
|---|---|
| `typeexe.py` | reads Havok's types out of the running exe: `HavokTypes-1.2.1.txt` |
| `havok.py` | the exe with Havok started, for the other scripts |
| `physexe.py` | runs the exe's loading on every physics file, and writes down what it makes of it |
| `physcases.py` | makes up files by chance, for what the game's own files do not have, and does the same with them |

`main121` is the unpacked `main` (`../McLift/nso2bin.py`). `sdk121.bin` is the `sdk` of the same dump, unpacked the same way. Needs `pip install unicorn numpy`. With `V` for `dotnet run --project ../MSysROMSharp.Verify -c Release --`:

```
python typeexe.py main121 ../../src/MSysROMSharp/Physics/HavokTypes-1.2.1.txt
V --physics-dump "<dump>/romfs" physics.dump                      (all physics files, each once and unpacked: 5.2 GB; only for the scripts)
python physexe.py main121 sdk121.bin physics.dump ../MSysROMSharp.Verify/PhysicsReference-1.2.1.bin
python physcases.py main121 sdk121.bin physics.dump ../MSysROMSharp.Verify/PhysicsCases-1.2.1.bin.gz
```
The run over all files takes two minutes with 11 processes, the made-up ones 20 seconds. A process takes 1.3 GB of memory. Then:

| mode | what it compares |
|---|---|
| `--physics "<dump>/romfs"` | every physics file of the game, those in packs too; it also follows every link in the Havok files |
| `--physics-cases` | the made-up files |
| `--physics-text "<dump>/romfs" …` | nothing; it prints what is compared, for the files with this in their path. `physexe.py main121 sdk121.bin physics.dump - …` prints the exe's side |

What the exe itself runs in the check:
- `doCreate_` of phive's resources: `ShapeResource` (0x7100d742b0), `StaticCompoundResource` (0x7100fbb374), `NavMeshResource` (0x71024a72ec),
  `ClothResource` (0x7101038610), and the loading of helper bones (0x71009cfc0c), with all of Havok's loading that they call
- `hknpMeshShape::getGeometry` (0x71002a1f60) for the triangles
- `phive::DynamicsFramework::findStaticCompoundBody` (0x710063d3b0), for up to 20 objects of each static compound and as many hashes that are not in it
- the shapes that `StaticCompoundResource` makes of the water in a file (`phive::CreateShapeHeightFieldBox`, `-Quadrant`, `-Cylinder`, `CreateShapeBox`)
- `phive::CreateStaticCompoundBody` (0x7100990b64), which makes the bodies of the ground, the water and the meshes that come along, says where water is in
  its group, and turns the parts of linked objects off

What is compared: all of the memory of the objects of every Havok file after loading, which object is the shape, the nav mesh and so on, the triangles with
their tags, and every table and parameter of the files. Left out of the memory are the addresses of virtual tables, a pointer that the resource keeps in its shape,
and the hash map that `hkaiStreamingSet` makes. They are for the running game only.

For `StaticCompoundFile` it is also all shapes made of water with their tables of heights, and of every body the name, the layers, the place, the shape and the
settings that the exe asks for.

What the scripts stand in for: a few functions of the console, and the running world. The exe's calls to `CreateRigidBodyEntity` and `CreateRigidBodySensor` are
noted down and get a body back that has nothing but its place, its shape and its layer. The world has the convex radius that the game sets it up with (0.05). The
sub-layer "Waterfall" gets a made-up number, as the game's numbers for them come from its config.

Small numbers: `AppMain` (0x7100e7ac68) sets the processor to take numbers under 2^-126 as 0. The library does so too where it
calculates (`GameFloat`, also used for models, animations and maps). The exe only does this on its main
thread, before it makes any other. A new thread starts with the setting of the one that makes it: `CreateThread` in the kernel of the console copies it
(`CloneFpuStatus`). This is known from Atmosphère's rewrite of the kernel (mesosphere, `kern_svc_thread.cpp`), not from Nintendo's own code.

Limits:
- The library hands over the objects of Havok as they are: the members have the names and types of the exe, but what they mean is only worked out for the triangles of
  `hknpMeshShape`. The faces of a nav mesh, the tree of a compound shape and the particles of a cloth are there to be read, member by member.
- Fields that are called `Reserved` or `Padding`, and `SRTHash`, are in the files, but the exe has no code that reads them.
- What the physics does with the bodies once they are in the world is not part of the library.
- Which static compounds and nav meshes a scene loads, and when, is not worked out. `LoadStaticCompound` and `LoadNavMesh` need a path.
- The game does not check much. Where it would read past the end of a file, or crash, the library throws a `ResourceLoadException`. No file of the game does that.
- A big-endian parameter archive, the triangles of the older `hknpCompressedMeshShape`, and a few rare things in Havok files (links to types,
  sections that the game's files do not have) throw a `NotSupportedException`. The game has no such file.
- For a pose of a helper bone that the file counts but does not have, the game leaves one rotation (`InverseBaseRotation`) as the memory happens to be. The library has 0.
