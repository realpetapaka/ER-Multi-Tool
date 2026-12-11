# Testing on a new game version

Known so far: eldenring.exe file version 2.7.2.0 (the current game) doesn't match the widescreen patterns.

The memory patterns in `EldenRingFPSUnlockAndMore/GameData.cs` were made for eldenring.exe 1.2.0.0/1.2.1.0 (game version 1.02/1.03, 2022). The game is now on 1.17.x. Run through this list on the current game version, offline and without EAC, and note the result.

1. Start `ER-Multi-Tool.exe` as administrator and start the game with `Start game without EAC`.
2. Hover the status bar: note the game version and any features listed as "not found".
3. Test one feature at a time: tick only that one, click `Patch game`, play a bit, then untick it and click `Patch game` to check it turns off again. If the game crashes, the last feature you ticked is the cause.

Code patches are only used if their pattern matches exactly once in eldenring.exe. The log shows each one as `found at eldenring.exe+0x...`, or `pattern matches N times, not used` when the game changed that code and the feature is greyed out. Under each one it logs the bytes around every match (`|` marks the match), which is what new patterns are made from.

Known crash: on 1.17.x the game crashed after `Patch game` with camera rotation, camera reset, Runes loss and game speed (20%) ticked. The patcher used the first match of each pattern back then; it now refuses patterns that match more than once.

| Feature | Works on 1.17.x | Notes |
| --- | --- | --- |
| Frame rate lock (and the 60 Hz lock) | works on 2.7.2.0 | 60 Hz lock found at eldenring.exe+0x19F0F15 |
| Change FOV | works on 2.7.2.0 | found at eldenring.exe+0x3B77C2 |
| Widescreen support | not found on eldenring.exe 2.7.2.0 | The resolution scaling pattern has no match on that exe and the log says "resolution not found", so the option is greyed out. TODO: find new patterns later, not used day to day. |
| Disable camera auto rotate | works on 2.7.2.0 | found at eldenring.exe+0x3B631B |
| Disable camera reset on lock-on | doesn't work on 2.7.2.0 | The pattern matches once (eldenring.exe+0x3B62C6) but the camera still resets, so it flips some other jump. Keep it unticked. TODO: new pattern from the logged bytes. |
| Disable Runes loss on death | greyed out on 2.7.2.0 | The pattern matches twice; older builds patched the first match, which may have crashed the game. TODO: pick the right match from the logged bytes. |
| Game speed | greyed out on 2.7.2.0 | The pattern matches more than once; older builds wrote the speed to the first match, the likely cause of the crash. TODO: pick the right match from the logged bytes. |
| Close and reopen the patcher while the game runs (patches are taken over) | untested | |
| Start game with Seamless Co-op | untested | |

When everything works, add the exe's file version (shown in the status bar tooltip and the log) to `TESTED_EXE_VERSIONS` in `GameData.cs`.

The log is at `%LocalAppData%\EldenRingFPSUnlockAndMore\logs.log`.
