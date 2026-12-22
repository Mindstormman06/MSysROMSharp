# AIFiles: the check of the AI file reader against the exe

`aiexe.py` runs the readers of the TotK 1.2.1 `main` itself on the game's `.ainb` files, under Unicorn, and writes down what they say.
`MSysROMSharp.Verify --ai` compares that with what `src/MSysROMSharp/AI/AIFile.cs` reads.

```
python ../McLift/nso2bin.py "<dump>/exefs/main" main121
python aiexe.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/AIReference-1.2.1.bin
python aiexe.py main121 "<dump>/romfs" --text <part of a path>
dotnet run --project ../MSysROMSharp.Verify -c Release -- --ai "<dump>/romfs"
```
Needs `pip install unicorn zstandard`.

All 8,484 different files match. No AI node runs: the library reads what a node is given, not what it does.
