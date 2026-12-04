using Microsoft.Win32;

namespace LaserSnaps.Shell
{
    internal static class SystemTheme
    {
        private const string PersonalizeKey =
            @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        internal static bool AppsDark()
        {
            bool light;
            if (!TryRead("AppsUseLightTheme", out light)) return false;
            return !light;
        }

        private static bool TryRead(string name, out bool light)
        {
            light = true;
            try
            {
                object value = Registry.GetValue(PersonalizeKey, name, null);
                if (!(value is int)) return false;
                light = (int)value != 0;
                return true;
            }
            catch { return false; }
        }
    }
}
