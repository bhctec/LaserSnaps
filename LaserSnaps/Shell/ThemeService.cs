using System;
using System.Windows;
using LaserSnaps.Services.Storage;

namespace LaserSnaps.Shell
{
    internal static class ThemeService
    {
        internal const string System = "system";
        internal const string Dark = "dark";
        internal const string Light = "light";

        private const string StoreKey = "THEME";

        private static string _preference;
        private static bool? _appliedDark;
        private static ResourceDictionary _palette;

        internal static event EventHandler Changed;

        internal static string Preference
        {
            get
            {
                if (_preference == null) _preference = ReadPreference();
                return _preference;
            }
        }

        internal static bool EffectiveDark
        {
            get
            {
                string preference = Preference;
                if (string.Equals(preference, Dark, StringComparison.OrdinalIgnoreCase)) return true;
                if (string.Equals(preference, Light, StringComparison.OrdinalIgnoreCase)) return false;
                return SystemTheme.AppsDark();
            }
        }

        internal static void Initialize()
        {
            Apply();
        }

        internal static bool Set(string value)
        {
            string normalized = Normalize(value);
            bool changed = !string.Equals(normalized, Preference, StringComparison.OrdinalIgnoreCase);
            _preference = normalized;
            bool saved = false;
            try { saved = GeneralStore.Set(StoreKey, normalized); } catch { }
            if (Apply() || changed) Raise();
            return saved;
        }

        internal static void RefreshIfSystem()
        {
            if (!string.Equals(Preference, System, StringComparison.OrdinalIgnoreCase)) return;
            if (Apply()) Raise();
        }

        private static bool Apply()
        {
            try
            {
                Application app = Application.Current;
                if (app == null) return false;
                bool dark = EffectiveDark;
                if (_appliedDark.HasValue && _appliedDark.Value == dark) return false;

                var palette = new ResourceDictionary();
                palette.Source = new Uri(
                    "/LaserSnaps;component/Themes/Palette" + (dark ? "Dark" : "Light") + ".xaml",
                    UriKind.Relative);

                var merged = app.Resources.MergedDictionaries;
                if (_palette != null)
                {
                    int index = merged.IndexOf(_palette);
                    if (index >= 0) merged[index] = palette;
                    else merged.Add(palette);
                }
                else merged.Add(palette);
                _palette = palette;
                _appliedDark = dark;
                return true;
            }
            catch { return false; }
        }

        private static void Raise()
        {
            try
            {
                EventHandler handler = Changed;
                if (handler != null) handler(null, EventArgs.Empty);
            }
            catch { }
        }

        private static string ReadPreference()
        {
            try { return Normalize(GeneralStore.Get(StoreKey, System)); }
            catch { return System; }
        }

        private static string Normalize(string value)
        {
            if (string.Equals(value, Dark, StringComparison.OrdinalIgnoreCase)) return Dark;
            if (string.Equals(value, Light, StringComparison.OrdinalIgnoreCase)) return Light;
            return System;
        }
    }
}
