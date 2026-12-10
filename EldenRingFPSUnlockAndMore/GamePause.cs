using System;

namespace EldenRingFPSUnlockAndMore
{
    /// <summary>
    /// Suspends all threads of the game while code is patched, so no thread runs a half-written instruction.
    /// Threads always stop on an instruction boundary, and every patch keeps the game's instruction boundaries intact.
    /// Uses its own process handle, so the game always gets resumed even if the main handle is closed meanwhile.
    /// </summary>
    internal sealed class GamePause : IDisposable
    {
        private const uint PROCESS_SUSPEND_RESUME = 0x0800;

        private IntPtr _hProcess;
        private bool _suspended;

        internal GamePause(int processId)
        {
            try
            {
                _hProcess = WinAPI.OpenProcess(PROCESS_SUSPEND_RESUME, false, (uint)processId);
                if (_hProcess == IntPtr.Zero)
                {
                    MainWindow.LogToFile("Couldn't open the game to pause it, patching without a pause.");
                    return;
                }
                _suspended = WinAPI.NtSuspendProcess(_hProcess) >= 0; // NTSTATUS success
                if (!_suspended)
                    MainWindow.LogToFile("Couldn't pause the game, patching without a pause.");
            }
            catch (Exception ex)
            {
                MainWindow.LogToFile($"Couldn't pause the game: {ex.Message}");
            }
        }

        public void Dispose()
        {
            try
            {
                if (_suspended)
                    WinAPI.NtResumeProcess(_hProcess);
            }
            catch (Exception ex)
            {
                MainWindow.LogToFile($"Couldn't resume the game: {ex.Message}");
            }
            finally
            {
                _suspended = false;
                if (_hProcess != IntPtr.Zero)
                {
                    WinAPI.CloseHandle(_hProcess);
                    _hProcess = IntPtr.Zero;
                }
            }
        }
    }
}
