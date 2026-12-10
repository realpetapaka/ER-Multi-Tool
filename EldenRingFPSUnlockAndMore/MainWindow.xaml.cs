using System;
using System.Windows;
using System.Threading;
using System.Windows.Media;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.ServiceProcess;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using System.ComponentModel;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Security.Principal;
using System.Windows.Interop;

namespace EldenRingFPSUnlockAndMore
{
    public partial class MainWindow : Window
    {
        internal Process _gameProc;
        internal IntPtr _gameHwnd = IntPtr.Zero;
        internal IntPtr _gameAccessHwnd = IntPtr.Zero;
        internal static IntPtr _gameAccessHwndStatic;

        internal long _offset_framelock = 0x0;
        internal long _offset_hertzlock = 0x0;
        internal long _offset_resolution = 0x0;
        internal long _offset_resolution_scaling_fix = 0x0;
        internal long _offset_fovmultiplier = 0x0;
        internal long _offset_deathpenalty = 0x0;
        internal long _offset_camrotation = 0x0;
        internal long _offset_camreset = 0x0;
        internal long _offset_timescale = 0x0;

        internal byte[] _patch_hertzlock_disable;
        internal byte[] _patch_resolution_enable;
        internal byte[] _patch_resolution_disable;
        internal byte[] _patch_deathpenalty_disable;
        internal byte[] _patch_camrotation_disable;

        internal bool _codeCave_fovmultiplier = false;
        internal const string _DATACAVE_FOV_MULTIPLIER = "dfovMultiplier";
        internal const string _CODECAVE_FOV_MULTIPLIER = "cfovMultiplier";

        internal const string _SEAMLESS_LAUNCHER = "ersc_launcher.exe";
        internal const string _SEAMLESS_DLL = "ersc.dll";

        /// <summary>
        /// Path to logs file.
        /// </summary>
        internal static string _path_logs;

        /// <summary>
        /// Determines if game is currently being started up.
        /// </summary>
        internal static bool _startup = false;

        /// <summary>
        /// Determines if our functionality is up and running.
        /// </summary>
        internal static bool _running = false;

        internal MemoryCaveGenerator _memoryCaveGenerator;
        internal readonly DispatcherTimer _dispatcherTimerGameCheck = new DispatcherTimer(DispatcherPriority.Send);
        internal readonly BackgroundWorker _bgwScanGame = new BackgroundWorker();

        /// <summary>
        /// Single instance mutex, kept in a field so it isn't garbage collected (and released) while the app runs.
        /// </summary>
        private static Mutex _instanceMutex;

        /// <summary>
        /// True while a game check or game start is in progress, so the timer and the buttons don't run at the same time.
        /// </summary>
        private bool _busy = false;

        /// <summary>
        /// Process id the automatic game check leaves alone (restart declined or reading failed), -1 for none.
        /// </summary>
        private int _ignoredPid = -1;

        /// <summary>
        /// Process id the user chose not to restart (answered No), the automatic check attaches without asking again.
        /// </summary>
        private int _noRestartPid = -1;

        /// <summary>
        /// Process id and time since the automatic check gets NotReady for it, to give up on a hung game.
        /// </summary>
        private int _notReadyPid = -1;
        private DateTime _notReadySince = DateTime.MinValue;

        /// <summary>
        /// When we last restarted the game ourselves, the new process isn't offered a restart for a while.
        /// </summary>
        private DateTime _restartedAt = DateTime.MinValue;

        /// <summary>
        /// Last status text without the timestamp.
        /// </summary>
        private string _lastStatusText;

        private enum GameCheckResult
        {
            NotRunning,      // no game process
            Attached,        // opened the game, ready to read it
            AlreadyAttached, // already attached to this game process
            Cancelled,       // the user cancelled, do nothing
            NotReady,        // game is starting / not responding yet, retry later
            Failed           // something went wrong, already reported
        }

        /// <summary>
        /// Last status colour requested in code, re-mapped when the theme changes.
        /// </summary>
        private Brush _lastStatusColor;

        public MainWindow()
        {
            // carry settings over from the previous version (settings are stored per version)
            try
            {
                if (Properties.Settings.Default.UpgradeRequired)
                {
                    Properties.Settings.Default.Upgrade();
                    Properties.Settings.Default.UpgradeRequired = false;
                    Properties.Settings.Default.Save();
                }
            }
            catch { }

            ThemeManager.Apply(Properties.Settings.Default.Theme);
            InitializeComponent();
            rVersion.Text = $"v{System.Reflection.Assembly.GetExecutingAssembly().GetName().Version}";
            UpdateThemeIcon();
            SourceInitialized += (s, e) => ApplyTitleBarTheme();
            ThemeManager.ThemeChanged += (s, e) =>
            {
                ApplyTitleBarTheme();
                UpdateThemeIcon();
                if (_lastStatusColor != null)
                    tbStatus.Background = ThemeManager.MapStatus(_lastStatusColor);
            };
        }

        /// <summary>
        /// Asks Windows for a dark or light title bar to match the theme.
        /// </summary>
        private void ApplyTitleBarTheme()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
                return;
            int useDark = ThemeManager.IsDark ? 1 : 0;
            try
            {
                if (WinAPI.DwmSetWindowAttribute(hwnd, WinAPI.DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int)) != 0)
                    WinAPI.DwmSetWindowAttribute(hwnd, WinAPI.DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref useDark, sizeof(int));
            }
            catch { } // older Windows without the attribute
        }

        /// <summary>
        /// Shows a moon in dark mode and a sun in light mode.
        /// </summary>
        private void UpdateThemeIcon()
        {
            if (bTheme == null)
                return;
            cSun.Visibility = ThemeManager.IsDark ? Visibility.Collapsed : Visibility.Visible;
            pMoon.Visibility = ThemeManager.IsDark ? Visibility.Visible : Visibility.Collapsed;
            bTheme.ToolTip = $"Theme: {ThemeManager.DisplayName(Properties.Settings.Default.Theme)}\nClick to switch between dark and light, right-click to follow Windows";
        }

        /// <summary>
        /// Runs the display / NVIDIA checks in the background and shows the results.
        /// </summary>
        private async void RunDisplayChecks()
        {
            hlRecheck.IsEnabled = false;
            tbChecks.Inlines.Clear();
            tbChecks.Text = "checking...";
            string gameName = Properties.Settings.Default.GameName;
            List<DisplayChecks.CheckResult> results = await Task.Run(() => DisplayChecks.RunAll(gameName));

            tbChecks.Text = string.Empty;
            tbChecks.Inlines.Clear();
            for (int i = 0; i < results.Count; i++)
            {
                if (i > 0)
                    tbChecks.Inlines.Add(new System.Windows.Documents.LineBreak());
                string label;
                string colorKey;
                switch (results[i].Status)
                {
                    case DisplayChecks.CheckStatus.Ok: label = "OK"; colorKey = "Theme.CheckOk"; break;
                    case DisplayChecks.CheckStatus.Warn: label = "CHECK"; colorKey = "Theme.CheckWarn"; break;
                    case DisplayChecks.CheckStatus.Fix: label = "FIX"; colorKey = "Theme.WarningText"; break;
                    default: label = "NOTE"; colorKey = "Theme.InfoText"; break;
                }
                var status = new System.Windows.Documents.Run(label + "  ") { FontWeight = FontWeights.Bold };
                status.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, colorKey);
                tbChecks.Inlines.Add(status);
                tbChecks.Inlines.Add(new System.Windows.Documents.Run(results[i].Text));
            }
            hlRecheck.IsEnabled = true;
        }

        /// <summary>
        /// On window loaded.
        /// </summary>
        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _path_logs = Path.Combine(local, "EldenRingFPSUnlockAndMore", "logs.log");
            if (!Directory.Exists(Path.Combine(local, "EldenRingFPSUnlockAndMore")))
                Directory.CreateDirectory(Path.Combine(local, "EldenRingFPSUnlockAndMore"));

            _instanceMutex = new Mutex(true, "ErFpsUnlockAndMore", out bool isNewInstance);
            if (!isNewInstance)
            {
                MessageBox.Show("Another instance is already running!", "Elden Ring FPS Unlocker and more", MessageBoxButton.OK, MessageBoxImage.Exclamation);
                Environment.Exit(0);
            }

            if (!IsAdministrator())
            {
                MessageBox.Show("Please run this utility as administrator!", "Elden Ring FPS Unlocker and more", MessageBoxButton.OK, MessageBoxImage.Exclamation);
                Environment.Exit(0);
            }

            _bgwScanGame.DoWork += new DoWorkEventHandler(ReadGame);
            _bgwScanGame.RunWorkerCompleted += new RunWorkerCompletedEventHandler(OnReadGameFinish);

            _dispatcherTimerGameCheck.Tick += new EventHandler(async (object s, EventArgs a) =>
            {
                // a message box keeps the timer ticking, so don't start a second check while one is open
                if (_startup || _busy || _bgwScanGame.IsBusy)
                    return;
                _busy = true;
                // the start buttons would silently do nothing while the check runs
                bStart.IsEnabled = false;
                bStartSeamless.IsEnabled = false;
                try
                {
                    GameCheckResult result = await CheckGame(false, true);
                    if (result == GameCheckResult.Attached)
                    {
                        _notReadyPid = -1;
                        _notReadySince = DateTime.MinValue;
                        _restartedAt = DateTime.MinValue;
                        StartReadingGame();
                    }
                    else if (result == GameCheckResult.NotRunning)
                    {
                        _notReadyPid = -1;
                        _notReadySince = DateTime.MinValue;
                        // the game we restarted is gone, a new one may be offered a restart again; wait a minute
                        // first, a slow start (UAC, slow disk) can leave a gap before the new process appears
                        if ((DateTime.Now - _restartedAt).TotalSeconds > 60)
                            _restartedAt = DateTime.MinValue;
                        // a start that never brought the game up would leave "starting..." forever, errors stay visible
                        if (_lastStatusText == "starting game..." || _lastStatusText == "starting Seamless Co-op...")
                            UpdateStatus("waiting for game...", Brushes.White);
                    }
                    else if (result == GameCheckResult.NotReady)
                    {
                        // a hung game would be checked forever, give up after it stayed not ready for a few minutes
                        Process current = Process.GetProcessesByName(Properties.Settings.Default.GameName).FirstOrDefault();
                        int currentPid = current != null ? current.Id : -1;
                        if (currentPid != _notReadyPid)
                        {
                            _notReadyPid = currentPid;
                            _notReadySince = DateTime.Now;
                        }
                        if ((DateTime.Now - _notReadySince).TotalMinutes >= 3)
                        {
                            _ignoredPid = currentPid;
                            _notReadyPid = -1;
                            _notReadySince = DateTime.MinValue;
                            UpdateStatus("game not responding, use a start button...", Brushes.Red);
                        }
                        else
                            UpdateStatus("game not ready, retrying...", Brushes.White); // transient, keep checking this process
                    }
                    else if (result == GameCheckResult.Failed)
                    {
                        // don't retry (and show the same error) every 2 seconds, the start buttons still work
                        Process failed = Process.GetProcessesByName(Properties.Settings.Default.GameName).FirstOrDefault();
                        if (failed != null)
                            _ignoredPid = failed.Id;
                    }
                }
                catch (Exception ex)
                {
                    LogToFile($"Game check failed: {ex}");
                    _startup = false; // SafeStartGame may have thrown, don't leave the timer blocked
                }
                finally
                {
                    _busy = false;
                    bStart.IsEnabled = true;
                    bStartSeamless.IsEnabled = true;
                }
            });
            _dispatcherTimerGameCheck.Interval = new TimeSpan(0, 0, 0, 0, 2000);

            ResetGame();
            bStart.IsEnabled = true;
            bStartSeamless.IsEnabled = true;
            RunDisplayChecks();
        }

        /// <summary>
        /// On window closing.
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void Window_Closing(object sender, CancelEventArgs e)
        {
            // save all settings
            Properties.Settings.Default.Save();
            ThemeManager.Detach();

            // cleanup
            _dispatcherTimerGameCheck.Stop();
            if (_gameAccessHwnd != IntPtr.Zero)
                WinAPI.CloseHandle(_gameAccessHwnd);
            try
            {
                // GamePath defaults to a directory, only clean up next to a real game executable
                string gameExePath = Properties.Settings.Default.GamePath;
                if (!string.IsNullOrEmpty(gameExePath) && File.Exists(gameExePath))
                {
                    string steamIdPath = Path.Combine(Path.GetDirectoryName(gameExePath), "steam_appid.txt");
                    if (File.Exists(steamIdPath))
                        File.Delete(steamIdPath);
                }
            }
            catch (Exception ex)
            {
                LogToFile($"Couldn't delete steam_appid.txt: {ex.Message}");
            }
        }

        /// <summary>
        /// Starts reading the game's offsets in the background.
        /// </summary>
        private void StartReadingGame()
        {
            _dispatcherTimerGameCheck.Stop();
            if (_bgwScanGame.IsBusy)
                return;
            UpdateStatus("reading game...", Brushes.Orange);
            _bgwScanGame.RunWorkerAsync();
        }

        /// <summary>
        /// Check if game is running and runs without EAC, offers to restart it if not.
        /// </summary>
        /// <param name="seamless">If a restart is chosen, restart through Seamless Co-op instead of vanilla.</param>
        /// <param name="fromTimer">True if called by the automatic game check, which leaves an ignored process alone.</param>
        /// <returns>The result of the check.</returns>
        private async Task<GameCheckResult> CheckGame(bool seamless = false, bool fromTimer = false)
        {
            // check for game
            Process[] procList = Process.GetProcessesByName(Properties.Settings.Default.GameName);
            if (!procList.Any() || procList[0].HasExited)
                return GameCheckResult.NotRunning;
            Process game = procList[0];

            // the user declined to restart this process (or reading it failed), don't ask again
            if (fromTimer && game.Id == _ignoredPid)
                return GameCheckResult.Cancelled;

            // make sure game isn't in half-dead state
            int timeout = 0;
            while (!game.Responding)
            {
                UpdateStatus("game not responding...", Brushes.White);
                if (timeout > 10000)
                    break;

                game.Refresh();
                await Task.Delay(500);
                timeout += 500;
            }

            // a start button was pressed but the game hangs: offer to restart it instead of waiting forever
            game.Refresh();
            if (!fromTimer && !game.HasExited && !game.Responding)
            {
                MessageBoxResult answer = MessageBox.Show("The game isn't responding.\n\nDo you want to close it and start it again?", "Elden Ring FPS Unlocker and more", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (answer != MessageBoxResult.Yes)
                    return GameCheckResult.Cancelled;
                foreach (Process hung in procList)
                {
                    try
                    {
                        hung.Kill();
                        hung.WaitForExit(3000);
                    }
                    catch (Exception killEx)
                    {
                        LogToFile($"Couldn't close game process: {killEx.Message}");
                    }
                    finally
                    {
                        hung.Close();
                    }
                }
                await Task.Delay(2500);
                return GameCheckResult.NotRunning; // the caller resets and starts the game
            }

            // check if game is running without EAC
            ServiceController eacService = ServiceController.GetServices().FirstOrDefault(s => s.ServiceName.Contains("EasyAntiCheat") &&
                                                                                               (s.Status == System.ServiceProcess.ServiceControllerStatus.Running ||
                                                                                                s.Status == System.ServiceProcess.ServiceControllerStatus.ContinuePending ||
                                                                                                s.Status == System.ServiceProcess.ServiceControllerStatus.StartPending));
            bool eacRunning = eacService != null;

            // a game started through Seamless Co-op (ersc.dll loaded) runs without EAC, no restart needed
            bool seamlessLoaded = IsSeamlessLoaded(game);
            string gameDir;
            try
            {
                gameDir = Path.GetDirectoryName(game.MainModule.FileName);
            }
            catch (Win32Exception ex)
            {
                // module list isn't available yet while the process initializes
                LogToFile($"Game main module unavailable: {ex.Message}");
                return GameCheckResult.NotReady;
            }
            catch (InvalidOperationException ex)
            {
                LogToFile($"Game main module unavailable: {ex.Message}");
                return GameCheckResult.NotReady;
            }
            bool appIdExists = File.Exists(Path.Combine(gameDir, "steam_appid.txt"));

            // Seamless Co-op was requested but the game runs vanilla offline
            bool wrongMode = seamless && !seamlessLoaded && !eacRunning && appIdExists;
            bool needsRestart = eacRunning || (!seamlessLoaded && !appIdExists) || wrongMode;
            // the user already declined to restart this process, or we just restarted it ourselves (EAC may still run)
            if (game.Id == _noRestartPid || (DateTime.Now - _restartedAt).TotalMinutes < 3)
                needsRestart = false;

            if (needsRestart)
            {
                string message = wrongMode
                    ? "Game is running without Seamless Co-op!\n\nDo you want to close and restart it through Seamless Co-op?\n\n"
                    : "Game is already running!\n\nDo you want to close and restart it in offline mode without EAC" + (seamless ? " through Seamless Co-op" : "") + "?\n\n";
                MessageBoxResult result = MessageBox.Show(message, "Elden Ring FPS Unlocker and more", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
                switch (result)
                {
                    case MessageBoxResult.No:
                        if (!fromTimer)
                            _ignoredPid = -1;
                        _noRestartPid = game.Id; // AttachTo may return NotReady, don't ask again on the next tick
                        return await AttachTo(game);
                    case MessageBoxResult.Yes:
                    {
                        if (!fromTimer)
                            _ignoredPid = -1;
                        string filePath = gameDir;
                        foreach (Process proc in procList)
                        {
                            try
                            {
                                proc.Kill();
                                proc.WaitForExit(3000);
                            }
                            catch (Exception ex)
                            {
                                LogToFile($"Couldn't close game process: {ex.Message}");
                            }
                            finally
                            {
                                proc.Close();
                            }
                        }
                        await Task.Delay(2500);
                        if (eacService != null)
                        {
                            try
                            {
                                eacService.Refresh();
                                if (eacService.Status != System.ServiceProcess.ServiceControllerStatus.Stopped &&
                                    eacService.Status != System.ServiceProcess.ServiceControllerStatus.StopPending)
                                    eacService.Stop();
                            }
                            catch (Exception ex)
                            {
                                LogToFile($"Couldn't stop EAC service: {ex.Message}");
                            }
                        }
                        await Task.Delay(2500);
                        ResetGame();
                        if (!await SafeStartGame(filePath, seamless))
                            return GameCheckResult.Failed;
                        _restartedAt = DateTime.Now; // EAC may not have stopped, don't offer a restart of the new process
                        // don't attach right away: the window may not be up yet, and a Failed result would ignore the
                        // new pid; NotReady lets the timer (started by ResetGame) retry and attach once the game is up
                        return GameCheckResult.NotReady;
                    }
                    default: // Cancel or closed: leave this process alone
                        _ignoredPid = game.Id;
                        return GameCheckResult.Cancelled;
                }
            }

            return await AttachTo(game);
        }

        /// <summary>
        /// Attaches to a game process that runs without EAC.
        /// </summary>
        /// <param name="game">The game process.</param>
        /// <returns>The result of the attach attempt.</returns>
        private async Task<GameCheckResult> AttachTo(Process game)
        {
            if (_gameProc != null && _gameProc.Id == game.Id && (_running || _bgwScanGame.IsBusy))
                return GameCheckResult.AlreadyAttached;
            if (_gameProc != null && _gameProc.Id != game.Id)
                ResetGame(); // stale attachment to an old process

            if (!game.Responding)
                await Task.Delay(2500);
            if (game.HasExited)
            {
                await Task.Delay(500);
                return GameCheckResult.NotRunning;
            }
            game.Refresh();
            // Responding is also true before the game has a window, reading it then fails
            if (game.MainWindowHandle == IntPtr.Zero)
                return GameCheckResult.NotReady; // game still starting, try again later
            if (game.Responding && !game.HasExited)
                return await OpenGame() ? GameCheckResult.Attached : GameCheckResult.Failed;
            return GameCheckResult.NotReady; // still not responding (loading), try again later
        }

        /// <summary>
        /// Starts the game (and steam) in offline mode without EAC.
        /// </summary>
        /// <param name="path">Optional game folder.</param>
        /// <param name="seamless">Start through Seamless Co-op's ersc_launcher.exe instead of the vanilla executable.</param>
        /// <returns>True if the game was started (Seamless: came up with Seamless Co-op loaded), false if starting failed.</returns>
        private async Task<bool> SafeStartGame(string path = null, bool seamless = false)
        {
            _startup = true;
            UpdateStatus("starting game...", Brushes.Orange);

            // get game path
            string gameExePath = Properties.Settings.Default.GamePath;
            string gamePath;

            if (!File.Exists(gameExePath))
            {
                gamePath = path ?? GetApplicationPath("ELDEN RING");
                if (gamePath == null || (!File.Exists(Path.Combine(gamePath, $"{Properties.Settings.Default.GameName}.exe")) && !File.Exists(Path.Combine(gamePath, "GAME", $"{Properties.Settings.Default.GameName}.exe"))))
                    gameExePath = PromptForGamePath();
                else
                {
                    if (File.Exists(Path.Combine(gamePath, "GAME", $"{Properties.Settings.Default.GameName}.exe")))
                        gameExePath = Path.Combine(gamePath, "GAME", $"{Properties.Settings.Default.GameName}.exe");
                    else if (File.Exists(Path.Combine(gamePath, $"{Properties.Settings.Default.GameName}.exe")))
                        gameExePath = Path.Combine(gamePath, $"{Properties.Settings.Default.GameName}.exe");
                    else
                        gameExePath = PromptForGamePath();
                }
            }
            else
            {
                if (!IsGameExecutable(gameExePath))
                    gameExePath = PromptForGamePath();
            }
            if (gameExePath == null)
            {
                UpdateStatus("game not found...", Brushes.Red);
                _startup = false;
                return false;
            }
            Properties.Settings.Default.GamePath = gameExePath;
            gamePath = Path.GetDirectoryName(gameExePath);

            // make sure Seamless Co-op is installed before touching anything
            if (seamless && (!File.Exists(Path.Combine(gamePath, _SEAMLESS_LAUNCHER)) || !File.Exists(Path.Combine(gamePath, "SeamlessCoop", _SEAMLESS_DLL))))
            {
                MessageBox.Show($"Seamless Co-op not found in:\n{gamePath}\n\nExpected {_SEAMLESS_LAUNCHER} and SeamlessCoop\\{_SEAMLESS_DLL}.", "Elden Ring FPS Unlocker and more", MessageBoxButton.OK, MessageBoxImage.Exclamation);
                UpdateStatus("Seamless Co-op not found...", Brushes.Red);
                _startup = false;
                return false;
            }

            // create steam_appid
            try
            {
                File.WriteAllText(Path.Combine(gamePath, "steam_appid.txt"), "1245620");
            }
            catch
            {
                MessageBox.Show("Couldn't write steam id file!", "Elden Ring FPS Unlocker and more", MessageBoxButton.OK, MessageBoxImage.Exclamation);
                UpdateStatus("couldn't write steam_appid.txt...", Brushes.Red);
                _startup = false;
                return false;
            }

            // start steam
            if (cbDisableSteamCheck.IsChecked == false)
            {
                Process[] procList = Process.GetProcessesByName("steam");
                if (procList.Length == 0)
                {
                    try
                    {
                        ProcessStartInfo siSteam = new ProcessStartInfo
                        {
                            WindowStyle = ProcessWindowStyle.Minimized,
                            Verb = "open",
                            FileName = "steam://open/console",
                        };
                        Process procSteam = new Process
                        {
                            StartInfo = siSteam
                        };
                        procSteam.Start();
                        await WaitForProgram("steam", 6000);
                        await Task.Delay(4000);
                    }
                    catch (Exception ex)
                    {
                        LogToFile($"Couldn't start Steam: {ex.Message}");
                    }
                }
            }

            // start the game through Seamless Co-op
            if (seamless)
            {
                UpdateStatus("starting Seamless Co-op...", Brushes.Orange);
                Process procSeamless = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = Path.Combine(gamePath, _SEAMLESS_LAUNCHER),
                        WorkingDirectory = gamePath,
                        UseShellExecute = true
                    }
                };
                try
                {
                    procSeamless.Start();
                }
                catch (Exception ex)
                {
                    LogToFile($"Couldn't start {_SEAMLESS_LAUNCHER}: {ex}");
                    MessageBox.Show($"Couldn't start {_SEAMLESS_LAUNCHER}: {ex.Message}", "Elden Ring FPS Unlocker and more", MessageBoxButton.OK, MessageBoxImage.Exclamation);
                    UpdateStatus("Seamless Co-op didn't start...", Brushes.Red);
                    procSeamless.Close();
                    _startup = false;
                    return false;
                }
                bool seamlessUp = await WaitForSeamlessGame(90000);
                procSeamless.Close();
                if (!seamlessUp)
                {
                    UpdateStatus("Seamless Co-op didn't start...", Brushes.Red);
                    LogToFile("Seamless Co-op: game with ersc.dll didn't appear within 90s");
                }
                else
                    await Task.Delay(4000);
                _startup = false;
                return seamlessUp;
            }

            // start the game
            ProcessStartInfo siGame = new ProcessStartInfo
            {
                WindowStyle = ProcessWindowStyle.Hidden,
                Verb = "runas",
                FileName = "cmd.exe",
                WorkingDirectory = gamePath,
                Arguments = $"/C \"{Properties.Settings.Default.GameName}.exe -noeac\""
            };
            Process procGameStarter = new Process
            {
                StartInfo = siGame
            };
            try
            {
                procGameStarter.Start();
            }
            catch (Exception ex)
            {
                // e.g. the UAC prompt was declined; without this _startup would stay true and block the game check
                LogToFile($"Couldn't start the game: {ex}");
                UpdateStatus("couldn't start game...", Brushes.Red);
                procGameStarter.Close();
                _startup = false;
                return false;
            }
            bool started = await WaitForProgram(Properties.Settings.Default.GameName, 10000);
            if (!started)
                LogToFile("game didn't appear within 10s, still waiting");
            await Task.Delay(4000);
            procGameStarter.Close();
            _startup = false;
            // the starter launched, a slow game start is not a failure: the timer attaches once it is up
            return true;
        }

        /// <summary>
        /// Opens the game for full memory access.
        /// </summary>
        /// <param name="retry">Indicates if a single retry for access should be executed.</param>
        /// <returns>True if access has been granted.</returns>
        private async Task<bool> OpenGame(bool retry = false)
        {
            UpdateStatus("accessing game...", Brushes.Orange);
            Process[] procList = Process.GetProcessesByName(Properties.Settings.Default.GameName);
            if (procList.Length != 1)
            {
                MessageBox.Show("Couldn't find the game! Start the game without EAC manually.", "Elden Ring FPS Unlocker and more", MessageBoxButton.OK, MessageBoxImage.Exclamation);
                return false;
            }
            _gameProc = procList[0];

            // close a handle left over from a previous attempt
            if (_gameAccessHwnd != IntPtr.Zero)
            {
                WinAPI.CloseHandle(_gameAccessHwnd);
                _gameAccessHwnd = IntPtr.Zero;
                _gameAccessHwndStatic = IntPtr.Zero;
            }

            // open game
            _gameHwnd = _gameProc.MainWindowHandle;
            _gameAccessHwnd = WinAPI.OpenProcess(WinAPI.PROCESS_ALL_ACCESS, false, (uint)_gameProc.Id);
            _gameAccessHwndStatic = _gameAccessHwnd;
            long baseAddress = 0;
            try
            {
                baseAddress = _gameProc.MainModule.BaseAddress.ToInt64();
            }
            catch (Exception ex)
            {
                LogToFile($"MainModule unavailable: {ex.Message}");
            }
            if (_gameHwnd == IntPtr.Zero || _gameAccessHwnd == IntPtr.Zero || baseAddress == 0)
            {
                UpdateStatus("no game access...", Brushes.Red);
                LogToFile($"Process: {_gameProc.ProcessName} - {_gameProc.MainWindowTitle}");
                LogToFile($"hWnd: {_gameHwnd.ToInt64():X}");
                LogToFile($"Access hWnd: {_gameAccessHwnd.ToInt64():X}");
                LogToFile($"BaseAddress: {baseAddress:X}");
                LogToFile($"Responding: {_gameProc.Responding}");
                if (!retry)
                {
                    await Task.Delay(5000);
                    return await OpenGame(true);
                }
                else
                {
                    MessageBox.Show("Couldn't gain access to game process!", "Elden Ring FPS Unlocker and more", MessageBoxButton.OK, MessageBoxImage.Exclamation);
                    return false;
                }
            }
            UpdateStatus("game init...", Brushes.Orange);
            return true;
        }

        /// <summary>
        /// Read all game offsets and pointer (external).
        /// </summary>
        private void ReadGame(object sender, DoWorkEventArgs doWorkEventArgs)
        {
            _codeCave_fovmultiplier = false;
            _patch_camrotation_disable = null;
            _patch_resolution_disable = null;

            PatternScan patternScan = new PatternScan(_gameAccessHwnd, _gameProc.MainModule);
            try
            {
                _memoryCaveGenerator = new MemoryCaveGenerator(_gameAccessHwnd, _gameProc.MainModule.BaseAddress.ToInt64());

                _offset_framelock = patternScan.FindPattern(GameData.PATTERN_FRAMELOCK) + GameData.PATTERN_FRAMELOCK_OFFSET;
                Debug.WriteLine($"fFrameTick found at: 0x{_offset_framelock:X}");
                if (!IsValidAddress(_offset_framelock))
                {
                    _offset_framelock = patternScan.FindPattern(GameData.PATTERN_FRAMELOCK_FUZZY) + GameData.PATTERN_FRAMELOCK_OFFSET_FUZZY;
                    if (!IsValidAddress(_offset_framelock))
                        _offset_framelock = 0x0;
                }

                _offset_hertzlock = patternScan.FindPattern(GameData.PATTERN_HERTZLOCK) + GameData.PATTERN_HERTZLOCK_OFFSET;
                Debug.WriteLine($"HertzLock found at: 0x{_offset_hertzlock:X}");
                if (!IsValidAddress(_offset_hertzlock))
                    _offset_hertzlock = 0x0;
                else
                {
                    _patch_hertzlock_disable = new byte[GameData.PATCH_HERTZLOCK_INSTRUCTION_LENGTH];
                    if (!WinAPI.ReadProcessMemory(_gameAccessHwndStatic, _offset_hertzlock, _patch_hertzlock_disable, GameData.PATCH_HERTZLOCK_INSTRUCTION_LENGTH, out _))
                        _offset_hertzlock = 0x0;
                }

                Size nativeRes = GetDpiSafeResolution();
                if (nativeRes != Size.Empty && nativeRes.Width > 1)
                {
                    Debug.WriteLine($"Native Res:{nativeRes.Width}x{nativeRes.Height}");
                    _patch_resolution_enable = new byte[8];
                    Buffer.BlockCopy(BitConverter.GetBytes((Int32)nativeRes.Width), 0, _patch_resolution_enable, 0, 4);
                    Buffer.BlockCopy(BitConverter.GetBytes((Int32)nativeRes.Height), 0, _patch_resolution_enable, 4, 4);
                    _offset_resolution = patternScan.FindPattern(nativeRes.Width < 1080 ? GameData.PATTERN_RESOLUTION_DEFAULT_720 : GameData.PATTERN_RESOLUTION_DEFAULT);
                    Debug.WriteLine($"pResolution found at: 0x{_offset_resolution:X}");
                    if (!IsValidAddress(_offset_resolution))
                        _offset_resolution = 0x0;
                    else
                    {
                        _offset_resolution_scaling_fix = patternScan.FindPattern(GameData.PATTERN_RESOLUTION_SCALING_FIX) + GameData.PATTERN_RESOLUTION_SCALING_FIX_OFFSET;
                        Debug.WriteLine($"resolution scaling found at: 0x{_offset_resolution_scaling_fix:X}");
                        if (!IsValidAddress(_offset_resolution_scaling_fix))
                            _offset_resolution = 0x0;
                        else
                        {
                            _patch_resolution_disable = new byte[8];
                            if (!WinAPI.ReadProcessMemory(_gameAccessHwndStatic, _offset_resolution, _patch_resolution_disable, 8, out _))
                                _offset_resolution = 0x0;
                        }
                    }
                }

                _offset_fovmultiplier = patternScan.FindPattern(GameData.PATTERN_FOV_MULTIPLIER) + GameData.PATTERN_FOV_MULTIPLIER_OFFSET;
                Debug.WriteLine($"pFovMultiplier found at: 0x{_offset_fovmultiplier:X}");
                if (!IsValidAddress(_offset_fovmultiplier))
                    _offset_fovmultiplier = 0x0;
                else
                {
                    if (_memoryCaveGenerator.CreateNewCodeCave(_CODECAVE_FOV_MULTIPLIER, _offset_fovmultiplier, GameData.INJECT_FOV_MULTIPLIER_OVERWRITE_LENGTH, GameData.INJECT_FOV_MULTIPLIER_SHELLCODE, true))
                    {
                        Debug.WriteLine($"pFovMultiplier code cave at: 0x{_memoryCaveGenerator.GetCodeCaveAddressByName(_CODECAVE_FOV_MULTIPLIER):X}");
                        if (_memoryCaveGenerator.CreateNewDataCave(_DATACAVE_FOV_MULTIPLIER, _memoryCaveGenerator.GetCodeCaveAddressByName(_CODECAVE_FOV_MULTIPLIER) + GameData.INJECT_FOV_MULTIPLIER_SHELLCODE_OFFSET, BitConverter.GetBytes(1.0f), PointerStyle.dwRelative))
                        {
                            Debug.WriteLine($"pFovMultiplier data cave at: 0x{_memoryCaveGenerator.GetDataCaveAddressByName(_DATACAVE_FOV_MULTIPLIER):X}");
                            if (_memoryCaveGenerator.ActivateDataCaveByName(_DATACAVE_FOV_MULTIPLIER))
                                _codeCave_fovmultiplier = true;
                        }
                    }
                }

                long ref_lpTimeRelated = patternScan.FindPattern(GameData.PATTERN_TIMESCALE) + GameData.PATTERN_TIMESCALE_OFFSET;
                Debug.WriteLine($"ref_lpTimeRelated found at: 0x{ref_lpTimeRelated:X}");
                if (IsValidAddress(ref_lpTimeRelated))
                {
                    long lpTimescaleManager = DereferenceRelativeOffset(ref_lpTimeRelated);
                    Debug.WriteLine($"lpTimescaleManager found at: 0x{lpTimescaleManager:X}");
                    if (IsValidAddress(lpTimescaleManager))
                    {
                        _offset_timescale = Read<Int64>(lpTimescaleManager) + Read<Int32>(ref_lpTimeRelated + GameData.PATTERN_TIMESCALE_POINTER_OFFSET);
                        Debug.WriteLine($"fTimescale found at: 0x{_offset_timescale:X}");
                        if (!IsValidAddress(_offset_timescale))
                            _offset_timescale = 0x0;
                    }
                }

                _offset_deathpenalty = patternScan.FindPattern(GameData.PATTERN_DEATHPENALTY) + GameData.PATTERN_DEATHPENALTY_OFFSET;
                Debug.WriteLine($"death penalty found at: 0x{_offset_deathpenalty:X}");
                if (!IsValidAddress(_offset_deathpenalty))
                    _offset_deathpenalty = 0x0;
                else 
                {
                    _patch_deathpenalty_disable = new byte[GameData.PATCH_DEATHPENALTY_INSTRUCTION_LENGTH];
                    if (!WinAPI.ReadProcessMemory(_gameAccessHwndStatic, _offset_deathpenalty, _patch_deathpenalty_disable, GameData.PATCH_DEATHPENALTY_INSTRUCTION_LENGTH, out _))
                        _offset_deathpenalty = 0x0;
                }

                _offset_camrotation = patternScan.FindPattern(GameData.PATTERN_CAMERA_ROTATION) + GameData.PATTERN_CAMERA_ROTATION_OFFSET;
                Debug.WriteLine($"cam rotation found at: 0x{_offset_camrotation:X}");
                if (!IsValidAddress(_offset_camrotation))
                    _offset_camrotation = 0x0;
                else
                {
                    _patch_camrotation_disable = new byte[GameData.PATCH_CAMERA_ROTATION_INSTRUCTION_LENGTH];
                    if (!WinAPI.ReadProcessMemory(_gameAccessHwndStatic, _offset_camrotation, _patch_camrotation_disable, GameData.PATCH_CAMERA_ROTATION_INSTRUCTION_LENGTH, out _))
                        _offset_camrotation = 0x0;
                }

                _offset_camreset = patternScan.FindPattern(GameData.PATTERN_CAMRESET_LOCKON) + GameData.PATTERN_CAMRESET_LOCKON_OFFSET;
                Debug.WriteLine($"cam reset found at: 0x{_offset_camreset:X}");
                if (!IsValidAddress(_offset_camreset))
                    _offset_camreset = 0x0;
            }
            finally
            {
                patternScan.Dispose();
            }
        }

        /// <summary>
        /// All game data has been read.
        /// </summary>
        private void OnReadGameFinish(object sender, RunWorkerCompletedEventArgs e)
        {
            if (e.Error != null)
            {
                LogToFile($"Reading game failed: {e.Error}");
                int pid = _gameProc?.Id ?? -1;
                ResetGame();
                _ignoredPid = pid; // don't retry this process over and over
                UpdateStatus("reading game failed, see log...", Brushes.Red);
                return;
            }

            List<string> missing = new List<string>();
            if (_offset_framelock == 0x0)
            {
                LogToFile("frame tick not found...");
                missing.Add("frame rate lock");
                cbFramelock.IsEnabled = false;
            }

            if (_offset_hertzlock == 0x0)
            {
                LogToFile("hertz lock not found...");
                missing.Add("60 Hz lock (hertz)");
            }

            if (_offset_fovmultiplier == 0x0 || !_codeCave_fovmultiplier)
            {
                LogToFile("FOV multiplier not found...");
                missing.Add("FOV");
                cbFov.IsEnabled = false;
            }

            if (_offset_resolution == 0x0)
            {
                LogToFile("resolution not found...");
                missing.Add("widescreen");
                cbAddWidescreen.IsEnabled = false;
            }

            if (_offset_deathpenalty == 0x0)
            {
                LogToFile("death penalty not found...");
                missing.Add("Runes loss");
                cbDeathPenalty.IsEnabled = false;
            }

            if (_offset_camrotation == 0x0)
            {
                LogToFile("cam rotation not found...");
                missing.Add("camera rotation");
                cbCamRotation.IsEnabled = false;
            }

            if (_offset_camreset == 0x0)
            {
                LogToFile("cam reset not found...");
                missing.Add("camera reset");
                cbCamLockReset.IsEnabled = false;
            }

            if (_offset_timescale == 0x0)
            {
                LogToFile("time scale not found...");
                missing.Add("game speed");
                cbGameSpeed.IsEnabled = false;
            }

            bPatch.IsEnabled = true;
            _running = true;
            bool patched = PatchGame();
            if (!_running)
                return; // the game exited while reading, ResetGame already set the status
            if (missing.Count > 0)
            {
                UpdateStatus($"{(patched ? "game patched" : "ready")}, {missing.Count} not found (hover)", Brushes.Orange);
                tbStatus.ToolTip = "Not found in this game version:\n" + string.Join("\n", missing);
            }
            else if (!patched)
                UpdateStatus("ready...", Brushes.Green);
        }

        /// <summary>
        /// Determines whether everything is ready for patching. If the game has exited, resets the game data.
        /// </summary>
        /// <returns>True if we can patch game, false otherwise.</returns>
        private bool CanPatchGame()
        {
            if (!_running || _gameProc == null)
                return false;

            // don't reset just because the game isn't responding for a moment (loading screens)
            _gameProc.Refresh();
            if (_gameProc.HasExited)
            {
                ResetGame();
                return false;
            }
            return true;
        }

        /// <summary>
        /// Resets all game data.
        /// </summary>
        private void ResetGame()
        {
            _running = false;
            if (_gameAccessHwnd != IntPtr.Zero)
                WinAPI.CloseHandle(_gameAccessHwnd);
            _gameProc = null;
            _gameHwnd = IntPtr.Zero;
            _gameAccessHwnd = IntPtr.Zero;
            _gameAccessHwndStatic = IntPtr.Zero;
            _offset_framelock = 0x0;
            _offset_hertzlock = 0x0;
            _offset_fovmultiplier = 0x0;
            _offset_resolution = 0x0;
            _offset_resolution_scaling_fix = 0x0;
            _offset_deathpenalty = 0x0;
            _offset_camrotation = 0x0;
            _offset_camreset = 0x0;
            _offset_timescale = 0x0;
            _startup = false;
            _patch_hertzlock_disable = null;
            _patch_deathpenalty_disable = null;
            _patch_resolution_enable = null;
            _patch_resolution_disable = null;
            _patch_camrotation_disable = null;
            _codeCave_fovmultiplier = false;
            if (_memoryCaveGenerator != null)
                _memoryCaveGenerator.ClearCaves();
            _memoryCaveGenerator = null;
            cbFramelock.IsEnabled = true;
            cbFov.IsEnabled = true;
            cbAddWidescreen.IsEnabled = true;
            cbDeathPenalty.IsEnabled = true;
            cbCamRotation.IsEnabled = true;
            cbCamLockReset.IsEnabled = true;
            cbGameSpeed.IsEnabled = true;
            bPatch.IsEnabled = false;
            tbStatus.ToolTip = null;
            // _ignoredPid is kept on purpose, the automatic check must keep leaving that process alone

            UpdateStatus("waiting for game...", Brushes.White);
            _dispatcherTimerGameCheck.Start();
        }

        /// <summary>
        /// Patch game memory.
        /// </summary>
        /// <returns>True if any patch has been applied.</returns>
        private bool PatchGame()
        {
            if (!CanPatchGame())
                return false;
            List<bool> results = new List<bool>
            {
                PatchFramelock(),
                PatchFov(),
                PatchWidescreen(),
                PatchCamRotation(),
                PatchCamReset(),
                PatchDeathPenalty(),
                PatchGameSpeed()
            };
            if (results.Contains(true))
            {
                UpdateStatus("game patched!", Brushes.Green);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Patch the game's frame rate lock.
        /// </summary>
        private bool PatchFramelock()
        {
            if (!cbFramelock.IsEnabled || _offset_framelock == 0x0 || !CanPatchGame()) return false;
            if (cbFramelock.IsChecked == true)
            {
                int fps = -1;
                bool isNumber = Int32.TryParse(tbFramelock.Text, out fps);
                if (!isNumber || fps < 1)
                {
                    tbFramelock.Text = "60";
                    fps = 60;
                }
                else if (fps < 30)
                {
                    tbFramelock.Text = "30";
                    fps = 30;
                }
                else if (fps > 360)
                {
                    tbFramelock.Text = "360";
                    fps = 360;
                }

                float deltaTime = (1000f / fps) / 1000f;
                WriteBytes(_offset_framelock, BitConverter.GetBytes(deltaTime));
                if (_offset_hertzlock != 0x0)
                {
                    Int32 noHertzLock = 0x00000000;
                    WriteBytes(_offset_hertzlock + GameData.PATTERN_HERTZLOCK_OFFSET_INTEGER1, BitConverter.GetBytes(noHertzLock));
                    WriteBytes(_offset_hertzlock + GameData.PATTERN_HERTZLOCK_OFFSET_INTEGER2, BitConverter.GetBytes(noHertzLock));
                }
            }
            else
            {
                float deltaTime = (1000f / 60) / 1000f;
                WriteBytes(_offset_framelock, BitConverter.GetBytes(deltaTime));
                if (_offset_hertzlock != 0x0)
                    WriteBytes(_offset_hertzlock, _patch_hertzlock_disable);
            }
            return true;
        }

        /// <summary>
        /// Patches the game's field of view.
        /// </summary>
        private bool PatchFov()
        {
            if (!cbFov.IsEnabled || _offset_fovmultiplier == 0x0 || !CanPatchGame()) return false;
            if (cbFov.IsChecked == true)
            {
                bool isNumber = Int32.TryParse(tbFov.Text, out int fovIncrease);
                if (fovIncrease < -95 || !isNumber)
                {
                    tbFov.Text = "-95";
                    fovIncrease = -95;
                }
                else if (fovIncrease > 95)
                {
                    tbFov.Text = "95";
                    fovIncrease = 95;
                }

                float fovValue = 1.0f + (fovIncrease / 100f);
                _memoryCaveGenerator.UpdateDataCaveValueByName(_DATACAVE_FOV_MULTIPLIER, BitConverter.GetBytes(fovValue));
                _memoryCaveGenerator.ActivateCodeCaveByName(_CODECAVE_FOV_MULTIPLIER);
            }
            else if (cbFov.IsChecked == false)
            {
                _memoryCaveGenerator.DeactivateCodeCaveByName(_CODECAVE_FOV_MULTIPLIER);
                return false;
            }

            return true;
        }

        /// <summary>
        /// Patch games resolutions.
        /// </summary>
        /// <returns></returns>
        private bool PatchWidescreen()
        {
            if (!cbAddWidescreen.IsEnabled || _offset_resolution == 0x0 || !CanPatchGame()) return false;
            if (cbAddWidescreen.IsChecked == true)
            {
                WriteBytes(_offset_resolution, _patch_resolution_enable);
                WriteBytes(_offset_resolution_scaling_fix, GameData.PATCH_RESOLUTION_SCALING_FIX_ENABLE);
            }
            else if (cbAddWidescreen.IsChecked == false)
            {
                WriteBytes(_offset_resolution, _patch_resolution_disable);
                WriteBytes(_offset_resolution_scaling_fix, GameData.PATCH_RESOLUTION_SCALING_FIX_DISABLE);
                return false;
            }

            return true;
        }

        /// <summary>
        /// Patches the game's death penalties.
        /// </summary>
        private bool PatchDeathPenalty()
        {
            if (!cbDeathPenalty.IsEnabled || _offset_deathpenalty == 0x0 || !CanPatchGame()) return false;
            if (cbDeathPenalty.IsChecked == true)
            {
                WriteBytes(_offset_deathpenalty, GameData.PATCH_DEATHPENALTY_ENABLE);
            }
            else if (cbDeathPenalty.IsChecked == false)
            {
                WriteBytes(_offset_deathpenalty, _patch_deathpenalty_disable);
                return false;
            }
            return true;
        }

        /// <summary>
        /// Patches game's camera rotation
        /// </summary>
        private bool PatchCamRotation()
        {
            if (!cbCamRotation.IsEnabled || _offset_camrotation == 0x0 || !CanPatchGame()) return false;
            if (cbCamRotation.IsChecked == true)
            {
                WriteBytes(_offset_camrotation, GameData.PATCH_CAMERA_ROTATION_ENABLE);
            }
            else if (cbCamRotation.IsChecked == false)
            {
                WriteBytes(_offset_camrotation, _patch_camrotation_disable);
                return false;
            }

            return true;
        }

        /// <summary>
        /// Patches the game's camera centering on lock-on
        /// </summary>
        private bool PatchCamReset()
        {
            if (!cbCamLockReset.IsEnabled || _offset_camreset == 0x0 || !CanPatchGame()) return false;
            if (cbCamLockReset.IsChecked == true)
            {
                WriteBytes(_offset_camreset, GameData.PATCH_CAMRESET_LOCKON_ENABLE);
            }
            else if (cbCamLockReset.IsChecked == false)
            {
                WriteBytes(_offset_camreset, GameData.PATCH_CAMRESET_LOCKON_DISABLE);
                return false;
            }

            return true;
        }

        /// <summary>
        /// Patches game's global speed.
        /// </summary>
        private bool PatchGameSpeed()
        {
            if (!cbGameSpeed.IsEnabled || _offset_timescale == 0x0 || !CanPatchGame()) return false;
            if (cbGameSpeed.IsChecked == true)
            {
                bool isNumber = Int32.TryParse(tbGameSpeed.Text, out int gameSpeed);
                if (gameSpeed < 0 || !isNumber)
                {
                    tbGameSpeed.Text = "100";
                    gameSpeed = 100;
                }
                else if (gameSpeed > 999)
                {
                    tbGameSpeed.Text = "999";
                    gameSpeed = 999;
                }
                float timeScale = gameSpeed / 100f;
                if (timeScale < 0.01f)
                    timeScale = 0.0001f;
                WriteBytes(_offset_timescale, BitConverter.GetBytes(timeScale));
            }
            else if (cbGameSpeed.IsChecked == false)
            {
                WriteBytes(_offset_timescale, BitConverter.GetBytes(1.0f));
                return false;
            }
            return true;
        }

        /// <summary>
        /// Checks if the user has called this application as administrator.
        /// </summary>
        /// <returns>True if application is running as administrator.</returns>
        private static bool IsAdministrator()
        {
            return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        }

        /// <summary>
        /// Gets the install path of an application.
        /// </summary>
        /// <param name="p_name">The full name of the application from control panel.</param>
        /// <returns>The folder the application is installed into.</returns>
        public static string GetApplicationPath(string p_name)
        {
            // search in: CurrentUser, LocalMachine_32, LocalMachine_64
            var locations = new[]
            {
                new KeyValuePair<RegistryKey, string>(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                new KeyValuePair<RegistryKey, string>(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                new KeyValuePair<RegistryKey, string>(Registry.LocalMachine, @"SOFTWARE\Wow6432Node\Microsoft\Windows\CurrentVersion\Uninstall")
            };

            foreach (KeyValuePair<RegistryKey, string> location in locations)
            {
                using (RegistryKey key = location.Key.OpenSubKey(location.Value))
                {
                    if (key == null)
                        continue;
                    foreach (string keyName in key.GetSubKeyNames())
                    {
                        using (RegistryKey subkey = key.OpenSubKey(keyName))
                        {
                            string displayName = subkey?.GetValue("DisplayName") as string;
                            if (displayName != null && InstallDirCheck(displayName, p_name, subkey, out string installDir))
                                return installDir;
                        }
                    }
                }
            }

            // NOT FOUND
            return null;
        }

        /// <summary>
        /// Check if installDir of an application is valid.
        /// </summary>
        /// <param name="displayName">The application install dir.</param>
        /// <param name="p_name">The apps name.</param>
        /// <param name="subkey">The registry key.</param>
        /// <param name="installDir"></param>
        /// <returns>True if valid.</returns>
        private static bool InstallDirCheck(string displayName, string p_name, RegistryKey subkey, out string installDir)
        {
            const string RegexNotASCII = @"[^\x00-\x80]+";
            installDir = string.Empty;

            // Check for non-English characters in displayName (CN, KR, ...) 
            if (Regex.IsMatch(displayName, RegexNotASCII))
            {
                // check if InstallLocation path contains ELDEN RING sind displayName contains non-standard characters 
                installDir = subkey.GetValue("InstallLocation") as string;
                if (installDir != null && installDir.Contains(p_name))
                {
                    // Not needed but just an additional check to see if eldenring.exe is in the InstallLocation path
                    if (File.Exists(installDir + @"\Game\eldenring.exe"))
                        return true;
                }
            }
            else if (p_name.Equals(displayName, StringComparison.OrdinalIgnoreCase))
            {
                installDir = subkey.GetValue("InstallLocation") as string;
                if (!string.IsNullOrEmpty(installDir))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Open a prompt to let user choose game installation path.
        /// </summary>
        /// <returns>The choosen file location, null if cancelled or invalid.</returns>
        private string PromptForGamePath()
        {
            MessageBox.Show("Couldn't find game installation path!\n\n" +
                            "Please specify the installation path yourself...", "Elden Ring FPS Unlocker and more", MessageBoxButton.OK, MessageBoxImage.Exclamation);
            string gameExePath = OpenFile("Select eldenring.exe", "C:\\", new[] { "*.exe" }, new[] { "Elden Ring Executable" }, true);
            if (string.IsNullOrEmpty(gameExePath) || !File.Exists(gameExePath))
                return null;
            if (!IsGameExecutable(gameExePath))
            {
                MessageBox.Show("Invalid game file!", "Elden Ring FPS Unlocker and more", MessageBoxButton.OK, MessageBoxImage.Exclamation);
                return null;
            }
            Properties.Settings.Default.GameName = Path.GetFileNameWithoutExtension(gameExePath);
            return gameExePath;
        }

        /// <summary>
        /// Checks if a file is the game's executable by its file description.
        /// </summary>
        /// <param name="exePath">Path to the executable.</param>
        /// <returns>True if the file description matches the game.</returns>
        private static bool IsGameExecutable(string exePath)
        {
            try
            {
                string description = FileVersionInfo.GetVersionInfo(exePath).FileDescription;
                return description != null && description.ToLower().Contains(GameData.PROCESS_DESCRIPTION);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Waits a set timeout for a process to appear.
        /// </summary>
        /// <param name="appName">The process to look for.</param>
        /// <param name="timeout">The maximum amount of time in milliseconds to wait for.</param>
        /// <returns>True if process showed up before timeout passed.</returns>
        private async Task<bool> WaitForProgram(string appName, int timeout = 5000)
        {
            int timePassed = 0;
            while (true)
            {
                Process[] procList = Process.GetProcessesByName(appName);
                foreach (Process proc in procList)
                {
                    if (proc.ProcessName == appName && proc.Responding)
                        return true;
                }

                await Task.Delay(500);
                timePassed += 500;
                if (timePassed > timeout)
                    return false;
            }
        }

        /// <summary>
        /// Checks if Seamless Co-op's ersc.dll is loaded into a process.
        /// </summary>
        /// <param name="proc">The game process.</param>
        /// <returns>True if ersc.dll is loaded.</returns>
        private static bool IsSeamlessLoaded(Process proc)
        {
            try
            {
                proc.Refresh();
                foreach (ProcessModule module in proc.Modules)
                {
                    if (string.Equals(module.ModuleName, _SEAMLESS_DLL, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch { } // module list can be unavailable while the process initializes
            return false;
        }

        /// <summary>
        /// Waits until the game runs with Seamless Co-op loaded and has a window.
        /// </summary>
        /// <param name="timeout">The maximum amount of time in milliseconds to wait for.</param>
        /// <returns>True if the game showed up with Seamless Co-op before timeout passed.</returns>
        private async Task<bool> WaitForSeamlessGame(int timeout = 90000)
        {
            int timePassed = 0;
            while (timePassed <= timeout)
            {
                foreach (Process proc in Process.GetProcessesByName(Properties.Settings.Default.GameName))
                {
                    try
                    {
                        proc.Refresh();
                        if (!proc.HasExited && proc.MainWindowHandle != IntPtr.Zero && IsSeamlessLoaded(proc))
                            return true;
                    }
                    catch { }
                }
                await Task.Delay(500);
                timePassed += 500;
            }
            return false;
        }

        /// <summary>
        /// Gets DPI-clean resolution of the primary screen. 
        /// </summary>
        /// <returns></returns>
        private Size GetDpiSafeResolution()
        {
            IntPtr hwnd = WinAPI.GetDC(IntPtr.Zero);
            return new Size(WinAPI.GetDeviceCaps(hwnd, WinAPI.DeviceCap.HORZRES), WinAPI.GetDeviceCaps(hwnd, WinAPI.DeviceCap.VERTRES));

            // Requires dpiAware in manifest.
            //PresentationSource presentationSource = PresentationSource.FromVisual(this);
            //if (presentationSource == null)
            //    return new Size(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
            //Matrix matrix = presentationSource.CompositionTarget.TransformToDevice;
            //return new Size(SystemParameters.PrimaryScreenWidth * matrix.M22, SystemParameters.PrimaryScreenHeight * matrix.M11);
        }

        /// <summary>
        /// Checks if an address is valid.
        /// </summary>
        /// <param name="address">The address (the pointer points to).</param>
        /// <returns>True if (pointer points to a) valid address.</returns>
        private static bool IsValidAddress(Int64 address)
        {
            return (address >= 0x10000 && address < 0x000F000000000000);
        }

        /// <summary>
        /// Reads a given type from processes memory using a generic method.
        /// </summary>
        /// <typeparam name="T">The base type to read.</typeparam>
        /// <param name="lpBaseAddress">The address to read from.</param>
        /// <returns>The given base type read from memory.</returns>
        /// <remarks>GCHandle and Marshal are costy.</remarks>
        private static T Read<T>(Int64 lpBaseAddress)
        {
            byte[] lpBuffer = new byte[Marshal.SizeOf(typeof(T))];
            WinAPI.ReadProcessMemory(_gameAccessHwndStatic, lpBaseAddress, lpBuffer, (ulong)lpBuffer.Length, out _);
            GCHandle gcHandle = GCHandle.Alloc(lpBuffer, GCHandleType.Pinned);
            T structure = (T)Marshal.PtrToStructure(gcHandle.AddrOfPinnedObject(), typeof(T));
            gcHandle.Free();
            return structure;
        }

        /// <summary>
        /// Writes a given type and value to processes memory using a generic method.
        /// </summary>
        /// <param name="lpBaseAddress">The address to write from.</param>
        /// <param name="bytes">The byte array to write.</param>
        /// <returns>True if successful, false otherwise.</returns>
        private static bool WriteBytes(Int64 lpBaseAddress, byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || lpBaseAddress == 0)
                return false;
            return WinAPI.WriteProcessMemory(_gameAccessHwndStatic, lpBaseAddress, bytes, (ulong)bytes.Length, out _);
        }

        /// <summary>
        /// Reads a compile-time static, relative 4 bytes offset from an instruction and dereferences it.
        /// </summary>
        /// <param name="addressToRelativeOffset">The address the offset is located at.</param>
        /// <returns>The actual, non-relative address the offset points to.</returns>
        private static Int64 DereferenceRelativeOffset(Int64 addressToRelativeOffset)
        {
            return addressToRelativeOffset + Read<Int32>(addressToRelativeOffset) + 0x4;
        }

        /// <summary>
        /// Returns the command line arguments a process has been started with.
        /// </summary>
        /// <param name="proc"></param>
        /// <returns></returns>
        private static string GetCommandLineOfProcess(Process proc)
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher($"SELECT CommandLine FROM Win32_Process WHERE ProcessId = {proc.Id}"))
                using (var objects = searcher.Get())
                {
                    foreach (var obj in objects)
                        return obj?["CommandLine"]?.ToString() ?? "";
                }
            }
            catch
            {
                return string.Empty;
            }
            return string.Empty;
        }

        /// <summary>
        /// Opens file dialog.
        /// </summary>
        /// <param name="title">The title to sho in the file selection window.</param>
        /// <param name="defaultDir">The default directory to start up to.</param>
        /// <param name="defaultExt">A list of default extensions in ".extension" format.</param>
        /// <param name="filter">A list of names of a file with this extension ("Extension File").</param>
        /// <returns>The path to the selected file.</returns>
        private static string OpenFile(string title, string defaultDir, string[] defaultExt, string[] filter, bool explicitFilter = false)
        {
            if (defaultExt.Length != filter.Length)
                throw new ArgumentOutOfRangeException("defaultExt must be the same length as filter!");
            string fullFilter = "";
            if (explicitFilter)
            {
                fullFilter = filter[0] + "|" + defaultExt[0];
            }
            else
            {
                for (int i = 0; i < defaultExt.Length; i++)
                {
                    if (i > 0)
                        fullFilter += "|";
                    fullFilter += filter[i] + " (*" + defaultExt[i] + ")|*" + defaultExt[i];
                }
            }

            OpenFileDialog dlg = new OpenFileDialog
            {
                Title = title,
                InitialDirectory = defaultDir,
                //DefaultExt = defaultExt,
                Filter = fullFilter,
                FilterIndex = 0,
            };
            bool? result = dlg.ShowDialog();
            if (result != true)
                return null;
            return File.Exists(dlg.FileName) ? dlg.FileName : null;
        }

        /// <summary>
        /// Logs messages to log file.
        /// </summary>
        /// <param name="msg">The message to write to file.</param>
        internal static void LogToFile(string msg)
        {
            string timedMsg = $"[{DateTime.Now:HH:mm:ss}] {msg}";
            Debug.WriteLine(timedMsg);
            try
            {
                using (StreamWriter writer = new StreamWriter(_path_logs, true))
                {
                    writer.WriteLine(timedMsg);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Writing to log file failed: {ex.Message}", "Elden Ring Fps Unlock And More");
            }
        }

        /// <summary>
        /// Write a status to the status bar.
        /// </summary>
        /// <param name="text">The text to write.</param>
        /// <param name="color">The color to use.</param>
        private void UpdateStatus(string text, Brush color)
        {
            _lastStatusColor = color;
            _lastStatusText = text;
            tbStatus.Background = ThemeManager.MapStatus(color);
            Debug.WriteLine($"[{DateTime.Now:HH:mm:ss}] {text}");
            tbStatus.Text = $"{DateTime.Now:HH:mm:ss} {text}";
        }

        #region EventHandler

        private void Hyperlink_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri));
            e.Handled = true;
        }

        private void bTheme_Click(object sender, RoutedEventArgs e)
        {
            Properties.Settings.Default.Theme = ThemeManager.IsDark ? ThemeManager.ThemeLight : ThemeManager.ThemeDark;
            ThemeManager.Apply(Properties.Settings.Default.Theme);
        }

        private void bTheme_MouseRightButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            Properties.Settings.Default.Theme = ThemeManager.ThemeSystem;
            ThemeManager.Apply(Properties.Settings.Default.Theme);
            e.Handled = true;
        }

        private void hlRecheck_Click(object sender, RoutedEventArgs e)
        {
            RunDisplayChecks();
        }

        private void bPatch_Click(object sender, RoutedEventArgs e)
        {
            PatchGame();
        }

        private async void bStart_Click(object sender, RoutedEventArgs e)
        {
            await StartGameClicked(false);
        }

        private async void bStartSeamless_Click(object sender, RoutedEventArgs e)
        {
            await StartGameClicked(true);
        }

        /// <summary>
        /// Attaches to a running game or starts it (offline without EAC).
        /// </summary>
        /// <param name="seamless">Start through Seamless Co-op instead of vanilla.</param>
        private async Task StartGameClicked(bool seamless)
        {
            if (_busy || _bgwScanGame.IsBusy)
                return;
            _busy = true;
            bStart.IsEnabled = false;
            bStartSeamless.IsEnabled = false;
            try
            {
                // an explicit button press asks about a restart again
                _noRestartPid = -1;
                _restartedAt = DateTime.MinValue;
                GameCheckResult res = await CheckGame(seamless);
                switch (res)
                {
                    case GameCheckResult.Attached:
                        _restartedAt = DateTime.MinValue;
                        StartReadingGame();
                        break;
                    case GameCheckResult.AlreadyAttached:
                        MessageBox.Show("Game is already running without EAC!", "Elden Ring FPS Unlocker and more", MessageBoxButton.OK, MessageBoxImage.Information);
                        break;
                    case GameCheckResult.NotRunning:
                        ResetGame();
                        _ignoredPid = -1;
                        if (await SafeStartGame(null, seamless)) // the timer attaches once the game is up
                            _restartedAt = DateTime.Now; // EAC may not have stopped yet, don't offer a restart of the new process
                        break;
                    case GameCheckResult.NotReady:
                        UpdateStatus("waiting for game...", Brushes.White);
                        break;
                    case GameCheckResult.Failed:
                    {
                        // already reported, don't let the timer retry (and show the same error) right away
                        Process failed = Process.GetProcessesByName(Properties.Settings.Default.GameName).FirstOrDefault();
                        if (failed != null)
                            _ignoredPid = failed.Id;
                        break;
                    }
                    // Cancelled: nothing to do (Cancel used to start the game anyway)
                }
            }
            catch (Exception ex)
            {
                LogToFile($"Starting game failed: {ex}");
                _startup = false;
                UpdateStatus("error, see log...", Brushes.Red);
            }
            finally
            {
                _busy = false;
                bStart.IsEnabled = true;
                bStartSeamless.IsEnabled = true;
            }
        }

        private void BFov0_Click(object sender, RoutedEventArgs e)
        {
            tbFov.Text = "0";
            if (cbFov.IsChecked == true) 
                PatchFov();
        }

        private void BFovLower_Click(object sender, RoutedEventArgs e)
        {
            if (Int32.TryParse(tbFov.Text, out int fov) && fov > -91)
            {
                tbFov.Text = (fov - 5).ToString();
                if (cbFov.IsChecked == true) 
                    PatchFov();
            }
        }

        private void BFovHigher_Click(object sender, RoutedEventArgs e)
        {
            if (Int32.TryParse(tbFov.Text, out int fov) && fov < 91)
            {
                tbFov.Text = (fov + 5).ToString();
                if (cbFov.IsChecked == true) 
                    PatchFov();
            }
        }

        private void BGsLower_Click(object sender, RoutedEventArgs e)
        {
            if (Int32.TryParse(tbGameSpeed.Text, out int gameSpeed) && gameSpeed > 4)
            {
                tbGameSpeed.Text = (gameSpeed - 5).ToString();
                if (cbGameSpeed.IsChecked == true) 
                    PatchGameSpeed();
            }
        }

        private void BGsHigher_Click(object sender, RoutedEventArgs e)
        {
            if (Int32.TryParse(tbGameSpeed.Text, out int gameSpeed) && gameSpeed < 995)
            {
                tbGameSpeed.Text = (gameSpeed + 5).ToString();
                if (cbGameSpeed.IsChecked == true) 
                    PatchGameSpeed();
            }
        }

        private void BGs100_Click(object sender, RoutedEventArgs e)
        {
            tbGameSpeed.Text = "100";
            if (cbGameSpeed.IsChecked == true) 
                PatchGameSpeed();
        }

        #endregion
    }
}
