using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace EldenRingFPSUnlockAndMore
{
    /// <summary>
    /// Reads a module of another process once and searches it for byte patterns.
    /// </summary>
    internal sealed class PatternScan : IDisposable
    {
        private const int PAGE_SIZE = 0x1000;

        private readonly long _start;
        private byte[] _data;

        /// <summary>
        /// True if enough of the module could be read for a meaningful scan.
        /// </summary>
        internal bool IsValid { get; }

        /// <summary>
        /// Start address of the scanned module.
        /// </summary>
        internal long ModuleBase => _start;

        /// <summary>
        /// Size of the scanned module in bytes.
        /// </summary>
        internal long ModuleSize { get; }

        /// <summary>
        /// Reads all memory of the module. Unreadable pages (guard or no-access pages) are left as zeros.
        /// </summary>
        /// <param name="hProcess">Handle to the process, needs read access.</param>
        /// <param name="pModule">Module which will be searched.</param>
        internal PatternScan(IntPtr hProcess, ProcessModule pModule)
        {
            _start = pModule.BaseAddress.ToInt64();
            int size = pModule.ModuleMemorySize;
            ModuleSize = size;
            _data = new byte[size];
            if (size <= 0)
            {
                MainWindow.LogToFile("PatternScan: module has no size!");
                return;
            }

            // fast path: the whole module in one read
            if (WinAPI.ReadProcessMemory(hProcess, _start, _data, (ulong)size, out IntPtr read) && read.ToInt64() == size)
            {
                IsValid = true;
                return;
            }

            // a single unreadable page makes the read above fail, read page by page and skip those
            Array.Clear(_data, 0, size);
            byte[] page = new byte[PAGE_SIZE];
            long readTotal = 0;
            int unreadable = 0;
            for (int offset = 0; offset < size; offset += PAGE_SIZE)
            {
                int length = Math.Min(PAGE_SIZE, size - offset);
                if (WinAPI.ReadProcessMemory(hProcess, _start + offset, page, (ulong)length, out IntPtr pageRead) && pageRead.ToInt64() == length)
                {
                    Buffer.BlockCopy(page, 0, _data, offset, length);
                    readTotal += length;
                }
                else
                    unreadable++;
            }
            MainWindow.LogToFile($"PatternScan: read {readTotal:N0} of {size:N0} bytes, {unreadable} unreadable pages.");
            IsValid = readTotal >= size / 2;
        }

        public void Dispose()
        {
            _data = null;
        }

        /// <summary>
        /// Returns the address of the first match of the pattern, '??' acts as wildcard.
        /// </summary>
        /// <returns>-1 if pattern is not found.</returns>
        internal long FindPattern(string szPattern)
        {
            if (_data == null)
                throw new ObjectDisposedException(nameof(PatternScan));
            long index = PatternMatcher.IndexOf(_data, szPattern);
            return index < 0 ? -1 : _start + index;
        }

        /// <summary>
        /// Like <see cref="FindPattern"/>, but only if the pattern matches exactly once in the module. On a game version
        /// the pattern wasn't made for, a loose pattern can also match unrelated code, and patching that crashes the game.
        /// </summary>
        /// <param name="szPattern">The pattern.</param>
        /// <param name="name">Feature name for the log.</param>
        /// <returns>-1 if the pattern is not found or matches more than once.</returns>
        internal long FindUniquePattern(string szPattern, string name)
        {
            if (_data == null)
                throw new ObjectDisposedException(nameof(PatternScan));
            List<long> matches = PatternMatcher.FindAll(_data, szPattern, 8);
            if (matches.Count == 0)
                return -1;
            if (matches.Count > 1)
            {
                MainWindow.LogToFile($"{name}: pattern matches {(matches.Count < 8 ? matches.Count.ToString() : "8 or more")} times, not used (the game version may have changed this code).");
                foreach (long match in matches)
                    LogContext(name, match);
                return -1;
            }
            MainWindow.LogToFile($"{name}: found at eldenring.exe+0x{matches[0]:X}");
            LogContext(name, matches[0]);
            return _start + matches[0];
        }

        /// <summary>
        /// Returns the addresses of all matches (at most <paramref name="limit"/>) and logs the code around each.
        /// </summary>
        internal List<long> FindAllPatterns(string szPattern, string name, int limit = 8)
        {
            if (_data == null)
                throw new ObjectDisposedException(nameof(PatternScan));
            List<long> matches = PatternMatcher.FindAll(_data, szPattern, limit);
            List<long> addresses = new List<long>(matches.Count);
            foreach (long match in matches)
            {
                LogContext(name, match);
                addresses.Add(_start + match);
            }
            return addresses;
        }

        /// <summary>
        /// Logs the code around a match, so new patterns can be made from a log (see TESTING.md).
        /// </summary>
        private void LogContext(string name, long index)
        {
            MainWindow.LogToFile($"  {name} at eldenring.exe+0x{index:X}: {PatternMatcher.Context(_data, index, 48, 64)}");
        }
    }
}
