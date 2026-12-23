using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LaserSnaps.Models;
using LaserSnaps.Services;
using LaserSnaps.Shell;
using LaserSnaps.Services.Device;
using LaserSnaps.Services.Input;
using LaserSnaps.Services.Lighting;
using LaserSnaps.Services.Storage;
using LaserSnaps.Services.Update;
using WinForms = System.Windows.Forms;

namespace LaserSnaps
{
    public partial class MainWindow : Window
    {
        private const int WM_DEVICECHANGE = 0x0219;
        private const int WM_SETTINGCHANGE = 0x001A;
        private const int WM_SYSCOMMAND = 0x0112;
        private const int WM_NCLBUTTONDBLCLK = 0x00A3;
        private const int DBT_DEVICEARRIVAL = 0x8000;
        private const int DBT_DEVICEREMOVECOMPLETE = 0x8004;
        private const int HTCAPTION = 2;
        private const int SC_MAXIMIZE = 0xF030;

        private bool InDesigner
        {
            get
            {
                try
                {
                    if (System.ComponentModel.LicenseManager.UsageMode
                        == System.ComponentModel.LicenseUsageMode.Designtime) return true;
                }
                catch { }
                try
                {
                    string process = System.Diagnostics.Process.GetCurrentProcess().ProcessName;
                    if (process.IndexOf("XDesProc", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }
                catch { }
                try { return System.ComponentModel.DesignerProperties.GetIsInDesignMode(this); }
                catch { return false; }
            }
        }

        private List<UsbDevice> _devices = new List<UsbDevice>();
        private UsbDevice _active;
        private HwndSource _hookSource;

        private bool _suppress;
        private bool _scanning;
        private bool _closed;
        private BatteryStatus _batteryLast;
        private string _batteryState;
        private DispatcherTimer _batteryTimer;
        private DpiOsdController _dpiOsd;
        private WindowChromeController _windowChrome;
        private bool _langLoading;
        private bool _connected;
        private int _connectedCount;
        private int _dpiMax = MouseSettingsService.MaxDpi;
        private int[] _hzOptions = MouseSettingsService.AllowedHz;
        private List<int> _stages = new List<int>(DefaultStages);
        private List<string> _stageNames = new List<string>();
        private int _stageActive;
        private bool _stageEditing;
        private int _currentDpi = MouseSettingsService.DefaultDpi;
        private int _startupSavedDpi;
        private int _startupSavedActive;
        private bool _hwBusy;

        private bool _hwPending;
        private int _hwPendingDpi;
        private int _hwPendingHz;
        private DispatcherTimer _autoApplyTimer;
        private bool _autoApplying;
        private bool _autoApplyQueued;
        private bool _autoHardwarePending;
        private const int MaxStages = 20;
        private static readonly int[] DefaultStages = { 400, 800, 1600, 2400, 3200 };
        private DateTime _lastDevEvent = DateTime.MinValue;
        private int _scanGeneration;
        private bool _scanPending;
        private int _syncGen;
        private Dictionary<string, string> _buttonMap = MouseButtons.Defaults();

        private bool _leftHanded;

        private DateTime _lastAppDpiWrite = DateTime.MinValue;
        private int _lastAppDpiWriteValue;

        private List<string> _lightZones = new List<string>(LaserSnaps.Services.Lighting.LightZones.Generic);
        private readonly Dictionary<string, Color> _lightColors = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
        private string _lightEffect = LightingFx.Spectrum;
        private string _lightSpeed = LightingFx.Normal;
        private int _lightBright = 15;
        private int _lightIdle;
        private string _activeZone = string.Empty;
        private List<string> _customColors = new List<string>();

        internal UsbDevice ActiveDevice { get { return _active; } }
        internal bool IsClosed { get { return _closed; } }
        internal int CurrentProfileSlot { get { return _profileSlot; } }
        internal int DeviceCount { get { try { return _devices != null ? _devices.Count : 0; } catch { return 0; } } }
        internal bool HardwareBusy { get { return _hwBusy; } }
        internal PageId CurrentPage { get { return PageHost != null ? PageHost.Current : PageId.Device; } }
        internal bool LanguageLoading { get { return _langLoading; } }

        internal DateTime LastAppDpiWrite
        {
            get { return _lastAppDpiWrite; }
            set { _lastAppDpiWrite = value; }
        }

        internal int LastAppDpiWriteValue
        {
            get { return _lastAppDpiWriteValue; }
            set { _lastAppDpiWriteValue = value; }
        }

        private int _dpiIntentGen;
        private int _dpiIntentDpi;
        private DateTime _dpiIntentAt = DateTime.MinValue;

        internal int DpiIntentGen { get { return _dpiIntentGen; } }
        internal int DpiIntentDpi { get { return _dpiIntentDpi; } }
        internal DateTime DpiIntentAt { get { return _dpiIntentAt; } }

        internal int BeginDpiIntent(int dpi)
        {
            try
            {
                _dpiIntentGen++;
                _dpiIntentDpi = dpi;
                _dpiIntentAt = DateTime.UtcNow;
            }
            catch { }
            return _dpiIntentGen;
        }

        private readonly Dictionary<int, DateTime> _appDpiValues =
            new Dictionary<int, DateTime>();
        private readonly object _appDpiValuesLock = new object();
        private const double AppDpiWindowSeconds = 2.5;

        internal void NoteAppDpiValue(int dpi)
        {
            try
            {
                if (dpi <= 0) return;
                lock (_appDpiValuesLock)
                {
                    DateTime now = DateTime.UtcNow;
                    _appDpiValues[dpi] = now;
                    if (_appDpiValues.Count > 32)
                    {
                        var stale = new List<int>();
                        foreach (var kv in _appDpiValues)
                        {
                            if ((now - kv.Value).TotalSeconds > AppDpiWindowSeconds)
                                stale.Add(kv.Key);
                        }
                        foreach (int k in stale) _appDpiValues.Remove(k);
                    }
                }
            }
            catch { }
        }

        internal bool WasRecentAppDpi(int dpi)
        {
            try
            {
                if (dpi <= 0) return false;
                lock (_appDpiValuesLock)
                {
                    DateTime at;
                    if (_appDpiValues.TryGetValue(dpi, out at))
                        return (DateTime.UtcNow - at).TotalSeconds < AppDpiWindowSeconds;
                }
            }
            catch { }
            return false;
        }

        private bool _dpiStepBusy;
        private DateTime _dpiStepAt = DateTime.MinValue;
        private int _pendingStepDir;
        private bool _pendingStepWrap;

        internal bool DpiStepBusy
        {
            get
            {
                try
                {
                    if (!_dpiStepBusy) return false;
                    return (DateTime.UtcNow - _dpiStepAt).TotalSeconds < 6.0;
                }
                catch { return false; }
            }
        }

        internal void BeginDpiStep()
        {
            try
            {
                _dpiStepBusy = true;
                _dpiStepAt = DateTime.UtcNow;
            }
            catch { }
        }

        internal void EndDpiStep()
        {
            try { _dpiStepBusy = false; } catch { }
        }

        internal Dictionary<string, string> ButtonMap
        {
            get { return _buttonMap; }
            set { _buttonMap = value; }
        }

        internal bool LeftHanded
        {
            get { return _leftHanded; }
            set { _leftHanded = value; }
        }

        internal List<string> LightZones
        {
            get { return _lightZones; }
            set { _lightZones = value; }
        }

        internal Dictionary<string, Color> LightColors { get { return _lightColors; } }

        internal string LightEffect
        {
            get { return _lightEffect; }
            set { _lightEffect = value; }
        }

        internal string LightSpeed
        {
            get { return _lightSpeed; }
            set { _lightSpeed = value; }
        }

        internal int LightBrightness
        {
            get { return _lightBright; }
            set { _lightBright = value; }
        }

        internal int LightIdleMinutes
        {
            get { return _lightIdle; }
            set { _lightIdle = value; }
        }

        internal string ActiveZone
        {
            get { return _activeZone; }
            set { _activeZone = value; }
        }

        internal List<string> CustomColors
        {
            get { return _customColors; }
            set { _customColors = value; }
        }

        internal bool LightsDimmed
        {
            get { return _lightsDimmed; }
            set { _lightsDimmed = value; }
        }

        internal int OsdDurationMs
        {
            get { return _osdDurationMs; }
            set { _osdDurationMs = value; }
        }

        internal string ActivePid()
        {
            try { return _active != null ? (_active.Pid ?? string.Empty) : string.Empty; }
            catch { return string.Empty; }
        }

        internal string CurrentProfileNote()
        {
            try
            {
                if (_profileSlot >= 1)
                {
                    ProfileStore.Profile p = null;
                    try { p = CurrentSlotProfile(); } catch { p = null; }
                    return ProfileStore.SlotDisplayName(p, _profileSlot);
                }
                if (_stageNames != null && _stageActive >= 0 && _stageActive < _stageNames.Count)
                {
                    string nm = string.Empty;
                    try { nm = _stageNames[_stageActive] ?? string.Empty; } catch { nm = string.Empty; }
                    if (!string.IsNullOrEmpty(nm)) return nm;
                }
            }
            catch { }
            return string.Empty;
        }

        internal void ShowDpiOsd(int dpi, string profile) { _dpiOsd?.Show(dpi, profile); }
        internal void UpdateOsdDuration() { _dpiOsd?.UpdateDuration(); }
        internal string OsdPosition
        {
            get { return _osdPosition; }
            set { _osdPosition = value; }
        }
        internal void UpdateOsdPosition() { _dpiOsd?.UpdatePosition(); }

        private void MacroPlayback_StateChanged(string name, bool running)
        {
            try
            {
                if (!Dispatcher.CheckAccess())
                {
                    Dispatcher.BeginInvoke(new Action(() => MacroPlayback_StateChanged(name, running)));
                    return;
                }
                string text = Services.LanguageService.Get(running ? "osd.macro_running" : "osd.macro_stopped");
                _dpiOsd?.ShowText(text, name, 26);
            }
            catch { }
        }

        public MainWindow()
        {
            InitializeComponent();
            InitUpdateMenu();
            _dpiOsd = new DpiOsdController(Dispatcher, () => _closed, () => _osdDurationMs, () => _osdPosition);
            Services.Input.MacroPlaybackService.StateChanged += MacroPlayback_StateChanged;
            _windowChrome = new WindowChromeController(
                this, WindowFrameBorder, TitleBar, TitleMinimizeButton, TitleCloseButton, TitleBarIcon, TitleBarText);
            ThemeService.Changed += MainWindow_ThemeChanged;
            _tray = new TrayIconController(IsShownOnScreen, Dispatcher);
            _tray.ToggleRequested += (s, e) => ToggleTrayVisibility();
            _tray.ExitRequested += (s, e) =>
            {
                _allowClose = true;
                try { Dispatcher.BeginInvoke(new Action(() => { try { Close(); } catch { } })); }
                catch { try { Close(); } catch { } }
            };
            InitPages();
            PopulateDesignTimeSamples();
            RefreshLightingAvailability();
            if (!InDesigner)
            {
                ResetRanges();
                PositionBottomRight();
            }

            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
            Closed += MainWindow_Closed;
        }

        private TrayIconController _tray;
        private MenuItem _updateMenuItem;
        private bool _allowClose;

        private void ShowHomeTab()
        {
            try
            {
                if (PageHost == null) return;
                PageHost.Navigate(PageId.Device);
            }
            catch { }
        }

        private void TitleMinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            try { WindowState = WindowState.Minimized; } catch { }
        }

        private void TitleCloseButton_Click(object sender, RoutedEventArgs e)
        {
            try { Close(); } catch { }
        }

        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            try
            {
                if (_allowClose) return;
                e.Cancel = true;
                HideToTray();
            }
            catch { }
        }

        private void MainWindow_ThemeChanged(object sender, EventArgs e)
        {
            try { _windowChrome?.ApplySystemTitleBarTheme(); } catch { }
            try { EnsureContrast(); } catch { }
            try { RefreshStageUi(); } catch { }
            try { ButtonsView?.RefreshButtonsLanguage(); } catch { }
        }

        private void MainWindow_Closed(object sender, EventArgs e)
        {

            ThemeService.Changed -= MainWindow_ThemeChanged;
            UpdateAuto.Changed -= UpdateAuto_Changed;
            try { ButtonsView?.Shutdown(); } catch { }
            try { LightingPage?.FlushLightingPersist(); } catch { }
            _closed = true;
            try
            {
                if (_autoApplyTimer != null)
                {
                    try { _autoApplyTimer.Stop(); } catch { }
                    try { _autoApplyTimer.Tick -= AutoApplyTimer_Tick; } catch { }
                    _autoApplyTimer = null;
                }
                LightingPage?.ClearSliderDrag();
            }
            catch { }
            try { _dpiOsd?.Dispose(); } catch { }
            try { StopBatteryTimer(); } catch { }
            try { _tray?.Dispose(); } catch { }
            try { StopIdleTimer(); } catch { }

            try { RestoreLightsOnClose(); } catch { }
            try { ButtonRemapService.Shutdown(); } catch { }
            try { ButtonRemapService.Detach(); } catch { }
            try
            {
                if (_hookSource != null)
                {
                    _hookSource.RemoveHook(WndProc);
                    _hookSource = null;
                }
            }
            catch { }
        }

        private bool _initialized;

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try { PositionBottomRight(); } catch { }
            try
            {
                if (InDesigner)
                    PopulateDesignTimeSamples();
                else
                    EnsureInitialized();
            }
            catch { }
        }

        internal void InitializeBackground()
        {
            try { EnsureInitialized(); } catch { }
        }

        private void EnsureInitialized()
        {
            try
            {
                if (_initialized) return;
                _initialized = true;
                if (InDesigner) return;
                AppPaths.EnsureMigrated();
                try { ProfileStore.MergeLegacyLastLightFiles(); } catch { }
                DeviceSpecs.Load();
                LoadOsdDuration();
                try { _dpiOsd?.Prepare(); } catch { }
                InitLanguage();
                SyncAutoStartAtStartup();
                SetupTrayIcon();
                try
                {
                    if (Application.Current != null)
                        Application.Current.SessionEnding += (s, args) => { try { _allowClose = true; } catch { } };
                }
                catch { }
                ResetRanges();
                InitButtons();
                InitLighting();

                ShowHomeTab();
                StartIdleTimer();
                StartBatteryTimer();
                _ = RefreshBatteryAsync(true);
                _ = RefreshDevicesAsync();
                _ = StartupRescanAsync();

                try
                {
                    if (StartupService.StartHidden()) HideToTray();
                }
                catch { }
            }
            catch { }
        }

        private DispatcherTimer _idleTimer;
        private bool _lightsDimmed;
        private uint _lastIdleMs;

        private int _osdDurationMs = 750;
        private string _osdPosition = "center";

        private void MenuBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (e.ChangedButton != MouseButton.Left) return;
                DependencyObject o = e.OriginalSource as DependencyObject;
                while (o != null)
                {
                    if (o is MenuItem) return;
                    if (o is Menu) break;
                    o = VisualTreeHelper.GetParent(o);
                }
                try { DragMove(); } catch { }
            }
            catch { }
        }

        private void ViewItem_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var item = sender as MenuItem;
                if (item == null || item.Tag == null || PageHost == null) return;
                int idx;
                if (!int.TryParse(item.Tag.ToString(), out idx)) return;
                if (idx < 0 || idx > 3) return;
                PageHost.Navigate((PageId)idx);
            }
            catch { }
        }

        private void InitUpdateMenu()
        {
            try
            {
                Menu menu = ViewSettingsItem.Parent as Menu;
                if (menu == null) menu = ItemsControl.ItemsControlFromItemContainer(ViewSettingsItem) as Menu;
                if (menu == null) return;
                _updateMenuItem = new MenuItem { Visibility = Visibility.Collapsed };
                _updateMenuItem.Click += ViewUpdateItem_Click;
                menu.Items.Add(_updateMenuItem);
                UpdateAuto.Changed += UpdateAuto_Changed;
                UpdateUpdateMenu();
            }
            catch { }
        }

        private void UpdateAuto_Changed(object sender, EventArgs e)
        {
            try
            {
                if (Dispatcher.CheckAccess()) UpdateUpdateMenu();
                else Dispatcher.BeginInvoke(new Action(UpdateUpdateMenu));
            }
            catch { }
        }

        private void UpdateUpdateMenu()
        {
            try
            {
                bool show = UpdateAuto.UpdateAvailable && UpdateAuto.Latest != null;
                Visibility visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (_updateMenuItem != null) _updateMenuItem.Visibility = visibility;
            }
            catch { }
        }

        private void ViewUpdateItem_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!UpdateAuto.UpdateAvailable || UpdateAuto.Latest == null) return;
                var window = new LaserSnaps.Pages.UpdateWindow(this);
                window.ShowDialog();
            }
            catch { }
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            try
            {
                _hookSource = PresentationSource.FromVisual(this) as HwndSource;
                _hookSource?.AddHook(WndProc);
            }
            catch { }
            try { _windowChrome?.Initialize(); } catch { }
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            try { _windowChrome?.ApplyNativeTitleBarMetrics(); } catch { }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_NCLBUTTONDBLCLK && wParam.ToInt64() == HTCAPTION)
            {
                handled = true;
                return IntPtr.Zero;
            }
            if (msg == WM_SYSCOMMAND && (wParam.ToInt64() & 0xFFF0) == SC_MAXIMIZE)
            {
                handled = true;
                return IntPtr.Zero;
            }
            if (msg == WM_SETTINGCHANGE)
            {
                try { ThemeService.RefreshIfSystem(); } catch { }
                try { _windowChrome?.HandleSettingChange(lParam); } catch { }
                handled = false;
                return IntPtr.Zero;
            }
            if (msg == WM_DEVICECHANGE)
            {
                try
                {
                    int ev = wParam.ToInt32();
                    if (ev == DBT_DEVICEARRIVAL || ev == DBT_DEVICEREMOVECOMPLETE)
                    {
                        var now = DateTime.UtcNow;
                        if ((now - _lastDevEvent).TotalMilliseconds > 800)
                        {
                            _lastDevEvent = now;
                            _calLastKey = string.Empty;
                            int gen = ++_scanGeneration;
                            _ = Task.Delay(600).ContinueWith(async _ =>
                            {
                                try
                                {
                                    if (_closed || gen != _scanGeneration) return;
                                    _scanPending = true;
                                    await Dispatcher.BeginInvoke(new Action(() => { _ = RefreshDevicesAsync(); }));
                                }
                                catch { }
                            }, TaskScheduler.Default);
                        }
                    }
                }
                catch { }
            }
            handled = false;
            return IntPtr.Zero;
        }

        private void RunSuppressed(Action action)
        {
            _suppress = true;
            try { action(); }
            finally { _suppress = false; }
        }

        private int _profileSlot;
        private bool _profileLoading;

        private bool _discarding;

        private bool _trackLoading;
        private int _trackMode = 1;
        private int _trackLevel = 1;
        private int _trackAsym = 1;
        private string _calLastKey = string.Empty;
        private bool _calBusy;
        private bool _calPending;

        internal void Log(string msg)
        {
            DiagnosticLog.Info(msg);
        }

        private void StartBatteryTimer()
        {
            try
            {
                StopBatteryTimer();
                _batteryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
                _batteryTimer.Tick += BatteryTimer_Tick;
                _batteryTimer.Start();
            }
            catch { }
        }

        private void StopBatteryTimer()
        {
            try
            {
                if (_batteryTimer == null) return;
                _batteryTimer.Stop();
                _batteryTimer.Tick -= BatteryTimer_Tick;
                _batteryTimer = null;
            }
            catch { }
        }

        private void BatteryTimer_Tick(object sender, EventArgs e)
        {
            _ = RefreshBatteryAsync(false);
        }

        private async Task RefreshBatteryAsync(bool force)
        {
            try
            {
                var dev = _active;
                if (_closed || dev == null || !dev.IsMouse) return;
                var spec = DeviceSpecs.Get(dev.Pid);
                if (spec == null || !spec.Battery)
                {
                    _batteryLast = null;
                    _batteryState = null;
                    UpdateBatteryUi();
                    return;
                }
                if (_hwBusy) return;

                BatteryStatus status = await Task.Run(() => BatteryMonitor.Read(dev, force));
                if (_closed || !ReferenceEquals(_active, dev)) return;
                _batteryLast = status;
                string state = StatusLight.StateKey(status);
                bool changed = _batteryState != null && state != null
                    && !string.Equals(state, _batteryState, StringComparison.Ordinal);
                if (state != null) _batteryState = state;
                UpdateBatteryUi();
                if (changed)
                {
                    try { ButtonsView?.ShowStatusLight(); } catch { }
                }
            }
            catch { }
        }

        private void UpdateBatteryUi()
        {
            try
            {
                if (BatteryPanel == null) return;
                var status = _batteryLast;
                if (status == null || !status.Supported)
                {
                    BatteryPanel.Visibility = Visibility.Collapsed;
                    return;
                }

                BatteryPanel.Visibility = Visibility.Visible;
                BatteryText.Text = status.Percent + "%";

                bool low = status.Percent <= 10;
                Brush normal;
                try { normal = (Brush)FindResource("MutedFg"); }
                catch { normal = Brushes.Gray; }
                BatteryText.Foreground = low ? Brushes.OrangeRed : normal;

                bool charging = status.ChargingKnown && status.Charging;
                if (BatteryChargeIcon != null) BatteryChargeIcon.Visibility = charging ? Visibility.Visible : Visibility.Collapsed;
                if (BatteryIdleIcon != null) BatteryIdleIcon.Visibility = charging ? Visibility.Collapsed : Visibility.Visible;

                if (!status.ChargingKnown)
                    BatteryPanel.ToolTip = string.Format(LanguageService.Get("battery.tooltip.plain"), status.Percent);
                else
                    BatteryPanel.ToolTip = string.Format(LanguageService.Get("battery.tooltip"), status.Percent,
                        LanguageService.Get(charging ? "battery.charging" : "battery.idle"));
            }
            catch { }
        }

        private Pages.DevicePage DevicePage;
        private Pages.ButtonsView ButtonsView;
        private Pages.LightingPage LightingPage;
        private Pages.SettingsPage SettingsPage;

        private bool ShellDpiWatcherActive
        {
            get { try { return ButtonsView != null && ButtonsView.DpiWatcherActive; } catch { return false; } }
        }

        private void InitPages()
        {
            DevicePage = new Pages.DevicePage(this);
            ButtonsView = new Pages.ButtonsView(this);
            LightingPage = new Pages.LightingPage(this);
            SettingsPage = new Pages.SettingsPage(this);
            PageHost.Navigated += PageHost_Navigated;
            PageHost.Initialize(DevicePage, ButtonsView, LightingPage, SettingsPage);
        }

        private void PageHost_Navigated(object sender, EventArgs e)
        {
            try { EnsureContrast(); } catch { }
            try
            {
                if (RestoreLastDpiSelection()) { RefreshStageUi(); SyncHwTexts(); }
            }
            catch { }
            try { SyncButtonsAutoListen(); } catch { }
        }

        private void InitButtons() { ButtonsView?.InitButtons(); }
        private void RefreshButtonsLanguage() { ButtonsView?.RefreshButtonsLanguage(); }
        private void SyncButtonsAutoListen() { ButtonsView?.SyncButtonsAutoListen(); }
        private void LoadHandedness(string pid) { ButtonsView?.LoadHandedness(pid); }
        private void ApplyButtonMap(System.Collections.Generic.Dictionary<string, string> map) { ButtonsView?.ApplyButtonMap(map); }
        private void InvalidateDpiSnapshot() { ButtonsView?.InvalidateDpiSnapshot(); }
        private void InitLighting() { LightingPage?.InitLighting(); }
        private void RefreshLightingLanguage() { LightingPage?.RefreshLightingLanguage(); }
        private void RefreshLighting(bool reloadData = true) { LightingPage?.RefreshLighting(reloadData); }
        private void BuildSwatches() { LightingPage?.BuildSwatches(); }
        private void EnsurePickerBitmaps() { LightingPage?.EnsurePickerBitmaps(); }
        private void RebuildCustomPanel() { LightingPage?.RebuildCustomPanel(); }
        private void LoadOsdDuration() { SettingsPage?.LoadOsdDuration(); }
        private void RefreshAboutPage() { SettingsPage?.RefreshAboutPage(); }
    }

    public sealed class PageHost : ContentControl
    {
        private readonly Dictionary<PageId, UserControl> _views = new Dictionary<PageId, UserControl>();
        private UserControl _current;

        public event EventHandler Navigated;

        public PageId Current { get; private set; }

        public void Initialize(UserControl device, UserControl buttons, UserControl lighting, UserControl settings)
        {
            _views[PageId.Device] = device;
            _views[PageId.Buttons] = buttons;
            _views[PageId.Lighting] = lighting;
            _views[PageId.Settings] = settings;

            Current = PageId.Device;
            _current = device;
            Content = device;
        }

        public void Navigate(PageId id)
        {
            UserControl next;
            if (!_views.TryGetValue(id, out next)) return;
            if (ReferenceEquals(_current, next)) return;

            var oldPage = _current as IPage;
            if (oldPage != null) oldPage.OnDeactivated();

            _current = next;
            Current = id;
            Content = next;

            var newPage = next as IPage;
            if (newPage != null) newPage.OnActivated();

            var handler = Navigated;
            if (handler != null) handler(this, EventArgs.Empty);
        }
    }

    public interface IPage
    {
        void OnActivated();
        void OnDeactivated();
        void RefreshTexts();
    }

    public enum PageId
    {
        Device = 0,
        Buttons = 1,
        Lighting = 2,
        Settings = 3
    }
}


