using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LaserSnaps.Services.Input;

namespace LaserSnaps.Shell
{
    internal sealed class DpiOsdController : IDisposable
    {
        private const int GwlExStyle = -20;
        private const int WsExTransparent = 0x00000020;
        private const int WsExNoActivate = 0x08000000;
        private const int WsExToolWindow = 0x00000080;

        private readonly Dispatcher _dispatcher;
        private readonly Func<bool> _isClosed;
        private readonly Func<int> _durationMilliseconds;
        private readonly Func<string> _position;

        private Window _window;
        private TextBlock _dpiText;
        private TextBlock _profileText;
        private DispatcherTimer _timer;
        private int _generation;

        internal DpiOsdController(Dispatcher dispatcher, Func<bool> isClosed, Func<int> durationMilliseconds,
            Func<string> position)
        {
            _dispatcher = dispatcher;
            _isClosed = isClosed;
            _durationMilliseconds = durationMilliseconds;
            _position = position;
        }

        internal void Prepare()
        {
            try
            {
                EnsureWindow();
                if (_window == null) return;
                var helper = new WindowInteropHelper(_window);
                helper.EnsureHandle();
            }
            catch { }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        internal void Show(int dpi, string profile)
        {
            if (dpi < MouseSettingsService.MinDpi || dpi > MouseSettingsService.MaxDpi) return;
            string note = (profile ?? string.Empty).Trim();
            if (note.Length > 32) note = note.Substring(0, 32);
            ShowCore(dpi + " DPI", note, 34);
        }

        internal void ShowText(string primary, string secondary, double fontSize)
        {
            string title = (primary ?? string.Empty).Trim();
            if (title.Length > 20) title = title.Substring(0, 20);
            string note = (secondary ?? string.Empty).Trim();
            if (note.Length > 32) note = note.Substring(0, 32);
            ShowCore(title, note, fontSize);
        }

        private void ShowCore(string primary, string secondary, double fontSize)
        {
            try
            {
                if (_isClosed != null && _isClosed()) return;
                if (!_dispatcher.CheckAccess())
                {
                    string copyPrimary = primary;
                    string copySecondary = secondary;
                    double copySize = fontSize;
                    try { _dispatcher.BeginInvoke(new Action(() => ShowCore(copyPrimary, copySecondary, copySize))); } catch { }
                    return;
                }

                EnsureWindow();
                if (_window == null || _dpiText == null || _profileText == null || _timer == null) return;

                _dpiText.Text = primary;
                _dpiText.FontSize = fontSize <= 0 ? 34 : fontSize;
                _profileText.Text = secondary;
                _profileText.Visibility = string.IsNullOrEmpty(secondary) ? Visibility.Collapsed : Visibility.Visible;
                try { _window.UpdateLayout(); } catch { }

                PositionWindow();
                try
                {
                    if (_window.Visibility != Visibility.Visible) _window.Show();
                }
                catch { return; }

                PositionWindow();

                int generation = ++_generation;
                try
                {
                    _timer.Tag = generation;
                    _timer.Stop();
                    _timer.Interval = TimeSpan.FromMilliseconds(_durationMilliseconds != null ? _durationMilliseconds() : 750);
                    _timer.Start();
                }
                catch { }
            }
            catch { }
        }

        internal void Close()
        {
            try
            {
                try { if (_timer != null) _timer.Stop(); } catch { }
                try { if (_window != null) _window.Close(); } catch { }
            }
            catch { }
            finally
            {
                _window = null;
                _timer = null;
                _dpiText = null;
                _profileText = null;
            }
        }

        internal void UpdateDuration()
        {
            try
            {
                if (_timer != null)
                    _timer.Interval = TimeSpan.FromMilliseconds(_durationMilliseconds != null ? _durationMilliseconds() : 750);
            }
            catch { }
        }

        internal void UpdatePosition()
        {
            try
            {
                if (_window != null && _window.Visibility == Visibility.Visible) PositionWindow();
            }
            catch { }
        }

        public void Dispose()
        {
            Close();
        }

        private void EnsureWindow()
        {
            try
            {
                if (_window != null) return;

                var window = new Window
                {
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Background = Brushes.Transparent,
                    Topmost = true,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    Focusable = false,
                    ResizeMode = ResizeMode.NoResize,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Width = 280,
                    Height = 112
                };

                var border = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x1B, 0x1B, 0x1B)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0x3D, 0x3D, 0x3D)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(16, 12, 16, 12)
                };

                var stack = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                };

                _dpiText = new TextBlock
                {
                    FontSize = 34,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                _profileText = new TextBlock
                {
                    FontSize = 13,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xB9, 0xB9, 0xB9)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 0)
                };

                stack.Children.Add(_dpiText);
                stack.Children.Add(_profileText);
                border.Child = stack;
                window.Content = border;

                window.SourceInitialized += (s, e) =>
                {
                    try
                    {
                        IntPtr hwnd = new WindowInteropHelper(window).Handle;
                        if (hwnd == IntPtr.Zero) return;
                        int style = GetWindowLong(hwnd, GwlExStyle);
                        SetWindowLong(hwnd, GwlExStyle, style | WsExTransparent | WsExNoActivate | WsExToolWindow);
                    }
                    catch { }
                };

                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
                timer.Tick += (s, e) =>
                {
                    try
                    {
                        int generation = -1;
                        try { generation = (int)timer.Tag; } catch { }
                        if (generation != _generation) return;
                        timer.Stop();
                        if (_window != null) _window.Hide();
                    }
                    catch { }
                };

                _timer = timer;
                _window = window;
            }
            catch { }
        }

        private void PositionWindow()
        {
            try
            {
                if (_window == null) return;

                double screenWidth = 0;
                double screenHeight = 0;
                double originX = 0;
                double originY = 0;
                bool positioned = false;

                try
                {
                    var mouse = System.Windows.Forms.Control.MousePosition;
                    var screen = System.Windows.Forms.Screen.FromPoint(mouse);
                    if (screen != null)
                    {
                        screenWidth = screen.Bounds.Width;
                        screenHeight = screen.Bounds.Height;
                        originX = screen.Bounds.X;
                        originY = screen.Bounds.Y;
                        positioned = screenWidth > 0 && screenHeight > 0;
                    }
                }
                catch { positioned = false; }

                if (!positioned)
                {
                    try
                    {
                        screenWidth = SystemParameters.PrimaryScreenWidth;
                        screenHeight = SystemParameters.PrimaryScreenHeight;
                        positioned = screenWidth > 0 && screenHeight > 0;
                    }
                    catch { positioned = false; }
                }

                if (!positioned) return;

                try
                {
                    var source = PresentationSource.FromVisual(_window);
                    if (source != null && source.CompositionTarget != null)
                    {
                        var m = source.CompositionTarget.TransformFromDevice;
                        if (m.M11 > 0 && m.M22 > 0)
                        {
                            originX *= m.M11;
                            originY *= m.M22;
                            screenWidth *= m.M11;
                            screenHeight *= m.M22;
                        }
                    }
                }
                catch { }

                double w = _window.Width;
                double h = _window.Height;
                const double edge = 24;
                string pos = _position != null ? (_position() ?? string.Empty) : string.Empty;
                double left;
                double top;
                switch (pos)
                {
                    case "top": left = originX + (screenWidth - w) / 2.0; top = originY + edge; break;
                    case "bottom": left = originX + (screenWidth - w) / 2.0; top = originY + screenHeight - h - edge; break;
                    case "center_left": left = originX + edge; top = originY + (screenHeight * 0.75) - h / 2.0; break;
                    case "center_right": left = originX + screenWidth - w - edge; top = originY + (screenHeight * 0.75) - h / 2.0; break;
                    case "top_left": left = originX + edge; top = originY + edge; break;
                    case "top_right": left = originX + screenWidth - w - edge; top = originY + edge; break;
                    case "bottom_left": left = originX + edge; top = originY + screenHeight - h - edge; break;
                    case "bottom_right": left = originX + screenWidth - w - edge; top = originY + screenHeight - h - edge; break;
                    default: left = originX + (screenWidth - w) / 2.0; top = originY + (screenHeight * 0.75) - h / 2.0; break;
                }

                double minLeft = originX + 2;
                double minTop = originY + 2;
                double maxLeft = originX + screenWidth - w - 2;
                double maxTop = originY + screenHeight - h - 2;
                if (maxLeft < minLeft) maxLeft = minLeft;
                if (maxTop < minTop) maxTop = minTop;
                if (left < minLeft) left = minLeft;
                else if (left > maxLeft) left = maxLeft;
                if (top < minTop) top = minTop;
                else if (top > maxTop) top = maxTop;

                _window.Left = left;
                _window.Top = top;
            }
            catch { }
        }
    }
}


