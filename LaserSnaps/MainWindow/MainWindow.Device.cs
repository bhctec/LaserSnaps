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
using WinForms = System.Windows.Forms;

namespace LaserSnaps
{
    public partial class MainWindow
    {

        private string _buttonsAppliedTo = string.Empty;

        private int ReadCurrentDpi()
        {
            return Math.Max(MouseSettingsService.MinDpi, Math.Min(_dpiMax, _currentDpi));
        }


        private int NearestHz(int hz)
        {
            int[] opts = _hzOptions != null && _hzOptions.Length > 0 ? _hzOptions : MouseSettingsService.AllowedHz;
            int best = opts[0];
            int bestDiff = int.MaxValue;
            foreach (int h in opts)
            {
                int d = Math.Abs(h - hz);
                if (d < bestDiff) { bestDiff = d; best = h; }
            }
            return best;
        }


        private int CurrentHz()
        {
            try
            {
                if (DevicePage.HzCombo.SelectedItem is int h) return NearestHz(h);
                if (DevicePage.HzCombo.SelectedItem != null && int.TryParse(DevicePage.HzCombo.SelectedItem.ToString(), out int hp))
                    return NearestHz(hp);
            }
            catch { }
            return NearestHz(MouseSettingsService.DefaultHz);
        }


        internal void HzCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                if (_suppress || DevicePage.HzCombo == null || DevicePage.HzCombo.SelectedItem == null) return;
                try { SaveUiProfileToSlot(); } catch { }
                RequestAutoApply(true);
            }
            catch { }
        }


        private async Task StartupDpiSyncAsync(UsbDevice dev)
        {
            int gen = _syncGen;
            try
            {
                if (dev == null || _closed) return;
                string pid = dev.Pid ?? string.Empty;
                if (string.IsNullOrEmpty(pid)) return;
                var spec = DeviceSpecs.Get(pid);
                int rx = dev.HwDpi;
                bool okDpi = rx > 0;
                List<int> stages = dev.HwStages;
                int hwActive = dev.HwActive;
                bool okStages = stages != null && stages.Count > 0 && hwActive >= 1 && hwActive <= stages.Count;
                for (int attempt = 0; attempt < 3 && !(okDpi && okStages); attempt++)
                {
                    if (_closed || _active != dev || gen != _syncGen || _hwBusy) return;
                    if (attempt > 0) { try { await Task.Delay(900); } catch { return; } }
                    if (_closed || _active != dev || gen != _syncGen || _hwBusy) return;
                    int r = 0; bool od = false;
                    int a = 0; List<int> s = null; bool os = false;
                    await Task.Run(() =>
                    {
                        try
                        {
                            if (_closed) return;
                            try { HandshakeOne(dev); } catch { }
                            if (_closed) return;
                            int t;
                            if (MouseProtocol.TryGetDpi(pid, spec.Tid, out t, out _)) { r = t; od = true; }
                            int aa; List<int> ss;
                            if (MouseProtocol.TryGetDpiStages(pid, spec.Tid, out aa, out ss) && ss != null && ss.Count > 0) { a = aa; s = ss; os = true; }
                        }
                        catch { }
                    });
                    if (_closed || _active != dev || gen != _syncGen) return;
                    if (od && r > 0) { rx = r; okDpi = true; try { dev.HwDpi = r; } catch { } }
                    if (os && s != null) { stages = s; hwActive = a; okStages = a >= 1 && a <= s.Count; }
                }
                if (_closed || _active != dev || gen != _syncGen) return;
                if (okStages && stages != null && stages.Count > 0)
                {
                    try { dev.HwStages = stages; dev.HwActive = hwActive; } catch { }
                }

                if (!IsFreshDefaultProfile() && _startupSavedDpi > 0)
                {
                    int savedDpi = Math.Max(MouseSettingsService.MinDpi, Math.Min(_dpiMax, _startupSavedDpi));
                    try { if (_startupSavedActive >= 0 && _startupSavedActive < _stages.Count) _stageActive = _startupSavedActive; } catch { }
                    try { _currentDpi = savedDpi; } catch { }
                    try { await DoHardwareWriteAsync(savedDpi, CurrentHz()); } catch { }
                    if (_closed || _active != dev || gen != _syncGen) return;
                    try { SnapStageToDpi(_currentDpi); } catch { }
                    try { RememberDpiSelection(); } catch { }
                    try { RefreshStageUi(); } catch { }
                    try { SyncHwTexts(); } catch { }
                    return;
                }

                if (_profileSlot >= 1 && okDpi && rx > 0)
                {
                    int m = -1;
                    try { m = MatchSlotByDpi(pid, rx); } catch { }
                    if (m >= 1 && m != _profileSlot)
                    {
                        try { FollowProfileByHwDpi(pid, rx); } catch { }
                        if (_closed || _active != dev || gen != _syncGen) return;
                    }
                }

                int truth = 0;
                if (okStages && stages != null && hwActive >= 1 && hwActive <= stages.Count) truth = stages[hwActive - 1];
                else if (okDpi && rx > 0) truth = rx;
                if (truth >= MouseSettingsService.MinDpi && truth <= _dpiMax)
                {
                    _currentDpi = Math.Max(MouseSettingsService.MinDpi, Math.Min(_dpiMax, truth));
                    try { SnapStageToDpi(_currentDpi); } catch { }
                    _stageActive = Math.Max(0, Math.Min(_stageActive, _stages.Count - 1));
                    try { _currentDpi = _stages[_stageActive]; } catch { }
                    try { RememberDpiSelection(); } catch { }
                }
                try { RefreshStageUi(); } catch { }
                try { SyncHwTexts(); } catch { }
            }
            catch { }
        }


        private void RefreshLightingAvailability()
        {
            try
            {
                bool supported = false;
                if (_active != null)
                {
                    try
                    {
                        var spec = DeviceSpecs.Get(_active.Pid);
                        supported = LightingSupport.Supports(spec, _active.Pid, _active.IsMouse);
                    }
                    catch { supported = false; }
                }

                if (ViewColorItem != null)
                    ViewColorItem.Visibility = (supported || InDesigner)
                        ? Visibility.Visible : Visibility.Collapsed;

                if (!supported && PageHost != null && PageHost.Current == PageId.Lighting)
                    PageHost.Navigate(PageId.Device);
            }
            catch { }
        }


        private async Task DoHardwareWriteAsync(int dpi, int hz)
        {
            var dev = _active;
            if (dev == null)
            {
                Log(LanguageService.GetLog("log.nodevice"));
                return;
            }
            if (!DeviceSpecs.CanWrite(dev.Pid))
            {
                Log(LanguageService.GetLog("log.readonly"));
                return;
            }
            if (_hwBusy)
            {
                try { _hwPending = true; _hwPendingDpi = dpi; _hwPendingHz = hz; } catch { }
                return;
            }
            _hwBusy = true;
            int gen = DpiIntentGen;
            try
            {
                _lastAppDpiWrite = DateTime.UtcNow;
                _lastAppDpiWriteValue = dpi;
            }
            catch { }
            NoteAppDpiValue(dpi);
            try
            {
                string pid = dev.Pid ?? string.Empty;
                var spec = DeviceSpecs.Get(pid);
                bool hwDpi = false;
                bool hwPoll = false;

                List<int> stagesSnap = null;
                int activeSnap = 0;
                int dpiSnap = dpi;
                try
                {
                    stagesSnap = _stages != null ? new List<int>(_stages) : new List<int>();
                    activeSnap = _stageActive;
                    dpiSnap = Math.Max(MouseSettingsService.MinDpi, Math.Min(_dpiMax, dpi));
                }
                catch { stagesSnap = null; }
                List<int> written = null;
                int wActive = 0;
                await Task.Run(() =>
                {
                    if (_closed) return;

                    bool fullOk = false;
                    try
                    {
                        if (stagesSnap != null && stagesSnap.Count > 0)
                        {
                            if (MouseProtocol.TrySetDpiStagesFull(pid, spec.Tid, stagesSnap, activeSnap, dpiSnap, out written, out wActive)
                                && written != null && written.Count > 0)
                                fullOk = true;
                        }
                    }
                    catch { fullOk = false; }

                    if (fullOk)
                    {
                        hwDpi = true;
                        try
                        {
                            dev.HwStages = written;
                            dev.HwActive = wActive;
                            if (wActive >= 1 && wActive <= written.Count)
                                dev.HwDpi = written[wActive - 1];
                        }
                        catch { }
                    }
                    else
                    {
                        hwDpi = MouseProtocol.TrySetDpi(pid, spec.Tid, dpi);
                        int rx;
                        if (MouseProtocol.TryGetDpi(pid, spec.Tid, out rx, out _)) dev.HwDpi = rx;
                        try
                        {
                            int fa;
                            List<int> fs;
                            if (MouseProtocol.TryGetDpiStages(pid, spec.Tid, out fa, out fs)
                                && fs != null && fs.Count > 0)
                            {
                                dev.HwStages = fs;
                                dev.HwActive = fa;
                            }
                        }
                        catch { }
                    }

                    bool hzKnown = false;
                    try { hzKnown = dev.HwHz > 0 && dev.HwHz == hz; } catch { }
                    if (hzKnown)
                    {
                        hwPoll = true;
                    }
                    else
                    {
                        hwPoll = MouseProtocol.TrySetPolling(pid, spec.Tid, spec.PollV2, hz);
                        int rh;
                        if (MouseProtocol.TryGetPolling(pid, spec.Tid, spec.PollV2, out rh)) dev.HwHz = rh;
                    }
                    dev.HardwareOk = hwDpi || hwPoll || dev.HardwareOk;
                });
                if (_closed) return;

                if (written != null)
                {
                    foreach (int v in written) NoteAppDpiValue(v);
                }
                NoteAppDpiValue(dpi);
                bool superseded = false;
                try { superseded = _hwPending && _hwPendingDpi != dpi; } catch { }
                if (gen != DpiIntentGen) superseded = true;

                bool okSave = true;
                if (!superseded)
                {
                    try { ApplyOnboardStagesToUi(); } catch { }
                    okSave = SaveUiProfileToSlot();
                    try { RememberDpiSelection(); } catch { }
                    RefreshStageUi();
                    SyncHwTexts();
                }
                ShowDetail(_active);
                bool verifyMismatch = false;
                try
                {
                    if (dev.HwDpi > 0 && dev.HwDpi != dpi) verifyMismatch = true;
                    if (dev.HwHz > 0 && dev.HwHz != hz) verifyMismatch = true;
                }
                catch { }

                string statusMsg = okSave
                    ? LanguageService.FormatLog("log.applied", dpi, hz)
                    : LanguageService.GetLog("log.applied_nosave");
                if (verifyMismatch)
                    statusMsg += " " + LanguageService.GetLog("log.verify_mismatch");
                Log(statusMsg);
            }
            finally
            {

                InvalidateDpiSnapshot();
                _hwBusy = false;

                bool morePending = false;
                try
                {
                    if (_hwPending && !_closed)
                    {
                        morePending = true;
                        _hwPending = false;
                        int pd = _hwPendingDpi;
                        int ph = _hwPendingHz;
                        _ = DoHardwareWriteAsync(pd, ph);
                    }
                }
                catch { }
                if (!morePending) EndDpiStep();
            }
        }


        internal void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            _ = RefreshDevicesAsync();
        }


        private async Task RefreshDevicesAsync()
        {
            if (_scanning || _closed) return;
            _scanPending = false;
            _scanning = true;
            try
            {
                DevicePage.RefreshButton.IsEnabled = false;
                string prevPid = _active?.Pid;
                string prevAddress = _active?.Address;
                var found = await Task.Run(() => UsbDeviceService.GetDevices());
                if (_closed) return;
                _devices = found ?? new List<UsbDevice>();
                LoadDeviceNames(_devices);
                BindDevices();
                if (_devices.Count > 0)
                {
                    var pick = PickDevice(prevAddress, prevPid);
                    RunSuppressed(() =>
                    {
                        DevicePage.DeviceCombo.SelectedItem = pick;
                    });
                    SetActive(pick);
                    SetStatus(true, _devices.Count);
                    await Task.Run(() => HandshakeDevices());
                    if (_closed) return;
                    _ = RefreshBatteryAsync(true);
                    try { ButtonsView?.RefreshButtonHardware(); } catch { }
                    ApplyProfileButtonsToDevice();

                    try { MouseLighting.InvalidateAll(); } catch { }
                    BindDevices();
                    ShowDetail(_active);

                    try { SyncBuiltInSelectionFromHardware(_active); } catch { }

                    _ = StartupDpiSyncAsync(_active);
                    RefreshStageUi();
                    SyncHwTexts();
                    EnsureContrast();
                    _ = RestoreStoredLightingAsync();
                }
                else
                {
                    RunSuppressed(() =>
                    {
                        DevicePage.DeviceCombo.SelectedItem = null;
                    });
                    _active = null;
                    _buttonsAppliedTo = string.Empty;
                    ResetRanges();
                    SetStatus(false, 0);
                    ShowDetail(null);
                    RefreshLightingAvailability();
                    EnsureContrast();
                }
            }
            catch { Log(LanguageService.GetLog("log.scan_error")); }
            finally
            {
                DevicePage.RefreshButton.IsEnabled = true;
                _scanning = false;

                if (_scanPending && !_closed)
                {
                    _scanPending = false;
                    _ = RefreshDevicesAsync();
                }
            }
        }


        private async Task RestoreStoredLightingAsync(int attempt = 0)
        {
            try
            {
                var dev = _active;
                if (_closed || dev == null) return;

                if (!dev.HardwareOk)
                {
                    if (attempt >= 3) return;
                    try { await Task.Delay(900); } catch { }
                    if (_closed) return;
                    try { HandshakeOne(dev); } catch { }
                    if (!dev.HardwareOk)
                    {

                        if (attempt == 1)
                        {
                            try { await RefreshDevicesAsync(); } catch { }
                            return;
                        }
                        try { await Task.Delay(1200); } catch { }
                        if (_closed) return;
                        try { HandshakeOne(dev); } catch { }
                        if (!dev.HardwareOk) return;
                    }
                    dev = _active;
                    if (_closed || dev == null || !dev.HardwareOk) return;
                    try { ButtonsView?.RefreshButtonHardware(); } catch { }
                }
                string pid = dev.Pid ?? string.Empty;
                var stored = CurrentSlotLighting();

                bool known = HasStoredLighting(pid);
                string fx = stored.Effect;
                var spec = DeviceSpecs.Get(pid);
                var zones = LightingSupport.Zones(spec, pid, dev.IsMouse);
                if (zones.Count == 0)
                {
                    DiagnosticLog.Info("lighting restore skipped: pid=" + pid + " (no zones)");
                    return;
                }
                string spd = stored.Speed;
                int bright = stored.Bright;

                try
                {
                    var supported = LightingFx.EffectiveEffects(spec != null && spec.Lighting != null ? spec.Lighting.Effects : null);
                    fx = LightingFx.FallbackEffect(supported, fx);
                    spd = LightingFx.NormalizeSpeed(spd);
                    bright = LightingFx.ClampBright(bright);
                }
                catch { }
                var hexByZone = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    if (known)
                    {
                        foreach (var kv in stored.Colors)
                            hexByZone[kv.Key] = LaserSnaps.Services.Lighting.LightZones.NormHex(kv.Value);
                    }
                    else
                    {
                        foreach (var kv in _lightColors)
                            hexByZone[kv.Key] = LightingColors.ToHex(kv.Value);
                    }
                }
                catch { }
                int tid = spec.Tid;

                try { MouseLighting.Invalidate(pid); } catch { }
                LedResult res = await Task.Run(() => MouseLighting.ApplyProfile(pid, tid, zones, hexByZone, fx, spd, bright, null, true));
                if (_closed) return;
                if (res.OkZones > 0)
                {
                    _lightsDimmed = false;
                    DiagnosticLog.Info("lighting restored: pid=" + pid + " zones=" + res.OkZones + " fx=" + fx);
                }
                else if (attempt < 2)
                {

                    try { await Task.Delay(900); } catch { }
                    if (_closed) return;
                    await RestoreStoredLightingAsync(attempt + 1);
                }
                else
                {
                    DiagnosticLog.Warn("lighting restore failed: pid=" + pid
                        + " zones=" + zones.Count + " fx=" + fx);
                }
            }
            catch { }
        }


        private void BindDevices()
        {
            var sel = _active;
            DevicePage.DeviceCombo.ItemsSource = null;
            DevicePage.DeviceCombo.ItemsSource = _devices;
            if (sel != null)
            {
                var match = _devices.FirstOrDefault(d => d.Pid == sel.Pid);
                if (match != null)
                {
                    _active = match;
                    DevicePage.DeviceCombo.SelectedItem = match;
                }
            }
        }


        private async Task StartupRescanAsync()
        {
            try
            {
                int[] delays = new int[] { 3000, 7000, 12000 };
                bool relit = false;
                foreach (int d in delays)
                {
                    await Task.Delay(d);
                    if (_closed) return;
                    if (_active != null && _devices.Count > 0)
                    {

                        if (!relit)
                        {
                            relit = true;
                            try { await RestoreStoredLightingAsync(1); } catch { }
                        }
                        return;
                    }
                    await RefreshDevicesAsync();
                }
            }
            catch { }
        }


        private static string DeviceKey(UsbDevice dev)
        {
            try
            {
                if (dev == null) return string.Empty;
                return !string.IsNullOrEmpty(dev.Address) ? dev.Address : (dev.Pid ?? string.Empty);
            }
            catch { return string.Empty; }
        }


        private UsbDevice PickDevice(string prevAddress, string prevPid)
        {
            if (!string.IsNullOrEmpty(prevAddress))
            {
                var byAddress = _devices.FirstOrDefault(d =>
                    !string.IsNullOrEmpty(d.Address) &&
                    string.Equals(d.Address, prevAddress, StringComparison.OrdinalIgnoreCase));
                if (byAddress != null) return byAddress;
            }
            return _devices.FirstOrDefault(d =>
                    !string.IsNullOrEmpty(prevPid) &&
                    string.Equals(d.Pid, prevPid, StringComparison.OrdinalIgnoreCase))
                ?? _devices.FirstOrDefault(d => d.IsMouse)
                ?? _devices[0];
        }


        private void HandshakeDevices()
        {
            try
            {

                int mice = 0;
                foreach (var dev in _devices)
                {
                    if (_closed) return;
                    if (!dev.IsMouse) continue;
                    if (++mice > 32) break;
                    HandshakeOne(dev);
                }
                int rest = 0;
                foreach (var dev in _devices)
                {
                    if (_closed) return;
                    if (dev.IsMouse) continue;
                    if (++rest > 8) break;
                    HandshakeOne(dev);
                }
            }
            catch { }
        }


        private void HandshakeOne(UsbDevice dev)
        {
            try
            {
                if (dev == null) return;
                var spec = DeviceSpecs.Get(dev.Pid);
                string fw;
                if (!MouseProtocol.TryHandshake(dev.Pid, spec.Tid, out fw))
                {
                    dev.HardwareOk = false;
                    return;
                }
                dev.Firmware = fw;
                dev.HardwareOk = true;
                int x;
                int unused;
                if (MouseProtocol.TryGetDpi(dev.Pid, spec.Tid, out x, out unused)) dev.HwDpi = x;
                int hz;
                if (MouseProtocol.TryGetPolling(dev.Pid, spec.Tid, spec.PollV2, out hz)) dev.HwHz = hz;
            }
            catch { }
        }


        internal void SyncHwTexts()
        {
            try
            {
                try { SyncDpiValue(); } catch { }
                try { ApplyOnboardStagesToUi(); } catch { }
            }
            catch { }
        }


        private void ApplyOnboardStagesToUi()
        {
            try
            {
                if (_profileSlot != 0) return;
                if (ProfileHasOwnStages()) return;
                if (IsFreshDefaultProfile()) return;
                var dev = _active;
                if (dev == null || dev.HwStages == null || dev.HwStages.Count == 0) return;

                var stages = new List<int>(dev.HwStages.Count);
                foreach (int dpi in dev.HwStages)
                    stages.Add(Math.Max(MouseSettingsService.MinDpi, Math.Min(_dpiMax, dpi)));
                if (stages.Count == 0) return;

                bool same = _stages != null && _stages.Count == stages.Count;
                if (same)
                {
                    var have = new List<int>(_stages);
                    var want = new List<int>(stages);
                    have.Sort();
                    want.Sort();
                    for (int i = 0; i < have.Count; i++)
                    {
                        if (have[i] != want[i]) { same = false; break; }
                    }
                }
                if (!same)
                {
                    _stages = stages;
                    _stageNames = new List<string>(stages.Count);
                }
                else if (_stageNames == null)
                {
                    _stageNames = new List<string>(stages.Count);
                }
                while (_stageNames.Count < _stages.Count) _stageNames.Add(string.Empty);

                int current = 0;
                try
                {
                    if (DpiIntentDpi > 0 && (DateTime.UtcNow - DpiIntentAt).TotalSeconds < 3.0)
                        current = DpiIntentDpi;
                }
                catch { }
                if (current <= 0)
                {
                    try { current = dev.HwDpi; } catch { }
                }
                if (current <= 0) current = ReadCurrentDpi();

                int active = current > 0 ? _stages.IndexOf(current) : -1;
                if (active < 0 && dev.HwActive >= 1 && dev.HwActive <= stages.Count)
                    active = _stages.IndexOf(stages[dev.HwActive - 1]);
                if (active < 0)
                {
                    active = 0;
                    for (int i = 1; i < _stages.Count; i++)
                    {
                        if (Math.Abs(_stages[i] - current) < Math.Abs(_stages[active] - current))
                            active = i;
                    }
                }
                _stageActive = active;
                _currentDpi = _stages[_stageActive];

                try { RememberDpiSelection(); } catch { }
                try { SyncDpiValue(); } catch { }
                try { RebuildStages(); } catch { }
            }
            catch { }
        }


        private void SetActive(UsbDevice dev)
        {
            try
            {
                string prev = DeviceKey(_active);
                string now = DeviceKey(dev);
                if (!string.Equals(prev, now, StringComparison.OrdinalIgnoreCase))
                {
                    try { ButtonsView?.RefreshButtonHardware(); } catch { }
                }
            }
            catch { }
            _syncGen++;
            _active = dev;
            try { BatteryMonitor.Forget(); } catch { }
            _ = RefreshBatteryAsync(true);
            _lightsDimmed = false;
            try
            {
                if (dev != null && dev.IsMouse && dev.HardwareOk)
                {
                    var spec = DeviceSpecs.Get(dev.Pid);
                    PhysicalMapLearner.EnsureAsync(dev.Pid, spec.Tid, dev.Firmware);
                }
            }
            catch { }
            if (dev == null)
            {
                RefreshLightingAvailability();
                return;
            }
            ShowDetail(dev);
            ApplySpec(DeviceSpecs.Get(dev.Pid));
            RefreshLightingAvailability();
            try { LoadHandedness(dev.Pid); } catch { }
            MigrateLegacyProfile(dev.Pid);
            LoadSlotIntoUi(ResolveStartupSlot(dev.Pid), true);

            bool freshDefault = IsFreshDefaultProfile();
            _startupSavedDpi = 0;
            _startupSavedActive = 0;
            if (!freshDefault)
            {
                try
                {
                    _startupSavedDpi = _currentDpi;
                    _startupSavedActive = _stageActive;
                }
                catch { _startupSavedDpi = 0; _startupSavedActive = 0; }
            }
            if (!freshDefault && _profileSlot == 0 && dev.HwDpi > 0)
            {
                int hz = dev.HwHz > 0 ? dev.HwHz : CurrentHz();
                _currentDpi = Math.Max(MouseSettingsService.MinDpi, Math.Min(_dpiMax, dev.HwDpi));
                SnapStageToDpi(_currentDpi);
                try { RememberDpiSelection(); } catch { }
                RunSuppressed(() => DevicePage.HzCombo.SelectedItem = NearestHz(hz));
                RefreshStageUi();
                SyncHwTexts();
            }
            else if (!freshDefault && dev.HwDpi <= 0)
            {
                _ = SyncLiveValuesAsync(dev);
            }

            _ = RefreshOnboardAsync(dev);
            _ = ReapplyTrackingAsync(dev);
            try { SyncButtonsAutoListen(); } catch { }
            ApplyProfileButtonsToDevice();
        }


        private void ApplyProfileButtonsToDevice()
        {
            try
            {
                var dev = _active;
                if (dev == null || !dev.IsMouse || !dev.HardwareOk) return;
                string key = DeviceKey(dev);
                if (string.IsNullOrEmpty(key)) return;
                if (string.Equals(key, _buttonsAppliedTo, StringComparison.OrdinalIgnoreCase)) return;
                var view = ButtonsView;
                if (view == null) return;
                _buttonsAppliedTo = key;
                view.ApplyStoredButtonMap();
            }
            catch { }
        }


        private async Task SyncLiveValuesAsync(UsbDevice dev)
        {
            int gen = _syncGen;
            try
            {
                if (dev == null || _closed) return;
                var spec = DeviceSpecs.Get(dev.Pid);
                int rx = 0;
                int rh = 0;
                bool okDpi = false;
                bool okHz = false;
                await Task.Run(() =>
                {
                    if (_closed) return;
                    int a;
                    if (MouseProtocol.TryGetDpi(dev.Pid, spec.Tid, out a, out _)) { rx = a; okDpi = true; }
                    int h;
                    if (MouseProtocol.TryGetPolling(dev.Pid, spec.Tid, spec.PollV2, out h)) { rh = h; okHz = true; }
                });
                if (_closed || _active != dev || gen != _syncGen) return;
                if (okDpi) dev.HwDpi = rx;
                if (okHz) dev.HwHz = rh;
                if (!okDpi && !okHz) return;
                if (okDpi) { _currentDpi = Math.Max(MouseSettingsService.MinDpi, Math.Min(_dpiMax, rx)); SnapStageToDpi(_currentDpi); try { RememberDpiSelection(); } catch { } }
                RunSuppressed(() =>
                {
                    if (okHz) DevicePage.HzCombo.SelectedItem = NearestHz(rh);
                });
                RefreshStageUi();
                SyncHwTexts();
            }
            catch { }
        }


        private async Task RefreshOnboardAsync(UsbDevice dev)
        {
            int gen = _syncGen;
            try
            {
                if (dev == null || _closed) return;
                var spec = DeviceSpecs.Get(dev.Pid);
                int active = 0;
                List<int> stages = null;
                await Task.Run(() =>
                {
                    if (_closed) return;
                    try
                    {
                        int a;
                        List<int> s;
                        if (MouseProtocol.TryGetDpiStages(dev.Pid, spec.Tid, out a, out s)) { active = a; stages = s; }
                    }
                    catch { }
                });
                if (_closed || _active != dev || gen != _syncGen) return;
                if (stages != null && stages.Count > 0) { dev.HwStages = stages; dev.HwActive = active; }
                else { dev.HwStages = null; dev.HwActive = 0; }
                ApplyOnboardStagesToUi();
            }
            catch { }
        }


        private void SetStatus(bool connected, int count)
        {
            _connected = connected;
            _connectedCount = Math.Max(0, Math.Min(64, count));
            if (DevicePage.StatusText == null) return;
            DevicePage.StatusText.Text = connected
                ? (_connectedCount > 1
                    ? LanguageService.Format("status.connected_count", _connectedCount)
                    : LanguageService.Get("status.connected"))
                : LanguageService.Get("status.disconnected");
        }


        internal void DeviceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppress) return;
            var dev = DevicePage.DeviceCombo.SelectedItem as UsbDevice;
            if (dev == null) return;
            SetActive(dev);
        }


        private void ShowDetail(UsbDevice dev)
        {
            if (dev == null)
            {
                DevicePage.DetailName.Text = "-";
                DevicePage.DetailVidPid.Text = "-";
                DevicePage.DetailMfr.Text = "-";
                DevicePage.DetailStatus.Text = "-";
                DevicePage.DetailIface.Text = "-";
                DevicePage.DetailFuncs.Text = "-";
                DevicePage.DetailDeviceId.Text = "-";
                return;
            }
            DevicePage.DetailName.Text = dev.DisplayName;
            DevicePage.DetailVidPid.Text = dev.VidPid;
            DevicePage.DetailMfr.Text = string.IsNullOrEmpty(dev.Vid) ? "-" : ("VID " + dev.Vid);
            string status = string.IsNullOrEmpty(dev.Status) ? "-" : dev.Status;
            if (dev.IsMouse && !DeviceSpecs.CanWrite(dev.Pid))
                status += " - " + LanguageService.Get("status.readonly");
            DevicePage.DetailStatus.Text = status;
            DevicePage.DetailIface.Text = string.IsNullOrEmpty(dev.Interface) ? "-" : dev.Interface;
            DevicePage.DetailFuncs.Text = dev.FunctionCount > 1
                ? (dev.FunctionCount + " (" + dev.Functions + ")")
                : (string.IsNullOrEmpty(dev.Functions) ? "-" : dev.Functions);
            DevicePage.DetailDeviceId.Text = string.IsNullOrEmpty(dev.DeviceId) ? "-" : dev.DeviceId;
        }


        private static void LoadDeviceNames(List<UsbDevice> devices)
        {
            try
            {
                if (devices == null) return;
                foreach (var dev in devices)
                {
                    if (dev == null || string.IsNullOrEmpty(dev.Pid)) continue;
                    try
                    {
                        dev.CustomName = LaserSnaps.Services.Storage.GeneralStore
                            .Get("DEVNAME_" + dev.Pid, string.Empty);
                    }
                    catch { }
                }
            }
            catch { }
        }


        internal void RenameDevice()
        {
            try
            {
                var dev = DevicePage.DeviceCombo.SelectedItem as UsbDevice;
                if (dev == null || string.IsNullOrEmpty(dev.Pid)) return;

                var owner = Window.GetWindow(DevicePage);
                string name = Pages.TextPromptDialog.Show(
                    owner,
                    LanguageService.Get("device.name_title"),
                    (dev.IsMouse ? "Mouse" : "Device") + " - ",
                    dev.CustomName);
                if (name == null) return;

                name = name.Trim();
                dev.CustomName = name;

                try
                {
                    LaserSnaps.Services.Storage.GeneralStore.Set(
                        "DEVNAME_" + dev.Pid, dev.CustomName);
                }
                catch { }

                try { DevicePage.DeviceCombo.Items.Refresh(); } catch { }
                ShowDetail(dev);
            }
            catch { }
        }


        internal void ResetDeviceName()
        {
            try
            {
                var dev = DevicePage.DeviceCombo.SelectedItem as UsbDevice;
                if (dev == null || string.IsNullOrEmpty(dev.Pid)) return;
                if (string.IsNullOrEmpty(dev.CustomName)) return;

                dev.CustomName = string.Empty;
                try
                {
                    LaserSnaps.Services.Storage.GeneralStore.Set("DEVNAME_" + dev.Pid, string.Empty);
                }
                catch { }

                try { DevicePage.DeviceCombo.Items.Refresh(); } catch { }
                ShowDetail(dev);
                Log(LanguageService.GetLog("device.name_reset"));
            }
            catch { }
        }


        private void RequestAutoApply(bool writeDpiHz)
        {
            try
            {
                if (_closed || _suppress) { EndDpiStep(); return; }
                if (writeDpiHz) _autoHardwarePending = true;

                if (writeDpiHz)
                {
                    _ = ApplyAutoChangesAsync();
                    return;
                }

                if (_autoApplyTimer == null)
                {
                    _autoApplyTimer = new DispatcherTimer
                    {
                        Interval = TimeSpan.FromMilliseconds(60)
                    };
                    _autoApplyTimer.Tick += AutoApplyTimer_Tick;
                }
                _autoApplyTimer.Stop();
                _autoApplyTimer.Start();
            }
            catch { }
        }


        private async void AutoApplyTimer_Tick(object sender, EventArgs e)
        {
            try { if (_autoApplyTimer != null) _autoApplyTimer.Stop(); } catch { }
            await ApplyAutoChangesAsync();
        }


        private async Task ApplyAutoChangesAsync()
        {
            if (_closed || _active == null) { EndDpiStep(); return; }
            if (_autoApplying)
            {
                _autoApplyQueued = true;
                return;
            }
            _autoApplying = true;
            try
            {
                await ApplyTrackingFromUiAsync();
                if (_closed) return;
                if (_autoHardwarePending)
                {
                    _autoHardwarePending = false;
                    await DoHardwareWriteAsync(ReadCurrentDpi(), CurrentHz());
                }
            }
            catch { }
            finally
            {
                _autoApplying = false;
                if (!_closed)
                {
                    if (_autoHardwarePending)
                    {
                        _autoApplyQueued = false;
                        _ = ApplyAutoChangesAsync();
                    }
                    else if (_autoApplyQueued)
                    {
                        _autoApplyQueued = false;
                        RequestAutoApply(false);
                    }
                }
            }
        }

    }
}

