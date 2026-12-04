using System;
using System.Windows;

namespace LaserSnaps.Shell
{
    public sealed class DesignTimePalette : ResourceDictionary
    {
        public DesignTimePalette()
        {
            Source = new Uri(
                "/LaserSnaps;component/Themes/Palette" + (SystemTheme.AppsDark() ? "Dark" : "Light") + ".xaml",
                UriKind.Relative);
        }
    }
}
