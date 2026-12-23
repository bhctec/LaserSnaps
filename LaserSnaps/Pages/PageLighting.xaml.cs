using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LaserSnaps;
using LaserSnaps.Services;
using LaserSnaps.Services.Device;
using LaserSnaps.Services.Input;
using LaserSnaps.Services.Lighting;
using LaserSnaps.Services.Storage;

namespace LaserSnaps.Pages
{
    public partial class LightingPage : UserControl, IPage
    {
        internal MainWindow Shell;

        public LightingPage()
        {
            InitializeComponent();
        }

        internal LightingPage(MainWindow shell)
        {
            Shell = shell;
            InitializeComponent();
        }
    }

    public partial class LightingPage
    {
        private bool _lightLoading;
        private string _lightFixed = string.Empty;
        private List<string> _lightEffects = new List<string>(LightingFx.Core);
        private Color _previewColor = Colors.White;

        private readonly object _lightLiveGate = new object();
        private readonly SemaphoreSlim _lightLiveSignal = new SemaphoreSlim(0);
        private bool _lightLiveWorkerStarted;
        private bool _lightLiveForce;
        private long _lightLiveVersion;
        private long _lightLiveServedVersion;
        private DateTime _lastLightLive = DateTime.MinValue;
        private List<string> _lightLiveZones;
        private Dictionary<string, string> _lightLiveHex;
        private string _lightLiveFx = string.Empty;
        private string _lightLiveSpd = string.Empty;
        private int _lightLiveBright;
        private string _lightLivePid = string.Empty;
        private int _lightLiveTid;
        private DispatcherTimer _lightPersistTimer;

        private static readonly string[] SwatchHexes =
        {
            "FFFFFF", "9E9E9E",
            "FF0000", "FF9800", "FFFF00", "00FF00", "00FFFF", "0000FF",
            "673AB7", "FF00FF", "E91E63"
        };

        private bool _initDone;
        private bool _activated;

        internal void InitLighting()
        {
            if (_initDone) return;
            _initDone = true;
            try
            {
                EnsurePickerBitmaps();
                if (_activated) BuildSwatches();
                RefreshLightingLanguage();
                RefreshLighting();
            }
            catch { }
        }

        public void OnActivated()
        {
            try
            {
                _activated = true;
                if (!_initDone) { InitLighting(); return; }
                BuildSwatches();
                RefreshLighting();
            }
            catch { }
        }

        public void OnDeactivated() { }

        public void RefreshTexts()
        {
            if (!_activated) return;
            try { RefreshLightingLanguage(); } catch { }
        }


        internal void BuildSwatches()
        {
            try
            {
                if (SwatchPanel == null) return;
                SwatchPanel.Children.Clear();
                foreach (string hex in SwatchHexes)
                {
                    var b = CreateSwatchButton(hex);
                    if (b == null) continue;
                    SwatchPanel.Children.Add(b);
                }
            }
            catch { }
        }

        private Button CreateSwatchButton(string hex)
        {
            try
            {
                Color c;
                if (!LightingColors.TryParseHex(hex, out c)) return null;
                var b = new Button();
                b.Width = 26;
                b.Height = 26;
                b.Margin = new Thickness(0, 0, 6, 6);
                b.Padding = new Thickness(0);
                b.Tag = LightZones.NormHex(hex);
                try { var brush = new SolidColorBrush(c); brush.Freeze(); b.Background = brush; } catch { }
                try { b.ToolTip = "#" + b.Tag; } catch { }
                b.Click += Swatch_Click;
                return b;
            }
            catch { return null; }
        }

        private void Swatch_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var b = sender as Button;
                if (b == null || b.Tag == null) return;
                SetZoneColor(b.Tag.ToString());
            }
            catch { }
        }

        internal void RebuildCustomPanel()
        {
            try
            {
                if (CustomPanel == null) return;
                CustomPanel.Children.Clear();
                foreach (string hex in Shell.CustomColors)
                {
                    var b = CreateSwatchButton(hex);
                    if (b == null) continue;
                    var cm = new ContextMenu();
                    var del = new MenuItem();
                    del.Header = LanguageService.Get("menu.delete");
                    del.Tag = hex;
                    del.Padding = new Thickness(12, 8, 12, 8);
                    del.MinWidth = 150;
                    del.Click += CustomDeleteMenu_Click;
                    cm.Items.Add(del);
                    b.ContextMenu = cm;
                    CustomPanel.Children.Add(b);
                }
                var add = new Button();
                add.Width = 26;
                add.Height = 26;
                add.Margin = new Thickness(0, 0, 6, 6);
                add.Padding = new Thickness(0);
                add.Content = "+";
                add.FontSize = 14;
                add.Click += AddCustomButton_Click;
                CustomPanel.Children.Add(add);
            }
            catch { }
        }

        private void AddCustomButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string hex = LightingColors.ToHex(_previewColor);
                if (string.IsNullOrEmpty(LightZones.NormHex(hex))) return;
                if (Shell.CustomColors.Contains(hex)) return;
                if (!CustomColors.Add(hex))
                {
                    Shell.Log(LanguageService.FormatLog("color.custom_full", CustomColors.Max));
                    return;
                }
                Shell.CustomColors = CustomColors.Load();
                RebuildCustomPanel();
            }
            catch { }
        }

        private void CustomDeleteMenu_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var item = sender as MenuItem;
                string hex = item != null ? (item.Tag as string ?? string.Empty) : string.Empty;
                if (string.IsNullOrEmpty(LightZones.NormHex(hex))) return;
                if (!CustomColors.Remove(hex)) return;
                Shell.CustomColors = CustomColors.Load();
                RebuildCustomPanel();
            }
            catch { }
        }

        private void SetZoneColor(string hex)
        {
            try
            {
                if (string.IsNullOrEmpty(Shell.ActiveZone)) return;
                if (!string.IsNullOrEmpty(_lightFixed)) hex = _lightFixed;
                Color c;
                if (!LightingColors.TryParseHex(hex, out c)) return;
                if (Shell.ActiveZone == LightZones.All)
                {
                    foreach (string z in Shell.LightZones) Shell.LightColors[z] = c;
                }
                else Shell.LightColors[Shell.ActiveZone] = c;
                SyncColorEditor();
                try { ScheduleLightLive(); } catch { }
            }
            catch { }
        }

        private void ScheduleLightLive(bool force = false)
        {
            try
            {
                if (Shell == null || Shell.IsClosed || _lightLoading) return;

                ScheduleLightPersist();

                var dev = Shell.ActiveDevice;
                if (dev == null || !dev.HardwareOk) return;
                if (Shell.LightZones == null || Shell.LightZones.Count == 0) return;
                string pid = dev.Pid ?? string.Empty;
                if (string.IsNullOrEmpty(pid)) return;
                DeviceSpec spec = null;
                try { spec = DeviceSpecs.Get(pid); } catch { spec = null; }
                if (spec == null) return;
                if (LightingSupport.Zones(spec, pid, dev.IsMouse).Count == 0) return;

                var zones = new List<string>(Shell.LightZones);
                var hex = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                try { foreach (var kv in Shell.LightColors) hex[kv.Key] = LightingColors.ToHex(kv.Value); } catch { return; }

                lock (_lightLiveGate)
                {
                    _lightLiveZones = zones;
                    _lightLiveHex = hex;
                    _lightLiveFx = Shell.LightEffect;
                    _lightLiveSpd = Shell.LightSpeed;
                    _lightLiveBright = Shell.LightBrightness;
                    _lightLivePid = pid;
                    _lightLiveTid = spec.Tid;
                    _lightLiveVersion++;
                    if (force) _lightLiveForce = true;
                }
                try { Shell.LightsDimmed = false; } catch { }

                EnsureLightLiveWorker();
                try { _lightLiveSignal.Release(); } catch { }
            }
            catch { }
        }

        private void EnsureLightLiveWorker()
        {
            lock (_lightLiveGate)
            {
                if (_lightLiveWorkerStarted) return;
                _lightLiveWorkerStarted = true;
            }
            _ = Task.Run(() => LightLiveLoop());
        }

        private void LightLiveLoop()
        {
            while (true)
            {
                try { _lightLiveSignal.Wait(); } catch { return; }
                if (Shell == null || Shell.IsClosed) return;
                try
                {
                    while (true)
                    {
                        if (Shell == null || Shell.IsClosed) return;

                        long version;
                        bool force;
                        int waitMs = 0;
                        lock (_lightLiveGate)
                        {
                            if (_lightLiveVersion == _lightLiveServedVersion) break;
                            version = _lightLiveVersion;
                            force = _lightLiveForce;
                            if (!force)
                            {
                                double elapsed = (DateTime.UtcNow - _lastLightLive).TotalMilliseconds;
                                if (elapsed < 120) waitMs = (int)Math.Ceiling(120 - elapsed);
                            }
                        }
                        if (waitMs > 0)
                        {
                            try { Thread.Sleep(Math.Max(20, waitMs)); } catch { }
                            continue;
                        }

                        List<string> zones;
                        Dictionary<string, string> hex;
                        string fx;
                        string spd;
                        string pid;
                        int bright;
                        int tid;
                        lock (_lightLiveGate)
                        {
                            if (_lightLiveVersion == _lightLiveServedVersion) break;
                            version = _lightLiveVersion;
                            force = _lightLiveForce;
                            _lightLiveForce = false;
                            zones = _lightLiveZones;
                            hex = _lightLiveHex;
                            fx = _lightLiveFx;
                            spd = _lightLiveSpd;
                            bright = _lightLiveBright;
                            pid = _lightLivePid;
                            tid = _lightLiveTid;
                            if (zones == null || hex == null || string.IsNullOrEmpty(pid)) break;
                            _lastLightLive = DateTime.UtcNow;
                        }

                        try { MouseLighting.ApplyProfile(pid, tid, zones, hex, fx, spd, bright, null, force); } catch { }
                        try { if (Shell != null && !Shell.IsClosed) Shell.LightsDimmed = false; } catch { }

                        lock (_lightLiveGate)
                        {
                            if (version > _lightLiveServedVersion) _lightLiveServedVersion = version;
                            if (_lightLiveVersion == version) break;
                        }
                    }
                }
                catch { }
            }
        }

        private void ScheduleLightPersist()
        {
            try
            {
                if (Shell == null || Shell.IsClosed) return;
                if (_lightPersistTimer == null)
                {
                    var timer = new DispatcherTimer(DispatcherPriority.Background);
                    timer.Interval = TimeSpan.FromMilliseconds(500);
                    timer.Tick += LightPersistTimer_Tick;
                    _lightPersistTimer = timer;
                }
                _lightPersistTimer.Stop();
                _lightPersistTimer.Start();
            }
            catch { }
        }

        private void LightPersistTimer_Tick(object sender, EventArgs e)
        {
            try
            {
                if (_lightPersistTimer != null) _lightPersistTimer.Stop();
                if (Shell == null || Shell.IsClosed) return;
                Shell.PersistLightingDeferred();
            }
            catch { }
        }

        internal void FlushLightingPersist()
        {
            try
            {
                if (_lightPersistTimer != null)
                {
                    _lightPersistTimer.Stop();
                    _lightPersistTimer.Tick -= LightPersistTimer_Tick;
                    _lightPersistTimer = null;
                }
                if (Shell == null || Shell.IsClosed) return;
                Shell.PersistLighting();
            }
            catch { }
        }


        private void SyncColorEditor()
        {
            try
            {
                if (Shell.ActiveZone == LightZones.All)
                {
                    string firstHex = null;
                    bool uniform = true;
                    foreach (string z in Shell.LightZones)
                    {
                        Color zc;
                        string hx = Shell.LightColors.TryGetValue(z, out zc) ? LightingColors.ToHex(zc) : "FFFFFF";
                        if (firstHex == null) firstHex = hx;
                        else if (firstHex != hx) { uniform = false; break; }
                    }
                    if (uniform && firstHex != null)
                    {
                        Color uc;
                        if (LightingColors.TryParseHex(firstHex, out uc))
                        {
                            ShowPreview(uc, firstHex);
                            return;
                        }
                    }
                    ShowPreview(null, null);
                    return;
                }
                if (string.IsNullOrEmpty(Shell.ActiveZone) || !Shell.LightColors.TryGetValue(Shell.ActiveZone, out Color c))
                {
                    ShowPreview(null, null);
                    return;
                }
                ShowPreview(c, LightingColors.ToHex(c));
            }
            catch { }
        }

        private void ShowPreview(Color? c, string hex)
        {
            try
            {
                if (c.HasValue) _previewColor = c.Value;
                try
                {
                    if (ColorPreview != null)
                    {
                        if (c.HasValue)
                        {
                            var brush = new SolidColorBrush(c.Value);
                            brush.Freeze();
                            ColorPreview.Background = brush;
                        }
                        else
                        {
                            ColorPreview.Background = Brushes.Transparent;
                        }
                    }
                }
                catch { }
                try
                {
                    if (HexBox != null && !HexBox.IsFocused)
                        HexBox.Text = c.HasValue ? ("#" + (hex ?? LightingColors.ToHex(c.Value))) : string.Empty;
                }
                catch { }
                try { SyncPickerFromPreview(); } catch { }
            }
            catch { }
        }

        private void HexBox_Commit()
        {
            try
            {
                if (HexBox == null) return;
                string t = (HexBox.Text ?? string.Empty).Trim();
                byte r, g, b;
                if (!ColorSpaces.TryParseHex(t, out r, out g, out b))
                {
                    try { SyncColorEditor(); } catch { }
                    return;
                }
                SetZoneColor(ColorSpaces.ToHex(r, g, b));
            }
            catch { }
        }

        internal void HexBox_LostFocus(object sender, RoutedEventArgs e)
        {
            try { HexBox_Commit(); } catch { }
        }

        internal void HexBox_KeyDown(object sender, KeyEventArgs e)
        {
            try
            {
                if (e.Key == Key.Enter) { HexBox_Commit(); e.Handled = true; }
                else if (e.Key == Key.Escape) { try { SyncColorEditor(); } catch { } e.Handled = true; }
            }
            catch { }
        }

        private static bool IsHexChar(char c)
        {
            return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F') || c == '#';
        }

        internal void HexBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            try
            {
                if (string.IsNullOrEmpty(e.Text)) { e.Handled = true; return; }
                foreach (char c in e.Text)
                {
                    if (!IsHexChar(c)) { e.Handled = true; return; }
                }
                var tb = sender as TextBox;
                string cur = tb != null ? (tb.Text ?? string.Empty) : string.Empty;
                int sel = 0;
                try { sel = tb != null ? Math.Max(0, tb.SelectionLength) : 0; } catch { }
                if (cur.Length - sel + e.Text.Length > 7) { e.Handled = true; return; }
            }
            catch { e.Handled = true; }
        }

        private const int PickerSvW = 168;
        private const int PickerSvH = 120;
        private const int PickerHueW = 18;
        private double _pickerHue;
        private double _pickerSat = 1.0;
        private double _pickerVal = 1.0;
        private bool _pickerLive;
        private double _pickerPlaneHue = -1;
        private WriteableBitmap _pickerHueStrip;
        private WriteableBitmap _pickerSvPlane;

        private static double Clamp01(double v)
        {
            if (v < 0) return 0;
            if (v > 1) return 1;
            return v;
        }

        internal void EnsurePickerBitmaps()
        {
            try
            {
                if (_pickerHueStrip == null)
                {
                    var bmp = new WriteableBitmap(PickerHueW, PickerSvH, 96, 96, PixelFormats.Bgra32, null);
                    var px = new int[PickerHueW * PickerSvH];
                    for (int y = 0; y < PickerSvH; y++)
                    {
                        double h = (y / (double)(PickerSvH - 1)) * 360.0;
                        ColorSpaces.HsvToRgb(h, 1, 1, out byte r, out byte g, out byte b);
                        int argb = unchecked((255 << 24) | (r << 16) | (g << 8) | b);
                        for (int x = 0; x < PickerHueW; x++) px[y * PickerHueW + x] = argb;
                    }
                    bmp.WritePixels(new Int32Rect(0, 0, PickerHueW, PickerSvH), px, PickerHueW * 4, 0);
                    _pickerHueStrip = bmp;
                }
                if (HueImage != null && HueImage.Source == null && _pickerHueStrip != null)
                    HueImage.Source = _pickerHueStrip;
                if (_pickerSvPlane == null && SvImage != null)
                {
                    _pickerSvPlane = new WriteableBitmap(PickerSvW, PickerSvH, 96, 96, PixelFormats.Bgra32, null);
                    _pickerPlaneHue = -1;
                    SvImage.Source = _pickerSvPlane;
                }
            }
            catch { }
        }

        private void RenderPickerPlane(double hue)
        {
            try
            {
                EnsurePickerBitmaps();
                if (_pickerSvPlane == null) return;
                if (Math.Abs(hue - _pickerPlaneHue) < 0.5) return;
                var px = new int[PickerSvW * PickerSvH];
                for (int y = 0; y < PickerSvH; y++)
                {
                    double v = 1.0 - (y / (double)(PickerSvH - 1));
                    for (int x = 0; x < PickerSvW; x++)
                    {
                        double s = x / (double)(PickerSvW - 1);
                        ColorSpaces.HsvToRgb(hue, s, v, out byte r, out byte g, out byte b);
                        px[y * PickerSvW + x] = unchecked((255 << 24) | (r << 16) | (g << 8) | b);
                    }
                }
                _pickerSvPlane.WritePixels(new Int32Rect(0, 0, PickerSvW, PickerSvH), px, PickerSvW * 4, 0);
                _pickerPlaneHue = hue;
            }
            catch { }
        }

        private void PositionPickerMarkers(double h, double s, double v)
        {
            try
            {
                double x = s * (PickerSvW - 1);
                double y = (1.0 - v) * (PickerSvH - 1);
                if (SvMarkerOuter != null) { Canvas.SetLeft(SvMarkerOuter, x - 7); Canvas.SetTop(SvMarkerOuter, y - 7); }
                if (SvMarkerInner != null) { Canvas.SetLeft(SvMarkerInner, x - 5); Canvas.SetTop(SvMarkerInner, y - 5); }
                if (HueMarker != null) Canvas.SetTop(HueMarker, (h / 360.0) * (PickerSvH - 1) - 2.5);
            }
            catch { }
        }

        private void SyncPickerFromPreview()
        {
            try
            {
                if (SvImage == null || HueImage == null) return;
                if (_pickerLive) return;
                ColorSpaces.RgbToHsv(_previewColor.R, _previewColor.G, _previewColor.B,
                    out double h, out double s, out double v);
                if (v > 0)
                {
                    if (s > 0) _pickerHue = h;
                    _pickerSat = s;
                }
                _pickerVal = v;
                RenderPickerPlane(_pickerHue);
                PositionPickerMarkers(_pickerHue, _pickerSat, _pickerVal);
            }
            catch { }
        }

        private void PickFromSv(MouseEventArgs e)
        {
            try
            {
                if (SvImage == null) return;
                Point p = e.GetPosition(SvImage);
                double s = Clamp01(p.X / (PickerSvW - 1));
                double v = 1.0 - Clamp01(p.Y / (PickerSvH - 1));
                _pickerSat = s;
                _pickerVal = v;
                PositionPickerMarkers(_pickerHue, s, v);
                ColorSpaces.HsvToRgb(_pickerHue, s, v, out byte r, out byte g, out byte b);
                try
                {
                    _pickerLive = true;
                    SetZoneColor(ColorSpaces.ToHex(r, g, b));
                }
                finally { _pickerLive = false; }
            }
            catch { }
        }

        private void PickFromHue(MouseEventArgs e)
        {
            try
            {
                if (HueImage == null) return;
                Point p = e.GetPosition(HueImage);
                double h = Clamp01(p.Y / (PickerSvH - 1)) * 360.0;
                if (h >= 360.0) h = 359.9;
                _pickerHue = h;
                RenderPickerPlane(h);
                PositionPickerMarkers(h, _pickerSat, _pickerVal);
                ColorSpaces.HsvToRgb(h, _pickerSat, _pickerVal, out byte r, out byte g, out byte b);
                try
                {
                    _pickerLive = true;
                    SetZoneColor(ColorSpaces.ToHex(r, g, b));
                }
                finally { _pickerLive = false; }
            }
            catch { }
        }

        internal void SvImage_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed) return;

                try { if (SvImage != null && !SvImage.IsMouseCaptured) SvImage.CaptureMouse(); } catch { }
                PickFromSv(e);
            }
            catch { }
        }

        internal void SvImage_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (e.ChangedButton != MouseButton.Left) return;
                try { if (SvImage != null && SvImage.IsMouseCaptured) SvImage.ReleaseMouseCapture(); } catch { }
            }
            catch { }
        }

        internal void SvImage_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            try { if (e.LeftButton == MouseButtonState.Pressed) PickFromSv(e); } catch { }
        }

        internal void HueImage_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed) return;
                try { if (HueImage != null && !HueImage.IsMouseCaptured) HueImage.CaptureMouse(); } catch { }
                PickFromHue(e);
            }
            catch { }
        }

        internal void HueImage_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (e.ChangedButton != MouseButton.Left) return;
                try { if (HueImage != null && HueImage.IsMouseCaptured) HueImage.ReleaseMouseCapture(); } catch { }
            }
            catch { }
        }

        internal void HueImage_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            try { if (e.LeftButton == MouseButtonState.Pressed) PickFromHue(e); } catch { }
        }

        internal void RefreshLightingLanguage()
        {
            try
            {
                if (ZonesCard == null) return;

                ZoneTitle.Text = LanguageService.Get("color.zone");
                FxTitle.Text = LanguageService.Get("color.effect");
                SpeedTitle.Text = LanguageService.Get("color.speed");

                if (SpeedMinText != null) SpeedMinText.Text = LanguageService.Get("speed.fast");
                if (SpeedMaxText != null) SpeedMaxText.Text = LanguageService.Get("speed.slow");
                BrightTitle.Text = LanguageService.Get("color.brightness");
                if (IdleTitle != null) IdleTitle.Text = LanguageService.Get("color.idle");
                if (IdleUnit != null) IdleUnit.Text = LanguageService.Get("color.idle_unit");
                if (CustomTitle != null) CustomTitle.Text = LanguageService.Get("color.custom_title");
                RefreshLighting(false);
            }
            catch { }
        }

        internal void RefreshLighting(bool reloadData = true)
        {
            try
            {
                if (ZonesCard == null) return;
                var spec = DeviceSpecs.Get(Shell.ActivePid());
                var dev = Shell.ActiveDevice;
                bool isMouse = dev == null || dev.IsMouse;
                List<string> zones = LightingSupport.Zones(spec, Shell.ActivePid(), isMouse);
                bool noLighting = zones.Count == 0;
                Shell.LightZones = zones;
                _lightEffects = LightingFx.EffectiveEffects(
                    spec != null && spec.Lighting != null ? spec.Lighting.Effects : null);

                try
                {
                    if (string.Equals((Shell.LightEffect ?? string.Empty).Trim(), LightingFx.Off, StringComparison.OrdinalIgnoreCase))
                    {
                        Shell.LightEffect = LightingFx.Static;
                        Shell.LightBrightness = 0;
                    }
                }
                catch { }
                if (Shell.LightEffect == null || !_lightEffects.Contains(Shell.LightEffect))
                    Shell.LightEffect = PreferStaticFallback(_lightEffects);
                if (Shell.LightZones.Count == 0) Shell.ActiveZone = string.Empty;
                else if (Shell.ActiveZone != LightZones.All && !Shell.LightZones.Contains(Shell.ActiveZone)) Shell.ActiveZone = LightZones.All;
                string fixedHex = string.Empty;
                if (spec != null && spec.Lighting != null && spec.Lighting.ColorsMode == "single")
                    fixedHex = LightZones.NormHex(spec.Lighting.Fixed);
                _lightFixed = fixedHex;
                bool designPreview = AppPaths.IsDesignTime;
                bool show = Shell.LightZones.Count > 0 || designPreview;
                try
                {
                    ZonesCard.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                    FxCard.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                }
                catch { }
                if (reloadData)
                {
                    var prof = Shell.CurrentSlotLighting();

                    var keep = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        foreach (var kv in Shell.LightColors) keep[kv.Key] = LightingColors.ToHex(kv.Value);
                    }
                    catch { }
                    Shell.LightColors.Clear();
                    foreach (string z in Shell.LightZones)
                    {
                        string storedHex = null;
                        try { if (prof.Colors != null) prof.Colors.TryGetValue(z, out storedHex); }
                        catch { storedHex = null; }
                        string memHex = null;
                        try { keep.TryGetValue(z, out memHex); }
                        catch { memHex = null; }
                        string hex = LightingFx.ResolveZoneHex(_lightFixed, storedHex, memHex);
                        Color c;
                        if (!LightingColors.TryParseHex(hex, out c)) c = Colors.White;
                        Shell.LightColors[z] = c;
                    }
                    Shell.LightEffect = prof.Effect;
                    Shell.LightSpeed = prof.Speed;
                    Shell.LightBrightness = prof.Bright;
                    Shell.LightIdleMinutes = prof.IdleMin;
                }
                if (Shell.LightEffect == null || !_lightEffects.Contains(Shell.LightEffect))
                    Shell.LightEffect = PreferStaticFallback(_lightEffects);
                if (!_activated) return;
                SyncSpeedVisibility();
                RebuildZoneCombo();
                RebuildFxCombos();
                Shell.CustomColors = CustomColors.Load();
                RebuildCustomPanel();
                SyncColorEditor();
            }
            catch { }
        }

        private void RebuildZoneCombo()
        {
            try
            {
                if (ZoneCombo == null) return;
                _lightLoading = true;
                ZoneCombo.Items.Clear();
                if (Shell.LightZones.Count > 0)
                {
                    var allItem = new ComboBoxItem();
                    allItem.Content = LanguageService.Get("zone.all");
                    allItem.Tag = LightZones.All;
                    ZoneCombo.Items.Add(allItem);
                }
                foreach (string z in Shell.LightZones)
                {
                    var item = new ComboBoxItem();
                    item.Content = LanguageService.Get(LightZones.LabelKey(z));
                    item.Tag = z;
                    ZoneCombo.Items.Add(item);
                }
                foreach (ComboBoxItem item in ZoneCombo.Items)
                {
                    if ((item.Tag as string) == Shell.ActiveZone) { ZoneCombo.SelectedItem = item; break; }
                }
                if (ZoneCombo.SelectedItem == null && ZoneCombo.Items.Count > 0)
                {
                    foreach (ComboBoxItem item in ZoneCombo.Items)
                    {
                        if ((item.Tag as string) == LightZones.All) { ZoneCombo.SelectedItem = item; break; }
                    }
                    if (ZoneCombo.SelectedItem == null) ZoneCombo.SelectedIndex = 0;
                    var sel = ZoneCombo.SelectedItem as ComboBoxItem;
                    if (sel != null && sel.Tag is string st) Shell.ActiveZone = st;
                    else Shell.ActiveZone = string.Empty;
                }
            }
            catch { }
            finally { _lightLoading = false; }
        }

        private void SyncSpeedVisibility()
        {
            try
            {
                if (SpeedPanel == null) return;
                SpeedPanel.Visibility = (AppPaths.IsDesignTime
                    || Shell.LightEffect == LightingFx.Reactive)
                    ? Visibility.Visible : Visibility.Collapsed;
            }
            catch { }
        }

        private static string PreferStaticFallback(List<string> effects)
        {
            try
            {
                if (effects != null)
                {
                    if (effects.Contains(LightingFx.Static)) return LightingFx.Static;
                    if (effects.Count > 0) return effects[0];
                }
            }
            catch { }
            return LightingFx.Static;
        }

        private void SyncLightControlStates()
        {
            try
            {
                bool en = Shell.LightZones.Count > 0;
                if (BrightSlider != null) BrightSlider.IsEnabled = en;
                if (BrightBox != null) BrightBox.IsEnabled = en;
                if (IdleSlider != null) IdleSlider.IsEnabled = en;
                if (IdleBox != null) IdleBox.IsEnabled = en;
                if (SpeedSlider != null) SpeedSlider.IsEnabled = en;
                if (SpeedBox != null) SpeedBox.IsEnabled = en;
                bool canColor = Shell.LightZones.Count > 0
                    && Shell.LightEffect != LightingFx.Spectrum
                    && Shell.LightEffect != LightingFx.Wave
                    && string.IsNullOrEmpty(_lightFixed);
                if (SwatchPanel != null) SwatchPanel.IsEnabled = canColor;
                if (CustomPanel != null) CustomPanel.IsEnabled = canColor;
                if (PickerPanel != null) PickerPanel.IsEnabled = canColor;
            }
            catch { }
        }

        private void RebuildFxCombos()
        {
            try
            {
                if (EffectCombo == null) return;
                _lightLoading = true;
                FillFxCombo(EffectCombo, _lightEffects.ToArray(), LightingFx.EffectLabelKey, Shell.LightEffect);
                SyncSpeedVisibility();
                SyncLightControlStates();
                SyncSpeedEditor();
                SyncBrightEditor();
                SyncIdleEditor();
            }
            catch { }
            finally { _lightLoading = false; }
        }

        private void FillFxCombo(ComboBox combo, string[] ids, Func<string, string> labelKey, string current)
        {
            try
            {
                if (combo == null || ids == null) return;
                combo.Items.Clear();
                foreach (string id in ids)
                {
                    var item = new ComboBoxItem();
                    item.Content = LanguageService.Get(labelKey(id));
                    item.Tag = id;
                    combo.Items.Add(item);
                }
                foreach (ComboBoxItem item in combo.Items)
                {
                    if ((item.Tag as string) == current) { combo.SelectedItem = item; break; }
                }
                if (combo.SelectedItem == null && combo.Items.Count > 0)
                    combo.SelectedIndex = 0;
            }
            catch { }
        }

        internal void ZoneCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_lightLoading) return;
            try
            {
                var item = (ZoneCombo != null ? ZoneCombo.SelectedItem : null) as ComboBoxItem;
                if (item != null && item.Tag is string s && (s == LightZones.All || Shell.LightZones.Contains(s)))
                    Shell.ActiveZone = s;
                SyncColorEditor();
            }
            catch { }
        }

        internal void EffectCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_lightLoading) return;
            try
            {
                bool changed = false;
                var item = (EffectCombo != null ? EffectCombo.SelectedItem : null) as ComboBoxItem;
                if (item != null && item.Tag is string s)
                {
                    string fx = LightingFx.NormalizeEffect(s);
                    changed = !string.Equals(Shell.LightEffect, fx, StringComparison.OrdinalIgnoreCase);
                    Shell.LightEffect = fx;
                }
                SyncSpeedVisibility();
                SyncLightControlStates();
                try { ScheduleLightLive(changed); } catch { }
            }
            catch { }
        }

        private void SyncSpeedEditor()
        {
            try
            {
                Shell.LightSpeed = LightingFx.NormalizeSpeed(Shell.LightSpeed);
                int v = LightingFx.SpeedValue(Shell.LightSpeed);
                if (SpeedSlider != null)
                {
                    try { SpeedSlider.Value = v; } catch { }
                }
                if (SpeedBox != null && !SpeedBox.IsFocused)
                {
                    try { SpeedBox.Text = v.ToString(); } catch { }
                }
            }
            catch { }
        }

        internal void SpeedSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_lightLoading) return;
            try
            {
                if (SpeedSlider == null) return;
                int v = LightingFx.ClampSpeed((int)Math.Round(SpeedSlider.Value));
                Shell.LightSpeed = v.ToString();
                if (SpeedBox != null && !SpeedBox.IsFocused)
                {
                    try { SpeedBox.Text = Shell.LightSpeed; } catch { }
                }
                try { ScheduleLightLive(); } catch { }
            }
            catch { }
        }

        private void SpeedBox_Commit()
        {
            try
            {
                if (SpeedBox == null) return;
                string t = (SpeedBox.Text ?? string.Empty).Trim();
                int v;
                if (!int.TryParse(t, out v))
                {
                    SyncSpeedEditor();
                    return;
                }
                Shell.LightSpeed = LightingFx.ClampSpeed(v).ToString();
                SyncSpeedEditor();
                try { ScheduleLightLive(); } catch { }
            }
            catch { }
        }

        internal void SpeedBox_LostFocus(object sender, RoutedEventArgs e)
        {
            try { SpeedBox_Commit(); } catch { }
        }

        internal void SpeedBox_KeyDown(object sender, KeyEventArgs e)
        {
            try
            {
                if (e.Key == Key.Enter) { SpeedBox_Commit(); e.Handled = true; }
                else if (e.Key == Key.Escape) { SyncSpeedEditor(); e.Handled = true; }
            }
            catch { }
        }

        private static void PreviewNumericInput(object sender, TextCompositionEventArgs e, int max)
        {
            try
            {
                if (string.IsNullOrEmpty(e.Text)) { e.Handled = true; return; }
                foreach (char c in e.Text)
                {
                    if (!char.IsDigit(c)) { e.Handled = true; return; }
                }

                var tb = sender as TextBox;
                string cur = tb != null ? (tb.Text ?? string.Empty) : string.Empty;
                int sel = 0;
                try { sel = tb != null ? Math.Max(0, tb.SelectionLength) : 0; } catch { }
                string next = cur;
                try
                {
                    int caret = tb != null ? Math.Max(0, tb.CaretIndex) : cur.Length;
                    if (caret > next.Length) caret = next.Length;
                    next = next.Substring(0, caret) + e.Text + next.Substring(Math.Min(caret + sel, next.Length));
                }
                catch { next = cur + e.Text; }
                if (next.Length > 3) { e.Handled = true; return; }
                int v;
                if (int.TryParse(next, out v) && v > max) { e.Handled = true; return; }
            }
            catch { e.Handled = true; }
        }

        internal void SpeedBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            PreviewNumericInput(sender, e, LightingFx.MaxSpeed);
        }

        private void SyncBrightEditor()
        {
            try
            {
                Shell.LightBrightness = LightingFx.ClampBright(Shell.LightBrightness);
                if (BrightSlider != null)
                {
                    try { BrightSlider.Value = Shell.LightBrightness; } catch { }
                }
                if (BrightBox != null)
                {
                    try { BrightBox.Text = Shell.LightBrightness.ToString(); } catch { }
                }
            }
            catch { }
        }

        internal void BrightSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_lightLoading) return;
            try
            {
                if (BrightSlider == null) return;
                Shell.LightBrightness = LightingFx.ClampBright((int)Math.Round(BrightSlider.Value));
                if (BrightBox != null && !BrightBox.IsFocused)
                {
                    try { BrightBox.Text = Shell.LightBrightness.ToString(); } catch { }
                }
                try { ScheduleLightLive(); } catch { }
            }
            catch { }
        }

        private readonly HashSet<Slider> _trackDrag = new HashSet<Slider>();

        private static void SliderValueFromPoint(Slider slider, Point p)
        {
            try
            {
                if (slider == null) return;
                double thumbW = 14.0;
                try
                {
                    var track = slider.Template.FindName("PART_Track", slider) as System.Windows.Controls.Primitives.Track;
                    if (track != null && track.Thumb != null && track.Thumb.ActualWidth > 0)
                        thumbW = track.Thumb.ActualWidth;
                }
                catch { }
                double usable = slider.ActualWidth - thumbW;
                if (usable <= 0) return;
                double x = p.X - thumbW / 2.0;
                if (x < 0) x = 0;
                if (x > usable) x = usable;
                slider.Value = slider.Minimum + (x / usable) * (slider.Maximum - slider.Minimum);
            }
            catch { }
        }

        private void SliderJumpToPoint(Slider slider, MouseButtonEventArgs e)
        {
            try
            {
                if (slider == null || e.ChangedButton != MouseButton.Left) return;
                DependencyObject o = e.OriginalSource as DependencyObject;
                while (o != null && o != slider)
                {

                    if (o is System.Windows.Controls.Primitives.Thumb) return;
                    o = System.Windows.Media.VisualTreeHelper.GetParent(o);
                }
                SliderValueFromPoint(slider, e.GetPosition(slider));

                e.Handled = true;
                try
                {
                    if (!slider.IsMouseCaptured) slider.CaptureMouse();
                }
                catch { }
                try { _trackDrag.Add(slider); } catch { }
            }
            catch { }
        }

        internal void RowSlider_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            try { SliderJumpToPoint(sender as Slider, e); }
            catch { }
        }

        internal void RowSlider_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            try
            {
                var slider = sender as Slider;
                if (slider == null || e.LeftButton != MouseButtonState.Pressed) return;
                bool active = false;
                try { active = _trackDrag.Contains(slider); } catch { active = false; }
                if (!active) return;
                if (!slider.IsMouseCaptured)
                {
                    try { _trackDrag.Remove(slider); } catch { }
                    return;
                }
                SliderValueFromPoint(slider, e.GetPosition(slider));
            }
            catch { }
        }

        internal void RowSlider_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            try
            {
                var slider = sender as Slider;
                if (slider == null || e.ChangedButton != MouseButton.Left) return;
                try { _trackDrag.Remove(slider); } catch { }
                try { if (slider.IsMouseCaptured) slider.ReleaseMouseCapture(); } catch { }
            }
            catch { }
        }

        private void SyncIdleEditor()
        {
            try
            {
                Shell.LightIdleMinutes = ProfileStore.ClampIdleMin(Shell.LightIdleMinutes);
                if (IdleSlider != null)
                {
                    try { IdleSlider.Value = Shell.LightIdleMinutes; } catch { }
                }
                if (IdleBox != null)
                {
                    try { IdleBox.Text = Shell.LightIdleMinutes.ToString(); } catch { }
                }
            }
            catch { }
        }

        internal void IdleSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_lightLoading) return;
            try
            {
                if (IdleSlider == null) return;
                Shell.LightIdleMinutes = ProfileStore.ClampIdleMin((int)Math.Round(IdleSlider.Value));
                if (IdleBox != null && !IdleBox.IsFocused)
                {
                    try { IdleBox.Text = Shell.LightIdleMinutes.ToString(); } catch { }
                }
            }
            catch { }
        }

        private void IdleBox_Commit()
        {
            try
            {
                if (IdleBox == null) return;
                string t = (IdleBox.Text ?? string.Empty).Trim();
                int v;
                if (!int.TryParse(t, out v))
                {
                    SyncIdleEditor();
                    return;
                }
                Shell.LightIdleMinutes = ProfileStore.ClampIdleMin(v);
                SyncIdleEditor();
            }
            catch { }
        }

        internal void IdleBox_LostFocus(object sender, RoutedEventArgs e)
        {
            try { IdleBox_Commit(); } catch { }
        }

        internal void IdleBox_KeyDown(object sender, KeyEventArgs e)
        {
            try
            {
                if (e.Key == Key.Enter) { IdleBox_Commit(); e.Handled = true; }
                else if (e.Key == Key.Escape) { SyncIdleEditor(); e.Handled = true; }
            }
            catch { }
        }

        private void BrightBox_Commit()
        {
            try
            {
                if (BrightBox == null) return;
                string t = (BrightBox.Text ?? string.Empty).Trim().TrimEnd('%');
                int v;
                if (!int.TryParse(t, out v))
                {
                    SyncBrightEditor();
                    return;
                }
                Shell.LightBrightness = LightingFx.ClampBright(v);
                SyncBrightEditor();
                try { ScheduleLightLive(); } catch { }
            }
            catch { }
        }

        internal void BrightBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            PreviewNumericInput(sender, e, 100);
        }

        internal void IdleBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            try
            {
                if (string.IsNullOrEmpty(e.Text)) { e.Handled = true; return; }
                foreach (char c in e.Text)
                {
                    if (!char.IsDigit(c)) { e.Handled = true; return; }
                }
                var tb = sender as TextBox;
                string cur = tb != null ? (tb.Text ?? string.Empty) : string.Empty;
                int sel = 0;
                try { sel = tb != null ? Math.Max(0, tb.SelectionLength) : 0; } catch { }
                if (cur.Length - sel + e.Text.Length > 3) { e.Handled = true; return; }
            }
            catch { e.Handled = true; }
        }

        internal void BrightBox_LostFocus(object sender, RoutedEventArgs e)
        {
            try { BrightBox_Commit(); } catch { }
        }

        internal void BrightBox_KeyDown(object sender, KeyEventArgs e)
        {
            try
            {
                if (e.Key == Key.Enter) { BrightBox_Commit(); e.Handled = true; }
                else if (e.Key == Key.Escape) { SyncBrightEditor(); e.Handled = true; }
            }
            catch { }
        }

        internal void BrightBox_GotFocus(object sender, RoutedEventArgs e)
        {
            try
            {
                var tb = sender as TextBox;
                if (tb != null) tb.SelectAll();
            }
            catch { }
        }

        internal void BrightBox_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            try
            {
                var tb = sender as TextBox;
                if (tb == null || e.ChangedButton != MouseButton.Left) return;
                if (!tb.IsFocused) tb.Focus();
                tb.SelectAll();
                e.Handled = true;
            }
            catch { }
        }

        internal void ClearSliderDrag()
        {
            try { _trackDrag.Clear(); } catch { }
        }
    }
}


