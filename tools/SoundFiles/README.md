# SoundFiles: the check of the sound groups, the attenuation and the samples against the exe

- `SoundGroupFile` reads `.bagst`: the groups that all sounds are sorted into, with their volumes, filters and limits, and what they do to each other ("ducking"). `ResourceSystem.SoundGroups` is the one of the game.
- `AttenuationFile` reads `.baatarc`: for each of 27,993 sounds, how loud it is at a distance, and how much of it goes to the buses "Room" and "FieldDepth". `ResourceSystem.Attenuations` is the one of the game. A sound is found by the `NameHash` of its metadata.

`soundexe.py` lets the exe's own code read the group file and 1,513 changed copies of it, and compute the curves of 6,005 sounds at eight distances each, and look up 1,098 names in the one list of sounds (`.blal`). `MSysROMSharp.Verify --sound <romfs>` compares.

## The samples

`Waveform` reads `.bwav`, the 34,577 sounds in files of their own and those in the archives. There are three ways of storing samples:

- ADPCM (24,284 files). The game gives them to the console's audio renderer as they are. `Waveform.Samples` decodes them as the console's library does; `Waveform.ContextAt` is the state of the decoder in the middle of a sound, which the renderer needs for a loop.
- Opus (10,292 files, and nearly all of the voices). `Waveform.OpusPackets` gives the packets that the game gives to the console's decoder: also the ones before the start, and how many samples at both ends are not heard. The first part of such a sound in an archive is already decoded (`Samples`), with a few samples more to go over into the rest (`Crossfade`).
- Plain 16-bit samples (one file).

`waveexe.py` lets the console's library decode 1,837 channels, the exe's code find the state at 20,207 positions, and the exe's Opus reader make the list of packets for 4,856 starts. `MSysROMSharp.Verify --waves <romfs>` compares, and reads all other sound files to the end. The rig takes about eight minutes.

Limits:

- The library has no Opus decoder. The packets have the console's 8 bytes in front; most decoders want them without.
- No Opus sound of the game loops. How the exe loops one was read from its code and tried on a made-up loop, where it only works if the loop ends with the file.
- Where one of the 48 KB blocks that the game reads ends just before the place where an Opus sound is picked up, the exe forgets to leave out the first samples of the packet. The library does the same.
- In the romfs that this was checked with, `NV_EUde_Custom_Rouge_Understand00.bwav` is empty and `NV_EUfr_Custom_Rouge_Understand00.bwav` has only 92 bytes. The library refuses their samples.
- How `Crossfade` is mixed in was read from the code of the exe, not run.

- `Value1B0` of a group is a number that nothing was found for. It is 0 for all groups of the game.
- Six words of each group are not read by the exe's code, and so not by the library. The third table in the file, which is empty, has no reader.
- For `AttenuationCurve.Volume2` no code was found that asks for it. The exe's function for it was run all the same.
- The buses are only looked up by name: the library gives the names. The buses themselves are in `Sound/Bus/BusSetting.byml`, an ordinary table.

`main121` and `sdk121` are as in `../TextureFiles`. Needs `pip install unicorn zstandard`. `soundexe.py` takes half a minute.
