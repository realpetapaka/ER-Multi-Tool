# ER-Multi-Tool
ER-Multi-Tool is a personal build of [Elden Ring FPS Unlocker and more](https://github.com/uberhalit/EldenRingFpsUnlockAndMore) by [uberhalit](https://github.com/uberhalit) with a Seamless Co-op launch button, dark mode and a display check. All credit for the original tool goes to uberhalit, please star the original repository.

A small utility for [Elden Ring](https://en.bandainamcoent.eu/elden-ring/elden-ring) written in C# that removes the frame rate limit, changes the FOV (Field of View), adds widescreen support, alters game speed and more.
Patches the game's memory while running, does not modify any game files.

## Download
**[Get the latest release here](https://github.com/realpetapaka/ER-Multi-Tool/releases)** and download `ER-Multi-Tool.exe`. Each release also has `ER-Multi-Tool.exe.sha256`; compare it with `Get-FileHash ER-Multi-Tool.exe` in PowerShell. The exe isn't code-signed, so Windows SmartScreen may warn the first time.

Every push is also built on the [Actions page](https://github.com/realpetapaka/ER-Multi-Tool/actions/workflows/build.yml): open the latest successful run and download the artifact. Actions artifacts need a GitHub login and expire after 90 days.

## Features
* does not modify any game files, RAM patches only
* unlock frame rate (remove FPS limit) and the forced 60 Hz limit in fullscreen
* increase or decrease field of view (FOV)
* disable camera auto rotate on movement (intended for mouse users)
* disable camera reset on lock-on if there is no target
* add support for widescreen monitors
* game modifications
  * global game speed modifier (increase or decrease)
  * disable losing Runes on death
* launch the game through Seamless Co-op (this build)
* dark mode with a sun/moon toggle, or follow Windows (this build)
* display check for refresh rate and NVIDIA preferred refresh rate (this build)

## Preview
![ER-Multi-Tool, dark and light mode](docs/preview.webp)

## Usage
**Make sure the game is running in offline mode and the AntiCheat (EAC) isn't running.** Patching a game protected by EAC can get your account banned, so the patcher refuses to attach while EAC is running, unless it started the game itself (offline, without EAC) or the game runs through Seamless Co-op. Never use it online.

**Game version:** the memory patterns were made for game version 1.02/1.03 (2022). The game is now on 1.17.x and not every feature has been re-tested, see [TESTING.md](TESTING.md). Features that aren't found in your game version are greyed out and listed in the status bar tooltip; an untested game version is shown there too.

**When patches are applied:** on attaching, the patcher applies the ticked frame rate, FOV, widescreen and camera options. Gameplay changes (game speed, Runes loss) are only applied when you click `Patch game`, also in Seamless Co-op where game speed affects your session with other players. Patches stay in the game when you close the patcher; if you open it again while the game runs, it takes over its earlier patches.

The patcher hot-patches memory, so **start it every time you want to use its features**. The graphics setup below only has to be done once: the game enforces VSYNC and forces 60 Hz in fullscreen, so these have to be overridden in the driver.

#### **Nvidia**: set 'Vertical sync' to 'Off' (NVIDIA app or Control Panel) if you aren't using GSYNC/FreeSync, and keep 'Preferred refresh rate' on 'Highest available' (NVIDIA Control Panel).
#### **AMD**: set 'Wait for Vertical Refresh' to 'Enhanced Sync', 'Fast Sync' or 'Always Off' on an Elden Ring profile.

### Nvidia (see below for GSYNC):
1. In the NVIDIA app, go to `System -> Displays` and **set your monitor to its highest refresh rate**:
   [![NVIDIA app display properties with the Refresh Rate set to the highest value](docs/nvidia-refresh-rate.png)](#)
2. Go to `Graphics -> Program Settings -> Elden Ring` and **set `Vertical Sync` to `Off`**:
   [![NVIDIA app program settings for Elden Ring with Vertical Sync set to Off](docs/nvidia-vsync.png)](#)
   Also make sure `Preferred refresh rate` is `Highest available`. It's set in the NVIDIA Control Panel under `3D Settings -> Manage 3D settings -> Program Settings -> Elden Ring`; the patcher's display check shows its current value.
3. Start `ER-Multi-Tool` and start the game through one of the start buttons
4. Set your new refresh rate limit, tick the checkbox and click `Patch game`

### AMD:
1. Right click on Desktop -> `Display settings -> Advanced Display Settings -> Display Adapter Properties`, and on the `Monitor` tab **set your monitor to its highest refresh rate**
2. In Radeon Settings, go to `Gaming -> Elden Ring` (or add it via `Add -> Browse -> Elden Ring`)
3. **Set `Wait for Vertical Refresh` to `Enhanced Sync`, `Fast Sync` or `Always Off`**, apply and close Radeon Settings
4. Start `ER-Multi-Tool` and start the game through one of the start buttons
5. Set your new refresh rate limit, tick the checkbox and click `Patch game`

### GSYNC (Nvidia), in addition:
1. In `System -> Displays`, turn on `G-SYNC` (see the refresh rate screenshot above). In `Graphics -> Program Settings -> Elden Ring`, set `Monitor Technology` to `G-SYNC Compatible`:
   [![NVIDIA app program settings for Elden Ring with Monitor Technology set to G-SYNC Compatible](docs/nvidia-gsync.png)](#)
2. You can leave `Vertical Sync` on `Use 3D app setting` to help remove frame time stutters ([see here](https://www.blurbusters.com/gsync/gsync101-input-lag-tests-and-settings/15/))
3. Use a frame rate limiter like [RTSS](https://www.guru3d.com/download/rtss-rivatuner-statistics-server-download) set a few fps below your refresh rate (e.g. 138 on a 144 Hz monitor)
4. Start the patcher, set your refresh rate limit, tick the checkbox and click `Patch game`

### On 'Start game with Seamless Co-op' (this build)
Starts `ersc_launcher.exe` from your game folder and waits until the game runs with Seamless Co-op loaded. If the game is already running through Seamless Co-op, the patcher attaches without asking to restart it.

### On 'Change FOV by (%)'
Increase or decrease the game's FOV between -95% and +95%.

### On 'Widescreen support'
Adds your monitor's **native resolution** to the game's video options, replacing the default 1920x1080, so widescreen monitors can use their full resolution and aspect ratio.

### On 'Disable Steam check'
Tells the patcher not to start Steam when it launches the game. Normally not needed; if your game isn't starting, untick this.

### On 'Disable camera auto rotate on movement':
Disables the automatic camera adjustments while moving. Mostly intended for mouse users.

### On 'Disable camera reset on lock-on':
Stops the game from resetting the camera (and blocking your input) when you press lock-on with no target in sight.

### On 'Disable Runes loss on death':
Like 'Unseen Aid' in Sekiro, you won't lose any Runes when you die.

### On 'Game speed':
A global time scale that affects everything equally: timing windows like dodges get proportionally longer or shorter, while damage stays the same. Can crash the game in certain cutscenes and NPC interactions, so use it with caution.

## Troubleshooting:
* Make sure you followed the steps above and didn't skip any
* Disable `Fullscreen optimization` for Elden Ring: right click `eldenring.exe -> Properties -> Compatibility -> Disable fullscreen optimizations`
* Make sure ReShade presets don't enforce 60 Hz, or try without ReShade
* Game isn't starting when you click a start button? Untick 'Disable Steam check'
* Add the game folder and the patcher to your antivirus exclusions
* Disable Steam Broadcast, overlays, screen recording, streaming and "booster" programs
* Try force disabling VSYNC even when using GSYNC/FreeSync/FastSync
* Do a clean graphics driver reinstall with [DDU](https://www.wagnardsoft.com/display-driver-uninstaller-ddu) in safe mode, with the internet disconnected so Windows doesn't install a driver in between

## Prerequisites
* .NET Framework 4.8
* administrative privileges (for patching)
* 64 bit OS

## Building
Use Visual Studio 2022 to build `Release|x64`, or let GitHub Actions build it on every push to `main` and every pull request. Unit tests for the pattern scanner, code cave maths and the EAC check live in `tests/` (`dotnet test tests/ER-Multi-Tool.Tests/ER-Multi-Tool.Tests.csproj`).

Releases: create a draft release on GitHub with a tag like `v1.2.2` (matching `AssemblyVersion` 1.2.2.0) and publish it when it's ready. Publishing builds the exe from that tag and attaches it with its SHA-256 checksum. Pushing a tag on its own doesn't create a release.

## Contributing
Feel free to open an issue or create a pull request at any time

## License
This project is licensed under the MIT License - see the [LICENSE](LICENSE) file for details

## Credits
* [uberhalit](https://github.com/uberhalit) for the original Elden Ring FPS Unlocker and more
* huovnn for their contribution to disable the automatic camera adjustments on movement
* the icon is cropped from Elden Ring artwork, © FromSoftware / Bandai Namco Entertainment

## Limitations
* the game has forced VSYNC, so unlocking the frame rate on a 60 Hz monitor does nothing until VSYNC is disabled in the driver, see Usage
* in fullscreen the game forces 60 Hz, which also has to be overridden in the driver, see Usage
* widescreen support only works with resolutions your monitor natively supports
* game speed modification can crash the game in certain cutscenes and NPC interactions

## Version History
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
* v1.2.1.0 (2026-12-10)
  * fixed crashes when some patterns aren't found (60 Hz lock, Runes loss) and a broken restore of 'Disable camera auto rotate' that could crash the game
  * Cancel on the 'Game is already running' prompt no longer starts the game anyway, and the prompt no longer repeats every 2 seconds
  * 'Start game with Seamless Co-op' offers to restart a game that runs without Seamless Co-op
  * features not found in your game version are listed in the status bar tooltip
  * more robust start-up, game path prompt and EAC handling, fixed single-instance check
  * light and dark mode now look the same apart from colours, with a new preview animation and NVIDIA app screenshots in the ReadMe
  * renamed to ER-Multi-Tool (ER-Multi-Tool.exe); settings from earlier versions start fresh
  * new app icon
* v1.2.0.0 (2026-12-10)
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
