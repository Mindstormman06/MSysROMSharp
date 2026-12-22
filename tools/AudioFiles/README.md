# AudioFiles: the check of the sound archive reader against the exe

`audioexe.py` runs the sound archive functions (`aal::AudioResource`, `aal::AssetInfo`, `aal::MarkerArray`, `aal::ResMusicInfo`) of the
TotK 1.2.1 `main` on the game's `.bars` files, under Unicorn. `MSysROMSharp.Verify --audio` compares that with `src/MSysROMSharp/Audio`.

```
python ../McLift/nso2bin.py "<dump>/exefs/main" main121
python audioexe.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/AudioReference-1.2.1.bin
python audioexe.py main121 --cases ../MSysROMSharp.Verify/AudioCases-1.2.1.txt.gz
dotnet run --project ../MSysROMSharp.Verify -c Release -- --audio "<dump>/romfs"
```
Needs `pip install unicorn zstandard`.

All 1,629 archives and 2,000 made-up ones match.

Limits:
- The samples are not decoded. The library gives the sound file as it is in the archive.
- The loudness and send values of the metadata are left out: no function that reads them was found.
