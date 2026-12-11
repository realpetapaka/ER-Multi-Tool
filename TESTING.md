# Testing on a new game version

eldenring.exe 2.7.2.0 (game version 1.17.x, the latest) is the only tested version. Widescreen and reopening the patcher while the game runs are still untested.

The memory patterns in `EldenRingFPSUnlockAndMore/GameData.cs` were made for eldenring.exe 1.2.0.0/1.2.1.0, and 1.3.1.0 for the camera reset (game version 1.02/1.03, 2022). The game is now on 1.17.x. Run through this list on the current game version, offline and without EAC, and note the result.

1. Start `er-multi-tool.exe` as administrator and start the game with `Start game without EAC`.
2. Hover the status bar: note the game version and any features listed as "not found".
3. Test one feature at a time: tick only that one, click `Patch game`, play a bit, then untick it and click `Patch game` to check it turns off again. If the game crashes, the last feature you ticked is the cause.

Code patches are only used if their pattern matches exactly once in eldenring.exe. The log shows each one as `found at eldenring.exe+0x...`, or `pattern matches N times, not used` when the game changed that code and the feature is greyed out. Under each one it logs the bytes around every match (`|` marks the match), which is what new patterns are made from.

Known crash: on 1.17.x the game crashed after `Patch game` with camera rotation, camera reset, Runes loss and game speed (20%) ticked. The patcher used the first match of each pattern back then; it now refuses patterns that match more than once.

| Feature | Works on 1.17.x | Notes |
| --- | --- | --- |
| Frame rate lock (and the 60 Hz lock) | works on 2.7.2.0 | 60 Hz lock found at eldenring.exe+0x19F0F15 |
| Change FOV | works on 2.7.2.0 | found at eldenring.exe+0x3B77C2 |
| Widescreen support | untested | The old scaling pattern had no match. The new one matches once in eldenring.exe 2.7.2.0 (+0x19EF14C, checked in the file, not in the running game); its jump skips the 16:9 scaling. The resolution list is at +0x3B50178. Test it on a monitor that isn't 16:9: pick the new resolution in the video options. |
| Disable camera auto rotate | works on 2.7.2.0 | found at eldenring.exe+0x3B631B |
| Disable camera reset on lock-on | works on 2.7.2.0 | found at eldenring.exe+0x3B62C6. Test it by pressing lock-on with no enemy nearby: with an enemy in range the game just locks on. |
| Disable Runes loss on death | works on 2.7.2.0 | The old pattern matched twice: +0x59626B is the original code, +0x1483AA6 is unrelated code that uses the call's result. The pattern now includes the `add rsp` that follows and only matches +0x59626B. |
| Game speed | works on 2.7.2.0 | The pattern matches two copies of the same code (+0xDECA6F, +0xDED58F); both read the pointer at +0x4590B78, offset 0x2CC, so it is used. |
| Close and reopen the patcher while the game runs (patches are taken over) | untested | Up to v1.2.4 this asked to restart a game started with `Start game without EAC`. It must attach without asking, and the status bar tooltip lists what was taken over. |
| Start game with Seamless Co-op | works on 2.7.2.0 | |

Once a game version is tested, add the exe's file version (shown in the status bar tooltip and the log) to `TESTED_EXE_VERSIONS` in `GameData.cs`.

The log is at `%LocalAppData%\er-multi-tool\logs.log`.
