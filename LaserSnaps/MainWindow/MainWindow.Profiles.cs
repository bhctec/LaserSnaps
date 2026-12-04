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

        private string SlotKey(string pid)
        {
            try { return "LAST_PROFILE_" + (pid ?? string.Empty).Trim().ToUpperInvariant(); }
            catch { return "LAST_PROFILE_"; }
        }


        private void RememberSlot(string pid, int slot)
        {
            try
            {
                if (string.IsNullOrEmpty(pid)) return;
                GeneralStore.Set(SlotKey(pid), Math.Max(0, Math.Min(ProfileStore.MaxProfileSlots, slot)).ToString());
            }
            catch { }
        }


        private int ResolveStartupSlot(string pid)
        {
            try
            {
                if (string.IsNullOrEmpty(pid)) return 0;
                var have = ProfileStore.ListSlots(pid);
                int n;
                if (int.TryParse(GeneralStore.Get(SlotKey(pid), string.Empty), out n)
                    && n >= 1 && n <= ProfileStore.MaxProfileSlots && have.Contains(n)) return n;
            }
            catch { }
            return 0;
        }


        internal ProfileStore.Profile CurrentSlotProfile()
        {
            try
            {
                if (_profileSlot >= 1)
                {
                    var s = ProfileStore.LoadSlot(ActivePid(), _profileSlot);
                    if (s != null) return s;
                }
                else
                {
                    var builtIn = ProfileStore.LoadBuiltIn(ActivePid());
                    if (builtIn != null) return builtIn;
                    if (ProfileStore.ListSlots(ActivePid()).Count == 0 && ProfileStore.Exists(ActivePid()))
                        return ProfileStore.Load(ActivePid());
                }
            }
            catch { }
            return ProfileStore.DefaultBuiltIn();
        }


        private bool ProfileHasOwnStages()
        {
            try
            {
                string pid = ActivePid();
                if (string.IsNullOrEmpty(pid)) return false;
                var p = _profileSlot >= 1
                    ? ProfileStore.LoadSlot(pid, _profileSlot)
                    : ProfileStore.LoadBuiltIn(pid);
                return p != null && p.Stages != null && p.Stages.Count > 0;
            }
            catch { return false; }
        }


        private void AdoptStoredProfileName(ProfileStore.Profile p, string pid, int slot)
        {
            if (p == null) return;
            try
            {
                var cur = slot >= 1 ? ProfileStore.LoadSlot(pid, slot) : ProfileStore.LoadBuiltIn(pid);
                if (cur != null && !string.IsNullOrEmpty(cur.Name))
                {
                    p.Name = cur.Name;
                    return;
                }
            }
            catch { }
            p.Name = slot >= 1 ? NextLaserName(pid) : string.Empty;
        }


        private string BuiltInDisplayName(string pid)
        {
            try
            {
                var p = ProfileStore.LoadBuiltIn(pid);
                string nm = p != null ? ProfileStore.SanitizeProfileName(p.Name) : string.Empty;
                if (!string.IsNullOrEmpty(nm)) return nm;
            }
            catch { }
            return LanguageService.Get("profile.builtin");
        }


        private bool HasStoredProfile(string pid)
        {
            try
            {
                return ProfileStore.ListSlots(pid).Count > 0 || ProfileStore.Exists(pid) || ProfileStore.HasBuiltIn(pid);
            }
            catch { return false; }
        }


        private bool IsFreshDefaultProfile()
        {
            try { return _profileSlot == 0 && !HasStoredProfile(ActivePid()); }
            catch { return false; }
        }


        internal ProfileStore.LightingProfile CurrentSlotLighting()
        {
            try
            {

                if (_profileSlot < 1)
                {
                    try
                    {
                        var last = ProfileStore.LoadLastLighting(ActivePid());
                        if (last != null) return last;
                    }
                    catch { }
                }
                var p = CurrentSlotProfile();
                if (p != null && p.Lighting != null) return ProfileStore.SanitizeLighting(p.Lighting);
            }
            catch { }
            return ProfileStore.LightingDefaults();
        }


        private bool HasStoredLighting(string pid)
        {
            try
            {
                if (string.IsNullOrEmpty(pid)) return false;
                if (_profileSlot >= 1)
                {
                    try { return ProfileStore.LoadSlot(pid, _profileSlot) != null; }
                    catch { return false; }
                }
                if (ProfileStore.ListSlots(pid).Count == 0
                    && (ProfileStore.HasLastLighting(pid) || ProfileStore.HasLedLines(pid)))
                    return true;
            }
            catch { }
            return false;
        }


        private ProfileStore.LightingProfile BuildLightingProfile()
        {
            var lp = ProfileStore.LightingDefaults();
            try
            {
                foreach (var kv in _lightColors) lp.Colors[kv.Key] = LightingColors.ToHex(kv.Value);
                lp.Effect = _lightEffect;
                lp.Speed = _lightSpeed;
                lp.Bright = _lightBright;
                lp.IdleMin = _lightIdle;
            }
            catch { }
            return lp;
        }


        private ProfileStore.Profile BuildUiProfile()
        {
            var p = new ProfileStore.Profile();
            try
            {
                p.Stages = new List<int>(_stages ?? new List<int>());
                p.StageNames = new List<string>(_stageNames ?? new List<string>());
                p.Active = _stageActive;
                p.Dpi = ReadCurrentDpi();
                p.Hz = CurrentHz();
                p.CalMode = ProfileStore.ClampCalibration(_trackMode);
                p.CalLevel = ProfileStore.ClampCalibration(_trackLevel);
                p.CalAsym = ProfileStore.ClampCalibration(_trackAsym);
                try { p.Buttons = new Dictionary<string, string>(_buttonMap ?? MouseButtons.Defaults(), StringComparer.OrdinalIgnoreCase); }
                catch { p.Buttons = MouseButtons.Defaults(); }
                p.Lighting = BuildLightingProfile();
            }
            catch { }
            return p;
        }


        private int EnsureUserSlot()
        {
            try
            {
                if (_profileSlot >= 1 && _profileSlot <= ProfileStore.MaxProfileSlots) return _profileSlot;
                string pid = ActivePid();
                var have = ProfileStore.ListSlots(pid);
                for (int n = 1; n <= ProfileStore.MaxProfileSlots; n++)
                {
                    if (!have.Contains(n)) return n;
                }
                return 0;
            }
            catch { return _profileSlot; }
        }


        private string NextLaserName(string pid)
        {
            try
            {
                var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (int n in ProfileStore.ListSlots(pid))
                {
                    try
                    {
                        var sp = ProfileStore.LoadSlot(pid, n);
                        if (sp != null && !string.IsNullOrEmpty(sp.Name)) taken.Add(sp.Name.Trim());
                    }
                    catch { }
                }
                if (!taken.Contains("LaserProfile")) return "LaserProfile";
                for (int i = 2; i < 100; i++)
                {
                    string c = "LaserProfile " + i;
                    if (!taken.Contains(c)) return c;
                }
                return "LaserProfile";
            }
            catch { return "LaserProfile"; }
        }


        private bool SaveCurrentProfile(Action<ProfileStore.Profile> mutate = null)
        {
            try
            {
                string pid = ActivePid();
                if (string.IsNullOrEmpty(pid)) return false;

                if (_profileSlot < 1)
                {
                    var builtIn = BuildUiProfile();
                    if (mutate != null) mutate(builtIn);
                    AdoptStoredProfileName(builtIn, pid, 0);
                    return ProfileStore.SaveBuiltIn(pid, builtIn);
                }
                int slot = EnsureUserSlot();
                if (slot < 1)
                {
                    Log(LanguageService.FormatLog("profile.full", ProfileStore.MaxProfileSlots));
                    return false;
                }
                var p = BuildUiProfile();
                if (mutate != null) mutate(p);
                AdoptStoredProfileName(p, pid, slot);
                if (!ProfileStore.SaveSlot(pid, slot, p)) return false;
                if (slot != _profileSlot)
                {
                    _profileSlot = slot;
                    Log(LanguageService.FormatLog("profile.created", p.Name));
                }
                RememberSlot(pid, slot);
                RebuildProfileCombo();
                return true;
            }
            catch { return false; }
        }


        private bool SaveUiProfileToSlot()
        {
            return SaveCurrentProfile();
        }


        private readonly object _dpiSaveLock = new object();
        private int _dpiSaveGen;


        private void SaveDpiStateDeferred()
        {
            try
            {
                if (_closed) return;
                string pid = ActivePid();
                if (string.IsNullOrEmpty(pid)) return;
                int slot = _profileSlot;

                var p = BuildUiProfile();
                int gen = ++_dpiSaveGen;

                _ = Task.Run(() =>
                {
                    try
                    {
                        lock (_dpiSaveLock)
                        {
                            if (gen != _dpiSaveGen) return;
                            if (slot < 1)
                            {
                                AdoptStoredProfileName(p, pid, 0);
                                ProfileStore.SaveBuiltIn(pid, p);
                                return;
                            }
                            AdoptStoredProfileName(p, pid, slot);
                            ProfileStore.SaveSlot(pid, slot, p);
                        }
                    }
                    catch { }
                });
            }
            catch { }
        }


        private bool SaveLightingToSlot(ProfileStore.LightingProfile lp)
        {
            return SaveCurrentProfile(p => p.Lighting = ProfileStore.SanitizeLighting(lp));
        }


        internal void PersistLighting()
        {
            try
            {
                string pid = ActivePid();
                if (string.IsNullOrEmpty(pid)) return;
                var lp = BuildLightingProfile();
                if (!SaveLightingToSlot(lp)) return;
                if (_profileSlot < 1)
                {
                    try { ProfileStore.SaveLastLighting(pid, lp); } catch { }
                }
            }
            catch { }
        }


        internal void PersistLightingDeferred()
        {
            try
            {
                if (_closed) return;
                var lp = BuildLightingProfile();
                string pid = ActivePid();
                if (string.IsNullOrEmpty(pid)) return;
                int slot = _profileSlot;
                _ = Task.Run(() => PersistLightingSnapshot(pid, slot, lp));
            }
            catch { }
        }


        private static void PersistLightingSnapshot(string pid, int slot, ProfileStore.LightingProfile lp)
        {
            try
            {
                if (lp == null) return;
                if (string.IsNullOrEmpty(pid)) return;
                if (slot >= 1)
                {
                    var p = ProfileStore.LoadSlot(pid, slot);
                    if (p == null) return;
                    p.Lighting = ProfileStore.SanitizeLighting(lp);
                    ProfileStore.SaveSlot(pid, slot, p);
                }
                else
                {
                    try { ProfileStore.SaveLastLighting(pid, lp); } catch { }
                }
            }
            catch { }
        }


        internal bool SaveButtonsToSlot()
        {
            return SaveCurrentProfile();
        }


        internal bool SaveCalibrationProfile()
        {
            try
            {
                string pid = ActivePid();
                if (string.IsNullOrEmpty(pid)) return false;
                return ProfileStore.SaveCalibration(pid, BuildUiProfile());
            }
            catch { return false; }
        }


        private void LoadSlotIntoUi(int slot, bool fromActivation = false)
        {
            try
            {
                string pid = ActivePid();
                if (slot < 0 || slot > ProfileStore.MaxProfileSlots) slot = 0;
                if (slot >= 1 && !ProfileStore.ListSlots(pid).Contains(slot)) slot = 0;
                _profileSlot = slot;
                var p = CurrentSlotProfile();
                DiagnosticLog.Info("profile loaded: pid=" + pid + " slot=" + slot
                    + " dpi=" + p.Dpi + " hz=" + p.Hz
                    + " stages=" + (p.Stages != null ? p.Stages.Count : 0));
                SetStages(p.Stages, p.StageNames);
                _stageActive = Math.Max(0, Math.Min(p.Active, _stages.Count - 1));

                if (p.Dpi >= MouseSettingsService.MinDpi && p.Dpi <= MouseSettingsService.MaxDpi)
                    SnapStageToDpi(p.Dpi);
                _currentDpi = _stages[_stageActive];
                if (fromActivation)
                {
                    try { RestoreLastDpiSelection(); } catch { }
                }
                try { RememberDpiSelection(); } catch { }
                RunSuppressed(() => DevicePage.HzCombo.SelectedItem = NearestHz(p.Hz));
                ApplyButtonMap(p.Buttons);
                RefreshLighting();
                try { SyncTrackingUi(DeviceSpecs.Get(pid)); } catch { }
                RefreshStageUi();
                SyncHwTexts();
                ShowDetail(_active);
                try { ApplyOnboardStagesToUi(); } catch { }
                RememberSlot(pid, slot);
                RebuildProfileCombo();
            }
            catch { }
        }


        private void DiscardUnsavedUiChanges()
        {
            try
            {
                if (_discarding) return;
                _discarding = true;
                if (System.ComponentModel.DesignerProperties.GetIsInDesignMode(this)) return;
                var p = CurrentSlotProfile();
                if (p == null) return;
                try
                {
                    SetStages(p.Stages, p.StageNames);
                    if (_stages != null && _stages.Count > 0)
                    {
                        _stageActive = Math.Max(0, Math.Min(p.Active, _stages.Count - 1));
                        if (p.Dpi >= MouseSettingsService.MinDpi && p.Dpi <= MouseSettingsService.MaxDpi)
                            SnapStageToDpi(p.Dpi);
                        _currentDpi = _stages[_stageActive];
                        RunSuppressed(() => DevicePage.HzCombo.SelectedItem = NearestHz(p.Hz));
                    }
                }
                catch { }
                try { ApplyButtonMap(p.Buttons); } catch { }
                try { RefreshLighting(); } catch { }
                try { RefreshStageUi(); } catch { }
                try { SyncHwTexts(); } catch { }
                try { LightingPage?.ClearSliderDrag(); } catch { }
            }
            catch { }
            finally { try { _discarding = false; } catch { } }
        }


        private void RebuildProfileCombo()
        {
            try
            {
                if (DevicePage.ProfileCombo == null) return;
                _profileLoading = true;
                DevicePage.ProfileCombo.Items.Clear();
                var b = new ComboBoxItem();
                b.Content = BuiltInDisplayName(ActivePid());
                b.Tag = 0;
                DevicePage.ProfileCombo.Items.Add(b);
                foreach (int n in ProfileStore.ListSlots(ActivePid()))
                {
                    var item = new ComboBoxItem();
                    ProfileStore.Profile sp = null;
                    try { sp = ProfileStore.LoadSlot(ActivePid(), n); } catch { }
                    item.Content = ProfileStore.SlotDisplayName(sp, n);
                    item.Tag = n;
                    DevicePage.ProfileCombo.Items.Add(item);
                }
                foreach (ComboBoxItem item in DevicePage.ProfileCombo.Items)
                {
                    if (item.Tag is int t && t == _profileSlot) { DevicePage.ProfileCombo.SelectedItem = item; break; }
                }
                if (DevicePage.ProfileCombo.SelectedItem == null && DevicePage.ProfileCombo.Items.Count > 0)
                    DevicePage.ProfileCombo.SelectedIndex = 0;
                try { if (DevicePage.ProfileDeleteButton != null) DevicePage.ProfileDeleteButton.IsEnabled = !string.IsNullOrEmpty(ActivePid()); } catch { }
                try { if (DevicePage.ProfileRenameButton != null) DevicePage.ProfileRenameButton.IsEnabled = !string.IsNullOrEmpty(ActivePid()); } catch { }
            }
            catch { }
            finally { _profileLoading = false; }
        }


        internal async void ProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_profileLoading) return;
            try
            {
                var item = (DevicePage.ProfileCombo != null ? DevicePage.ProfileCombo.SelectedItem : null) as ComboBoxItem;
                if (item == null || !(item.Tag is int)) return;
                int slot = (int)item.Tag;
                if (slot == _profileSlot) return;
                try { SaveCurrentProfile(); } catch { }
                LoadSlotIntoUi(slot);
                ProfileStore.Profile p = null;
                try { p = CurrentSlotProfile(); } catch { }
                Log(LanguageService.FormatLog("profile.loaded", ProfileStore.SlotDisplayName(p, slot)));

                try { await DoHardwareWriteAsync(ReadCurrentDpi(), CurrentHz()); } catch { }
                _ = ReapplyTrackingAsync(_active);
            }
            catch { }
        }


        internal void ProfileAddButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string pid = ActivePid();
                var have = ProfileStore.ListSlots(pid);
                int free = 0;
                for (int n = 1; n <= ProfileStore.MaxProfileSlots; n++)
                {
                    if (!have.Contains(n)) { free = n; break; }
                }
                if (free < 1)
                {
                    Log(LanguageService.FormatLog("profile.full", ProfileStore.MaxProfileSlots));
                    return;
                }
                var p = BuildUiProfile();
                p.Name = NextLaserName(pid);
                if (!ProfileStore.SaveSlot(pid, free, p)) return;
                _profileSlot = free;
                RememberSlot(pid, free);
                RebuildProfileCombo();
                Log(LanguageService.FormatLog("profile.created", p.Name));
            }
            catch { }
        }


        internal void ProfileDeleteButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_profileSlot < 1)
                {
                    var confirm = MessageBox.Show(
                        Window.GetWindow(DevicePage),
                        LanguageService.Get("profile.reset_confirm"),
                        LanguageService.Get("profile.reset_title"),
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);
                    if (confirm != MessageBoxResult.Yes) return;
                    ResetDefaultProfile();
                    return;
                }
                string pid = ActivePid();
                int deleted = _profileSlot;
                if (!ProfileStore.DeleteSlot(pid, deleted)) return;
                Log(LanguageService.FormatLog("profile.deleted", deleted));

                var remaining = ProfileStore.ListSlots(pid);
                if (remaining.Count == 0)
                {
                    LoadSlotIntoUi(0);
                    return;
                }

                int next = remaining[0];
                foreach (int n in remaining)
                {
                    if (n > deleted) { next = n; break; }
                }
                LoadSlotIntoUi(next);
            }
            catch { }
        }


        internal void ResetDefaultProfile()
        {
            try
            {
                string pid = ActivePid();
                if (string.IsNullOrEmpty(pid)) return;

                ProfileStore.ClearBuiltIn(pid);
                ProfileStore.Clear(pid);
                ProfileStore.ClearSlots(pid);
                ProfileStore.ClearCalibration(pid);
                try { MacroStore.ClearAll(); } catch { }
                try { LaserSnaps.Services.Storage.CustomColors.Clear(); } catch { }

                _profileSlot = 0;
                _stages = new List<int>(DefaultStages);
                _stageNames = new List<string>();
                _stageActive = 0;
                _currentDpi = MouseSettingsService.DefaultDpi;
                try { ApplySpec(DeviceSpecs.Get(pid)); } catch { }
                try { SaveTrackingToStore(pid, 0, 1, 1); } catch { }
                try { RememberSlot(pid, 0); } catch { }
                try { GeneralStore.Set(LastDpiKey(pid), MouseSettingsService.DefaultDpi.ToString()); } catch { }
                try { GeneralStore.Set("DEVNAME_" + pid, string.Empty); } catch { }
                try
                {
                    if (_active != null) _active.CustomName = string.Empty;
                    if (DevicePage.DeviceCombo != null) DevicePage.DeviceCombo.Items.Refresh();
                }
                catch { }
                try { ButtonsView?.ResetDeviceOverrides(pid); } catch { }
                try { ButtonsView?.RefreshMacrosUi(); } catch { }
                ButtonMap = MouseButtons.Defaults();
                try { this.CustomColors = new List<string>(); } catch { }
                try { LightColors.Clear(); } catch { }
                try { RefreshLighting(); } catch { }

                SaveCurrentProfile();
                LoadSlotIntoUi(0);
                RequestAutoApply(true);
                Log(LanguageService.GetLog("profile.reset_done"));
            }
            catch { }
        }


        internal void RenameProfile()
        {
            try
            {
                string pid = ActivePid();
                if (string.IsNullOrEmpty(pid)) return;
                int slot = _profileSlot;
                var p = slot >= 1 ? ProfileStore.LoadSlot(pid, slot) : ProfileStore.LoadBuiltIn(pid);
                if (p == null) p = BuildUiProfile();

                string initial = slot >= 1
                    ? ProfileStore.SlotDisplayName(p, slot)
                    : BuiltInDisplayName(pid);
                string name = Pages.TextPromptDialog.Show(
                    Window.GetWindow(DevicePage),
                    LanguageService.Get("profile.rename_title"),
                    string.Empty,
                    initial);
                if (name == null) return;

                name = ProfileStore.SanitizeProfileName(name);
                if (string.IsNullOrEmpty(name)) return;
                if (string.Equals(name, p.Name, StringComparison.Ordinal)) return;
                p.Name = name;
                bool ok = slot >= 1
                    ? ProfileStore.SaveSlot(pid, slot, p)
                    : ProfileStore.SaveBuiltIn(pid, p);
                if (!ok) return;
                RebuildProfileCombo();
                Log(LanguageService.FormatLog("profile.renamed", p.Name));
            }
            catch { }
        }


        private void MigrateLegacyProfile(string pid)
        {
            try
            {
                if (string.IsNullOrEmpty(pid)) return;
                if (ProfileStore.ListSlots(pid).Count > 0) return;
                if (!ProfileStore.Exists(pid)) return;
                ProfileStore.Profile legacy = null;
                try { legacy = ProfileStore.Load(pid); } catch { }
                if (legacy == null) return;
                if (ProfileStore.IsDefault(legacy))
                {
                    try { ProfileStore.Clear(pid); } catch { }
                    return;
                }
                legacy.Name = NextLaserName(pid);
                if (!ProfileStore.SaveSlot(pid, 1, legacy)) return;
                try { ProfileStore.Clear(pid); } catch { }
            }
            catch { }
        }


        private int MatchSlotByDpi(string pid, int dpi)
        {
            try
            {
                if (dpi <= 0 || string.IsNullOrEmpty(pid)) return -1;
                foreach (int n in ProfileStore.ListSlots(pid))
                {
                    if (n == _profileSlot) continue;
                    ProfileStore.Profile sp = null;
                    try { sp = ProfileStore.LoadSlot(pid, n); } catch { }
                    if (sp != null && sp.Dpi == dpi) return n;
                }
            }
            catch { }
            return -1;
        }


        internal bool FollowProfileByHwDpi(string pid, int read)
        {
            try
            {
                if (_closed || _hwBusy) return false;
                if (string.IsNullOrEmpty(pid) || !string.Equals(ActivePid(), pid, StringComparison.OrdinalIgnoreCase)) return false;
                int m = MatchSlotByDpi(pid, read);
                if (m < 1 || m == _profileSlot) return false;
                try
                {
                    var dev = _active;
                    if (dev != null) dev.HwDpi = read;
                }
                catch { }
                LoadSlotIntoUi(m);
                ProfileStore.Profile p = null;
                try { p = ProfileStore.LoadSlot(pid, m); } catch { }
                Log(LanguageService.FormatLog("profile.follow", ProfileStore.SlotDisplayName(p, m)));
                return true;
            }
            catch { }
            return false;
        }


        private int MatchSlotByTable(string pid, List<int> table, int active1Based)
        {
            try
            {
                if (string.IsNullOrEmpty(pid) || table == null || table.Count < 1) return -1;
                if (active1Based < 1 || active1Based > table.Count) return -1;
                foreach (int n in ProfileStore.ListSlots(pid))
                {
                    if (n == _profileSlot) continue;
                    ProfileStore.Profile sp = null;
                    try { sp = ProfileStore.LoadSlot(pid, n); } catch { continue; }
                    if (sp == null || sp.Stages == null || sp.Stages.Count < table.Count) continue;
                    bool same = true;
                    for (int i = 0; i < table.Count; i++)
                    {
                        if (sp.Stages[i] != table[i]) { same = false; break; }
                    }
                    if (same) return n;
                }
            }
            catch { }
            return -1;
        }


        private void FollowTableSlot(string pid, int slot, int deviceActive)
        {
            try
            {
                if (_closed || _hwBusy) return;
                if (string.IsNullOrEmpty(pid) || !string.Equals(ActivePid(), pid, StringComparison.OrdinalIgnoreCase)) return;
                LoadSlotIntoUi(slot);
                try
                {
                    if (_stages != null && _stages.Count > 0 && deviceActive >= 1 && deviceActive <= _stages.Count)
                    {
                        _stageActive = deviceActive - 1;
                        _currentDpi = _stages[_stageActive];
                        try { RememberDpiSelection(); } catch { }
                        if (_profileSlot >= 1) SaveUiProfileToSlot();
                        RefreshStageUi();
                        SyncHwTexts();
                        try { ApplyOnboardStagesToUi(); } catch { }
                    }
                }
                catch { }
                ProfileStore.Profile p = null;
                try { p = ProfileStore.LoadSlot(pid, slot); } catch { }
                Log(LanguageService.FormatLog("profile.follow", ProfileStore.SlotDisplayName(p, slot)));
            }
            catch { }
        }


        internal void AdoptHardwareDpi(int rx)
        {
            try
            {
                if (_closed) return;
                var dev = _active;
                if (dev == null) return;
                if (rx < MouseSettingsService.MinDpi || rx > MouseSettingsService.MaxDpi) return;
                if (_stages == null || _stages.Count == 0)
                {
                    bool firstChange = _currentDpi != rx;
                    _currentDpi = rx;
                    if (firstChange) try { RememberDpiSelectionDeferred(); } catch { }
                    SyncDpiValue();
                    return;
                }

                bool stagesChanged = false;

                if (!_stageEditing && _profileSlot == 0 && !ProfileHasOwnStages()
                    && dev.HwStages != null && dev.HwStages.Count > 0)
                {
                    var hwStages = new List<int>(dev.HwStages.Count);
                    foreach (int d in dev.HwStages)
                        hwStages.Add(Math.Max(MouseSettingsService.MinDpi, Math.Min(_dpiMax, d)));

                    bool same = _stages.Count == hwStages.Count;
                    if (same)
                    {
                        for (int i = 0; i < _stages.Count; i++)
                        {
                            if (_stages[i] != hwStages[i]) { same = false; break; }
                        }
                    }
                    if (!same)
                    {
                        _stages = hwStages;
                        _stageNames = new List<string>(hwStages.Count);
                        stagesChanged = true;
                    }
                }

                int idx = _stages.IndexOf(rx);
                bool exact = idx >= 0;
                if (!exact)
                {
                    idx = 0;
                    int best = Math.Abs(_stages[0] - rx);
                    for (int i = 1; i < _stages.Count; i++)
                    {
                        int d = Math.Abs(_stages[i] - rx);
                        if (d < best) { best = d; idx = i; }
                    }
                }
                int prevActive = _stageActive;
                int prevDpi = _currentDpi;
                _stageActive = Math.Max(0, Math.Min(idx, _stages.Count - 1));
                _currentDpi = rx;

                bool dpiChanged = prevDpi != rx || _stageActive != prevActive;
                if (dpiChanged)
                {
                    try { RememberDpiSelectionDeferred(); } catch { }
                    if (exact && _profileSlot >= 1) SaveDpiStateDeferred();
                }
                if (stagesChanged) RebuildStages();
                else if (dpiChanged) RefreshStageSelection();
                SyncDpiValue();
            }
            catch { }
        }


        private void MaybeFollowHardwareProfile()
        {
            try
            {
                if (_closed || _hwBusy) return;
                var dev = _active;
                if (dev == null || !dev.HardwareOk || string.IsNullOrEmpty(dev.Pid)) return;
                string pid = dev.Pid;
                int tid = DeviceSpecs.Get(pid).Tid;
                int known;
                try { known = dev.HwDpi; } catch { return; }
                _ = Task.Run(() =>
                {
                    try
                    {
                        int rx, unused;
                        if (!MouseProtocol.TryGetDpi(pid, tid, out rx, out unused)) return;
                        if (_closed || rx <= 0) return;
                        if (rx != _currentDpi)
                        {

                            bool isNew = (rx != known);
                            try { dev.HwDpi = rx; } catch { }
                            if (!isNew) return;
                            int m = MatchSlotByDpi(pid, rx);
                            bool follow = (m >= 1 && m != _profileSlot);

                            int tm = -1;
                            int tra = 0;
                            if (!follow)
                            {
                                try
                                {
                                    int a2;
                                    List<int> s2;
                                    if (MouseProtocol.TryGetDpiStages(pid, tid, out a2, out s2)
                                        && s2 != null && s2.Count > 0)
                                    {
                                        tra = a2;
                                        try { dev.HwStages = s2; dev.HwActive = a2; } catch { }
                                        tm = MatchSlotByTable(pid, s2, a2);
                                    }
                                }
                                catch { tm = -1; }
                            }
                            bool tableFollow = (tm >= 1 && tm != _profileSlot);
                            Dispatcher.BeginInvoke(new Action(() =>
                            {
                                try
                                {
                                    if (_closed) return;
                                    if (follow) FollowProfileByHwDpi(pid, rx);
                                    else if (tableFollow) FollowTableSlot(pid, tm, tra);
                                    else AdoptHardwareDpi(rx);
                                }
                                catch { }
                            }));
                            return;
                        }

                        int ra;
                        List<int> rs;
                        if (!MouseProtocol.TryGetDpiStages(pid, tid, out ra, out rs)
                            || rs == null || rs.Count < 1) return;
                        if (_closed) return;
                        bool hadTable = false;
                        bool sameTable = false;
                        try
                        {
                            var ks = dev.HwStages;
                            int ka = dev.HwActive;
                            hadTable = (ks != null && ks.Count > 0 && ka >= 1 && ka <= ks.Count);
                            if (hadTable)
                            {
                                sameTable = (ka == ra && ks.Count == rs.Count);
                                if (sameTable)
                                {
                                    for (int i = 0; i < rs.Count; i++)
                                    {
                                        if (ks[i] != rs[i]) { sameTable = false; break; }
                                    }
                                }
                            }
                            dev.HwStages = rs;
                            dev.HwActive = ra;
                        }
                        catch { return; }

                        if (!hadTable || sameTable) return;

                        int tm0 = MatchSlotByTable(pid, rs, ra);
                        if (tm0 >= 1 && tm0 != _profileSlot)
                        {
                            int fslot = tm0;
                            int fact = ra;
                            Dispatcher.BeginInvoke(new Action(() =>
                            {
                                try
                                {
                                    if (_closed) return;
                                    FollowTableSlot(pid, fslot, fact);
                                }
                                catch { }
                            }));
                            return;
                        }
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            try
                            {
                                if (_closed) return;
                                try { ApplyOnboardStagesToUi(); } catch { }
                                try { SyncHwTexts(); } catch { }
                            }
                            catch { }
                        }));
                    }
                    catch { }
                });
            }
            catch { }
        }

    }
}


