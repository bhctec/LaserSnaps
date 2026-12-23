using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Microsoft.Win32;

namespace LaserSnaps.Shell
{
    internal sealed class WindowChromeController
    {
        private const int DwmwaUseImmersiveDarkMode = 20;
        private const int DwmwaUseImmersiveDarkModeOld = 19;
        private const int SmCaption = 4;
        private const int SmSizeFrame = 33;
        private const int SmPaddedBorder = 92;

        private readonly Window _window;
        private readonly Border _frameBorder;
        private readonly Border _titleBar;
        private readonly Button _minimizeButton;
        private readonly Button _closeButton;
        private readonly Image _titleBarIcon;
        private readonly TextBlock _titleBarText;

        internal WindowChromeController(
            Window window,
            Border frameBorder,
            Border titleBar,
            Button minimizeButton,
            Button closeButton,
            Image titleBarIcon,
            TextBlock titleBarText)
        {
            _window = window;
            _frameBorder = frameBorder;
            _titleBar = titleBar;
            _minimizeButton = minimizeButton;
            _closeButton = closeButton;
            _titleBarIcon = titleBarIcon;
            _titleBarText = titleBarText;
        }

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmGetColorizationColor(out uint colorizationColor, out bool opaqueBlend);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetricsForDpi(int index, uint dpi);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        internal void Initialize()
        {
            ApplySystemTitleBarTheme();
            ApplyNativeTitleBarMetrics();
            ApplyWindowIcon();
        }

        internal void HandleSettingChange(IntPtr lParam)
        {
            try
            {
                string parameter = null;
                if (lParam != IntPtr.Zero) parameter = Marshal.PtrToStringUni(lParam);
                if (string.Equals(parameter, "ImmersiveColorSet", StringComparison.OrdinalIgnoreCase))
                    ApplySystemTitleBarTheme();
            }
            catch { }
        }

        internal void ApplySystemTitleBarTheme()
        {
            ApplyImmersiveDarkMode(_window);
            ApplyTitleBarColors();
        }

        internal static void ApplyImmersiveDarkMode(Window window)
        {
            try
            {
                if (window == null) return;
                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;
                int dark = IsSystemDarkTheme() ? 1 : 0;
                int size = 4;
                int hr = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, size);
                if (hr != 0)
                    DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeOld, ref dark, size);
            }
            catch { }
        }

        internal void ApplyNativeTitleBarMetrics()
        {
            try
            {
                double dpi = 96.0;
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                    if (hwnd != IntPtr.Zero)
                    {
                        uint value = GetDpiForWindow(hwnd);
                        if (value > 0) dpi = value;
                    }
                }
                catch { }

                int pixels;
                try
                {
                    uint value = (uint)Math.Round(dpi);
                    pixels = GetSystemMetricsForDpi(SmCaption, value)
                           + GetSystemMetricsForDpi(SmSizeFrame, value)
                           + GetSystemMetricsForDpi(SmPaddedBorder, value);
                }
                catch
                {
                    pixels = GetSystemMetrics(SmCaption)
                           + GetSystemMetrics(SmSizeFrame)
                           + GetSystemMetrics(SmPaddedBorder);
                }
                if (pixels < 20) pixels = 31;

                double height = pixels * 96.0 / dpi;
                if (height < 20) height = 31;

                double frame = 1.0;
                if (_frameBorder != null) frame = _frameBorder.BorderThickness.Top;
                double barHeight = Math.Max(20.0, height - frame);

                if (_titleBar != null) _titleBar.Height = barHeight;
                if (_minimizeButton != null) _minimizeButton.Height = barHeight;
                if (_closeButton != null) _closeButton.Height = barHeight;

                var chrome = WindowChrome.GetWindowChrome(_window);
                if (chrome != null) chrome.CaptionHeight = height;
            }
            catch { }
        }

        private void ApplyTitleBarColors()
        {
            try
            {
                bool dark = IsSystemDarkTheme();
                bool accentTitles = IsAccentColorOnTitleBars();
                Color background;
                Color foreground;

                if (SystemParameters.HighContrast)
                {
                    background = SystemColors.WindowColor;
                    foreground = SystemColors.WindowTextColor;
                }
                else if (accentTitles)
                {
                    background = GetSystemAccentColor();
                    foreground = RelativeLuminance(background) > 0.5 ? Colors.Black : Colors.White;
                }
                else
                {
                    background = dark ? Colors.Black : Colors.White;
                    foreground = dark ? Colors.White : Colors.Black;
                }

                SetBrushColor("TitleBarBg", background);
                SetBrushColor("TitleBarFg", foreground);
                SetBrushColor("TitleBarHoverBg", Blend(background, foreground, dark ? 0.14 : 0.10));
                SetBrushColor("TitleBarPressedBg", Blend(background, foreground, dark ? 0.24 : 0.18));

                var fg = new SolidColorBrush(foreground);
                fg.Freeze();
                if (_titleBarText != null) _titleBarText.Foreground = fg;
                if (_minimizeButton != null) _minimizeButton.Foreground = fg;
                if (_closeButton != null) _closeButton.Foreground = fg;

                var bg = new SolidColorBrush(background);
                bg.Freeze();
                if (_titleBar != null) _titleBar.Background = bg;
            }
            catch { }
        }

        private void SetBrushColor(string key, Color color)
        {
            try
            {
                var brush = _window.TryFindResource(key) as SolidColorBrush;
                if (brush == null) return;
                if (brush.IsFrozen)
                {
                    brush = brush.Clone();
                    _window.Resources[key] = brush;
                }
                brush.Color = color;
            }
            catch { }
        }

        private void ApplyWindowIcon()
        {
            try
            {
                using (var icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetEntryAssembly().Location))
                {
                    if (icon == null) return;
                    BitmapSource source = Imaging.CreateBitmapSourceFromHIcon(
                        icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    source.Freeze();
                    _window.Icon = source;
                    if (_titleBarIcon != null) _titleBarIcon.Source = source;
                }
            }
            catch { }
        }

        private static bool IsSystemDarkTheme()
        {
            return ThemeService.EffectiveDark;
        }

        private static bool IsAccentColorOnTitleBars()
        {
            try
            {
                object value = Registry.GetValue(
                    @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "ColorPrevalence", 0);
                if (value is int i) return i != 0;
            }
            catch { }
            return false;
        }

        private static Color GetSystemAccentColor()
        {
            try
            {
                uint argb;
                bool opaque;
                if (DwmGetColorizationColor(out argb, out opaque) == 0)
                {
                    byte r = (byte)(argb >> 16);
                    byte g = (byte)(argb >> 8);
                    byte b = (byte)argb;
                    return Color.FromRgb(r, g, b);
                }
            }
            catch { }
            return Color.FromRgb(0x00, 0xFF, 0x00);
        }

        private static double RelativeLuminance(Color color)
        {
            return (0.299 * color.R + 0.587 * color.G + 0.114 * color.B) / 255.0;
        }

        private static Color Blend(Color from, Color to, double amount)
        {
            if (amount < 0) amount = 0;
            if (amount > 1) amount = 1;
            byte r = (byte)Math.Round(from.R + (to.R - from.R) * amount);
            byte g = (byte)Math.Round(from.G + (to.G - from.G) * amount);
            byte b = (byte)Math.Round(from.B + (to.B - from.B) * amount);
            return Color.FromRgb(r, g, b);
        }
    }
}

