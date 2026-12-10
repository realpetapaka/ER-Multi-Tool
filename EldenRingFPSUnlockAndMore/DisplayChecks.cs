using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace EldenRingFPSUnlockAndMore
{
    /// <summary>
    /// Checks the display and NVIDIA driver settings needed for an unlocked frame rate.
    /// </summary>
    internal static class DisplayChecks
    {
        internal enum CheckStatus { Ok, Warn, Fix, Info }

        internal class CheckResult
        {
            internal CheckStatus Status;
            internal string Text;

            internal CheckResult(CheckStatus status, string text)
            {
                Status = status;
                Text = text;
            }
        }

        /// <summary>
        /// Runs all checks. Never throws.
        /// </summary>
        internal static List<CheckResult> RunAll(string gameExeName)
        {
            var results = new List<CheckResult>();
            try { results.Add(CheckRefreshRate()); }
            catch { results.Add(new CheckResult(CheckStatus.Info, "Refresh rate: couldn't be read.")); }
            try { results.AddRange(CheckNvidia(gameExeName)); }
            catch { results.Add(new CheckResult(CheckStatus.Info, "NVIDIA settings: couldn't be read.")); }
            return results;
        }

        #region Refresh rate

        /// <summary>
        /// Compares the primary display's current refresh rate with the highest one available at the current resolution.
        /// </summary>
        private static CheckResult CheckRefreshRate()
        {
            var current = NewDevMode();
            if (!EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref current))
                return new CheckResult(CheckStatus.Info, "Refresh rate: couldn't be read.");

            int max = 0;
            var mode = NewDevMode();
            for (int i = 0; EnumDisplaySettings(null, i, ref mode); i++)
            {
                if (mode.dmPelsWidth == current.dmPelsWidth && mode.dmPelsHeight == current.dmPelsHeight && mode.dmDisplayFrequency > max)
                    max = mode.dmDisplayFrequency;
            }

            int hz = current.dmDisplayFrequency;
            if (max <= 0 || hz >= max)
                return new CheckResult(CheckStatus.Ok, $"Refresh rate: {hz} Hz, the highest available.");
            return new CheckResult(CheckStatus.Fix, $"Refresh rate: {hz} Hz, but your monitor supports {max} Hz. Set it in Windows display settings.");
        }

        private const int ENUM_CURRENT_SETTINGS = -1;

        private static DEVMODE NewDevMode()
        {
            return new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmDeviceName;
            public short dmSpecVersion;
            public short dmDriverVersion;
            public short dmSize;
            public short dmDriverExtra;
            public int dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public int dmDisplayOrientation;
            public int dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel;
            public int dmPelsWidth;
            public int dmPelsHeight;
            public int dmDisplayFlags;
            public int dmDisplayFrequency;
            public int dmICMMethod;
            public int dmICMIntent;
            public int dmMediaType;
            public int dmDitherType;
            public int dmReserved1;
            public int dmReserved2;
            public int dmPanningWidth;
            public int dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);

        #endregion

        #region NVIDIA driver profile

        // Function and setting IDs from NVIDIA's public NVAPI headers (nvapi_interface.h, NvApiDriverSettings.h)
        private const uint ID_Initialize = 0x0150E828;
        private const uint ID_DRS_CreateSession = 0x0694D52E;
        private const uint ID_DRS_LoadSettings = 0x375DBD6B;
        private const uint ID_DRS_FindApplicationByName = 0xEEE566B2;
        private const uint ID_DRS_GetCurrentGlobalProfile = 0x617BFF9F;
        private const uint ID_DRS_GetSetting = 0x73BF8338;
        private const uint ID_DRS_DestroySession = 0xDAD9CFF8;

        private const uint VSYNCMODE_ID = 0x00A879CF;
        private const uint VSYNCMODE_PASSIVE = 0x60925292;
        private const uint VSYNCMODE_FORCEOFF = 0x08416747;
        private const uint VSYNCMODE_FORCEON = 0x47814940;
        private const uint VSYNCMODE_VIRTUAL = 0x18888888;

        private const uint REFRESH_RATE_OVERRIDE_ID = 0x0064B541;
        private const uint REFRESH_RATE_OVERRIDE_APPLICATION_CONTROLLED = 0x0;
        private const uint REFRESH_RATE_OVERRIDE_HIGHEST_AVAILABLE = 0x1;

        private const int NVAPI_OK = 0;
        private const int NVAPI_INCOMPATIBLE_STRUCT_VERSION = -9;

        // NVDRS_SETTING_V1 (pack 4): 12320 bytes, u32CurrentValue at offset 8220
        private const int SETTING_SIZE = 12320;
        private const int SETTING_CURRENT_VALUE_OFFSET = 8220;
        private const uint SETTING_VER1 = SETTING_SIZE | (1u << 16);
        // NVDRS_APPLICATION_V4: 20492 bytes, V3: 16396 bytes
        private const int APPLICATION_V4_SIZE = 20492;
        private const uint APPLICATION_VER_V4 = APPLICATION_V4_SIZE | (4u << 16);
        private const uint APPLICATION_VER_V3 = 16396 | (3u << 16);
        private const int UNICODE_STRING_BYTES = 2048 * 2;

        [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr NvApiQueryInterface(uint id);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int InitializeFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CreateSessionFn(out IntPtr session);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SessionFn(IntPtr session);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FindApplicationByNameFn(IntPtr session, IntPtr appName, out IntPtr profile, IntPtr application);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GetGlobalProfileFn(IntPtr session, out IntPtr profile);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GetSettingFn(IntPtr session, IntPtr profile, uint settingId, IntPtr setting);

        private static T GetFunction<T>(uint id) where T : class
        {
            IntPtr ptr = NvApiQueryInterface(id);
            return ptr == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer(ptr, typeof(T)) as T;
        }

        /// <summary>
        /// Reads Vertical sync and Preferred refresh rate from the game's NVIDIA profile (falling back to the global profile).
        /// </summary>
        private static IEnumerable<CheckResult> CheckNvidia(string gameExeName)
        {
            InitializeFn initialize;
            try
            {
                initialize = GetFunction<InitializeFn>(ID_Initialize);
            }
            catch (DllNotFoundException)
            {
                return new[] { NoNvidiaResult() };
            }
            if (initialize == null || initialize() != NVAPI_OK)
                return new[] { NoNvidiaResult() };

            var createSession = GetFunction<CreateSessionFn>(ID_DRS_CreateSession);
            var loadSettings = GetFunction<SessionFn>(ID_DRS_LoadSettings);
            var findApplication = GetFunction<FindApplicationByNameFn>(ID_DRS_FindApplicationByName);
            var getGlobalProfile = GetFunction<GetGlobalProfileFn>(ID_DRS_GetCurrentGlobalProfile);
            var getSetting = GetFunction<GetSettingFn>(ID_DRS_GetSetting);
            var destroySession = GetFunction<SessionFn>(ID_DRS_DestroySession);
            if (createSession == null || loadSettings == null || findApplication == null || getGlobalProfile == null || getSetting == null || destroySession == null)
                return new[] { new CheckResult(CheckStatus.Info, "NVIDIA settings: not supported by this driver.") };

            IntPtr session = IntPtr.Zero;
            IntPtr nameBuffer = AllocZeroed(UNICODE_STRING_BYTES);
            IntPtr appBuffer = AllocZeroed(APPLICATION_V4_SIZE);
            IntPtr settingBuffer = AllocZeroed(SETTING_SIZE);
            try
            {
                if (createSession(out session) != NVAPI_OK || loadSettings(session) != NVAPI_OK)
                    return new[] { new CheckResult(CheckStatus.Info, "NVIDIA settings: couldn't be read.") };

                // game profile
                string exe = gameExeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? gameExeName : gameExeName + ".exe";
                char[] chars = exe.ToCharArray();
                Marshal.Copy(chars, 0, nameBuffer, Math.Min(chars.Length, 2047));

                Marshal.WriteInt32(appBuffer, unchecked((int)APPLICATION_VER_V4));
                int status = findApplication(session, nameBuffer, out IntPtr gameProfile, appBuffer);
                if (status == NVAPI_INCOMPATIBLE_STRUCT_VERSION)
                {
                    ZeroMemory(appBuffer, APPLICATION_V4_SIZE);
                    Marshal.WriteInt32(appBuffer, unchecked((int)APPLICATION_VER_V3));
                    status = findApplication(session, nameBuffer, out gameProfile, appBuffer);
                }
                if (status != NVAPI_OK)
                    gameProfile = IntPtr.Zero;

                getGlobalProfile(session, out IntPtr globalProfile);

                uint? ReadSetting(uint settingId)
                {
                    foreach (IntPtr profile in new[] { gameProfile, globalProfile })
                    {
                        if (profile == IntPtr.Zero)
                            continue;
                        ZeroMemory(settingBuffer, SETTING_SIZE);
                        Marshal.WriteInt32(settingBuffer, unchecked((int)SETTING_VER1));
                        if (getSetting(session, profile, settingId, settingBuffer) == NVAPI_OK)
                            return unchecked((uint)Marshal.ReadInt32(settingBuffer, SETTING_CURRENT_VALUE_OFFSET));
                    }
                    return null;
                }

                uint vsync = ReadSetting(VSYNCMODE_ID) ?? VSYNCMODE_PASSIVE;
                uint refresh = ReadSetting(REFRESH_RATE_OVERRIDE_ID) ?? REFRESH_RATE_OVERRIDE_APPLICATION_CONTROLLED;
                return new[] { VsyncResult(vsync), RefreshResult(refresh) };
            }
            finally
            {
                if (session != IntPtr.Zero)
                    destroySession(session);
                Marshal.FreeHGlobal(nameBuffer);
                Marshal.FreeHGlobal(appBuffer);
                Marshal.FreeHGlobal(settingBuffer);
            }
        }

        private static CheckResult NoNvidiaResult()
        {
            return new CheckResult(CheckStatus.Info, "No NVIDIA driver found. On AMD, set 'Wait for Vertical Refresh' to Enhanced Sync, Fast Sync or Always Off in Radeon Settings.");
        }

        private static CheckResult VsyncResult(uint value)
        {
            switch (value)
            {
                case VSYNCMODE_FORCEOFF:
                    return new CheckResult(CheckStatus.Ok, "NVIDIA Vertical sync: Off.");
                case VSYNCMODE_VIRTUAL:
                    return new CheckResult(CheckStatus.Ok, "NVIDIA Vertical sync: Fast.");
                case VSYNCMODE_PASSIVE:
                    return new CheckResult(CheckStatus.Warn, "NVIDIA Vertical sync: Use the 3D application setting. Set it to Off in NVIDIA Control Panel, unless you use G-SYNC.");
                case VSYNCMODE_FORCEON:
                    return new CheckResult(CheckStatus.Fix, "NVIDIA Vertical sync: On. Set it to Off in NVIDIA Control Panel, unless you use G-SYNC.");
                default:
                    return new CheckResult(CheckStatus.Warn, "NVIDIA Vertical sync: not Off. Set it to Off in NVIDIA Control Panel, unless you use G-SYNC.");
            }
        }

        private static CheckResult RefreshResult(uint value)
        {
            if (value == REFRESH_RATE_OVERRIDE_HIGHEST_AVAILABLE)
                return new CheckResult(CheckStatus.Ok, "NVIDIA Preferred refresh rate: Highest available.");
            if (value == REFRESH_RATE_OVERRIDE_APPLICATION_CONTROLLED)
                return new CheckResult(CheckStatus.Fix, "NVIDIA Preferred refresh rate: Application-controlled. Set it to Highest available in NVIDIA Control Panel.");
            return new CheckResult(CheckStatus.Warn, "NVIDIA Preferred refresh rate: not Highest available. Set it to Highest available in NVIDIA Control Panel.");
        }

        private static IntPtr AllocZeroed(int size)
        {
            IntPtr ptr = Marshal.AllocHGlobal(size);
            ZeroMemory(ptr, size);
            return ptr;
        }

        private static void ZeroMemory(IntPtr ptr, int size)
        {
            Marshal.Copy(new byte[size], 0, ptr, size);
        }

        #endregion
    }
}
