# RumbleFiles: the check of the vibrations against the console's own library

`VibrationFile` reads `.bnvib`. All of them are in `Rumble/Common.bnvib.sarc`; `ResourceSystem.Rumble` has them, and the 61 names that the game uses for them (`RSDB/RumbleCall.Product.*.rstbl.byml`).

- A file has 200 values for each second. Each value is two strengths and two frequencies (`VibrationValue`), stored in 4 bytes.
- `Play` gives the values in the order they are played, also for loops.

The exe hands the files to the console's library as they are, so the check runs the library (`sdk121.bin`): `rumbleexe.py` lets nn::hid::VibrationPlayer read and play the 46 files and 600 damaged or made-up ones. `MSysROMSharp.Verify --rumble <romfs>` compares. The table of names was read from the code of the exe (0x71010249d4), not run.

`main121` and `sdk121` are as in `../TextureFiles`. Needs `pip install unicorn zstandard`. It takes a few seconds.
