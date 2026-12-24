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

## Broken files

The game's own files are sound. These are what the exe does with others, and `--event-cases` has all of them:

| what is broken | the exe | the library |
|---|---|---|
| the number of an event is too large | takes what lies behind the last event for one, as long as it has a bit for the number (it has them in groups of 64); past that it reads and writes next to its own list | the same, and past that `Build` throws |
| the number of an actor is too large | reads and writes next to its own list | `Build` throws |
| an event is of a kind that does not exist | goes on to event 65535, so nothing comes after it | the same |
| an action or a query that the flow only comes to by a call that its entry point does not list | jumps to address 0 and stops | the actor does not have it in `FlowchartActorBinding.Actions` or `Queries` |
| an actor in a cut info has no points | gives it those that the last actor with its number had, for the numbers 0 to 15; all others share those of number 0 | `CutInfoPositions` does the same |
| the game gives an event a wide text | leaves it out | the same |

`--event-cases` counts a case as "by chance" if the exe got outside of its own lists. All that is compared then is that the library throws.

## One event that cannot start

`946522066_247791726_398577564_D_T` (talking to `Npc_BaseCamp_Gerudo004` in the step `DefeatBlackZelda` of `HyruleCastleIncident`) has no row in `GameAnalyzedEventInfo`. The exe reads the
row all the same as it loads the flowcharts, and stops at 0x7100d00dcc; the check runs that. `EventSetting.SubFlowchartNames` and `LoadEventFlowcharts` throw for it. There is no list to put in its
place: its flowchart does not have the entry point that it names.

## Tracks

`TimelineClip.Track` and `EventActor.TrackCount` have no names in the exe. What they are comes from this:
- `engine::event::Action::process_` (0x7100f54248) reads the number of a clip, and only lets one with 0 run until its end. This was read, not run.
- For 2420 of the 2424 actors in the timelines, the number of the actor is the highest one of its clips plus 1. The other 4 have one more.
- No two clips with the same number overlap for any of the 175 actors that have more than one track.
- Nothing in the exe that was looked at reads the number of the actor.

## What stays open

The type of a parameter that a caller should give, but doesn't. If it is among the first ones, the exe uses a number that it never sets (0x7100f55458). For an action, nothing that is called
before gets down to that place on the stack, so it holds what the thread did earlier. For a query, it is mostly the upper half of an address in memory. Neither comes from the files, so there is
nothing to read. The library leaves such a parameter out, as the exe does with every number but 2 to 9. In the check, 6 of the events of the game come to that, because they are started without
the values that the game gives them.
