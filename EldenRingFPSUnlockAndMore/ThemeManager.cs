using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace EldenRingFPSUnlockAndMore
{
    /// <summary>
    /// Switches between the Light (original) and Dark theme dictionaries.
    /// </summary>
    internal static class ThemeManager
    {
        internal const string ThemeSystem = "System";
        internal const string ThemeLight = "Light";
        internal const string ThemeDark = "Dark";

        /// <summary>
        /// Raised after a theme dictionary was applied.
        /// </summary>
        internal static event EventHandler ThemeChanged;

        /// <summary>
        /// True if the dark dictionary is currently active.
        /// </summary>
        internal static bool IsDark { get; private set; }

        private static ResourceDictionary _current;
        private static bool _hooked;

        internal static string Normalize(string theme)
        {
            return theme == ThemeLight || theme == ThemeDark ? theme : ThemeSystem;
        }

        internal static string DisplayName(string theme)
        {
            switch (Normalize(theme))
            {
                case ThemeDark: return "Dark";
                case ThemeLight: return "Light";
                default: return "Follow Windows";
            }
        }

        /// <summary>
        /// Reads Windows' app mode (Settings > Personalization > Colors).
        /// </summary>
        internal static bool WindowsPrefersDark()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object value = key?.GetValue("AppsUseLightTheme");
                    if (value is int i)
                        return i == 0;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Applies a theme choice (System, Light or Dark).
        /// </summary>
        internal static void Apply(string theme)
        {
            Application app = Application.Current;
            if (app == null)
                return;

            theme = Normalize(theme);
            bool dark = theme == ThemeDark || (theme == ThemeSystem && WindowsPrefersDark());

            var dict = new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/EldenRingFPSUnlockAndMore;component/Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Absolute)
            };

            var merged = app.Resources.MergedDictionaries;
            // Remove only the previous palette; Themes/Controls.xaml (the shared control styles) stays.
            foreach (ResourceDictionary old in merged.Where(d => d == _current || IsPaletteDictionary(d)).ToList())
                merged.Remove(old);
            // Added last so the palette is merged after Controls.xaml.
            merged.Add(dict);
            _current = dict;
            IsDark = dark;

            if (!_hooked)
            {
                SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
                _hooked = true;
            }

            ThemeChanged?.Invoke(null, EventArgs.Empty);
        }

        private static bool IsPaletteDictionary(ResourceDictionary d)
        {
            string source = d.Source?.OriginalString;
            return source != null
                && (source.EndsWith("Themes/Light.xaml", StringComparison.OrdinalIgnoreCase)
                    || source.EndsWith("Themes/Dark.xaml", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Stops listening for Windows theme changes.
        /// </summary>
        internal static void Detach()
        {
            if (_hooked)
            {
                SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
                _hooked = false;
            }
        }

        private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.General)
                return;
            if (Normalize(Properties.Settings.Default.Theme) != ThemeSystem)
                return;
            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                bool dark = WindowsPrefersDark();
                if (dark != IsDark)
                    Apply(ThemeSystem);
            }));
        }

        /// <summary>
        /// Maps the status colours used in code to the current theme's shades.
        /// </summary>
        internal static Brush MapStatus(Brush color)
        {
            string key = null;
            if (color is SolidColorBrush solid)
            {
                if (solid.Color == Colors.Orange) key = "Theme.Status.Orange";
                else if (solid.Color == Colors.Green) key = "Theme.Status.Green";
                else if (solid.Color == Colors.Red) key = "Theme.Status.Red";
                else if (solid.Color == Colors.White) key = "Theme.Status.White";
            }
            if (key != null && Application.Current?.TryFindResource(key) is Brush themed)
                return themed;
            return color;
        }
    }
}
