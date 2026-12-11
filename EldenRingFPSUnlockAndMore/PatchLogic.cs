using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace EldenRingFPSUnlockAndMore
{
    // Pure logic without Windows or WPF dependencies, so it can be unit tested (see tests/er-multi-tool.Tests).

    /// <summary>
    /// Byte pattern parsing and matching. A pattern is a string like "48 8B ?? 05", '??' is a wildcard.
    /// </summary>
    internal static class PatternMatcher
    {
        /// <summary>
        /// Parses a pattern string into bytes and a mask ('x' = must match, '?' = wildcard).
        /// </summary>
        internal static void Parse(string pattern, out byte[] bytes, out string mask)
        {
            if (string.IsNullOrWhiteSpace(pattern))
                throw new ArgumentException("Pattern is empty!", nameof(pattern));
            string[] parts = pattern.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            bytes = new byte[parts.Length];
            StringBuilder sb = new StringBuilder(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] == "??")
                {
                    bytes[i] = 0;
                    sb.Append('?');
                }
                else
                {
                    bytes[i] = Convert.ToByte(parts[i], 16);
                    sb.Append('x');
                }
            }
            mask = sb.ToString();
        }

        /// <summary>
        /// Returns the index of the first match of the pattern in data, -1 if not found. Can match at index 0 and at the last position.
        /// </summary>
        internal static long IndexOf(byte[] data, string pattern)
        {
            Parse(pattern, out byte[] bytes, out string mask);
            return IndexOf(data, bytes, mask);
        }

        internal static long IndexOf(byte[] data, byte[] bytes, string mask)
        {
            if (data == null || bytes == null || bytes.Length == 0 || mask == null || mask.Length != bytes.Length)
                throw new ArgumentException("Invalid pattern!");
            long last = (long)data.Length - bytes.Length;
            for (long ix = 0; ix <= last; ix++)
            {
                bool found = true;
                for (int iy = bytes.Length - 1; iy >= 0; iy--)
                {
                    if (mask[iy] != 'x' || bytes[iy] == data[ix + iy])
                        continue;
                    found = false;
                    break;
                }
                if (found)
                    return ix;
            }
            return -1;
        }

        /// <summary>
        /// Counts the matches of the pattern in data, stopping once <paramref name="limit"/> matches are found.
        /// Overlapping matches count separately.
        /// </summary>
        internal static int Count(byte[] data, string pattern, int limit = 2)
        {
            return FindAll(data, pattern, limit).Count;
        }

        /// <summary>
        /// Returns the indices of the matches of the pattern in data, at most <paramref name="limit"/>.
        /// Overlapping matches count separately.
        /// </summary>
        internal static List<long> FindAll(byte[] data, string pattern, int limit)
        {
            Parse(pattern, out byte[] bytes, out string mask);
            List<long> matches = new List<long>();
            long last = (long)data.Length - bytes.Length;
            for (long ix = 0; ix <= last && matches.Count < limit; ix++)
            {
                bool found = true;
                for (int iy = bytes.Length - 1; iy >= 0; iy--)
                {
                    if (mask[iy] != 'x' || bytes[iy] == data[ix + iy])
                        continue;
                    found = false;
                    break;
                }
                if (found)
                    matches.Add(ix);
            }
            return matches;
        }

        /// <summary>
        /// Hex dump of data around <paramref name="index"/>: <paramref name="before"/> bytes before it, a '|' and
        /// <paramref name="after"/> bytes from it, clipped to the data.
        /// </summary>
        internal static string Context(byte[] data, long index, int before, int after)
        {
            StringBuilder sb = new StringBuilder();
            long start = Math.Max(0, index - before);
            long end = Math.Min(data.Length, index + after);
            for (long i = start; i < end; i++)
            {
                if (i == index)
                    sb.Append("| ");
                sb.Append(data[i].ToString("X2", CultureInfo.InvariantCulture)).Append(' ');
            }
            return sb.ToString().TrimEnd();
        }
    }

    /// <summary>
    /// Maths for the 5 byte relative JMP (E9 rel32) used by code caves.
    /// </summary>
    internal static class CaveMath
    {
        internal const int JMP_LENGTH = 5;

        /// <summary>
        /// The rel32 of a JMP placed at <paramref name="jmpAddress"/> that lands on <paramref name="target"/>.
        /// </summary>
        internal static int RelativeJump(long jmpAddress, long target)
        {
            long rel = target - (jmpAddress + JMP_LENGTH);
            if (rel < int.MinValue || rel > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(target), "Jump target is out of rel32 range!");
            return (int)rel;
        }

        /// <summary>
        /// Builds "E9 rel32" followed by NOPs up to <paramref name="totalLength"/> bytes.
        /// </summary>
        internal static byte[] JumpWithNops(long jmpAddress, long target, int totalLength)
        {
            if (totalLength < JMP_LENGTH)
                throw new ArgumentOutOfRangeException(nameof(totalLength));
            byte[] result = new byte[totalLength];
            result[0] = 0xE9;
            Buffer.BlockCopy(BitConverter.GetBytes(RelativeJump(jmpAddress, target)), 0, result, 1, 4);
            for (int i = JMP_LENGTH; i < totalLength; i++)
                result[i] = 0x90;
            return result;
        }

        /// <summary>
        /// The address a RIP relative operand at <paramref name="operandAddress"/> points to, when the operand is the
        /// last part of its instruction.
        /// </summary>
        internal static long RipTarget(long operandAddress, int rel32)
        {
            return operandAddress + 4 + rel32;
        }

        /// <summary>
        /// The rel32 of a RIP relative operand that sits at <paramref name="operandAddress"/> and is the last part of its instruction.
        /// </summary>
        internal static int RipRelative(long operandAddress, long target)
        {
            long rel = target - (operandAddress + 4);
            if (rel < int.MinValue || rel > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(target), "Target is out of rel32 range!");
            return (int)rel;
        }
    }

    /// <summary>
    /// Sanity checks on values found by pattern scans, so a loose match never gets overwritten.
    /// </summary>
    internal static class PatchChecks
    {
        /// <summary>
        /// True if the float is the game's default 1/60 s frame time (allowing for the rounding seen in different builds).
        /// </summary>
        internal static bool IsDefaultFrameTick(float value)
        {
            return !float.IsNaN(value) && value > 0.0160f && value < 0.0175f;
        }

        /// <summary>
        /// True if the float is a frame time this tool could have written (30 to 360 fps).
        /// </summary>
        internal static bool IsPatchedFrameTick(float value)
        {
            return !float.IsNaN(value) && value >= (1f / 361f) && value <= (1f / 29f);
        }

        /// <summary>
        /// True if the float looks like the game's speed scale: 1.0 by default, or a speed this tool could have
        /// written (0.0001 to 9.99). Anything else means the pointer chain led somewhere else.
        /// </summary>
        internal static bool IsPlausibleTimescale(float value)
        {
            return !float.IsNaN(value) && value >= 0.0001f && value <= 10f;
        }

        /// <summary>
        /// True if the ModRM byte of "C7 /0" encodes [reg+disp8], i.e. the imm32 starts 3 bytes after the opcode.
        /// </summary>
        internal static bool IsMovImmDisp8(byte modrm)
        {
            return (modrm & 0xC0) == 0x40 && (modrm & 0x38) == 0x00 && (modrm & 0x07) != 0x04;
        }
    }

    /// <summary>
    /// Decides whether the tool may open and patch a running game.
    /// </summary>
    internal static class AttachPolicy
    {
        /// <summary>
        /// True if attaching must be refused because the game may be protected by Easy Anti-Cheat.
        /// </summary>
        /// <param name="eacServiceRunning">An EasyAntiCheat service is running.</param>
        /// <param name="seamlessLoaded">The game was started through Seamless Co-op (ersc.dll loaded), which runs without EAC.</param>
        /// <param name="startedByTool">This tool started this game process itself, offline and without EAC.</param>
        internal static bool EacBlocksAttach(bool eacServiceRunning, bool seamlessLoaded, bool startedByTool)
        {
            if (seamlessLoaded || startedByTool)
                return false;
            return eacServiceRunning;
        }

        /// <summary>
        /// True if Seamless Co-op was requested but the game runs offline without it.
        /// </summary>
        /// <param name="offlineGame">steam_appid.txt exists, or an earlier run of this tool attached to this game process.</param>
        internal static bool IsWrongMode(bool seamlessRequested, bool seamlessLoaded, bool eacServiceRunning, bool offlineGame)
        {
            return seamlessRequested && !seamlessLoaded && !eacServiceRunning && offlineGame;
        }

        /// <summary>
        /// True if the user should be asked to restart the running game before attaching to it.
        /// </summary>
        /// <param name="offlineGame">steam_appid.txt exists, or an earlier run of this tool attached to this game process.
        /// The file alone isn't enough: the tool deletes it when it closes, also while the game keeps running.</param>
        internal static bool NeedsRestart(bool seamlessRequested, bool seamlessLoaded, bool eacServiceRunning, bool offlineGame)
        {
            return eacServiceRunning || (!seamlessLoaded && !offlineGame) || IsWrongMode(seamlessRequested, seamlessLoaded, eacServiceRunning, offlineGame);
        }

        /// <summary>
        /// True if a game process is the one this tool started itself. Matches the process id when it is known,
        /// otherwise only a process that started within a minute of the launch. A game started later (for example
        /// through Steam with EAC, after the tool's own game was closed) never counts.
        /// </summary>
        /// <param name="processId">The running game's process id.</param>
        /// <param name="processStart">The running game's start time.</param>
        /// <param name="launchedPid">The process id of the game this tool started, -1 if unknown.</param>
        /// <param name="launchedAt">When this tool started the game, DateTime.MinValue if it never did.</param>
        internal static bool IsLaunchedProcess(int processId, DateTime processStart, int launchedPid, DateTime launchedAt)
        {
            if (launchedAt == DateTime.MinValue || processStart < launchedAt.AddSeconds(-2))
                return false;
            if (launchedPid > 0)
                return processId == launchedPid;
            return processStart <= launchedAt.AddSeconds(60);
        }
    }

    /// <summary>
    /// What the tool patched in a game process, saved to disk so a restarted tool can pick up where it left off
    /// (patched code no longer matches the scan patterns).
    /// </summary>
    internal sealed class PatchState
    {
        internal int ProcessId;
        internal long ProcessStartTicks;
        internal long ModuleBase;
        internal long ModuleSize;

        /// <summary>
        /// Per patch: address and the game's original bytes.
        /// </summary>
        internal readonly Dictionary<string, KeyValuePair<long, byte[]>> Patches = new Dictionary<string, KeyValuePair<long, byte[]>>();

        /// <summary>
        /// Per code cave: instruction address, cave address, data cave address and the original instruction bytes.
        /// </summary>
        internal readonly Dictionary<string, CaveEntry> Caves = new Dictionary<string, CaveEntry>();

        internal sealed class CaveEntry
        {
            internal long InstructionAddress;
            internal long CaveAddress;
            internal long DataCaveAddress;
            internal byte[] OriginalInstruction;
        }

        internal bool Matches(int processId, long processStartTicks, long moduleBase)
        {
            return ProcessId == processId && ProcessStartTicks == processStartTicks && ModuleBase == moduleBase;
        }

        internal bool IsInModule(long address, int length)
        {
            return address >= ModuleBase && address + length <= ModuleBase + ModuleSize;
        }

        internal string Serialize()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("v1");
            sb.AppendLine($"process={ProcessId};{ProcessStartTicks};{ModuleBase:X};{ModuleSize:X}");
            foreach (KeyValuePair<string, KeyValuePair<long, byte[]>> p in Patches)
                sb.AppendLine($"patch={p.Key};{p.Value.Key:X};{ToHex(p.Value.Value)}");
            foreach (KeyValuePair<string, CaveEntry> c in Caves)
                sb.AppendLine($"cave={c.Key};{c.Value.InstructionAddress:X};{c.Value.CaveAddress:X};{c.Value.DataCaveAddress:X};{ToHex(c.Value.OriginalInstruction)}");
            return sb.ToString();
        }

        /// <summary>
        /// Parses a saved state, null if it is missing or malformed.
        /// </summary>
        internal static PatchState Parse(string text)
        {
            if (string.IsNullOrEmpty(text))
                return null;
            try
            {
                string[] lines = text.Replace("\r", "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length < 2 || lines[0] != "v1")
                    return null;
                PatchState state = new PatchState();
                bool hasProcess = false;
                for (int i = 1; i < lines.Length; i++)
                {
                    int eq = lines[i].IndexOf('=');
                    if (eq < 0)
                        return null;
                    string key = lines[i].Substring(0, eq);
                    string[] f = lines[i].Substring(eq + 1).Split(';');
                    switch (key)
                    {
                        case "process":
                            if (f.Length != 4) return null;
                            state.ProcessId = int.Parse(f[0], CultureInfo.InvariantCulture);
                            state.ProcessStartTicks = long.Parse(f[1], CultureInfo.InvariantCulture);
                            state.ModuleBase = long.Parse(f[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                            state.ModuleSize = long.Parse(f[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                            hasProcess = true;
                            break;
                        case "patch":
                            if (f.Length != 3) return null;
                            state.Patches[f[0]] = new KeyValuePair<long, byte[]>(long.Parse(f[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture), FromHex(f[2]));
                            break;
                        case "cave":
                            if (f.Length != 5) return null;
                            state.Caves[f[0]] = new CaveEntry
                            {
                                InstructionAddress = long.Parse(f[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                                CaveAddress = long.Parse(f[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                                DataCaveAddress = long.Parse(f[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                                OriginalInstruction = FromHex(f[4])
                            };
                            break;
                        default:
                            return null;
                    }
                }
                return hasProcess ? state : null;
            }
            catch (FormatException) { return null; }
            catch (OverflowException) { return null; }
        }

        internal static string ToHex(byte[] bytes)
        {
            if (bytes == null)
                return string.Empty;
            StringBuilder sb = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes)
                sb.Append(b.ToString("X2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        internal static byte[] FromHex(string hex)
        {
            if (hex == null || hex.Length % 2 != 0)
                throw new FormatException("Invalid hex string!");
            byte[] bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return bytes;
        }
    }
}
