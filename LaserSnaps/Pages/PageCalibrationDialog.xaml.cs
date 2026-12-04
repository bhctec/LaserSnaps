using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LaserSnaps.Dialogs;
using LaserSnaps.Services;
using LaserSnaps.Services.Device;
using LaserSnaps.Services.Input;

namespace LaserSnaps.Pages
{
    public partial class CalibrationDialog : Window
    {
        private static readonly string[][] Checklist =
        {
            new[] { "pointer_left", "button.left" },
            new[] { "pointer_right", "button.right" },
            new[] { "wheel", "button.wheel" },
            new[] { "x1", "button.x1" },
            new[] { "x2", "button.x2" },
            new[] { "top_forward", "button.top_forward" },
            new[] { "top_back", "button.top_back" },
            new[] { "key_bottom", "button.key_bottom" },
            new[] { "profile_bottom", "button.profile_bottom" },
            new[] { "extra", "button.extra" }
        };

        private readonly Window _window;
        private readonly MainWindow _shell;
        private readonly string _pid;
        private readonly DeviceSpec _spec;
        private readonly CalibrationLog _log = new CalibrationLog();
        private readonly Dictionary<string, TextBlock> _rows = new Dictionary<string, TextBlock>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _signals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly StackPanel _list;
        private readonly TextBlock _activity;
        private readonly TextBlock _status;
        private readonly TextBlock _device;

        private DispatcherTimer _rawTimer;
        private DispatcherTimer _dpiTimer;
        private int _tid = 0xFF;
        private int _maxDpi = 16000;
        private string _firmware = string.Empty;
        private int _lastDpi;
        private int _dpiChanges;
        private int _rawCount;
        private bool _finished;
        private bool _capturing;
        private string _scanState = "pending";

        private CalibrationDialog(Window owner, MainWindow shell, string pid)
        {
            InitializeComponent();
            _shell = shell;
            _pid = pid ?? string.Empty;
            _spec = DeviceSpecs.Get(_pid);
            if (_spec != null && _spec.MaxDpi > 0) _maxDpi = _spec.MaxDpi;
            _window = this;
            _list = CalibrationChecklistPanel;
            _activity = CalibrationActivityText;
            _status = CalibrationStatusText;
            _device = CalibrationDeviceText;
            Title = LanguageService.Get("calib.title");
            CalibrationTitleText.Text = LanguageService.Get("calib.title");
            CalibrationInstructionText.Text = LanguageService.Get("calib.press");
            CalibrationActivityText.Text = LanguageService.Get("calib.waiting");
            CalibrationFinishButton.Content = LanguageService.Get("calib.finish");
            CalibrationCancelButton.Content = LanguageService.Get("calib.close");
            FlowDirection = LanguageService.IsRightToLeft
                ? System.Windows.FlowDirection.RightToLeft
                : System.Windows.FlowDirection.LeftToRight;
            Owner = owner;
            CalibrationRoot.Children.Add(DialogResizeGrip.Attach(this));
            Loaded += (s, e) => Begin();
            Closed += (s, e) => Cleanup();
        }

        internal static void Show(Window owner, MainWindow shell)
        {
            try
            {
                string pid = shell != null ? shell.ActivePid() : string.Empty;
                if (string.IsNullOrEmpty(pid))
                {
                    try { shell.Log(LanguageService.GetLog("calib.no_device")); } catch { }
                    return;
                }
                new CalibrationDialog(owner, shell, pid).Run();
            }
            catch (Exception ex)
            {
                try { DiagnosticLog.Error("Calibration dialog", ex); } catch { }
            }
        }

        private void Run()
        {
            try
            {
                _window.ShowDialog();
            }
            catch (Exception ex)
            {
                try { DiagnosticLog.Error("Calibration run", ex); } catch { }
            }
            finally { Cleanup(); }
        }

        private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            }
            catch { }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            try { Close(); } catch { }
        }

        private void FinishButton_Click(object sender, RoutedEventArgs e)
        {
            Finish();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            _finished = true;
            try { Close(); } catch { }
        }
        private void BuildChecklist()
        {
            _list.Children.Clear();
            _rows.Clear();
            foreach (string[] item in Checklist) AddRow(item[0], LanguageService.Get(item[1]));
        }

        private void AddRow(string id, string label)
        {
            var grid = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var glyph = new TextBlock
            {
                Text = "\u25CB",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Theme("MutedFg", Color.FromRgb(0xB9, 0xB9, 0xB9))
            };
            var text = new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(glyph, 0);
            Grid.SetColumn(text, 1);
            grid.Children.Add(glyph);
            grid.Children.Add(text);
            _list.Children.Add(grid);
            _rows[id] = glyph;
        }

        private void Mark(string id, string signal)
        {
            if (string.IsNullOrEmpty(id)) return;
            TextBlock glyph;
            if (!_rows.TryGetValue(id, out glyph))
            {
                AddRow(id, id);
                glyph = _rows[id];
            }
            if (!string.IsNullOrEmpty(signal)) _signals[id] = signal;
            if (!_seen.Add(id)) return;
            glyph.Text = "\u2713";
            glyph.Foreground = Theme("Accent", Color.FromRgb(0x00, 0xFF, 0x00));
        }


        private void Begin()
        {
            BuildChecklist();
            _tid = _spec != null && _spec.Tid >= 1 && _spec.Tid <= 255 ? _spec.Tid : 0x3F;
            _status.Text = LanguageService.Get("calib.scanning");
            _device.Text = "PID " + _pid + "  \u2022  VID 1532";

            _log.Head("LS-CAL 1");
            _log.Head("gen=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            _log.Head("D pid=" + _pid + " vid=1532 maxdpi=" + _maxDpi
                + " known=" + (DeviceSpecs.Has(_pid) ? "yes" : "no")
                + " cfgmouse=" + (_spec != null ? "yes" : "no"));
            StartCapture();
            StartScan();
        }

        private async void StartScan()
        {
            try
            {
                string pid = _pid;
                DeviceSpec spec = _spec;
                Task<ScanResult> scan = Task.Run(() => Scan(pid, spec));
                Task done = await Task.WhenAny(scan, Task.Delay(60000)).ConfigureAwait(true);
                if (done != scan)
                {
                    _log.Head("SCAN timeout");
                    _scanState = "timeout";
                    if (!_finished) _status.Text = LanguageService.Get("calib.scan_timeout");
                    return;
                }
                ScanResult result = await scan.ConfigureAwait(true);
                if (_finished) return;
                ApplyScan(result);
            }
            catch (Exception ex)
            {
                try { DiagnosticLog.Error("Calibration scan", ex); } catch { }
                _log.Head("SCAN fail " + ex.GetType().Name + ": " + ex.Message);
                _scanState = "fail";
                if (!_finished) _status.Text = LanguageService.Get("calib.scan_failed");
            }
        }

        private sealed class FnLine
        {
            public byte Index;
            public int Profile;
            public int Category;
            public byte[] Data;
            public byte[] Resp;
        }

        private sealed class ScanResult
        {
            public int Tid = 0xFF;
            public string Firmware = string.Empty;
            public bool Handshake;
            public List<byte> Indices = new List<byte>();
            public List<byte> Plus = new List<byte>();
            public List<byte> Minus = new List<byte>();
            public List<int> Stages;
            public int Active;
            public int Dpi;
            public int Hz;
            public bool CalOk;
            public CalibrationState Cal;
            public string Proto = string.Empty;
            public List<FnLine> Functions = new List<FnLine>();
        }

        private ScanResult Scan(string pid, DeviceSpec spec)
        {
            var r = new ScanResult();
            int[] candidates = spec != null
                ? new[] { spec.Tid, 0x3F, 0xFF, 0x1F, 0x01 }
                : new[] { 0x3F, 0xFF, 0x1F, 0x01 };
            foreach (int t in candidates)
            {
                if (t < 1 || t > 255) continue;
                string fw;
                if (MouseProtocol.TryHandshake(pid, t, out fw))
                {
                    r.Tid = t;
                    r.Firmware = fw ?? string.Empty;
                    r.Handshake = true;
                    break;
                }
            }
            if (r.Tid < 1) r.Tid = spec != null ? spec.Tid : 0xFF;

            ProtocolTrace.Start();
            try
            {
                r.Indices = MouseProtocol.GetButtonIndices(pid, r.Tid);
                MouseProtocol.TryFindDpiSwitchButtons(pid, r.Tid, out List<byte> plus, out List<byte> minus);
                r.Plus = plus;
                r.Minus = minus;
                int active;
                List<int> stages;
                if (MouseProtocol.TryGetDpiStages(pid, r.Tid, out active, out stages))
                {
                    r.Active = active;
                    r.Stages = stages;
                }
                int dx, dy;
                if (MouseProtocol.TryGetDpi(pid, r.Tid, out dx, out dy)) r.Dpi = dx;
                int hz;
                if (MouseProtocol.TryGetPolling(pid, r.Tid, spec != null && spec.PollV2, out hz)) r.Hz = hz;
                CalibrationState cs;
                if (MouseProtocol.TryGetCalibration(pid, r.Tid, out cs)) { r.CalOk = true; r.Cal = cs; }
                r.Proto = ProtocolTrace.Dump();
            }
            finally { ProtocolTrace.Stop(); }

            foreach (byte b in r.Indices)
            {
                for (int p = 1; p <= 5; p++)
                {
                    int cat;
                    byte[] data;
                    byte[] raw;
                    if (MouseProtocol.TryGetButtonFunction(pid, r.Tid, p, b, false, out cat, out data, out raw))
                        r.Functions.Add(new FnLine { Index = b, Profile = p, Category = cat, Data = data, Resp = raw });
                }
            }
            return r;
        }

        private void ApplyScan(ScanResult r)
        {
            _tid = r.Tid;
            _firmware = r.Firmware;
            _scanState = "ok";
            _log.Head("SCAN tid=0x" + _tid.ToString("X2") + " hs=" + (r.Handshake ? "ok" : "-")
                + " fw=" + (string.IsNullOrEmpty(_firmware) ? "-" : _firmware));
            _log.Head("IND " + Bytes(r.Indices));
            _log.Head("DPISW plus=" + Bytes(r.Plus) + " minus=" + Bytes(r.Minus));
            _log.Head("STAGES " + Ints(r.Stages) + " active=" + r.Active + " dpi=" + r.Dpi);
            _log.Head("POLL hz=" + r.Hz + " v2=" + ((_spec != null && _spec.PollV2) ? "1" : "0"));
            _log.Head("CAL " + (r.CalOk && r.Cal != null
                ? ("p0=" + r.Cal.Param0 + " p1=" + r.Cal.Param1 + " p2=" + r.Cal.Param2 + " p7=" + r.Cal.Param7)
                : "none"));
            foreach (FnLine fn in r.Functions)
                _log.Head("FN idx=" + fn.Index.ToString("X2") + " prof=" + fn.Profile
                    + " cat=" + fn.Category.ToString("X2")
                    + " data=" + CalibrationLog.Hex(fn.Data)
                    + " resp=" + CalibrationLog.Hex(fn.Resp));
            if (!string.IsNullOrEmpty(r.Proto))
            {
                _log.Head("PROTO");
                foreach (string line in r.Proto.Split('\n'))
                    if (!string.IsNullOrEmpty(line)) _log.Head(line);
            }

            _device.Text = "PID " + _pid + "  \u2022  VID 1532  \u2022  tid 0x" + _tid.ToString("X2")
                + (string.IsNullOrEmpty(_firmware) ? string.Empty : ("  \u2022  " + _firmware))
                + "\n" + (DeviceSpecs.Has(_pid) ? LanguageService.Get("calib.device_known") : LanguageService.Get("calib.device_unknown"));
            _status.Text = LanguageService.Get("calib.ready");

            StartDpiPolling();
        }

        private void StartCapture()
        {
            try
            {
                if (!RawInputCapture.Start(_pid)) _log.Head("CAPTURE fail");
            }
            catch { _log.Head("CAPTURE fail"); }
            _capturing = true;

            _rawTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            _rawTimer.Tick += (s, e) => DrainRaw();
            _rawTimer.Start();
        }

        private void StartDpiPolling()
        {
            if (!_capturing) return;
            try
            {
                int dx, dy;
                if (MouseProtocol.TryGetDpi(_pid, _tid, out dx, out dy)) _lastDpi = dx;
            }
            catch { }

            _dpiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _dpiTimer.Tick += (s, e) => PollDpi();
            _dpiTimer.Start();
        }

        private async void PollDpi()
        {
            if (!_capturing) return;
            string pid = _pid;
            int tid = _tid;
            int dpi = 0;
            await Task.Run(() =>
            {
                try
                {
                    int dx, dy;
                    if (MouseProtocol.TryGetDpi(pid, tid, out dx, out dy)) dpi = dx;
                }
                catch { }
            });
            if (dpi <= 0 || dpi == _lastDpi) return;
            int old = _lastDpi;
            _lastDpi = dpi;
            _dpiChanges++;
            _log.Raw("S dpi " + old + "->" + dpi);
            Mark(dpi > old ? "top_forward" : "top_back", dpi > old ? "dpi_up" : "dpi_down");
        }

        private void DrainRaw()
        {
            try
            {
                RawInputEvent e;
                int n = 0;
                while (n < 300 && RawInputCapture.TryDequeue(out e))
                {
                    n++;
                    HandleEvent(e);
                }
                if (n > 0)
                {
                    _rawCount += n;
                    _activity.Text = LanguageService.Format("calib.activity", _rawCount, _seen.Count);
                }
            }
            catch { }
        }

        private void HandleEvent(RawInputEvent e)
        {
            if (e == null) return;
            _log.Raw("R " + e.Ms + " " + e.Kind + " " + e.Detail + " " + CalibrationLog.Hex(e.Raw, 64));
            if (e.Kind == 'm')
            {
                switch (e.Button)
                {
                    case 1: Mark("pointer_left", null); break;
                    case 2: Mark("pointer_right", null); break;
                    case 3: Mark("wheel", "middle"); break;
                    case 4: Mark("x1", "xbutton1"); break;
                    case 5: Mark("x2", "xbutton2"); break;
                }
                if (e.IsWheel) Mark("wheel", "middle");
            }
        }


        private void Finish()
        {
            if (_finished) return;
            _finished = true;
            Cleanup();
            string tail = BuildTail();
            string path = _log.Save(tail);
            try { _status.Text = LanguageService.Format("calib.done", path); } catch { }
            try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { }
            try { if (_shell != null) _shell.Log(LanguageService.FormatLog("calib.done", path)); } catch { }
            try { _window.Close(); } catch { }
        }

        private string BuildTail()
        {
            var sb = new StringBuilder(256);
            sb.Append("SUMMARY scan=").Append(_scanState)
              .Append(" seen=").Append(_seen.Count)
              .Append(" raw=").Append(_rawCount)
              .Append(" dpiChanges=").Append(_dpiChanges).Append('\n');
            sb.Append("DEVICE ").Append(SuggestJson());
            return sb.ToString();
        }

        private string SuggestJson()
        {
            var map = new List<string>();
            AddMap(map, "wheel", "middle", "wheel");
            AddMap(map, "x1", "xbutton1", "side_back");
            AddMap(map, "x2", "xbutton2", "side_forward");
            AddMap(map, "top_forward", "dpi_up", "top_forward");
            AddMap(map, "top_back", "dpi_down", "top_back");
            AddMap(map, "top_front", "dpi_cycle", "key_bottom");
            AddMap(map, "profile_bottom", "profile_switch", "profile_bottom");
            var sb = new StringBuilder(160);
            sb.Append("{\"pid\":\"").Append(_pid).Append('"')
              .Append(",\"transactionId\":").Append(_tid)
              .Append(",\"maxDpi\":").Append(_maxDpi);
            if (map.Count > 0)
            {
                sb.Append(",\"buttonMap\":{").Append(string.Join(",", map.ToArray())).Append('}');
            }
            sb.Append('}');
            return sb.ToString();
        }

        private void AddMap(List<string> map, string slot, string signal, string logical)
        {
            string got;
            if (_signals.TryGetValue(slot, out got) && string.Equals(got, signal, StringComparison.OrdinalIgnoreCase))
                map.Add("\"" + logical + "\":\"" + slot + "\"");
        }

        private void Cleanup()
        {
            _capturing = false;
            try { if (_rawTimer != null) _rawTimer.Stop(); } catch { }
            try { if (_dpiTimer != null) _dpiTimer.Stop(); } catch { }
            try { RawInputCapture.Stop(); } catch { }
            try { ProtocolTrace.Stop(); } catch { }
        }

        private static string Bytes(List<byte> values)
        {
            if (values == null || values.Count == 0) return "-";
            var sb = new StringBuilder(values.Count * 3);
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(values[i].ToString("X2"));
            }
            return sb.ToString();
        }

        private static string Ints(List<int> values)
        {
            if (values == null || values.Count == 0) return "-";
            var sb = new StringBuilder(values.Count * 6);
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0) sb.Append('/');
                sb.Append(values[i]);
            }
            return sb.ToString();
        }

        private static Brush Theme(string key, Color fallback)
        {
            try
            {
                object found = Application.Current != null ? Application.Current.TryFindResource(key) : null;
                var brush = found as Brush;
                if (brush != null) return brush;
            }
            catch { }
            return new SolidColorBrush(fallback);
        }
    }
}

