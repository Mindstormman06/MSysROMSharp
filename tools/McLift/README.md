# McLift: the .mc, .zs and .szs decoders from the exe

`src/MSysROMSharp/Compression/MeshCodec/McLifted.g.cs` is generated, not written by hand. It is a
mechanical AArch64 → C# translation of the TotK 1.2.1 `main` code that decodes `.bfres.mc`, `.zs` and `.szs` files, and
everything it calls. The entry points for `.bfres.mc`:

- 0x7100da31c4 and 0x7100da33a4, two stretches of `ares::ParallelMcDecompressor::tryDecompFromDevice`
  (0x7100da3054): the MCPK header check, then the zstd context setup, the frame loop
  (`ZSTD_decompressContinue`, 0x7100a157f0) and the placing of the mesh buffers. The exe has these inline, so
  they are lifted from the middle of the function to its exits (`EXITS`);
- 0x7100da3958, `nn::mc::Decompress`, the FMSH vertex/index decoder. The second stretch calls it.

For `.zs`:

- 0x7100a686f8 and 0x7100a6889c, two stretches of `sead::ParallelZstdDecompressor::tryDecompFromDevice`
  (0x7100a6863c), before and after it allocates the output: first read, content size, dictionary lookup, size limit
  and alignment; then the decoding. Files smaller than one read (0xd0000 bytes) take `ZSTD_decompressMultiFrame`
  (0x71007bd0b0), larger ones the thread body 0x7100a15220 with its state machine 0x7100a152a0;
- 0x71024a0220, where `sead::ZstdResource` builds a dictionary's `ZSTD_DDict`, and 0x7101126c84,
  `ParallelZstdDecompressor::addZsDic`;
- 0x7100880e70, the size `ares::System::readDecompressedSize` (0x71008803a0) reads from a file's first 0x20 bytes.

For `.szs` (Yaz0; TotK has the decoder but no such file):

- 0x710225bb44, `sead::ParallelSZSDecompressor::tryDecompFromDevice` (0x710225ba54) from the point where the file is open. It
  stops where the exe allocates the output and is run again with a buffer. Files smaller than one read (0x80000 bytes) take the
  assembly routine `decodeSZSNxAsm64_` (0x710225b7cc), larger ones the thread body 0x710225bf34 with its state machine 0x710225b47c;
- 0x7100880584, `sead::GetSzsDecompressedSize`.

For the pages of caves (`.chunk`):

- 0x7100f8c320, `game::cave::DecompressMeshCodec`: nn::mc without the header of a `.mc` file.

This folder holds the generator, the reference oracle and the differential fuzzers.

| file | what it does |
|---|---|
| `nso2bin.py` | unpacks `exefs/main` (NSO, lz4) and applies its relocations at base 0x7100000000 → `<prefix>.bin`, `<prefix>.imports.json` |
| `lift.py` | discovers every function reachable from those entry points, resolves jump tables and `blr` tables from the exe, and writes one C# method per function (270 functions) |
| `mcref.py` | runs the exe's own decoding of every `.bfres.mc` under Unicorn, file in and buffer out, and writes `path sha256` lines. Files larger than one read chunk (0x6fff8 bytes) also go through the exe's second path, the worker thread 0x71010caa2c, and both must agree |
| `mcframes.py` | the same for the outside of the file: builds packages with every kind of zstd frame, broken frames and broken headers |
| `mcfuzz.py` | builds FMSH blocks for the paths no romfs file uses, runs them through the exe under Unicorn, and writes cases with the exe's result code and output hash |
| `zsref.py` | runs the exe's own `.zs` decoding, dictionary setup included, on every `.zs` file of the romfs and writes a hash per file (about 10 minutes) |
| `zsfuzz.py` | `.zs` files with and without dictionaries, several frames, size limits, chunked files, broken files and dictionaries; also the dictionary tree and the size hint |
| `szfuzz.py` | made-up `.szs` files of both kinds, valid, cut off, overlong and broken, with size limits and alignments, run through the exe |

```
python nso2bin.py "<dump>/exefs/main" main121
python lift.py main121.bin ../../src/MSysROMSharp/Compression/MeshCodec/McLifted.g.cs
python mcref.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/MeshCodecReference-1.2.1.txt
python mcfuzz.py main121 "<dump>/romfs" new.txt 45 1 --all=all1.txt
python mcfuzz.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/MeshCodecCases-1.2.1.txt --reduce=all1.txt,all2.txt
python mcframes.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/PackageCases-1.2.1.txt 40 1 --all=every.txt
python zsref.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/ZsReference-1.2.1.bin
python zsfuzz.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/ZsCases-1.2.1.txt 40 6 7 --all=every.txt
python szfuzz.py main121 ../MSysROMSharp.Verify/SzsCases-1.2.1.txt.gz 400 1 12
dotnet run --project ../MSysROMSharp.Verify -c Release -- --szs-cases
dotnet run --project ../MSysROMSharp.Verify -c Release -- --zs "<dump>/romfs"
dotnet run --project ../MSysROMSharp.Verify -c Release -- --zs-cases "<dump>/romfs"
dotnet run --project ../MSysROMSharp.Verify -c Release -- --package-cases
dotnet run --project ../MSysROMSharp.Verify -c Release -- --meshcodec "<dump>/romfs"
dotnet run --project ../MSysROMSharp.Verify -c Release -- --meshcodec-cases "<dump>/romfs"
dotnet run --project ../MSysROMSharp.Verify -c Release -- --meshcodec-poison "<dump>/romfs"
```

How the lift works:
- **Registers** become locals (`x0..x30`, `sp`, `v<n>l`/`v<n>h`, flags `n z c v`). A register file
  `ulong* R` carries them across calls: a caller writes its registers before a call and reads them
  back after, so every function sees exactly the machine state the exe would.
- **Memory** is real native memory: lifted loads and stores dereference the same pointers the exe
  would, on buffers the harness (`McMachine`, `McDecompressor`) allocates. Pages the code addresses with
  `adrp` (tables, jump tables, function-pointer tables) are embedded byte for byte from the exe.
- **Branches** become `goto`. Jump tables (`br`) are read from the exe. Function-pointer calls (`blr`)
  dispatch on the target address through the table the exe loads it from.
- **Floating point** goes through `Fp` (A64.cs), which reproduces FPCR as nn::mc::SetFPUState
  (0x7100095e50) sets it: flush-to-zero, default NaN, round to nearest even.
- **Replaced, not lifted** (`SHIMS`): memcpy, memmove, memset, nn::util::ReferSymbol,
  nn::util::BinaryFileHeader::GetFileSize (u32 @0x1C, sdk code), and nn::mc::Error (0x7100097980), which ends the
  game with `exit(0)` and throws here. ResFile::ResCast (0x710075ceb4) is left out: it turns the BFRES's file offsets
  into pointers, which have no meaning outside the game. For `.zs` also: the file read (a copy from memory), the
  events between the reading and the decoding thread, and freeing a refused dictionary. The exe decodes one chunk while it
  reads the next; here the two take turns. The stack allocator, all three codecs
  (CodecNone, CodecZstd, MeshCodec), all 113 selectors, all index modes and the exe's own zstd block
  decoder are lifted.

What is checked (1.2.1):
- `--meshcodec`: all 12,393 `.bfres.mc` files decode to the exe's bytes. 247 of them are larger than a read chunk,
  and the exe's two paths gave the same bytes for each.
- `--zs`: all 218,396 `.zs` files (21 GB decoded, 186,230 with a dictionary, 1,989 read in chunks) decode to the exe's bytes.
- `--zs-cases`: 221 files, 78 dictionaries (27 of which the exe refuses), 200 dictionary trees and 600 size hints end as in
  the exe. A larger run with 5,665 files matched too. The work buffer and the stack start out full of garbage. The run executes 8,953
  of the 10,013 instructions of this code; the rest is translated by the same generator but has no case of its own.
- `--szs-cases`: 400 files end as in the exe: same bytes, refused, or lost (the exe reads or writes outside its buffers, or aborts;
  the library throws). Another 2,500 matched too. They execute all but 20 instructions of this code.
- `--package-cases`: 467 packages (valid, corrupt, cut short, bad header) end as in the exe: same output, same zstd
  error, or refused. A larger run of 6,866 matched too. The work slot starts out full of garbage. They execute 5,503 of the
  6,301 instructions of the frame code and the zstd decoder. Most of the rest is for zstd dictionaries, which the
  package path never loads, for frames with the zstd magic, which a package does not have, and for very short
  Huffman streams.
- `--meshcodec-cases`: 404 cases, reduced from 6,919 that all matched. They execute every selector, index
  mode and codec, and 27,403 of the 29,912 instructions the fuzzer counts. The rest (mostly zstd error and
  rare-table paths) are translated by the same generator but have no case of their own.
- `--meshcodec-poison`: the contents of the work buffer, the stack and the bytes after the file never affect
  the output. Vertex padding the codec does not write keeps whatever the output buffer held: heap garbage in
  the game, zero in this library.

A `.zs` frame that names a dictionary nobody registered makes the exe read through a null pointer; the library throws.
Where the library refuses instead of following the exe, because the exe has no defined result there: a selector
or table index beyond the exe's tables (113+), more than 4 components, a work size above the engine's 0x280000,
a zstd frame or block chain that runs past the end of the file, and mesh buffers that do not fit in the size the header gives. The exe checks none of these and reads out of bounds. Other
corrupt data can still make lifted code read outside its buffers, as it would in the game.
