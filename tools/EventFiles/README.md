# EventFiles: the check of the event readers against the exe

`src/MSysROMSharp/Events` reads what happens in an event: talks, cutscenes, and everything else that the game plays from `Event/`.

| file | class | what it is |
|---|---|---|
| `Event/EventFlow/<name>.bfevfl` | `EventFlowFile` | a `Flowchart` (which actor does or is asked what, and what comes next) or a `Timeline` (what happens at which time in a cutscene) |
| `Event/CutInfo/<name>.cutinfo` | `CutInfoFile` | how cloth lies as a cut of a cutscene starts |
| `RSDB/EventSetting…`, `RSDB/GameAnalyzedEventInfo…`, `Event/EventFlow/EventFlowFileEntry…` | `EventTable`, `EventSetting` | all events, and the files that each of them needs |

`ResourceSystem` has `Events`, `LoadEventFlow`, `LoadEventFlowcharts`, `LoadEventTimelines` and `LoadCutInfo`.

| class | what it does |
|---|---|
| `FlowchartSet` | `Build` does what the game does before an event can run: looks whether all calls lead somewhere, and which actors, actions and queries are needed |
| `EventStep`, `EventArguments` | the parameters of an action or a query as it gets them, with those that come from a caller, an entry point's variables or the game |

The library does not play events. Which event comes next after a query, or when an action is over, is up to what plays them.

| script | what it does |
|---|---|
| `event.py` | the exe's evfl library and what `engine::event` and `game::event` do with it, for the other scripts |
| `eventexe.py` | lets the exe read every file, and get every event ready, and writes down what comes out |
| `eventcases.py` | changes and spoils files by chance, for what the game's own files do not have, and does the same with them |

`main121` is as in `../TextureFiles`. Needs `pip install unicorn zstandard`. Both take one to two minutes, with 10 processes.

```
python eventexe.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/EventReference-1.2.1.bin
python eventcases.py main121 "<dump>/romfs" ../MSysROMSharp.Verify/EventCases-1.2.1.bin.gz 200
```

| mode | what it compares |
|---|---|
| `--events "<dump>/romfs"` | all files, all rows of the tables, and all events. With a name behind it, it only prints what is compared. `eventexe.py main121 "<dump>/romfs" - <name>` prints the exe's side |
| `--event-cases` | the made-up files, sets of flowcharts and values from the game |

A name is `Event/EventFlow/<name>.bfevfl`, `Event/CutInfo/<name>.cutinfo`, `setting <event>`, `event <flowchart>:<entry point> <all of its flowcharts>`, or `alone <flowchart>`
(all of its entry points, without other files).

What the exe itself runs in the check:
- `evfl::ResEventFlowFile::ResCast` (0x7100cd12b4) and the relocation of the pointers (0x710000065c)
- `evfl::FlowchartContext::Builder::SetEntryPoint` (0x710267e594) and `Build` (0x710267e7b8), then `Start` and `ProcessContextNode` (0x710267d570) for every event that can come up, with every answer
  that a query has a case for
- `engine::event::EventArg::parseArguments` (0x7100f55350) for all parameters, and `evfl::VariablePack::Init` (0x710267c6e8)
- `evfl::TimelineObj::CalcImpl` (0x7102680b30), and the number of the cut at a time (0x7100ea6254)
- the reading of both tables (0x71008f3810, 0x710075a380), and the loading of the files of an event (0x7100d00b74, 0x7100d04474, 0x710127c9b4)
- `game::event::EventContext::onCutEnd` (0x710124a3c8) for the cut infos

What the scripts stand in for: the loading of the files' bytes, the memory managers, the actors, and what the actions and queries do.

## What the check leaves out

- The type of a parameter that a caller should give, but doesn't: if it is among the first ones, the exe uses a number that it never sets, so what it makes of it is chance. The library leaves
  such a parameter out. In the check, 6 of the events of the game come to that, because they are started without the values that the game gives them.
- Numbers of events or actors that a file does not have. The exe reads and writes next to its own lists then; the library throws, or `--event-cases` does not have them.
- Actions that the flow only comes to by a call that its entry point does not list. No file of the game has that; the exe stops there.
- An actor in a cut info without any points. No file of the game has one; the exe goes on with those of an earlier cut.
- Wide strings among the values that the game gives an event.

## Gaps

- `EventActor.Value36` and `TimelineClip.ValueC` are in the files, but nothing in the exe that was looked at reads them.
- One event has no row in `GameAnalyzedEventInfo`. The exe would read from an empty pointer as it loads the flowcharts of it; the library takes it to call none.
