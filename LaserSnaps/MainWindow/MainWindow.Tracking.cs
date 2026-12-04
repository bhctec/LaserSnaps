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

        private static string TrackingMmText(int level)
        {
            return LanguageService.Format("tracking.mm", MouseProtocol.ClampTrackingLevel(level) + 1);
        }


        private static string TrackingSignature(string pid, int mode, int level, int landing)
        {
            return (pid ?? string.Empty).ToUpperInvariant() + ":" + mode + ":" + level + ":" + landing;
        }


        private static string TrackingStoreKey(string pid)
        {
            return "CALSET_" + (pid ?? string.Empty).ToUpperInvariant();
        }


        private void SaveTrackingToStore(string pid, int mode, int level, int asym)
        {
            try
            {
                GeneralStore.Set(TrackingStoreKey(pid),
                    ProfileStore.ClampCalibration(mode) + "," +
                    ProfileStore.ClampCalibration(level) + "," +
                    ProfileStore.ClampCalibration(asym));
            }
            catch { }
        }


        private bool LoadTrackingFromStore(string pid, out int mode, out int level, out int asym)
        {
            mode = 0;
            level = 1;
            asym = 1;
            try
            {
                string v = GeneralStore.Get(TrackingStoreKey(pid), string.Empty);
                if (string.IsNullOrEmpty(v)) return false;
                string[] parts = v.Split(',');
                if (parts.Length < 3) return false;
                if (!int.TryParse(parts[0], out mode)) mode = 0;
                if (!int.TryParse(parts[1], out level)) level = 1;
                if (!int.TryParse(parts[2], out asym)) asym = 1;
                mode = ProfileStore.ClampCalibration(mode);
                level = ProfileStore.ClampCalibration(level);
                asym = ProfileStore.ClampCalibration(asym);
                return true;
            }
            catch { return false; }
        }


        private int SelectedTrackingMode()
        {
            try
            {
                var item = DevicePage.TrackingModeCombo.SelectedItem as ComboBoxItem;
                if (item != null && item.Tag is int) return (int)item.Tag;
            }
            catch { }
            return _trackMode;
        }


        private void AddTrackingModeItem(TrackingMode mode, string textKey)
        {
            DevicePage.TrackingModeCombo.Items.Add(new ComboBoxItem
            {
                Content = LanguageService.Get(textKey),
                Tag = (int)mode
            });
        }


        private void RebuildTrackingModeCombo(bool asymmetric)
        {
            int current = SelectedTrackingMode();
            DevicePage.TrackingModeCombo.Items.Clear();
            AddTrackingModeItem(TrackingMode.Off, "tracking.mode_off");
            AddTrackingModeItem(TrackingMode.Smart, "tracking.mode_smart");
            if (asymmetric) AddTrackingModeItem(TrackingMode.Asymmetric, "tracking.mode_asym");
            SelectTrackingMode(current);
        }


        private void SelectTrackingMode(int mode)
        {
            try
            {
                int fallback = -1;
                for (int i = 0; i < DevicePage.TrackingModeCombo.Items.Count; i++)
                {
                    var item = DevicePage.TrackingModeCombo.Items[i] as ComboBoxItem;
                    if (item == null || !(item.Tag is int)) continue;
                    int tag = (int)item.Tag;
                    if (tag == mode)
                    {
                        DevicePage.TrackingModeCombo.SelectedIndex = i;
                        return;
                    }
                    if (tag == (int)TrackingMode.Smart) fallback = i;
                }
                if (fallback < 0 && DevicePage.TrackingModeCombo.Items.Count > 0) fallback = 0;
                if (fallback >= 0) DevicePage.TrackingModeCombo.SelectedIndex = fallback;
            }
            catch { }
        }


        private void UpdateTrackingLabels()
        {
            try
            {
                int level = MouseProtocol.ClampTrackingLevel((int)Math.Round(DevicePage.TrackingLevelSlider.Value));
                int landing = MouseProtocol.ClampTrackingLevel((int)Math.Round(DevicePage.TrackingAsymSlider.Value));
                DevicePage.TrackingLevelValue.Text = TrackingMmText(level);
                DevicePage.TrackingAsymValue.Text = TrackingMmText(landing);
            }
            catch { }
        }


        private void UpdateTrackingPanels()
        {
            try
            {
                if (InDesigner)
                {
                    DevicePage.TrackingLevelPanel.Visibility = Visibility.Visible;
                    DevicePage.TrackingAsymPanel.Visibility = Visibility.Visible;
                    return;
                }
                int mode = SelectedTrackingMode();
                bool supported = CalibrationService.IsSupported(ActivePid());
                bool showLevel = supported && mode != (int)TrackingMode.Off;
                bool showAsym = showLevel && mode == (int)TrackingMode.Asymmetric;
                DevicePage.TrackingLevelPanel.Visibility = showLevel ? Visibility.Visible : Visibility.Collapsed;
                DevicePage.TrackingAsymPanel.Visibility = showAsym ? Visibility.Visible : Visibility.Collapsed;
            }
            catch { }
        }


        private void ApplyTrackingValuesToUi(int mode, int level, int asym)
        {
            _trackLoading = true;
            try
            {
                int safeMode = ProfileStore.ClampCalibration(mode);
                if (safeMode == (int)TrackingMode.Asymmetric && !CalibrationService.SupportsAsymmetric(ActivePid()))
                    safeMode = (int)TrackingMode.Smart;
                _trackMode = safeMode;
                _trackLevel = MouseProtocol.ClampTrackingLevel(level);
                _trackAsym = MouseProtocol.ClampTrackingLevel(asym);
                SelectTrackingMode(_trackMode);
                DevicePage.TrackingLevelSlider.Value = _trackLevel;
                DevicePage.TrackingAsymSlider.Value = _trackAsym;
            }
            catch { }
            finally { _trackLoading = false; }
            UpdateTrackingLabels();
            UpdateTrackingPanels();
        }


        private void ApplyTrackingSupportToUi(bool supported, bool asymmetric)
        {
            try
            {
                if (DevicePage.TrackingGroup == null) return;
                int mode = SelectedTrackingMode();
                _trackLoading = true;
                try
                {
                    RebuildTrackingModeCombo(asymmetric);
                    SelectTrackingMode(mode);
                    bool hasDevice = _active != null;
                    DevicePage.TrackingModeCombo.IsEnabled = supported && hasDevice;
                    DevicePage.TrackingLevelSlider.IsEnabled = supported && hasDevice;
                    DevicePage.TrackingAsymSlider.IsEnabled = supported && asymmetric && hasDevice;
                }
                finally { _trackLoading = false; }
                UpdateTrackingPanels();
                UpdateTrackingLabels();
            }
            catch { }
        }


        private void SyncTrackingUi(DeviceSpec spec)
        {
            try
            {
                if (DevicePage.TrackingGroup == null) return;
                bool supported = CalibrationService.IsSupported(ActivePid());
                bool asymmetric = CalibrationService.SupportsAsymmetric(ActivePid());
                int mode = 0;
                int level = 1;
                int asym = 1;
                var p = CurrentSlotProfile();
                if (p != null)
                {
                    mode = p.CalMode;
                    level = p.CalLevel;
                    asym = p.CalAsym;
                }
                if (_profileSlot < 1 && LoadTrackingFromStore(ActivePid(), out int sm, out int sl, out int sa))
                {
                    mode = sm;
                    level = sl;
                    asym = sa;
                }
                ApplyTrackingValuesToUi(mode, level, asym);
                ApplyTrackingSupportToUi(supported, asymmetric);
            }
            catch { }
        }


        private void RefreshTrackingLanguage()
        {
            try
            {
                if (DevicePage.TrackingGroup == null) return;
                DevicePage.TrackingGroupTitle.Text = LanguageService.Get("group.tracking");
                var trackingTip = DevicePage.TrackingHelpIcon.ToolTip as ToolTip;
                if (trackingTip != null)
                    trackingTip.Content = LanguageService.Get("tracking.description");
                DevicePage.TrackingModeLabel.Text = LanguageService.Get("tracking.mode");
                DevicePage.TrackingLevelLabel.Text = LanguageService.Get("tracking.distance");
                DevicePage.TrackingAsymLabel.Text = LanguageService.Get("tracking.landing");
                DevicePage.TrackingLowLabel.Text = LanguageService.Get("tracking.low");
                DevicePage.TrackingMidLabel.Text = LanguageService.Get("tracking.medium");
                DevicePage.TrackingHighLabel.Text = LanguageService.Get("tracking.high");
                DevicePage.TrackingAsymLowLabel.Text = LanguageService.Get("tracking.low");
                DevicePage.TrackingAsymMidLabel.Text = LanguageService.Get("tracking.medium");
                DevicePage.TrackingAsymHighLabel.Text = LanguageService.Get("tracking.high");

                var spec = DeviceSpecs.Get(ActivePid());
                bool supported = CalibrationService.IsSupported(ActivePid());
                bool asymmetric = CalibrationService.SupportsAsymmetric(ActivePid());
                ApplyTrackingSupportToUi(supported, asymmetric);
            }
            catch { }
        }


        internal void TrackingModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_trackLoading) return;
            UpdateTrackingPanels();
            UpdateTrackingLabels();
            RequestAutoApply(false);
        }


        internal void TrackingLevelSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_trackLoading) return;
            UpdateTrackingLabels();
            RequestAutoApply(false);
        }


        internal void TrackingAsymSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_trackLoading) return;
            UpdateTrackingLabels();
            RequestAutoApply(false);
        }


        private async Task ApplyTrackingFromUiAsync()
        {
            var dev = _active;
            if (dev == null) return;
            var spec = DeviceSpecs.Get(dev.Pid);
            if (!CalibrationService.IsSupported(dev.Pid)) return;
            if (_calBusy) { _calPending = true; return; }

            int mode = SelectedTrackingMode();
            int level = MouseProtocol.ClampTrackingLevel((int)Math.Round(DevicePage.TrackingLevelSlider.Value));
            int landing = MouseProtocol.ClampTrackingLevel((int)Math.Round(DevicePage.TrackingAsymSlider.Value));
            if (mode == (int)TrackingMode.Asymmetric && !CalibrationService.SupportsAsymmetric(dev.Pid)) mode = (int)TrackingMode.Smart;

            string pid = dev.Pid ?? string.Empty;
            string sig = TrackingSignature(pid, mode, level, landing);
            if (string.Equals(sig, _calLastKey, StringComparison.Ordinal)) return;
            if (mode == (int)TrackingMode.Off && string.IsNullOrEmpty(_calLastKey)) return;

            _calBusy = true;
            int tid = spec.Tid;
            bool verified = false;
            OpResult result = OpResult.Failed;
            try
            {
                await Task.Run(() =>
                {
                    if (_closed) return;
                    result = CalibrationService.Apply(pid, tid, (TrackingMode)mode, level, landing, out verified);
                });
            }
            catch { result = OpResult.Failed; }
            finally { _calBusy = false; }

            if (_closed) return;

            if (result == OpResult.Ok)
            {
                _trackMode = mode;
                _trackLevel = level;
                _trackAsym = landing;
                _calLastKey = TrackingSignature(pid, mode, level, landing);
                SaveTrackingToStore(pid, mode, level, landing);
                try { SaveUiProfileToSlot(); } catch { }
                Log(LanguageService.GetLog("log.tracking_ok"));
            }
            else if (result == OpResult.NotSupported)
            {
                ApplyTrackingValuesToUi(_trackMode, _trackLevel, _trackAsym);
                Log(LanguageService.GetLog("log.tracking_fail"));
            }
            else
            {
                ApplyTrackingValuesToUi(_trackMode, _trackLevel, _trackAsym);
                Log(LanguageService.GetLog("log.tracking_fail"));
            }

            if (_calPending && !_closed)
            {
                _calPending = false;
                _ = ApplyTrackingFromUiAsync();
            }
        }


        private async Task ReapplyTrackingAsync(UsbDevice dev)
        {
            try
            {
                if (dev == null || _closed) return;
                string pid = dev.Pid ?? string.Empty;
                var spec = DeviceSpecs.Get(pid);
                if (!CalibrationService.IsSupported(dev.Pid)) return;

                int mode = 0;
                int level = 0;
                int landing = 0;
                var p = CurrentSlotProfile();
                bool have = false;
                if (p != null)
                {
                    mode = p.CalMode;
                    level = p.CalLevel;
                    landing = p.CalAsym;
                    have = true;
                }
                if (_profileSlot < 1 && LoadTrackingFromStore(pid, out int sm, out int sl, out int sa))
                {
                    mode = sm;
                    level = sl;
                    landing = sa;
                    have = true;
                }
                if (!have) return;
                if (mode == (int)TrackingMode.Asymmetric && !CalibrationService.SupportsAsymmetric(pid)) mode = (int)TrackingMode.Smart;

                string sig = TrackingSignature(pid, mode, level, landing);
                if (string.Equals(sig, _calLastKey, StringComparison.Ordinal)) return;
                if (mode == (int)TrackingMode.Off && string.IsNullOrEmpty(_calLastKey)) return;

                int tid = spec.Tid;
                bool verified = false;
                OpResult result = OpResult.Failed;
                await Task.Run(() =>
                {
                    if (_closed) return;
                    result = CalibrationService.Apply(pid, tid, (TrackingMode)mode, level, landing, out verified);
                });
                if (_closed) return;
                if (result == OpResult.Ok)
                    _calLastKey = sig;
            }
            catch { }
        }

    }
}

