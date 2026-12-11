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
        internal byte[] _patch_framelock_disable;

        /// <summary>
        /// File version of the attached game executable, and whether this tool was tested with it.
        /// </summary>
        internal string _gameVersion;
        internal bool _gameVersionTested = true;

        /// <summary>
        /// Features taken over from an earlier run of this tool in the same game process.
        /// </summary>
        private readonly List<string> _adopted = new List<string>();

        /// <summary>
        /// Features not found in the attached game, shown in the status bar tooltip.
        /// </summary>
        private readonly List<string> _missing = new List<string>();
        private const string FEATURE_GAME_SPEED = "game speed";

        /// <summary>
        /// Addresses of the code that reads the game speed. The game can set the pointer it uses after we attach, so it is
        /// checked again until it is set.
        /// </summary>
        private List<long> _timescaleMatches = new List<long>();
        private readonly DispatcherTimer _dispatcherTimerTimescale = new DispatcherTimer();

        internal bool _codeCave_fovmultiplier = false;
        internal const string _DATACAVE_FOV_MULTIPLIER = "dfovMultiplier";
        internal const string _CODECAVE_FOV_MULTIPLIER = "cfovMultiplier";

        internal const string _SEAMLESS_LAUNCHER = "ersc_launcher.exe";
        internal const string _SEAMLESS_DLL = "ersc.dll";
        internal const string APP_NAME = "er-multi-tool";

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
        /// When this tool last started the game itself (offline, without EAC).
        /// </summary>
        private DateTime _launchedAt = DateTime.MinValue;

        /// <summary>
        /// Process id of the game this tool last started itself, -1 if unknown.
        /// </summary>
        private int _launchedPid = -1;

        private const string STATUS_EAC_RUNNING = "EAC running, game not patched";

        private static readonly object _logLock = new object();
        private const long LOG_MAX_BYTES = 1024 * 1024;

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
            Version version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            rVersion.Text = $"v{version.Major}.{version.Minor}.{version.Build}";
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
            _path_logs = Path.Combine(local, APP_NAME, "logs.log");
            if (!Directory.Exists(Path.Combine(local, APP_NAME)))
                Directory.CreateDirectory(Path.Combine(local, APP_NAME));
            // up to v1.2.4 this folder was named EldenRingFPSUnlockAndMore: keep its patch state, so a game patched
            // by an older version can still be taken over (the state only applies to the game session that wrote it)
            try
            {
                string oldState = Path.Combine(local, "EldenRingFPSUnlockAndMore", "patchstate.txt");
                string newState = Path.Combine(local, APP_NAME, "patchstate.txt");
                if (File.Exists(oldState) && !File.Exists(newState))
                    File.Copy(oldState, newState);
            }
            catch { }

            // same name as the original EldenRingFpsUnlockAndMore on purpose: two patchers must never patch the same game
            _instanceMutex = new Mutex(true, "ErFpsUnlockAndMore", out bool isNewInstance);
            if (!isNewInstance)
            {
                MessageBox.Show("Another instance is already running!", APP_NAME, MessageBoxButton.OK, MessageBoxImage.Exclamation);
                Environment.Exit(0);
            }

            if (!IsAdministrator())
            {
                MessageBox.Show("Please run this utility as administrator!", APP_NAME, MessageBoxButton.OK, MessageBoxImage.Exclamation);
                Environment.Exit(0);
            }

            // a crash can leave steam_appid.txt behind, remove it while no game runs
            if (!Process.GetProcessesByName(Properties.Settings.Default.GameName).Any())
                DeleteSteamAppId();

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
                        if (_lastStatusText == "starting game..." || _lastStatusText == "starting Seamless Co-op..." || _lastStatusText == STATUS_EAC_RUNNING)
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

            _dispatcherTimerTimescale.Tick += (s, a) => RetryTimescale();
            _dispatcherTimerTimescale.Interval = TimeSpan.FromSeconds(3);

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
            _dispatcherTimerTimescale.Stop();
            if (_gameAccessHwnd != IntPtr.Zero)
                WinAPI.CloseHandle(_gameAccessHwnd);
            // patches stay in the game on purpose, the saved patch state lets a restarted tool take them over
            DeleteSteamAppId();
        }

        /// <summary>
        /// Deletes the steam_appid.txt this tool writes next to the game executable.
        /// </summary>
        private static void DeleteSteamAppId()
        {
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
        /// Returns a running Easy Anti-Cheat service, null if none runs.
        /// </summary>
        private static ServiceController GetRunningEacService()
        {
            return ServiceController.GetServices().FirstOrDefault(s => s.ServiceName.Contains("EasyAntiCheat") &&
                                                                       (s.Status == ServiceControllerStatus.Running ||
                                                                        s.Status == ServiceControllerStatus.ContinuePending ||
                                                                        s.Status == ServiceControllerStatus.StartPending));
        }

        /// <summary>
        /// True if this tool started the game process itself, offline and without EAC.
        /// </summary>
        private bool WasStartedByTool(Process game)
        {
            if (_launchedAt == DateTime.MinValue)
                return false;
            try
            {
                // a game started later through Steam (with EAC) must not count as ours
                return AttachPolicy.IsLaunchedProcess(game.Id, game.StartTime, _launchedPid, _launchedAt);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// True if an earlier run of this tool attached to this same game process. It only does that without EAC.
        /// </summary>
        private static bool WasAttachedBefore(Process game)
        {
            try
            {
                if (!File.Exists(PatchStatePath))
                    return false;
                PatchState state = PatchState.Parse(File.ReadAllText(PatchStatePath));
                return state != null && state.Matches(game.Id, game.StartTime.ToUniversalTime().Ticks, game.MainModule.BaseAddress.ToInt64());
            }
            catch (Exception ex)
            {
                LogToFile($"Couldn't check the patch state: {ex.Message}");
                return false;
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
                MessageBoxResult answer = MessageBox.Show("The game isn't responding.\n\nDo you want to close it and start it again?", APP_NAME, MessageBoxButton.YesNo, MessageBoxImage.Warning);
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
            ServiceController eacService = GetRunningEacService();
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
            bool offlineGame = File.Exists(Path.Combine(gameDir, "steam_appid.txt")) || WasAttachedBefore(game);

            // Seamless Co-op was requested but the game runs vanilla offline
            bool wrongMode = AttachPolicy.IsWrongMode(seamless, seamlessLoaded, eacRunning, offlineGame);
            bool needsRestart = AttachPolicy.NeedsRestart(seamless, seamlessLoaded, eacRunning, offlineGame);
            // the user already declined to restart this process, or we just restarted it ourselves (EAC may still run)
            if (game.Id == _noRestartPid || (DateTime.Now - _restartedAt).TotalMinutes < 3)
                needsRestart = false;

            if (needsRestart)
            {
                string message = wrongMode
                    ? "Game is running without Seamless Co-op!\n\nDo you want to close and restart it through Seamless Co-op?\n\n"
                    : "Game is already running!\n\nDo you want to close and restart it in offline mode without EAC" + (seamless ? " through Seamless Co-op" : "") + "?\n\n";
                MessageBoxResult result = MessageBox.Show(message, APP_NAME, MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
                switch (result)
                {
                    case MessageBoxResult.No:
                        if (!fromTimer)
                            _ignoredPid = -1;
                        _noRestartPid = game.Id; // AttachTo may return NotReady, don't ask again on the next tick
                        return await AttachTo(game); // refuses while EAC protects the game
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

            // never open or patch a game that may run with Easy Anti-Cheat, that risks a ban
            if (AttachPolicy.EacBlocksAttach(GetRunningEacService() != null, IsSeamlessLoaded(game), WasStartedByTool(game)))
            {
                _ignoredPid = game.Id; // the automatic check leaves it alone, a start button asks again
                LogToFile("EAC is running and the game wasn't started by this tool or Seamless Co-op, not attaching.");
                UpdateStatus(STATUS_EAC_RUNNING, Brushes.Red);
                return GameCheckResult.Cancelled;
            }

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
                MessageBox.Show($"Seamless Co-op not found in:\n{gamePath}\n\nExpected {_SEAMLESS_LAUNCHER} and SeamlessCoop\\{_SEAMLESS_DLL}.", APP_NAME, MessageBoxButton.OK, MessageBoxImage.Exclamation);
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
                MessageBox.Show("Couldn't write steam id file!", APP_NAME, MessageBoxButton.OK, MessageBoxImage.Exclamation);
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
                    MessageBox.Show($"Couldn't start {_SEAMLESS_LAUNCHER}: {ex.Message}", APP_NAME, MessageBoxButton.OK, MessageBoxImage.Exclamation);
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

            // start the game directly, it inherits our administrator rights
            ProcessStartInfo siGame = new ProcessStartInfo
            {
                FileName = gameExePath,
                WorkingDirectory = gamePath,
                Arguments = "-noeac",
                UseShellExecute = true
            };
            Process procGameStarter = new Process
            {
                StartInfo = siGame
            };
            try
            {
                _launchedPid = -1;
                _launchedAt = DateTime.Now;
                procGameStarter.Start();
                try
                {
                    _launchedPid = procGameStarter.Id;
                }
                catch (InvalidOperationException)
                {
                    _launchedPid = -1; // no process handle, fall back to the start time
                }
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
                MessageBox.Show("Couldn't find the game! Start the game without EAC manually.", APP_NAME, MessageBoxButton.OK, MessageBoxImage.Exclamation);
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
                    MessageBox.Show("Couldn't gain access to game process!", APP_NAME, MessageBoxButton.OK, MessageBoxImage.Exclamation);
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
            _patch_framelock_disable = null;
            _adopted.Clear();

            try
            {
                _gameVersion = _gameProc.MainModule.FileVersionInfo.FileVersion;
            }
            catch (Exception)
            {
                _gameVersion = null;
            }
            _gameVersionTested = _gameVersion != null && GameData.TESTED_EXE_VERSIONS.Contains(_gameVersion.Trim());
            LogToFile($"Game version: {_gameVersion ?? "unknown"}{(_gameVersionTested ? "" : " (untested)")}");

            PatternScan patternScan = new PatternScan(_gameAccessHwnd, _gameProc.MainModule);
            try
            {
                if (!patternScan.IsValid)
                    throw new InvalidOperationException("Couldn't read the game's memory.");

                _memoryCaveGenerator = new MemoryCaveGenerator(_gameAccessHwnd, _gameProc.MainModule.BaseAddress.ToInt64());

                _offset_framelock = FindFrameTick(patternScan);
                Debug.WriteLine($"fFrameTick found at: 0x{_offset_framelock:X}");
                if (_offset_framelock != 0x0)
                {
                    _patch_framelock_disable = new byte[4];
                    if (!WinAPI.ReadProcessMemory(_gameAccessHwndStatic, _offset_framelock, _patch_framelock_disable, 4, out _))
                    {
                        _offset_framelock = 0x0;
                        _patch_framelock_disable = null;
                    }
                }

                _offset_hertzlock = patternScan.FindUniquePattern(GameData.PATTERN_HERTZLOCK, "60 Hz lock") + GameData.PATTERN_HERTZLOCK_OFFSET;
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
                        _offset_resolution_scaling_fix = patternScan.FindUniquePattern(GameData.PATTERN_RESOLUTION_SCALING_FIX, "widescreen scaling") + GameData.PATTERN_RESOLUTION_SCALING_FIX_OFFSET;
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

                _offset_fovmultiplier = patternScan.FindUniquePattern(GameData.PATTERN_FOV_MULTIPLIER, "FOV") + GameData.PATTERN_FOV_MULTIPLIER_OFFSET;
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

                _timescaleMatches = patternScan.FindAllPatterns(GameData.PATTERN_TIMESCALE, FEATURE_GAME_SPEED);
                _offset_timescale = ResolveTimescale(_timescaleMatches, true);

                _offset_deathpenalty = patternScan.FindUniquePattern(GameData.PATTERN_DEATHPENALTY, "Runes loss") + GameData.PATTERN_DEATHPENALTY_OFFSET;
                Debug.WriteLine($"death penalty found at: 0x{_offset_deathpenalty:X}");
                if (!IsValidAddress(_offset_deathpenalty))
                    _offset_deathpenalty = 0x0;
                else 
                {
                    _patch_deathpenalty_disable = new byte[GameData.PATCH_DEATHPENALTY_INSTRUCTION_LENGTH];
                    // the patch NOPs a 5 byte CALL, anything else at this address must not be touched
                    if (!WinAPI.ReadProcessMemory(_gameAccessHwndStatic, _offset_deathpenalty, _patch_deathpenalty_disable, GameData.PATCH_DEATHPENALTY_INSTRUCTION_LENGTH, out _)
                        || _patch_deathpenalty_disable[0] != 0xE8)
                        _offset_deathpenalty = 0x0;
                }

                _offset_camrotation = patternScan.FindUniquePattern(GameData.PATTERN_CAMERA_ROTATION, "camera rotation") + GameData.PATTERN_CAMERA_ROTATION_OFFSET;
                Debug.WriteLine($"cam rotation found at: 0x{_offset_camrotation:X}");
                if (!IsValidAddress(_offset_camrotation))
                    _offset_camrotation = 0x0;
                else
                {
                    _patch_camrotation_disable = new byte[GameData.PATCH_CAMERA_ROTATION_INSTRUCTION_LENGTH];
                    if (!WinAPI.ReadProcessMemory(_gameAccessHwndStatic, _offset_camrotation, _patch_camrotation_disable, GameData.PATCH_CAMERA_ROTATION_INSTRUCTION_LENGTH, out _))
                        _offset_camrotation = 0x0;
                }

                _offset_camreset = patternScan.FindUniquePattern(GameData.PATTERN_CAMRESET_LOCKON, "camera reset") + GameData.PATTERN_CAMRESET_LOCKON_OFFSET;
                Debug.WriteLine($"cam reset found at: 0x{_offset_camreset:X}");
                if (!IsValidAddress(_offset_camreset))
                    _offset_camreset = 0x0;

                // patched code doesn't match the patterns anymore: take over what an earlier run of this tool patched
                AdoptPreviousPatches(patternScan.ModuleBase, patternScan.ModuleSize);
                SavePatchState(patternScan.ModuleBase, patternScan.ModuleSize);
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

            _missing.Clear();
            if (_offset_framelock == 0x0)
            {
                LogToFile("frame tick not found...");
                _missing.Add("frame rate lock");
                cbFramelock.IsEnabled = false;
            }

            if (_offset_hertzlock == 0x0)
            {
                LogToFile("hertz lock not found...");
                _missing.Add("60 Hz lock (hertz)");
            }

            if (_offset_fovmultiplier == 0x0 || !_codeCave_fovmultiplier)
            {
                LogToFile("FOV multiplier not found...");
                _missing.Add("FOV");
                cbFov.IsEnabled = false;
            }

            if (_offset_resolution == 0x0)
            {
                LogToFile("resolution not found...");
                _missing.Add("widescreen");
                cbAddWidescreen.IsEnabled = false;
            }

            if (_offset_deathpenalty == 0x0)
            {
                LogToFile("death penalty not found...");
                _missing.Add("Runes loss");
                cbDeathPenalty.IsEnabled = false;
            }

            if (_offset_camrotation == 0x0)
            {
                LogToFile("cam rotation not found...");
                _missing.Add("camera rotation");
                cbCamRotation.IsEnabled = false;
            }

            if (_offset_camreset == 0x0)
            {
                LogToFile("cam reset not found...");
                _missing.Add("camera reset");
                cbCamLockReset.IsEnabled = false;
            }

            if (_offset_timescale == 0x0)
            {
                LogToFile("time scale not found...");
                _missing.Add(FEATURE_GAME_SPEED);
                cbGameSpeed.IsEnabled = false;
                // the code is there but the game hasn't set the pointer yet, keep checking
                if (_timescaleMatches.Count > 0)
                    _dispatcherTimerTimescale.Start();
            }

            bPatch.IsEnabled = true;
            _running = true;
            // gameplay changes (game speed, Runes loss) are only applied when the user clicks Patch game
            bool patched = PatchGame(false);
            if (!_running)
                return; // the game exited while reading, ResetGame already set the status
            ShowReadyStatus(patched);
        }

        /// <summary>
        /// Shows that the game is attached, with the features that weren't found in the tooltip.
        /// </summary>
        /// <param name="patched">True if any patch has been applied.</param>
        private void ShowReadyStatus(bool patched)
        {
            List<string> notes = new List<string>();
            if (_missing.Count > 0)
                notes.Add("Not found in this game version:\n" + string.Join("\n", _missing));
            if (_dispatcherTimerTimescale.IsEnabled)
                notes.Add("Game speed may only be available once the game has loaded, checking again...");
            if (!_gameVersionTested)
                notes.Add($"Game version {_gameVersion ?? "unknown"} hasn't been tested with this tool.");
            if (_adopted.Count > 0)
                notes.Add("Taken over from an earlier run:\n" + string.Join("\n", _adopted));
            if ((cbDeathPenalty.IsEnabled && cbDeathPenalty.IsChecked == true) || (cbGameSpeed.IsEnabled && cbGameSpeed.IsChecked == true))
                notes.Add("Runes loss and game speed are only applied when you click Patch game.");

            string status = patched ? "game patched" : "ready";
            if (_missing.Count > 0)
                status += $", {_missing.Count} not found";
            else if (!_gameVersionTested)
                status += ", untested";
            if (notes.Count > 0)
                status += " (hover)";
            UpdateStatus(status, _missing.Count > 0 || !_gameVersionTested ? Brushes.Orange : Brushes.Green);
            tbStatus.ToolTip = notes.Count > 0 ? string.Join("\n\n", notes) : null;
        }

        /// <summary>
        /// Finds the default frame time (1/60 s) the game writes with "mov dword ptr [reg+disp8], imm32".
        /// A match is only used if the immediate really is 1/60 s, a loose match must never be overwritten.
        /// </summary>
        /// <returns>The address of the float, 0 if not found.</returns>
        private static long FindFrameTick(PatternScan patternScan)
        {
            long hit = patternScan.FindPattern(GameData.PATTERN_FRAMELOCK);
            if (IsValidAddress(hit) && IsFrameTickInstruction(hit + GameData.PATTERN_FRAMELOCK_MOV_OFFSET))
                return hit + GameData.PATTERN_FRAMELOCK_OFFSET;
            hit = patternScan.FindPattern(GameData.PATTERN_FRAMELOCK_FUZZY);
            if (IsValidAddress(hit) && IsFrameTickInstruction(hit + GameData.PATTERN_FRAMELOCK_MOV_OFFSET_FUZZY))
                return hit + GameData.PATTERN_FRAMELOCK_OFFSET_FUZZY;
            return 0x0;
        }

        /// <summary>
        /// True if the address holds "C7 /0 [reg+disp8], imm32" with an imm32 of 1/60 s.
        /// </summary>
        private static bool IsFrameTickInstruction(long movAddress)
        {
            byte[] mov = new byte[7];
            if (!WinAPI.ReadProcessMemory(_gameAccessHwndStatic, movAddress, mov, (ulong)mov.Length, out IntPtr read) || read.ToInt64() != mov.Length)
                return false;
            return mov[0] == 0xC7 && PatchChecks.IsMovImmDisp8(mov[1]) && PatchChecks.IsDefaultFrameTick(BitConverter.ToSingle(mov, 3));
        }

        /// <summary>
        /// Path of the saved patch state, next to the log file.
        /// </summary>
        private static string PatchStatePath => Path.Combine(Path.GetDirectoryName(_path_logs), "patchstate.txt");

        /// <summary>
        /// Start time of the game process in UTC ticks, -1 if unavailable.
        /// </summary>
        private long GameStartTicks()
        {
            try
            {
                return _gameProc.StartTime.ToUniversalTime().Ticks;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        /// <summary>
        /// Checks the game speed again after the game had time to set its pointer, and enables the option once it is found.
        /// </summary>
        private void RetryTimescale()
        {
            if (!CanPatchGame()) // resets (and stops this timer) if the game has exited
            {
                _dispatcherTimerTimescale.Stop();
                return;
            }
            long address = ResolveTimescale(_timescaleMatches, false);
            if (address == 0x0)
                return;
            _dispatcherTimerTimescale.Stop();
            _offset_timescale = address;
            _missing.Remove(FEATURE_GAME_SPEED);
            cbGameSpeed.IsEnabled = true;
            LogToFile("game speed: found after checking again");
            ShowReadyStatus(_lastStatusText != null && _lastStatusText.StartsWith("game patched"));
        }

        /// <summary>
        /// Finds the game speed float. The code reading it can appear more than once (2.7.2.0 has two copies), which is
        /// fine as long as every match leads to the same address. Every read along the pointer chain must succeed and the
        /// float must look like a game speed, otherwise "Patch game" could write to an unrelated address.
        /// </summary>
        /// <param name="matches">The addresses of the code.</param>
        /// <param name="log">False to check silently, for repeated checks.</param>
        /// <returns>The address of the game speed float, 0 if not found.</returns>
        private static long ResolveTimescale(List<long> matches, bool log)
        {
            if (matches.Count == 0)
                return 0x0;
            long found = 0x0;
            foreach (long match in matches)
            {
                long ref_lpTimeRelated = match + GameData.PATTERN_TIMESCALE_OFFSET;
                if (!TryRead(ref_lpTimeRelated, out Int32 relative) || !TryRead(match + GameData.PATTERN_TIMESCALE_POINTER_OFFSET + GameData.PATTERN_TIMESCALE_OFFSET, out Int32 timescaleOffset))
                    return 0x0;
                long lpTimescaleManager = CaveMath.RipTarget(ref_lpTimeRelated, relative);
                if (!IsValidAddress(lpTimescaleManager) || !TryRead(lpTimescaleManager, out Int64 timescaleManager) || !IsValidAddress(timescaleManager))
                {
                    if (log)
                        LogToFile($"game speed: the pointer at 0x{lpTimescaleManager:X} isn't set, not used.");
                    return 0x0;
                }
                long timescaleAddress = timescaleManager + timescaleOffset;
                if (found != 0x0 && found != timescaleAddress)
                {
                    if (log)
                        LogToFile("game speed: the matches lead to different addresses, not used.");
                    return 0x0;
                }
                found = timescaleAddress;
            }
            if (!IsValidAddress(found) || !TryRead(found, out float timescale) || !PatchChecks.IsPlausibleTimescale(timescale))
            {
                if (log)
                    LogToFile($"game speed: address 0x{found:X} doesn't hold a game speed, not used.");
                return 0x0;
            }
            if (log)
                LogToFile($"game speed: {matches.Count} match(es), all lead to the same address, current speed {timescale:0.##}");
            return found;
        }

        /// <summary>
        /// Saves what was found in this game process, so a restarted tool can take over patched code.
        /// </summary>
        private void SavePatchState(long moduleBase, long moduleSize)
        {
            long startTicks = GameStartTicks();
            if (startTicks < 0)
                return;
            PatchState state = new PatchState
            {
                ProcessId = _gameProc.Id,
                ProcessStartTicks = startTicks,
                ModuleBase = moduleBase,
                ModuleSize = moduleSize
            };
            void Add(string name, long offset, byte[] original)
            {
                if (offset != 0x0 && original != null)
                    state.Patches[name] = new KeyValuePair<long, byte[]>(offset, original);
            }
            Add("framelock", _offset_framelock, _patch_framelock_disable);
            Add("hertzlock", _offset_hertzlock, _patch_hertzlock_disable);
            Add("resolution", _offset_resolution, _patch_resolution_disable);
            if (_offset_resolution != 0x0)
                Add("resolution_scaling", _offset_resolution_scaling_fix, GameData.PATCH_RESOLUTION_SCALING_FIX_DISABLE);
            Add("deathpenalty", _offset_deathpenalty, _patch_deathpenalty_disable);
            Add("camrotation", _offset_camrotation, _patch_camrotation_disable);
            Add("camreset", _offset_camreset, GameData.PATCH_CAMRESET_LOCKON_DISABLE);
            if (_codeCave_fovmultiplier && _memoryCaveGenerator != null)
            {
                byte[] original = _memoryCaveGenerator.GetCodeCaveOriginalInstructionByName(_CODECAVE_FOV_MULTIPLIER);
                long cave = _memoryCaveGenerator.GetCodeCaveAddressByName(_CODECAVE_FOV_MULTIPLIER);
                long dataCave = _memoryCaveGenerator.GetDataCaveAddressByName(_DATACAVE_FOV_MULTIPLIER);
                if (original != null && cave > 0 && dataCave > 0)
                    state.Caves["fov"] = new PatchState.CaveEntry { InstructionAddress = _offset_fovmultiplier, CaveAddress = cave, DataCaveAddress = dataCave, OriginalInstruction = original };
            }
            try
            {
                File.WriteAllText(PatchStatePath, state.Serialize());
            }
            catch (Exception ex)
            {
                LogToFile($"Couldn't save patch state: {ex.Message}");
            }
        }

        /// <summary>
        /// Takes over features an earlier run of this tool patched in this same game process.
        /// Every address is checked to hold either the original or the patched bytes before it is used.
        /// </summary>
        private void AdoptPreviousPatches(long moduleBase, long moduleSize)
        {
            PatchState state;
            try
            {
                if (!File.Exists(PatchStatePath))
                    return;
                state = PatchState.Parse(File.ReadAllText(PatchStatePath));
            }
            catch (Exception ex)
            {
                LogToFile($"Couldn't read patch state: {ex.Message}");
                return;
            }
            long startTicks = GameStartTicks();
            if (state == null || startTicks < 0 || !state.Matches(_gameProc.Id, startTicks, moduleBase) || state.ModuleSize != moduleSize)
                return;

            byte[] Current(long address, int length)
            {
                byte[] buffer = new byte[length];
                if (!WinAPI.ReadProcessMemory(_gameAccessHwndStatic, address, buffer, (ulong)length, out IntPtr read) || read.ToInt64() != length)
                    return null;
                return buffer;
            }
            bool TryGet(string name, int length, out long offset, out byte[] original, out byte[] current)
            {
                offset = 0; original = null; current = null;
                if (!state.Patches.TryGetValue(name, out KeyValuePair<long, byte[]> entry) || entry.Value == null || entry.Value.Length != length || !state.IsInModule(entry.Key, length))
                    return false;
                current = Current(entry.Key, length);
                if (current == null)
                    return false;
                offset = entry.Key;
                original = entry.Value;
                return true;
            }
            bool AllNops(byte[] bytes) => bytes.All(b => b == 0x90);

            if (_offset_framelock == 0x0 && TryGet("framelock", 4, out long fOffset, out byte[] fOriginal, out byte[] fCurrent)
                && PatchChecks.IsDefaultFrameTick(BitConverter.ToSingle(fOriginal, 0))
                && (fCurrent.SequenceEqual(fOriginal) || PatchChecks.IsPatchedFrameTick(BitConverter.ToSingle(fCurrent, 0))))
            {
                _offset_framelock = fOffset;
                _patch_framelock_disable = fOriginal;
                _adopted.Add("frame rate lock");
            }

            if (_offset_hertzlock == 0x0 && TryGet("hertzlock", GameData.PATCH_HERTZLOCK_INSTRUCTION_LENGTH, out long hOffset, out byte[] hOriginal, out byte[] hCurrent))
            {
                byte[] hPatched = (byte[])hOriginal.Clone();
                Array.Clear(hPatched, GameData.PATTERN_HERTZLOCK_OFFSET_INTEGER1, 4);
                Array.Clear(hPatched, GameData.PATTERN_HERTZLOCK_OFFSET_INTEGER2, 4);
                if (hCurrent.SequenceEqual(hOriginal) || hCurrent.SequenceEqual(hPatched))
                {
                    _offset_hertzlock = hOffset;
                    _patch_hertzlock_disable = hOriginal;
                }
            }

            if (_offset_resolution == 0x0 && _patch_resolution_enable != null
                && TryGet("resolution", 8, out long rOffset, out byte[] rOriginal, out byte[] rCurrent)
                && TryGet("resolution_scaling", 1, out long sOffset, out _, out byte[] sCurrent)
                && (rCurrent.SequenceEqual(rOriginal) || rCurrent.SequenceEqual(_patch_resolution_enable))
                && (sCurrent[0] == GameData.PATCH_RESOLUTION_SCALING_FIX_DISABLE[0] || sCurrent[0] == GameData.PATCH_RESOLUTION_SCALING_FIX_ENABLE[0]))
            {
                _offset_resolution = rOffset;
                _patch_resolution_disable = rOriginal;
                _offset_resolution_scaling_fix = sOffset;
                _adopted.Add("widescreen");
            }

            // a patched address doesn't match the pattern anymore, so the scan may have found another match: an address
            // the earlier run patched in this process wins over the scan
            if (TryGet("deathpenalty", GameData.PATCH_DEATHPENALTY_INSTRUCTION_LENGTH, out long dOffset, out byte[] dOriginal, out byte[] dCurrent)
                && dOriginal[0] == 0xE8 && (AllNops(dCurrent) || (_offset_deathpenalty == 0x0 && dCurrent.SequenceEqual(dOriginal))))
            {
                _offset_deathpenalty = dOffset;
                _patch_deathpenalty_disable = dOriginal;
                _adopted.Add("Runes loss");
            }

            if (TryGet("camrotation", GameData.PATCH_CAMERA_ROTATION_INSTRUCTION_LENGTH, out long cOffset, out byte[] cOriginal, out byte[] cCurrent)
                && !AllNops(cOriginal) && (AllNops(cCurrent) || (_offset_camrotation == 0x0 && cCurrent.SequenceEqual(cOriginal))))
            {
                _offset_camrotation = cOffset;
                _patch_camrotation_disable = cOriginal;
                _adopted.Add("camera rotation");
            }

            if (TryGet("camreset", 1, out long lOffset, out _, out byte[] lCurrent)
                && (lCurrent[0] == GameData.PATCH_CAMRESET_LOCKON_ENABLE[0] || (_offset_camreset == 0x0 && lCurrent[0] == GameData.PATCH_CAMRESET_LOCKON_DISABLE[0])))
            {
                _offset_camreset = lOffset;
                _adopted.Add("camera reset");
            }

            // the FOV pattern was found, so the earlier run's cave isn't jumped to anymore (the game's original
            // instruction is back): this run made a new cave, free the old one instead of leaking it
            if (_codeCave_fovmultiplier && _memoryCaveGenerator != null && state.Caves.TryGetValue("fov", out PatchState.CaveEntry oldFov)
                && oldFov.InstructionAddress == _offset_fovmultiplier && oldFov.OriginalInstruction != null)
            {
                byte[] instruction = Current(_offset_fovmultiplier, GameData.INJECT_FOV_MULTIPLIER_OVERWRITE_LENGTH);
                if (instruction != null && instruction.SequenceEqual(oldFov.OriginalInstruction))
                {
                    bool codeFreed = _memoryCaveGenerator.FreeUnusedCave(oldFov.CaveAddress);
                    bool dataFreed = _memoryCaveGenerator.FreeUnusedCave(oldFov.DataCaveAddress);
                    LogToFile($"Freed the earlier run's FOV cave: code {codeFreed}, data {dataFreed}");
                }
            }

            if (!_codeCave_fovmultiplier && _memoryCaveGenerator != null && state.Caves.TryGetValue("fov", out PatchState.CaveEntry fov)
                && fov.OriginalInstruction != null && fov.OriginalInstruction.Length == GameData.INJECT_FOV_MULTIPLIER_OVERWRITE_LENGTH
                && state.IsInModule(fov.InstructionAddress, GameData.INJECT_FOV_MULTIPLIER_OVERWRITE_LENGTH))
            {
                byte[] instruction = Current(fov.InstructionAddress, GameData.INJECT_FOV_MULTIPLIER_OVERWRITE_LENGTH);
                byte[] caveHead = Current(fov.CaveAddress, GameData.INJECT_FOV_MULTIPLIER_SHELLCODE.Length);
                if (instruction != null && caveHead != null)
                {
                    int pointerOffset = GameData.INJECT_FOV_MULTIPLIER_SHELLCODE_OFFSET;
                    bool caveIntact = caveHead.Take(pointerOffset).SequenceEqual(GameData.INJECT_FOV_MULTIPLIER_SHELLCODE.Take(pointerOffset))
                                      && BitConverter.ToInt32(caveHead, pointerOffset) == CaveMath.RipRelative(fov.CaveAddress + pointerOffset, fov.DataCaveAddress);
                    bool active = instruction.SequenceEqual(CaveMath.JumpWithNops(fov.InstructionAddress, fov.CaveAddress, GameData.INJECT_FOV_MULTIPLIER_OVERWRITE_LENGTH));
                    bool inactive = instruction.SequenceEqual(fov.OriginalInstruction);
                    if (caveIntact && (active || inactive))
                    {
                        _memoryCaveGenerator.AdoptCaves(_CODECAVE_FOV_MULTIPLIER, fov.InstructionAddress, GameData.INJECT_FOV_MULTIPLIER_OVERWRITE_LENGTH, fov.CaveAddress, fov.OriginalInstruction, active,
                                                        _DATACAVE_FOV_MULTIPLIER, fov.CaveAddress + pointerOffset, fov.DataCaveAddress);
                        _offset_fovmultiplier = fov.InstructionAddress;
                        _codeCave_fovmultiplier = true;
                        _adopted.Add("FOV");
                    }
                }
            }

            if (_adopted.Count > 0)
                LogToFile($"Took over from an earlier run: {string.Join(", ", _adopted)}");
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
            _patch_framelock_disable = null;
            _codeCave_fovmultiplier = false;
            _gameVersion = null;
            _gameVersionTested = true;
            _adopted.Clear();
            _missing.Clear();
            _dispatcherTimerTimescale.Stop();
            _timescaleMatches = new List<long>();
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
        /// <param name="includeGameplay">Also apply the gameplay changes (Runes loss, game speed).</param>
        /// <returns>True if any patch has been applied.</returns>
        private bool PatchGame(bool includeGameplay = true)
        {
            if (!CanPatchGame())
                return false;
            List<bool> results = new List<bool>();
            using (new GamePause(_gameProc.Id))
            {
                results.Add(PatchFramelock());
                results.Add(PatchFov());
                results.Add(PatchWidescreen());
                results.Add(PatchCamRotation());
                results.Add(PatchCamReset());
                if (includeGameplay)
                {
                    results.Add(PatchDeathPenalty());
                    results.Add(PatchGameSpeed());
                }
            }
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
                // restore the game's own value
                WriteBytes(_offset_framelock, _patch_framelock_disable ?? BitConverter.GetBytes(1f / 60f));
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
                            "Please specify the installation path yourself...", APP_NAME, MessageBoxButton.OK, MessageBoxImage.Exclamation);
            string gameExePath = OpenFile("Select eldenring.exe", "C:\\", new[] { "*.exe" }, new[] { "Elden Ring Executable" }, true);
            if (string.IsNullOrEmpty(gameExePath) || !File.Exists(gameExePath))
                return null;
            if (!IsGameExecutable(gameExePath))
            {
                MessageBox.Show("Invalid game file!", APP_NAME, MessageBoxButton.OK, MessageBoxImage.Exclamation);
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
            IntPtr hdc = WinAPI.GetDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero)
                return Size.Empty;
            try
            {
                return new Size(WinAPI.GetDeviceCaps(hdc, WinAPI.DeviceCap.HORZRES), WinAPI.GetDeviceCaps(hdc, WinAPI.DeviceCap.VERTRES));
            }
            finally
            {
                WinAPI.ReleaseDC(IntPtr.Zero, hdc);
            }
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
        /// <param name="value">The value read, default if the read failed.</param>
        /// <returns>True if all bytes of the value could be read.</returns>
        /// <remarks>GCHandle and Marshal are costy.</remarks>
        private static bool TryRead<T>(Int64 lpBaseAddress, out T value) where T : struct
        {
            value = default(T);
            byte[] lpBuffer = new byte[Marshal.SizeOf(typeof(T))];
            if (!WinAPI.ReadProcessMemory(_gameAccessHwndStatic, lpBaseAddress, lpBuffer, (ulong)lpBuffer.Length, out IntPtr read) || read.ToInt64() != lpBuffer.Length)
                return false;
            GCHandle gcHandle = GCHandle.Alloc(lpBuffer, GCHandleType.Pinned);
            try
            {
                value = (T)Marshal.PtrToStructure(gcHandle.AddrOfPinnedObject(), typeof(T));
            }
            finally
            {
                gcHandle.Free();
            }
            return true;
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
            bool written = WinAPI.WriteProcessMemory(_gameAccessHwndStatic, lpBaseAddress, bytes, (ulong)bytes.Length, out IntPtr lpNumberOfBytesWritten) && lpNumberOfBytesWritten.ToInt64() == bytes.Length;
            if (written)
                WinAPI.FlushInstructionCache(_gameAccessHwndStatic, lpBaseAddress, new UIntPtr((uint)bytes.Length));
            else
                LogToFile($"Couldn't write {bytes.Length} bytes at 0x{lpBaseAddress:X}");
            return written;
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
            string timedMsg = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {msg}";
            Debug.WriteLine(timedMsg);
            if (string.IsNullOrEmpty(_path_logs))
                return;
            // called from the UI and the background thread; never show a dialog from here
            lock (_logLock)
            {
                try
                {
                    // keep the log small: move a full log to logs.old.log and start over
                    FileInfo info = new FileInfo(_path_logs);
                    if (info.Exists && info.Length > LOG_MAX_BYTES)
                    {
                        string oldPath = Path.Combine(info.DirectoryName, "logs.old.log");
                        if (File.Exists(oldPath))
                            File.Delete(oldPath);
                        File.Move(_path_logs, oldPath);
                    }
                    using (StreamWriter writer = new StreamWriter(_path_logs, true))
                    {
                        writer.WriteLine(timedMsg);
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Writing to log file failed: {ex.Message}");
                }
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

        /// <summary>
        /// Runs a single patch with the game paused.
        /// </summary>
        private void PatchWithGamePaused(Func<bool> patch)
        {
            if (!CanPatchGame())
                return;
            using (new GamePause(_gameProc.Id))
                patch();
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
                        MessageBox.Show("Game is already running without EAC!", APP_NAME, MessageBoxButton.OK, MessageBoxImage.Information);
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
                PatchWithGamePaused(PatchFov);
        }

        private void BFovLower_Click(object sender, RoutedEventArgs e)
        {
            if (Int32.TryParse(tbFov.Text, out int fov) && fov > -91)
            {
                tbFov.Text = (fov - 5).ToString();
                if (cbFov.IsChecked == true)
                    PatchWithGamePaused(PatchFov);
            }
        }

        private void BFovHigher_Click(object sender, RoutedEventArgs e)
        {
            if (Int32.TryParse(tbFov.Text, out int fov) && fov < 91)
            {
                tbFov.Text = (fov + 5).ToString();
                if (cbFov.IsChecked == true)
                    PatchWithGamePaused(PatchFov);
            }
        }

        private void BGsLower_Click(object sender, RoutedEventArgs e)
        {
            if (Int32.TryParse(tbGameSpeed.Text, out int gameSpeed) && gameSpeed > 4)
            {
                tbGameSpeed.Text = (gameSpeed - 5).ToString();
                if (cbGameSpeed.IsChecked == true)
                    PatchWithGamePaused(PatchGameSpeed);
            }
        }

        private void BGsHigher_Click(object sender, RoutedEventArgs e)
        {
            if (Int32.TryParse(tbGameSpeed.Text, out int gameSpeed) && gameSpeed < 995)
            {
                tbGameSpeed.Text = (gameSpeed + 5).ToString();
                if (cbGameSpeed.IsChecked == true)
                    PatchWithGamePaused(PatchGameSpeed);
            }
        }

        private void BGs100_Click(object sender, RoutedEventArgs e)
        {
            tbGameSpeed.Text = "100";
            if (cbGameSpeed.IsChecked == true)
                PatchWithGamePaused(PatchGameSpeed);
        }

        #endregion
    }
}
