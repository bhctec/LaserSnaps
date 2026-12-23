using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using LaserSnaps;
using LaserSnaps.Services;
using LaserSnaps.Services.Device;
using LaserSnaps.Services.Input;
using LaserSnaps.Services.Lighting;
using LaserSnaps.Services.Storage;
using LaserSnaps.Shell;

namespace LaserSnaps.Pages
{
    public partial class SettingsPage : UserControl, IPage
    {
        internal MainWindow Shell;

        public SettingsPage()
            : this(null)
        {
        }

        internal SettingsPage(MainWindow shell)
        {
            Shell = shell;
            InitializeComponent();
            FixOsdPositionRowBackground();
            LangCombo.AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(LangCombo_PreviewMouseLeftButtonDown), true);
            LangCombo.AddHandler(PreviewKeyDownEvent, new KeyEventHandler(LangCombo_PreviewKeyDown), true);
            try { SyncUpdateSettings(); } catch { }
        }
    }

    public partial class SettingsPage
    {
        private void FixOsdPositionRowBackground()
        {
            try
            {
                DependencyObject current = OsdPositionCombo;
                while (current != null)
                {
                    var border = current as Border;
                    if (border != null)
                    {
                        border.SetResourceReference(Border.BackgroundProperty, "SettingsRowBg");
                        return;
                    }
                    current = LogicalTreeHelper.GetParent(current);
                }
            }
            catch { }
        }

        private static readonly int[] OsdDurationOptions = { 500, 750, 1000, 1500, 2000, 3000, 5000 };
        private static readonly string[] OsdPositionOptions =
        {
            "center", "center_left", "center_right", "top", "bottom",
            "top_left", "top_right", "bottom_left", "bottom_right"
        };
        private bool _langComboLoading;
        private List<KeyValuePair<string, string>> _langItems;
        private ICollectionView _langView;
        private string _langQuery = string.Empty;
        private string _langSelectedName = string.Empty;
        private bool _themeComboLoading;
        private bool _autostartLoading;
        private bool _updateLoading;
        private bool _osdComboLoading;
        private bool _osdPosComboLoading;
        private bool _activated;

        public void OnActivated()
        {
            try
            {
                if (_activated) return;
                _activated = true;
                RefreshAboutPage();
            }
            catch { }
        }

        public void OnDeactivated() { }

        public void RefreshTexts()
        {
            if (!_activated) return;
            try { RefreshAboutPage(); } catch { }
        }
        internal void LoadOsdDuration()
        {
            try
            {
                int ms = 750;
                try { int.TryParse(GeneralStore.Get("OSD_DURATION_MS", "750"), out ms); } catch { ms = 750; }
                Shell.OsdDurationMs = NormalizeOsdDuration(ms);
            }
            catch { Shell.OsdDurationMs = 750; }
            try
            {
                string pos = GeneralStore.Get("OSD_POSITION", "center");
                if (Array.IndexOf(OsdPositionOptions, pos) < 0) pos = "center";
                Shell.OsdPosition = pos;
            }
            catch { Shell.OsdPosition = "center"; }
        }

        private static int NormalizeOsdDuration(int ms)
        {
            int best = OsdDurationOptions[0];
            int bestDiff = int.MaxValue;
            foreach (int option in OsdDurationOptions)
            {
                int diff = Math.Abs(option - ms);
                if (diff < bestDiff) { bestDiff = diff; best = option; }
            }
            return best;
        }

        private void BuildOsdDurationCombo()
        {
            try
            {
                if (OsdDurationCombo == null) return;
                _osdComboLoading = true;
                try
                {
                    OsdDurationCombo.Items.Clear();
                    string unit = LanguageService.Get("settings.osd_unit");
                    ComboBoxItem selected = null;
                    foreach (int ms in OsdDurationOptions)
                    {
                        var item = new ComboBoxItem();
                        item.Content = (ms / 1000.0).ToString("0.##") + " " + unit;
                        item.Tag = ms.ToString();
                        OsdDurationCombo.Items.Add(item);
                        if (ms == Shell.OsdDurationMs) selected = item;
                    }
                    OsdDurationCombo.SelectedItem = selected ?? (OsdDurationCombo.Items.Count > 0 ? OsdDurationCombo.Items[0] : null);
                }
                finally { _osdComboLoading = false; }
            }
            catch { }
        }

        internal void OsdDurationCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_osdComboLoading) return;
            try
            {
                var item = (OsdDurationCombo != null ? OsdDurationCombo.SelectedItem : null) as ComboBoxItem;
                int ms;
                if (item == null || item.Tag == null || !int.TryParse(item.Tag.ToString(), out ms)) return;
                Shell.OsdDurationMs = NormalizeOsdDuration(ms);
                try { GeneralStore.Set("OSD_DURATION_MS", Shell.OsdDurationMs.ToString()); } catch { }
                Shell.UpdateOsdDuration();
            }
            catch { }
        }

        private void BuildOsdPositionCombo()
        {
            try
            {
                if (OsdPositionCombo == null) return;
                _osdPosComboLoading = true;
                try
                {
                    OsdPositionCombo.Items.Clear();
                    ComboBoxItem selected = null;
                    foreach (string pos in OsdPositionOptions)
                    {
                        var item = new ComboBoxItem();
                        item.Content = LanguageService.Get("settings.osd_pos." + pos);
                        item.Tag = pos;
                        OsdPositionCombo.Items.Add(item);
                        if (string.Equals(pos, Shell.OsdPosition, StringComparison.OrdinalIgnoreCase)) selected = item;
                    }
                    OsdPositionCombo.SelectedItem = selected ?? (OsdPositionCombo.Items.Count > 0 ? OsdPositionCombo.Items[0] : null);
                }
                finally { _osdPosComboLoading = false; }
            }
            catch { }
        }

        internal void OsdPositionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_osdPosComboLoading) return;
            try
            {
                var item = (OsdPositionCombo != null ? OsdPositionCombo.SelectedItem : null) as ComboBoxItem;
                string pos = item != null && item.Tag != null ? item.Tag.ToString() : null;
                if (string.IsNullOrEmpty(pos) || Array.IndexOf(OsdPositionOptions, pos) < 0) return;
                Shell.OsdPosition = pos;
                try { GeneralStore.Set("OSD_POSITION", pos); } catch { }
                Shell.UpdateOsdPosition();
                int dpi = Shell.UiDpi;
                if (dpi <= 0) dpi = MouseSettingsService.DefaultDpi;
                Shell.ShowDpiOsd(dpi, Shell.CurrentProfileNote());
            }
            catch { }
        }

        private void BuildLangCombo()
        {
            try
            {
                if (LangCombo == null) return;
                _langComboLoading = true;
                _langItems = LanguageService.Available();
                _langQuery = string.Empty;
                _langView = CollectionViewSource.GetDefaultView(_langItems);
                _langView.Filter = FilterLangItem;
                LangCombo.ItemsSource = _langView;
                LangCombo.DisplayMemberPath = "Value";
                LangCombo.SelectedValuePath = "Key";
                LangCombo.SelectedValue = LanguageService.UsesSystemDefault
                    ? LanguageService.SystemCode
                    : LanguageService.Current;
                if (LangCombo.SelectedIndex < 0 && _langItems.Count > 0) LangCombo.SelectedIndex = 0;
                _langSelectedName = SelectedLangName();
                LangCombo.Text = _langSelectedName;
            }
            catch { }
            finally { _langComboLoading = false; }
        }

        private string SelectedLangName()
        {
            object selected = LangCombo != null ? LangCombo.SelectedItem : null;
            if (selected is KeyValuePair<string, string>)
                return ((KeyValuePair<string, string>)selected).Value ?? string.Empty;
            return string.Empty;
        }

        private void SyncLangText()
        {
            string name = SelectedLangName();
            if (name.Length == 0) return;
            _langSelectedName = name;
            SetLangText(name);
        }

        private void SetLangText(string name)
        {
            try
            {
                if (LangCombo == null || name.Length == 0) return;
                _langComboLoading = true;
                try { LangCombo.Text = name; }
                finally { _langComboLoading = false; }
            }
            catch { }
        }

        private void SelectLangFromQuery()
        {
            try
            {
                if (LangCombo == null || _langView == null || _langQuery.Length == 0) return;
                object match = null;
                object fallback = null;
                foreach (object entry in _langView)
                {
                    var kv = (KeyValuePair<string, string>)entry;
                    if (string.Equals(kv.Key, LanguageService.SeparatorCode, StringComparison.Ordinal)) continue;
                    if (string.Equals(kv.Value, _langQuery, StringComparison.CurrentCultureIgnoreCase))
                    {
                        match = entry;
                        break;
                    }
                    if (string.Equals(kv.Key, LanguageService.SystemCode, StringComparison.OrdinalIgnoreCase)) continue;
                    if (fallback == null
                        && (CompareContains(kv.Value, _langQuery, CultureInfo.InvariantCulture.CompareInfo)
                            || (kv.Key ?? string.Empty).StartsWith(_langQuery, StringComparison.OrdinalIgnoreCase)))
                        fallback = entry;
                }
                object target = match ?? fallback;
                if (target != null) LangCombo.SelectedItem = target;
            }
            catch { }
        }

        private bool FilterLangItem(object item)
        {
            var kv = (KeyValuePair<string, string>)item;
            if (string.Equals(kv.Key, LanguageService.SystemCode, StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(kv.Key, LanguageService.SeparatorCode, StringComparison.OrdinalIgnoreCase)) return _langQuery.Length == 0;
            if (string.Equals(kv.Key, LanguageService.DefaultCode, StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(kv.Key, LanguageService.Current, StringComparison.OrdinalIgnoreCase)) return true;
            if (_langQuery.Length == 0) return true;
            if (CompareContains(kv.Value, _langQuery, CultureInfo.InvariantCulture.CompareInfo)) return true;
            return (kv.Key ?? string.Empty).StartsWith(_langQuery, StringComparison.OrdinalIgnoreCase);
        }

        internal void LangCombo_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_langComboLoading) return;
            try
            {
                string text = LangCombo != null ? (LangCombo.Text ?? string.Empty).Trim() : string.Empty;
                string selectedName = SelectedLangName();
                if (selectedName.Length == 0) selectedName = _langSelectedName;
                _langQuery = (text.Length == 0 || string.Equals(text, selectedName, StringComparison.CurrentCultureIgnoreCase))
                    ? string.Empty
                    : text;
                if (_langQuery.Length > 0 && LangCombo.SelectedIndex >= 0)
                {
                    _langComboLoading = true;
                    try { LangCombo.SelectedIndex = -1; }
                    finally { _langComboLoading = false; }
                }
                if (_langView != null) _langView.Refresh();
                if (LangCombo != null && text.Length > 0 && !string.Equals(LangCombo.Text, text, StringComparison.Ordinal))
                {
                    _langComboLoading = true;
                    try { LangCombo.Text = text; }
                    finally { _langComboLoading = false; }
                }
                if (_langQuery.Length > 0 && LangCombo != null) LangCombo.IsDropDownOpen = true;
            }
            catch { }
        }

        internal void LangCombo_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (LangCombo == null || LangCombo.IsDropDownOpen) return;
                var box = LangCombo.Template.FindName("PART_EditableTextBox", LangCombo) as TextBox;
                var source = e.OriginalSource as DependencyObject;
                if (box == null || source == null) return;
                if (source != box && !box.IsAncestorOf(source)) return;
                LangCombo.IsDropDownOpen = true;
            }
            catch { }
        }

        internal void LangCombo_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            try
            {
                if (LangCombo == null || string.IsNullOrEmpty(e.Text)) return;
                var box = LangCombo.Template.FindName("PART_EditableTextBox", LangCombo) as TextBox;
                if (box == null) return;
                if (!string.Equals(box.Text, _langSelectedName, StringComparison.CurrentCultureIgnoreCase)) return;
                box.Text = e.Text;
                box.CaretIndex = box.Text.Length;
                e.Handled = true;
            }
            catch { }
        }

        internal void LangCombo_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            try
            {
                if (e.Key == Key.Escape)
                {
                    ResetLangFilter();
                    if (LangCombo != null) LangCombo.IsDropDownOpen = false;
                    e.Handled = true;
                }
                else if (e.Key == Key.Enter)
                {
                    SelectLangFromQuery();
                    if (LangCombo != null) LangCombo.IsDropDownOpen = false;
                    e.Handled = true;
                }
            }
            catch { }
        }

        internal void LangCombo_DropDownClosed(object sender, EventArgs e)
        {
            ResetLangFilter();
            CollapseLangSelection();
        }

        private void CollapseLangSelection()
        {
            try
            {
                if (LangCombo == null) return;
                var box = LangCombo.Template.FindName("PART_EditableTextBox", LangCombo) as TextBox;
                if (box == null) return;
                int length = box.Text != null ? box.Text.Length : 0;
                box.Select(length, 0);
            }
            catch { }
        }

        private void ResetLangFilter()
        {
            try
            {
                _langComboLoading = true;
                _langQuery = string.Empty;
                if (_langView != null) _langView.Refresh();
                if (LangCombo != null)
                {
                    if (LangCombo.SelectedIndex < 0)
                        LangCombo.SelectedValue = LanguageService.UsesSystemDefault
                            ? LanguageService.SystemCode
                            : LanguageService.Current;
                    string name = SelectedLangName();
                    if (name.Length > 0) _langSelectedName = name;
                    LangCombo.Text = _langSelectedName;
                }
            }
            catch { }
            finally { _langComboLoading = false; }
        }

        private static bool CompareContains(string text, string query, CompareInfo compare)
        {
            if (string.IsNullOrEmpty(text)) return false;
            try { return compare.IndexOf(text, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0; }
            catch { return false; }
        }

        private void BuildThemeCombo()
        {
            try
            {
                if (ThemeCombo == null) return;
                _themeComboLoading = true;
                try
                {
                    ThemeCombo.Items.Clear();
                    ComboBoxItem selected = null;
                    string[] values = { ThemeService.System, ThemeService.Dark, ThemeService.Light };
                    foreach (string value in values)
                    {
                        var item = new ComboBoxItem();
                        item.Content = LanguageService.Get("settings.theme." + value);
                        item.Tag = value;
                        ThemeCombo.Items.Add(item);
                        if (string.Equals(value, ThemeService.Preference, StringComparison.OrdinalIgnoreCase))
                            selected = item;
                    }
                    ThemeCombo.SelectedItem = selected ?? (ThemeCombo.Items.Count > 0 ? ThemeCombo.Items[0] : null);
                }
                finally { _themeComboLoading = false; }
            }
            catch { }
        }

        internal void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_themeComboLoading) return;
            try
            {
                var item = ThemeCombo != null ? ThemeCombo.SelectedItem as ComboBoxItem : null;
                string value = item != null && item.Tag != null ? item.Tag.ToString() : null;
                if (string.IsNullOrEmpty(value)) return;
                ThemeService.Set(value);
            }
            catch { }
        }

        private void SyncAutoStartCheck()
        {
            try
            {
                if (AutoStartCheck == null) return;
                _autostartLoading = true;
                try { StartupService.EnsureCurrent(); } catch { }
                bool on = false;
                try { on = StartupService.IsEnabled(); } catch { on = false; }
                try { AutoStartCheck.IsChecked = on; } catch { }
            }
            catch { }
            finally { _autostartLoading = false; }
        }

        internal void AutoStartCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (_autostartLoading) return;
            try
            {
                bool want = AutoStartCheck != null && AutoStartCheck.IsChecked == true;
                bool ok = false;
                try { ok = StartupService.SetEnabled(want); } catch { ok = false; }

                if (!ok)
                {
                    try
                    {
                        _autostartLoading = true;
                        try { AutoStartCheck.IsChecked = StartupService.IsEnabled(); }
                        catch { }
                    }
                    catch { }
                    finally { _autostartLoading = false; }
                    Shell.Log(LanguageService.GetLog("settings.autostart_fail"));
                }
            }
            catch { }
        }

        private static readonly int[] UpdateIntervalOptions = { 6, 12, 24, 72, 168 };

        private void SyncUpdateSettings()
        {
            try
            {
                if (UpdateAutoCheck == null) return;
                _updateLoading = true;
                try
                {
                    bool on = UpdateAutoEnabled();
                    UpdateAutoCheck.IsChecked = on;
                    BuildUpdateIntervalCombo();
                    if (UpdateIntervalCombo != null) UpdateIntervalCombo.IsEnabled = on;
                }
                finally { _updateLoading = false; }
            }
            catch { }
        }

        private static bool UpdateAutoEnabled()
        {
            try { return !string.Equals(GeneralStore.Get("UPDATE_AUTO", "1"), "0", StringComparison.Ordinal); }
            catch { return true; }
        }

        private static int NormalizeUpdateInterval(int hours)
        {
            int best = UpdateIntervalOptions[0];
            int bestDiff = int.MaxValue;
            foreach (int option in UpdateIntervalOptions)
            {
                int diff = Math.Abs(option - hours);
                if (diff < bestDiff) { bestDiff = diff; best = option; }
            }
            return best;
        }

        private static string IntervalKey(int hours)
        {
            if (hours == 6) return "update.interval_6h";
            if (hours == 12) return "update.interval_12h";
            if (hours == 72) return "update.interval_3d";
            if (hours == 168) return "update.interval_7d";
            return "update.interval_24h";
        }

        private void BuildUpdateIntervalCombo()
        {
            try
            {
                if (UpdateIntervalCombo == null) return;
                _updateLoading = true;
                try
                {
                    int hours = 24;
                    try { int.TryParse(GeneralStore.Get("UPDATE_INTERVAL_HOURS", "24"), out hours); } catch { hours = 24; }
                    hours = NormalizeUpdateInterval(hours);
                    UpdateIntervalCombo.Items.Clear();
                    ComboBoxItem selected = null;
                    foreach (int option in UpdateIntervalOptions)
                    {
                        var item = new ComboBoxItem();
                        item.Content = LanguageService.Get(IntervalKey(option));
                        item.Tag = option.ToString(CultureInfo.InvariantCulture);
                        UpdateIntervalCombo.Items.Add(item);
                        if (option == hours) selected = item;
                    }
                    UpdateIntervalCombo.SelectedItem = selected ?? (UpdateIntervalCombo.Items.Count > 0 ? UpdateIntervalCombo.Items[0] : null);
                }
                finally { _updateLoading = false; }
            }
            catch { }
        }

        internal void UpdateAutoCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (_updateLoading) return;
            try
            {
                bool on = UpdateAutoCheck != null && UpdateAutoCheck.IsChecked == true;
                try { GeneralStore.Set("UPDATE_AUTO", on ? "1" : "0"); } catch { }
                if (UpdateIntervalCombo != null) UpdateIntervalCombo.IsEnabled = on;
                if (on) { try { Services.Update.UpdateAuto.ApplySettings(); } catch { } }
            }
            catch { }
        }

        internal void UpdateIntervalCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updateLoading) return;
            try
            {
                var item = (UpdateIntervalCombo != null ? UpdateIntervalCombo.SelectedItem : null) as ComboBoxItem;
                int hours;
                if (item == null || item.Tag == null || !int.TryParse(item.Tag.ToString(), out hours)) return;
                try
                {
                    GeneralStore.Set("UPDATE_INTERVAL_HOURS",
                        NormalizeUpdateInterval(hours).ToString(CultureInfo.InvariantCulture));
                }
                catch { }
                try { Services.Update.UpdateAuto.ApplySettings(); } catch { }
            }
            catch { }
        }

        internal void LangCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_langComboLoading || (Shell != null && Shell.LanguageLoading)) return;
            try
            {
                object selected = LangCombo != null ? LangCombo.SelectedItem : null;
                string code = selected is KeyValuePair<string, string>
                    ? ((KeyValuePair<string, string>)selected).Key
                    : (LangCombo != null ? LangCombo.SelectedValue as string : null);
                if (string.IsNullOrEmpty(code) || code == LanguageService.SeparatorCode) return;
                bool systemDefault = string.Equals(code, LanguageService.SystemCode, StringComparison.OrdinalIgnoreCase);
                bool sameLanguage = !systemDefault
                    && string.Equals(code, LanguageService.Current, StringComparison.OrdinalIgnoreCase);
                if ((systemDefault && LanguageService.UsesSystemDefault)
                    || (sameLanguage && !LanguageService.UsesSystemDefault))
                {
                    SyncLangText();
                    return;
                }
                if (!LanguageService.Load(code)) return;
                _langSelectedName = SelectedLangName();
                if (_langSelectedName.Length > 0) SetLangText(_langSelectedName);
                LanguageService.SaveSelected(code);
                if (Shell != null) Shell.ApplyLanguage();
            }
            catch { }
        }

        internal void RefreshAboutPage()
        {
            try
            {
                if (AboutTitleText != null) AboutTitleText.Text = "LaserSnaps";
                if (AboutSubtitleText != null) AboutSubtitleText.Text = LanguageService.Get("app.developer");
                try
                {
                    if (AboutVersionText != null)
                    {
                        var asm = System.Reflection.Assembly.GetExecutingAssembly();
                        string ver = null;
                        try
                        {
                            var attrs = asm.GetCustomAttributes(
                                typeof(System.Reflection.AssemblyFileVersionAttribute), false);
                            if (attrs != null && attrs.Length > 0)
                                ver = ((System.Reflection.AssemblyFileVersionAttribute)attrs[0]).Version;
                        }
                        catch { ver = null; }
                        if (string.IsNullOrEmpty(ver))
                        {
                            try { ver = asm.GetName().Version.ToString(3); }
                            catch { ver = asm.GetName().Version.ToString(); }
                        }
                        AboutVersionText.Text = "v" + ver;
                    }
                }
                catch { }
                if (AboutBodyText != null) AboutBodyText.Text = LanguageService.Get("about.body");
                if (LicenseButton != null) LicenseButton.Content = LanguageService.Get("about.license");
                Shell.SyncTrayTexts();
                if (LangTitleText != null) LangTitleText.Text = LanguageService.Get("menu.language");
                if (ThemeTitleText != null) ThemeTitleText.Text = LanguageService.Get("settings.theme");
                if (AutoStartTitleText != null) AutoStartTitleText.Text = LanguageService.Get("settings.autostart");
                if (UpdateAutoTitleText != null) UpdateAutoTitleText.Text = LanguageService.Get("settings.updates");
                if (OsdTitleText != null) OsdTitleText.Text = LanguageService.Get("settings.osd");
                if (OsdPositionTitleText != null) OsdPositionTitleText.Text = LanguageService.Get("settings.osd_pos");
                if (LogButton != null) LogButton.Content = LanguageService.Get("log.button");
                SyncAutoStartCheck();
                if (_activated)
                {
                    BuildLangCombo();
                    BuildThemeCombo();
                    BuildOsdDurationCombo();
                    BuildOsdPositionCombo();
                    SyncUpdateSettings();
                }
            }
            catch { }
        }

        private void LicenseButton_Click(object sender, RoutedEventArgs e)
        {
            try { Dialogs.LicenseDialog.ShowNotice(Window.GetWindow(this)); } catch { }
        }

        private void AboutLink_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
        {
            e.Handled = true;
            try
            {
                Uri uri = e.Uri;
                if (uri == null || !uri.IsAbsoluteUri) return;
                if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)) return;
                if (!string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)) return;
                var start = new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri);
                start.UseShellExecute = true;
                System.Diagnostics.Process.Start(start);
            }
            catch { }
        }

        private void LogButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (LogButton != null) LogButton.IsEnabled = false;

                var runtime = CaptureRuntimeState();
                string path = string.Empty;
                try { path = DiagnosticLog.WriteReport(runtime); }
                catch (Exception ex) { try { DiagnosticLog.Error("Log", ex); } catch { } }

                if (!string.IsNullOrEmpty(path) && System.IO.File.Exists(path))
                {
                    try { Shell.Log(LanguageService.FormatLog("log.saved", path)); } catch { }
                    try
                    {
                        System.Diagnostics.Process.Start(
                            "explorer.exe", "/select,\"" + path + "\"");
                    }
                    catch { }
                }
                else
                {
                    try { Shell.Log(LanguageService.GetLog("log.fail")); } catch { }
                }
            }
            catch (Exception ex)
            {
                try { DiagnosticLog.Error("Log", ex); } catch { }
                try { Shell.Log(LanguageService.GetLog("log.fail")); } catch { }
            }
            finally
            {
                if (LogButton != null) LogButton.IsEnabled = true;
            }
        }

        private List<KeyValuePair<string, string>> CaptureRuntimeState()
        {
            var list = new List<KeyValuePair<string, string>>();
            try
            {
                string pid = string.Empty;
                var dev = Shell != null ? Shell.ActiveDevice : null;
                try { pid = Shell != null ? Shell.ActivePid() : string.Empty; } catch { }
                Add(list, "Device.VID", "1532");
                Add(list, "Device.PID", pid);
                Add(list, "Device.Known", DeviceSpecs.Has(pid) ? "yes" : "no");
                Add(list, "Device.Count", Shell != null ? Shell.DeviceCount.ToString() : "0");
                if (dev != null)
                {
                    Add(list, "Device.Model", dev.GuessModel);
                    Add(list, "Device.IsMouse", dev.IsMouse ? "yes" : "no");
                    Add(list, "Device.Functions", dev.FunctionCount.ToString());
                    Add(list, "Device.Firmware", dev.Firmware);
                    Add(list, "Device.HardwareOk", dev.HardwareOk ? "yes" : "no");
                    Add(list, "Device.HwDpi", dev.HwDpi.ToString());
                    Add(list, "Device.HwHz", dev.HwHz.ToString());
                    Add(list, "Device.HwStages", dev.HwStages != null ? dev.HwStages.Count.ToString() : "0");
                    Add(list, "Device.HwActive", dev.HwActive.ToString());
                }

                var spec = DeviceSpecs.Get(pid);
                if (spec != null)
                {
                    Add(list, "Spec.Model", spec.Model);
                    Add(list, "Spec.MaxDpi", spec.MaxDpi.ToString());
                    Add(list, "Spec.TransactionId", spec.Tid.ToString());
                    Add(list, "Spec.PollingV2", spec.PollV2.ToString());
                    Add(list, "Spec.PollingHz", JoinInts(spec.Hz));
                    Add(list, "Spec.Buttons", spec.ButtonIds != null ? spec.ButtonIds.Count.ToString() : "0");
                    Add(list, "Spec.ButtonIds", spec.ButtonIds != null ? string.Join(",", spec.ButtonIds.ToArray()) : string.Empty);
                    Add(list, "Spec.Lighting", spec != null
                        ? (LightingSupport.Zones(spec, pid, dev == null || dev.IsMouse).Count > 0
                            ? LightingSupport.Zones(spec, pid, dev == null || dev.IsMouse).Count + " zones"
                            : "not supported")
                        : "unknown");
                    Add(list, "Spec.Calibration", CalibrationService.IsSupported(pid)
                        ? (CalibrationService.SupportsAsymmetric(pid) ? "smart+asymmetric" : "smart") : "unsupported");
                }

                int slots = 0;
                try { slots = ProfileStore.ListSlots(pid).Count; } catch { }
                Add(list, "Profile.Slots", slots.ToString());
                Add(list, "Profile.ActiveSlot", Shell != null ? Shell.CurrentProfileSlot.ToString() : "0");
                Add(list, "Profile.BuiltInSaved", ProfileStore.HasBuiltIn(pid) ? "yes" : "no");
                Add(list, "Profile.LegacyFile", ProfileStore.Exists(pid) ? "yes" : "no");

                try
                {
                    var buttonMap = Shell != null && Shell.ButtonMap != null
                        ? Shell.ButtonMap : MouseButtons.Defaults();
                    ButtonReport.Capture(pid, dev, spec, buttonMap);
                }
                catch { }
                Add(list, "Settings.ButtonsPreset", MouseButtonsLabel());
            }
            catch { }
            return list;
        }

        private static string MouseButtonsLabel()
        {
            try { return string.Join(",", MouseButtons.Order); }
            catch { return string.Empty; }
        }

        private static string JoinInts(int[] values)
        {
            try { return values == null ? string.Empty : string.Join(",", Array.ConvertAll(values, v => v.ToString())); }
            catch { return string.Empty; }
        }

        private static void Add(List<KeyValuePair<string, string>> list, string key, string value)
        {
            try
            {
                if (list == null || string.IsNullOrEmpty(key)) return;
                list.Add(new KeyValuePair<string, string>(key, value ?? string.Empty));
            }
            catch { }
        }
    }
}


