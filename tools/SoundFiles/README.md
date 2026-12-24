# SoundFiles: the check of the sound groups and the attenuation against the exe

- `SoundGroupFile` reads `.bagst`: the groups that all sounds are sorted into, with their volumes, filters and limits, and what they do to each other ("ducking"). `ResourceSystem.SoundGroups` is the one of the game.
- `AttenuationFile` reads `.baatarc`: for each of 27,993 sounds, how loud it is at a distance, and how much of it goes to the buses "Room" and "FieldDepth". `ResourceSystem.Attenuations` is the one of the game. A sound is found by the `NameHash` of its metadata.

`soundexe.py` lets the exe's own code read the group file and 1,513 changed copies of it, and compute the curves of 6,005 sounds at eight distances each. `MSysROMSharp.Verify --sound <romfs>` compares.

Limits:

- `Value1B0` of a group is a number that nothing was found for. It is 0 for all groups of the game.
- Six words of each group are not read by the exe's code, and so not by the library. The third table in the file, which is empty, has no reader.
- For `AttenuationCurve.Volume2` no code was found that asks for it. The exe's function for it was run all the same.
- The buses are only looked up by name: the library gives the names. The buses themselves are in `Sound/Bus/BusSetting.byml`, an ordinary table.

`main121` and `sdk121` are as in `../TextureFiles`. Needs `pip install unicorn zstandard`. It takes half a minute.
