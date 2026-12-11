# er-multi-tool
A small Windows tool for [Elden Ring](https://en.bandainamcoent.eu/elden-ring/elden-ring) that unlocks the frame rate, changes the FOV, tweaks the camera and more. It patches the game's memory while it runs and never changes game files.

This is an updated, maintained continuation of [Elden Ring FPS Unlocker and more](https://github.com/uberhalit/EldenRingFpsUnlockAndMore) by [uberhalit](https://github.com/uberhalit), whose last release was in March 2022. It works on the current game version (1.17.x) and adds a Seamless Co-op button, dark mode and a display check. All credit for the original goes to uberhalit, so please star their repository.

![er-multi-tool, dark and light mode](docs/preview.webp)

> [!WARNING]
> **Offline only, never with Easy Anti-Cheat (EAC).** Patching a game protected by EAC can get your account banned. The tool refuses to attach while EAC runs, unless it started the game itself (offline, without EAC) or the game runs through Seamless Co-op.

## Download
Get `er-multi-tool.exe`, or the same exe in `er-multi-tool.zip`, from the **[latest release](https://github.com/realpetapaka/er-multi-tool/releases)**. To check the download, compare `Get-FileHash er-multi-tool.exe` in PowerShell with the release's `er-multi-tool.exe.sha256`. The exe isn't code-signed, so Windows SmartScreen may warn the first time.

Builds of `main` and of pull requests are on the [Actions page](https://github.com/realpetapaka/er-multi-tool/actions/workflows/build.yml) (a GitHub login is needed, and builds expire after 90 days).

Requires Windows 64-bit, .NET Framework 4.8, and running as administrator.

## Features
| Option | What it does |
| --- | --- |
| Frame rate lock | Sets a new frame rate limit and removes the forced 60 Hz in fullscreen. Needs the one-time driver setup below. |
| Change FOV by (%) | Widens or narrows the field of view, from -95% to +95%. |
| Widescreen support | Replaces 1920x1080 in the video options with your monitor's native resolution. |
| Disable Steam check | Starts the game without starting Steam first. If the game doesn't start, untick it. |
| Disable camera auto rotate | Stops the camera from turning by itself while you move. Mostly for mouse users. |
| Disable camera reset on lock-on | Pressing lock-on with **no enemy in range** no longer snaps the camera forward. |
| Disable Runes loss on death | You keep your Runes when you die. |
| Game speed (%) | Speeds up or slows down the whole game, including timing windows. Can crash some cutscenes and NPC dialogue. |
| Start game with Seamless Co-op | Starts `ersc_launcher.exe` from your game folder and attaches once Seamless Co-op is loaded. |
| Display check | Checks your refresh rate and NVIDIA's preferred refresh rate setting. |
| Dark mode | Click the sun/moon icon to switch, or right-click it to follow Windows. |

## Game version
Tested on the latest game version only, 1.17.x (`eldenring.exe` 2.7.2.0), including `Start game with Seamless Co-op`. Everything works, but widescreen was only tested on a 16:9 monitor, not on an ultrawide one. Other game versions show as untested. Hover the status bar to see the game version and any features that weren't found. Unfound features are greyed out rather than guessed at. See [TESTING.md](TESTING.md) for testing a new game version.

## One-time driver setup
The game forces VSYNC and 60 Hz in fullscreen, so a higher frame rate needs these overridden in your graphics driver.

**NVIDIA**
1. NVIDIA app, `System -> Displays`: set your monitor to its highest refresh rate.
   [![NVIDIA app display properties with the Refresh Rate set to the highest value](docs/nvidia-refresh-rate.png)](#)
2. `Graphics -> Program Settings -> Elden Ring`: set `Vertical Sync` to `Off`.
   [![NVIDIA app program settings for Elden Ring with Vertical Sync set to Off](docs/nvidia-vsync.png)](#)
3. NVIDIA Control Panel, `3D Settings -> Manage 3D settings -> Program Settings -> Elden Ring`: keep `Preferred refresh rate` on `Highest available`. The tool's display check shows this value.

**NVIDIA with G-SYNC**, instead of step 2:
1. Turn on `G-SYNC` in `System -> Displays`, and set `Monitor Technology` to `G-SYNC Compatible` for Elden Ring.
   [![NVIDIA app program settings for Elden Ring with Monitor Technology set to G-SYNC Compatible](docs/nvidia-gsync.png)](#)
2. You can leave `Vertical Sync` on `Use 3D app setting`, which helps against frame time stutter ([details](https://www.blurbusters.com/gsync/gsync101-input-lag-tests-and-settings/15/)).
3. Cap the frame rate a few fps below your refresh rate with a limiter like [RTSS](https://www.guru3d.com/download/rtss-rivatuner-statistics-server-download), for example 138 fps on 144 Hz.

**AMD**
1. Windows `Display settings -> Advanced display settings -> Display adapter properties -> Monitor`: set your monitor to its highest refresh rate.
2. Radeon Settings, `Gaming -> Elden Ring` (add it via `Add -> Browse` if it's missing): set `Wait for Vertical Refresh` to `Enhanced Sync`, `Fast Sync` or `Always Off`.

## Usage
1. Start `er-multi-tool.exe` as administrator, every time you play. Patches only live in memory.
2. Start the game with `Start game without EAC` or `Start game with Seamless Co-op`.
3. Tick the options you want. When the tool attaches, it applies frame rate, FOV, widescreen and camera options.
4. Click `Patch game` to apply changes. Game speed and Runes loss are **only** applied this way, also in Seamless Co-op, where game speed affects the whole session.

Patches stay in the game when you close the tool. If you open it again while the game runs, it takes over its earlier patches.

## Troubleshooting
* Recheck the driver setup above.
* Disable fullscreen optimizations: right-click `eldenring.exe -> Properties -> Compatibility`.
* Make sure ReShade presets don't force 60 Hz, or try without ReShade.
* Add the game folder and the tool to your antivirus exclusions.
* Turn off overlays, Steam Broadcast, recording, streaming and "booster" programs.
* Still stuck? Do a clean driver reinstall with [DDU](https://www.wagnardsoft.com/display-driver-uninstaller-ddu) in safe mode, offline.
* The log is at `%LocalAppData%\er-multi-tool\logs.log`.

## Building
Build `Release|x64` with Visual Studio 2022, or let GitHub Actions build every push to `main` and every pull request. Run the unit tests with `dotnet test tests/er-multi-tool.Tests/er-multi-tool.Tests.csproj`.

To release, create a draft release with a tag matching `AssemblyVersion` (e.g. `v1.2.4` for 1.2.4.0) and publish it. Publishing builds the exe from the tag and attaches it with its SHA-256 checksum and `er-multi-tool.zip`.

## Credits
* [uberhalit](https://github.com/uberhalit) for the original Elden Ring FPS Unlocker and more
* huovnn for disabling the camera auto rotate
* The icon is cropped from Elden Ring artwork, © FromSoftware / Bandai Namco Entertainment

Issues and pull requests are welcome. Licensed under the MIT License, see [LICENSE](LICENSE).

## Version History
* v1.2.5 (2026-12-11)
  * reopening the tool while a game started with `Start game without EAC` runs no longer asks to restart the game
  * widescreen support is found again on game version 1.17.x (eldenring.exe 2.7.2.0); tested on a 16:9 monitor, not on an ultrawide one
  * game speed is checked again if the game hasn't finished loading when the tool attaches, instead of staying greyed out
  * the log and patch data moved to `%LocalAppData%\er-multi-tool`
* v1.2.4 (2026-12-11)
  * tested on game version 1.17.x (eldenring.exe 2.7.2.0), including Seamless Co-op: everything works except widescreen
  * fixed a game crash: Runes loss could patch unrelated code on newer game versions, and its pattern now only matches the right code
  * game speed is found on the current game version
  * code patches are only applied where their pattern matches exactly once; anything unclear is greyed out instead of guessed
  * the log shows where each feature was found, which helps with testing new game versions
  * renamed to er-multi-tool (er-multi-tool.exe); releases also include er-multi-tool.zip with the exe. Settings from earlier versions start fresh
* v1.2.3 (2026-12-10)
  * the game speed value is now checked before it's used; if it doesn't look right, the option is greyed out
  * setting up the FOV patch again now puts the game's original code back first
  * patch data is now kept separately for each game session
* v1.2.2 (2026-12-10)
  * never attaches to or patches a game that may be protected by EAC (answering No on the restart prompt used to patch it anyway)
  * the frame rate lock is only patched where the game's 1/60 s value is really found, and turning it off restores the game's own value
  * reopening the patcher while the game runs takes over its earlier patches instead of reporting them as not found
  * the game is paused for a moment while code is patched, so it can't run a half-written instruction
  * Runes loss and game speed are no longer applied automatically on attach, click `Patch game` for them
  * shows when the game version hasn't been tested, and reports when the game's memory can't be read
  * code caves are no longer writable and executable at the same time
  * the game is started directly instead of through `cmd.exe`, the log file is capped at 1 MB, `steam_appid.txt` is also cleaned up after a crash
  * releases are drafts published by hand, with a SHA-256 checksum; unit tests run in CI
  * the version link now opens [realpetapaka.pages.dev](https://realpetapaka.pages.dev/#)
* v1.2.1 (2026-12-10)
  * fixed crashes when some patterns aren't found (60 Hz lock, Runes loss) and a broken restore of 'Disable camera auto rotate' that could crash the game
  * Cancel on the 'Game is already running' prompt no longer starts the game anyway, and the prompt no longer repeats every 2 seconds
  * 'Start game with Seamless Co-op' offers to restart a game that runs without Seamless Co-op
  * features not found in your game version are listed in the status bar tooltip
  * more robust start-up, game path prompt and EAC handling, fixed single-instance check
  * light and dark mode now look the same apart from colours, with a new preview animation and NVIDIA app screenshots in the ReadMe
  * renamed to ER-Multi-Tool (ER-Multi-Tool.exe); settings from earlier versions start fresh
  * new app icon
* v1.2.0 (2026-12-10)
  * added Seamless Co-op launch button, dark mode and display check
* v1.1.0.0 (2022-03-22)
  * added options to disable camera auto-rotate and camera reset on lock-on, and to disable the Steam check
* v1.0.0.1 (2022-02-28)
  * fixed the pattern for disabling Runes loss
* v1.0.0.0 (2022-02-28)
  * fixed widescreen aspect ratio, more robust game start-up and checks, better cleanup on exit
  * disabling Runes loss no longer drops the Runes you didn't lose
* v0.0.0.5-beta (2022-02-27)
  * frame rate unlock now removes the 60 Hz lock in fullscreen, added widescreen support, minor fixes
* v0.0.0.4-beta (2022-02-26)
  * added game speed modifier and option to disable Runes loss, fixed FOV changer, improved stability
* v0.0.0.3-beta (2022-02-25)
  * added FOV changer, handling of the alternative EAC service (thanks to [DubbleClick](https://github.com/DubbleClick)) and non-English install paths (thanks to [mrdellis](https://github.com/mrdellis))
* v0.0.0.2-beta (2022-02-25)
  * added game checks, install path prompt and icon, fixed game start, multiple fixes
* v0.0.0.1-beta (2022-02-25)
  * Initial release
