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

        private void SnapStageToDpi(int dpi)
        {
            try
            {
                if (_stages == null || _stages.Count == 0) return;
                int best = 0;
                int bestDiff = Math.Abs(_stages[0] - dpi);
                for (int i = 1; i < _stages.Count; i++)
                {
                    int d = Math.Abs(_stages[i] - dpi);
                    if (d < bestDiff) { bestDiff = d; best = i; }
                }
                _stageActive = best;
            }
            catch { }
        }


        private void HealStageSelection()
        {
            try
            {
                if (_stages == null || _stages.Count == 0) return;
                _stageActive = Math.Max(0, Math.Min(_stageActive, _stages.Count - 1));
                int dpi = Math.Max(MouseSettingsService.MinDpi, Math.Min(_dpiMax, _currentDpi));
                SnapStageToDpi(dpi);
                _stageActive = Math.Max(0, Math.Min(_stageActive, _stages.Count - 1));
                _currentDpi = _stages[_stageActive];
            }
            catch { }
        }


        private string LastDpiKey(string pid)
        {
            try { return "LAST_DPI_" + (pid ?? string.Empty).Trim().ToUpperInvariant(); }
            catch { return "LAST_DPI_"; }
        }


        private int _lastDpiMemGen;


        internal int UiDpi
        {
            get { try { return ReadCurrentDpi(); } catch { return 0; } }
        }


        private void RememberDpiSelection()
        {
            try
            {
                string pid = ActivePid();
                if (string.IsNullOrEmpty(pid)) return;
                int dpi = Math.Max(MouseSettingsService.MinDpi, Math.Min(_dpiMax, _currentDpi));
                try { GeneralStore.Set(LastDpiKey(pid), dpi.ToString()); } catch { }
            }
            catch { }
        }


        private void RememberDpiSelectionDeferred()
        {
            try
            {
                string pid = ActivePid();
                if (string.IsNullOrEmpty(pid)) return;
                int dpi = Math.Max(MouseSettingsService.MinDpi, Math.Min(_dpiMax, _currentDpi));
                string key = LastDpiKey(pid);
                int gen = ++_lastDpiMemGen;
                _ = Task.Run(() =>
                {
                    try
                    {
                        if (gen != _lastDpiMemGen) return;
                        GeneralStore.Set(key, dpi.ToString());
                    }
                    catch { }
                });
            }
            catch { }
        }


        private bool RestoreLastDpiSelection()
        {
            try
            {
                if (_hwBusy || _hwPending) return false;
                if (DpiIntentDpi > 0
                    && DpiIntentDpi != _currentDpi
                    && (DateTime.UtcNow - DpiIntentAt).TotalSeconds < 3.0)
                    return false;
                string pid = ActivePid();
                if (string.IsNullOrEmpty(pid) || _stages == null || _stages.Count == 0) return false;
                int v;
                if (!int.TryParse(GeneralStore.Get(LastDpiKey(pid), string.Empty), out v)) return false;
                if (v < MouseSettingsService.MinDpi || v > _dpiMax) return false;
                int idx = _stages.IndexOf(v);
                if (idx < 0) return false;
                if (_stageActive == idx && _currentDpi == v) return false;
                _stageActive = idx;
                _currentDpi = v;
                return true;
            }
            catch { return false; }
        }


        private bool SyncBuiltInSelectionFromHardware(UsbDevice dev)
        {
            try
            {
                if (_profileSlot != 0 || dev == null || dev.HwDpi <= 0) return false;
                if (_stages == null || _stages.Count == 0) return false;
                int hw = Math.Max(MouseSettingsService.MinDpi, Math.Min(_dpiMax, dev.HwDpi));
                if (_currentDpi == hw && _stages[_stageActive] == hw) return false;
                _currentDpi = hw;
                SnapStageToDpi(_currentDpi);
                _stageActive = Math.Max(0, Math.Min(_stageActive, _stages.Count - 1));
                _currentDpi = _stages[_stageActive];
                return true;
            }
            catch { return false; }
        }


        private string StageDisplayName(int index)
        {
            try
            {
                if (index >= 0 && index < _stageNames.Count && !string.IsNullOrEmpty(_stageNames[index]))
                    return _stageNames[index];
            }
            catch { }
            return (index + 1).ToString();
        }


        private void SetStages(List<int> stages, List<string> names)
        {
            try
            {
                var pairs = new List<KeyValuePair<int, string>>();
                if (stages != null)
                {
                    for (int i = 0; i < stages.Count && pairs.Count < MaxStages; i++)
                    {
                        int c = Math.Max(MouseSettingsService.MinDpi, Math.Min(_dpiMax, stages[i]));
                        string nm = (names != null && i < names.Count)
                            ? ProfileStore.SanitizeStageName(names[i]) : string.Empty;
                        bool dup = false;
                        foreach (var kv in pairs)
                        {
                            if (kv.Key == c) { dup = true; break; }
                        }
                        if (dup) continue;
                        pairs.Add(new KeyValuePair<int, string>(c, nm));
                    }
                }
                if (pairs.Count == 0)
                {
                    foreach (int v in DefaultStages)
                    {
                        if (v > _dpiMax) continue;
                        bool dup = false;
                        foreach (var kv in pairs)
                        {
                            if (kv.Key == v) { dup = true; break; }
                        }
                        if (dup) continue;
                        pairs.Add(new KeyValuePair<int, string>(v, string.Empty));
                    }
                }
                _stages = new List<int>(pairs.Count);
                _stageNames = new List<string>(pairs.Count);
                foreach (var kv in pairs) { _stages.Add(kv.Key); _stageNames.Add(kv.Value); }
            }
            catch { }
        }


        internal void RefreshStageUi()
        {
            try
            {
                if (_stageEditing) return;

                try { HealStageSelection(); } catch { }
                SyncDpiValue();
                RebuildStages();
            }
            catch { }
        }


        private void SyncDpiValue()
        {
            try
            {
                if (DevicePage.DpiValue == null) return;
                DevicePage.DpiValue.Text = ReadCurrentDpi() + " DPI";
            }
            catch { }
        }


        private void RebuildStages()
        {
            try
            {
                if (_stageEditing) return;
                if (DevicePage.StagePanel == null) return;
                if (_stages == null || _stages.Count == 0)
                {
                    _stages = new List<int>(DefaultStages);
                    _stageNames = new List<string>();

                    try { SnapStageToDpi(_currentDpi); } catch { _stageActive = 0; }
                    _stageActive = Math.Max(0, Math.Min(_stageActive, _stages.Count - 1));
                    try { _currentDpi = _stages[_stageActive]; } catch { }
                }
                _stageActive = Math.Max(0, Math.Min(_stageActive, _stages.Count - 1));
                DevicePage.StagePanel.Children.Clear();
                for (int i = 0; i < _stages.Count; i++)
                {
                    try { DevicePage.StagePanel.Children.Add(BuildStageItem(i)); }
                    catch { try { Log(LanguageService.GetLog("stages.invalid")); } catch { } }
                }
                try
                {
                    if (DevicePage.AddStageButton != null)
                    {
                        DevicePage.AddStageButton.IsEnabled = _stages.Count < MaxStages;
                        DevicePage.StagePanel.Children.Add(DevicePage.AddStageButton);
                    }
                }
                catch { }
            }
            catch { }
        }


        private void RefreshStageSelection()
        {
            try
            {
                if (_stageEditing) return;
                if (DevicePage.StagePanel == null) return;
                foreach (UIElement child in DevicePage.StagePanel.Children)
                {
                    var wrap = child as StackPanel;
                    if (wrap == null || !(wrap.Tag is int)) continue;
                    int index = (int)wrap.Tag;
                    bool selected = index == _stageActive;

                    TextBlock label = null;
                    Border border = null;
                    Button number = null;
                    foreach (UIElement e in wrap.Children)
                    {
                        var b = e as Border;
                        if (b == null) continue;
                        var tb = b.Child as TextBlock;
                        if (tb != null) { label = tb; continue; }
                        var btn = b.Child as Button;
                        if (btn != null) { border = b; number = btn; }
                    }

                    if (label != null)
                        label.FontWeight = selected ? FontWeights.Bold : FontWeights.Normal;
                    if (border != null)
                    {
                        border.Padding = selected ? new Thickness(1) : new Thickness(2);
                        border.BorderThickness = selected ? new Thickness(2) : new Thickness(1);
                        border.BorderBrush = selected
                            ? (TryFindResource("SelectionBorder") as Brush ?? Brushes.Gray)
                            : (TryFindResource("CardBorder") as Brush ?? Brushes.Gray);
                    }
                    if (number != null)
                        number.FontWeight = selected ? FontWeights.Bold : FontWeights.Normal;
                }
            }
            catch { }
        }


        private UIElement BuildStageItem(int index)
        {
            int dpi = _stages[index];
            bool selected = index == _stageActive;
            string name = StageDisplayName(index);
            var wrap = new StackPanel();
            wrap.Tag = index;
            wrap.Margin = new Thickness(0, 0, 4, 4);

            var slot = new Border();
            slot.Width = 44;
            slot.Height = 30;
            var lbl = new TextBlock();
            lbl.Text = name;
            try { lbl.ToolTip = name; } catch { }
            lbl.FontSize = 11;
            lbl.TextAlignment = TextAlignment.Center;
            lbl.TextWrapping = TextWrapping.Wrap;
            lbl.TextTrimming = TextTrimming.CharacterEllipsis;
            lbl.VerticalAlignment = VerticalAlignment.Bottom;
            try { lbl.Foreground = (TryFindResource("MutedFg") as Brush ?? Brushes.Gray); } catch { }
            if (selected) lbl.FontWeight = FontWeights.Bold;
            lbl.Tag = index;
            lbl.MouseLeftButtonDown += StageNameLabel_MouseDown;
            slot.Child = lbl;
            wrap.Children.Add(slot);
            var border = new Border();
            border.CornerRadius = new CornerRadius(8);

            border.Padding = selected ? new Thickness(1) : new Thickness(2);
            border.BorderThickness = selected ? new Thickness(2) : new Thickness(1);
            border.BorderBrush = selected
                ? (TryFindResource("SelectionBorder") as Brush ?? Brushes.Gray)
                : (TryFindResource("CardBorder") as Brush ?? Brushes.Gray);
            var num = new Button();
            string label = dpi.ToString();
            num.Content = label;
            num.Width = 44;
            num.Height = 56;
            num.FontSize = label.Length > 4 ? 10 : 13;
            num.Padding = new Thickness(2);
            num.Tag = index;
            num.Focusable = false;
            num.FocusVisualStyle = null;
            num.Click += StageSelect_Click;
            num.MouseDoubleClick += StageEdit_DoubleClick;
            if (selected) num.FontWeight = FontWeights.Bold;
            var cm = new ContextMenu();
            var del = new MenuItem();
            del.Header = LanguageService.Get("menu.delete");
            del.Tag = index;
            del.Padding = new Thickness(12, 8, 12, 8);
            del.MinWidth = 150;
            del.Click += StageDeleteMenu_Click;
            del.IsEnabled = _stages.Count > 1;
            cm.Items.Add(del);
            num.ContextMenu = cm;
            border.Child = num;
            wrap.Children.Add(border);
            return wrap;
        }


        private void StageNameLabel_MouseDown(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (e.ChangedButton != MouseButton.Left || e.ClickCount != 2) return;
                var lbl = sender as TextBlock;
                if (lbl == null || lbl.Tag == null) return;
                int index = (int)lbl.Tag;
                if (index < 0 || index >= _stages.Count) return;
                var slot = VisualTreeHelper.GetParent(lbl) as Border;
                if (slot == null || slot.Child != lbl) return;
                _stageEditing = true;
                var box = new TextBox();
                box.Text = (_stageNames != null && index < _stageNames.Count) ? (_stageNames[index] ?? string.Empty) : string.Empty;
                box.Width = 44;
                box.VerticalAlignment = VerticalAlignment.Bottom;
                box.FontSize = 11;
                box.MaxLength = 25;
                box.MaxLines = 1;
                box.Padding = new Thickness(1);
                box.VerticalContentAlignment = VerticalAlignment.Center;
                box.HorizontalContentAlignment = HorizontalAlignment.Center;
                StyleStageEditorBox(box);
                box.PreviewTextInput += (s, args) =>
                {
                    if (string.IsNullOrEmpty(args.Text)) { args.Handled = true; return; }
                    foreach (char c in args.Text)
                    {
                        if (!char.IsLetterOrDigit(c)) { args.Handled = true; return; }
                    }
                    try
                    {
                        var tb = s as TextBox;
                        string cur = tb == null ? string.Empty : (tb.Text ?? string.Empty);
                        int sel = tb == null ? 0 : Math.Max(0, tb.SelectionLength);
                        if (cur.Length - sel + args.Text.Length > 25) args.Handled = true;
                    }
                    catch { args.Handled = true; }
                };
                DataObject.AddPastingHandler(box, (s, args) =>
                {
                    try
                    {
                        if (!args.DataObject.GetDataPresent(typeof(string))) { args.CancelCommand(); return; }
                        string t = ((args.DataObject.GetData(typeof(string)) as string) ?? string.Empty).Trim();
                        if (t.Length == 0 || t.Length > 25) { args.CancelCommand(); return; }
                        foreach (char c in t)
                        {
                            if (!char.IsLetterOrDigit(c)) { args.CancelCommand(); return; }
                        }
                    }
                    catch { args.CancelCommand(); }
                });
                box.KeyDown += (s, args) =>
                {
                    if (args.Key == Key.Enter) { CommitStageName(index, box); args.Handled = true; }
                    else if (args.Key == Key.Escape) { _stageEditing = false; RefreshStageUi(); args.Handled = true; }
                };
                box.LostFocus += (s, args) => CommitStageName(index, box);
                slot.Child = box;
                box.Focus();
                box.SelectAll();
                e.Handled = true;
            }
            catch { _stageEditing = false; }
        }


        private void CommitStageName(int index, TextBox box)
        {
            _stageEditing = false;
            try
            {
                if (box == null) return;
                if (index < 0 || index >= _stages.Count) { RefreshStageUi(); return; }
                if (_stageNames == null) _stageNames = new List<string>();
                while (_stageNames.Count <= index) _stageNames.Add(string.Empty);
                _stageNames[index] = ProfileStore.SanitizeStageName(box.Text ?? string.Empty);
                SaveUiProfileToSlot();
                RefreshStageUi();
            }
            catch { }
        }


        private static bool IsStageDigits(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s)
                if (!char.IsDigit(c)) return false;
            return true;
        }


        private static void StyleStageEditorBox(TextBox box)
        {
            try { box.Background = FrozenBrush(Color.FromRgb(0x26, 0x4F, 0x78)); } catch { }
            try { box.Foreground = FrozenBrush(Colors.White); } catch { }
            try { box.CaretBrush = FrozenBrush(Colors.White); } catch { }
            try { box.SelectionBrush = FrozenBrush(Color.FromRgb(0x6F, 0xA8, 0xDC)); } catch { }
            try { box.SelectionTextBrush = FrozenBrush(Colors.Black); } catch { }
            try { box.BorderBrush = FrozenBrush(Color.FromRgb(0x6F, 0xA8, 0xDC)); } catch { }
            try { box.BorderThickness = new Thickness(0); } catch { }
        }


        private static Brush FrozenBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }


        private void StageEdit_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            try
            {
                var num = sender as Button;
                if (num == null || num.Tag == null) return;
                int index = (int)num.Tag;
                if (index < 0 || index >= _stages.Count) return;
                var border = VisualTreeHelper.GetParent(num) as Border;
                if (border == null) return;
                _stageEditing = true;
                var box = new TextBox();
                box.Text = _stages[index].ToString();
                box.Width = 44;
                box.Height = 56;
                box.Padding = new Thickness(1);
                Action fitBoxFont = () =>
                {
                    try
                    {
                        int len = (box.Text ?? string.Empty).Length;
                        box.FontSize = len > 4 ? 10 : (len == 4 ? 12 : 14);
                    }
                    catch { }
                };
                fitBoxFont();
                box.TextChanged += (s, args) =>
                {
                    try { fitBoxFont(); } catch { }
                };
                box.FontWeight = FontWeights.Bold;
                StyleStageEditorBox(box);
                box.MaxLength = 5;
                box.MaxLines = 1;
                box.VerticalContentAlignment = VerticalAlignment.Center;
                box.HorizontalContentAlignment = HorizontalAlignment.Center;
                box.PreviewTextInput += (s, args) =>
                {
                    if (!IsStageDigits(args.Text)) { args.Handled = true; return; }
                    try
                    {
                        var tb = s as TextBox;
                        string cur = tb == null ? string.Empty : (tb.Text ?? string.Empty);
                        int sel = tb == null ? 0 : Math.Max(0, tb.SelectionLength);
                        if (cur.Length - sel + args.Text.Length > 5) args.Handled = true;
                    }
                    catch { args.Handled = true; }
                };
                DataObject.AddPastingHandler(box, (s, args) =>
                {
                    try
                    {
                        if (!args.DataObject.GetDataPresent(typeof(string))) { args.CancelCommand(); return; }
                        string t = ((args.DataObject.GetData(typeof(string)) as string) ?? string.Empty).Trim();
                        if (t.Length == 0 || t.Length > 5 || !IsStageDigits(t)) args.CancelCommand();
                    }
                    catch { args.CancelCommand(); }
                });
                box.KeyDown += (s, args) =>
                {
                    if (args.Key == Key.Enter) { CommitStageEdit(border, index, box); args.Handled = true; }
                    else if (args.Key == Key.Escape) { _stageEditing = false; RefreshStageUi(); args.Handled = true; }
                };
                box.LostFocus += (s, args) => CommitStageEdit(border, index, box);
                border.Child = box;
                box.Focus();
                box.SelectAll();
                e.Handled = true;
            }
            catch { _stageEditing = false; }
        }


        private void CommitStageEdit(Border border, int index, TextBox box)
        {
            _stageEditing = false;
            try
            {
                if (border == null || box == null) return;
                if (index < 0 || index >= _stages.Count) { RefreshStageUi(); return; }
                string t = (box.Text ?? string.Empty).Trim();
                if (t.Length > 5) t = t.Substring(0, 5);
                int v = 0;
                bool wasActive = index == _stageActive;
                int oldActive = _stages[_stageActive];
                bool dup = false;
                bool ok = int.TryParse(t, out v);
                if (ok)
                {
                    v = Math.Max(MouseSettingsService.MinDpi, Math.Min(_dpiMax, v));
                    for (int i = 0; i < _stages.Count; i++)
                    {
                        if (i != index && _stages[i] == v) { dup = true; break; }
                    }
                }
                if (!ok || dup)
                {
                    RefreshStageUi();
                    Log(LanguageService.GetLog("stages.invalid"));
                    return;
                }
                _stages[index] = v;
                _stageActive = wasActive ? index : _stages.IndexOf(oldActive);
                if (_stageActive < 0) _stageActive = Math.Min(index, _stages.Count - 1);
                _stageActive = Math.Max(0, Math.Min(_stageActive, _stages.Count - 1));
                _currentDpi = _stages[_stageActive];
                RefreshStageUi();
                SaveUiProfileToSlot();
                RequestAutoApply(true);
            }
            catch { }
        }


        private void SelectStage(int index)
        {
            if (index < 0 || index >= _stages.Count) return;
            _stageActive = index;
            _currentDpi = _stages[index];
            BeginDpiIntent(_currentDpi);
            try { NoteAppDpiValue(_currentDpi); } catch { }
            RefreshStageUi();
            try { RememberDpiSelection(); } catch { }
            try { SaveUiProfileToSlot(); } catch { }
            RequestAutoApply(true);
        }

        internal void StepStage(int delta)
        {
            StepStage(delta, false);
        }

        internal void StepStageContinuous(int delta)
        {
            StepStage(delta, true);
        }

        private void StepStage(int delta, bool wrap)
        {
            try
            {
                if (_stages == null || _stages.Count < 2 || delta == 0) return;
                if (DpiStepBusy)
                {
                    _pendingStepDir = Math.Sign(delta);
                    _pendingStepWrap = wrap;
                    return;
                }
                int n = _stages.Count;
                int cur = _stages.IndexOf(_currentDpi);
                if (cur < 0)
                {
                    int hw = 0;
                    try { hw = ReadCurrentDpi(); } catch { }
                    cur = _stages.IndexOf(hw);
                }
                if (cur < 0)
                {
                    SnapStageToDpi(_currentDpi);
                    cur = _stageActive;
                }
                if (cur < 0 || cur >= n)
                    cur = Math.Max(0, Math.Min(_stageActive, n - 1));
                int idx = cur + delta;
                if (wrap)
                {
                    idx %= n;
                    if (idx < 0) idx += n;
                }
                else if (idx < 0 || idx >= n) return;
                if (idx == cur) return;
                BeginDpiStep();
                _stageActive = idx;
                _currentDpi = _stages[idx];
                BeginDpiIntent(_currentDpi);
                NoteAppDpiValue(_currentDpi);
                try { LastAppDpiWrite = DateTime.UtcNow; LastAppDpiWriteValue = _currentDpi; } catch { }
                RefreshStageUi();
                try { RememberDpiSelectionDeferred(); } catch { }
                try { ShowDpiOsd(_currentDpi, CurrentProfileNote()); } catch { }
                _ = StepDpiHardwareAsync(_currentDpi);
            }
            catch { }
        }

        private async Task StepDpiHardwareAsync(int dpi)
        {
            var dev = _active;
            try
            {
                if (_closed || dev == null)
                {
                    EndDpiStep();
                    return;
                }
                string pid = dev.Pid ?? string.Empty;
                if (string.IsNullOrEmpty(pid))
                {
                    EndDpiStep();
                    return;
                }
                if (_hwBusy)
                {
                    RequestAutoApply(true);
                    return;
                }

                int tid = DeviceSpecs.Get(pid).Tid;
                List<int> stages = _stages != null ? new List<int>(_stages) : null;
                int active = 1;
                if (stages != null && stages.Count > 0)
                    active = Math.Max(1, Math.Min(_stageActive + 1, stages.Count));
                bool ok = false;
                await Task.Run(() =>
                {
                    try
                    {
                        if (stages != null && stages.Count > 0)
                            ok = MouseProtocol.TrySetDpiStageTableFast(pid, tid, stages, active);
                        if (!ok) ok = MouseProtocol.TrySetDpi(pid, tid, dpi);
                    }
                    catch { ok = false; }
                });

                EndDpiStep();

                if (_closed) return;
                try
                {
                    if (ok)
                    {
                        dev.HwDpi = dpi;
                        if (stages != null && stages.Count > 0)
                        {
                            dev.HwStages = stages;
                            dev.HwActive = active;
                        }
                    }
                }
                catch { }
                try { SaveDpiStateDeferred(); } catch { }
            }
            catch { }
            finally
            {
                EndDpiStep();
                int pending = _pendingStepDir;
                bool pendingWrap = _pendingStepWrap;
                _pendingStepDir = 0;
                _pendingStepWrap = false;
                if (pending != 0 && !_closed)
                {
                    try
                    {
                        _ = Dispatcher.BeginInvoke(new Action(() =>
                        {
                            try
                            {
                                if (pendingWrap) StepStageContinuous(pending);
                                else StepStage(pending);
                            }
                            catch { }
                        }));
                    }
                    catch { }
                }
            }
        }


        private void RemoveStageAt(int index)
        {
            if (_stages.Count <= 1 || index < 0 || index >= _stages.Count) return;
            _stages.RemoveAt(index);
            try { if (_stageNames != null && index < _stageNames.Count) _stageNames.RemoveAt(index); } catch { }
            if (index < _stageActive) _stageActive--;
            _stageActive = Math.Max(0, Math.Min(_stageActive, _stages.Count - 1));
            _currentDpi = _stages[_stageActive];
            RefreshStageUi();

            if (_profileSlot >= 1) SaveUiProfileToSlot();
            RequestAutoApply(true);
        }


        private void ResetRanges()
        {
            _dpiMax = MouseSettingsService.MaxDpi;
            _hzOptions = MouseSettingsService.AllowedHz;
            _stages = new List<int>(DefaultStages);
            _stageNames = new List<string>();

            _currentDpi = MouseSettingsService.DefaultDpi;
            _stageActive = Math.Max(0, _stages.IndexOf(_currentDpi));
            if (_stageActive < 0 || _stageActive >= _stages.Count) _stageActive = 0;
            RunSuppressed(() =>
            {
                DevicePage.HzCombo.ItemsSource = _hzOptions;
                DevicePage.HzCombo.SelectedItem = MouseSettingsService.DefaultHz;
            });
            RefreshStageUi();
        }


        private void ApplySpec(DeviceSpec spec)
        {
            if (spec == null) { ResetRanges(); SyncTrackingUi(null); return; }
            _dpiMax = Math.Max(100, Math.Min(MouseSettingsService.MaxDpi, spec.MaxDpi));
            _hzOptions = spec.Hz != null && spec.Hz.Length > 0 ? spec.Hz : MouseSettingsService.AllowedHz;
            RunSuppressed(() =>
            {
                DevicePage.HzCombo.ItemsSource = _hzOptions;
                DevicePage.HzCombo.SelectedItem = NearestHz(CurrentHz());
            });
            SetStages(_stages, _stageNames);

            try { HealStageSelection(); } catch { }
            RefreshStageUi();
            SyncTrackingUi(spec);
        }


        private void StageSelect_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_stageEditing) return;
                var b = sender as Button;
                if (b == null || b.Tag == null) return;
                SelectStage((int)b.Tag);

                try { System.Windows.Input.Keyboard.ClearFocus(); } catch { }
            }
            catch { }
        }


        private void StageDeleteMenu_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var item = sender as MenuItem;
                if (item == null || item.Tag == null) return;
                RemoveStageAt((int)item.Tag);
            }
            catch { }
        }


        internal void AddStageButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_stages.Count >= MaxStages)
                {
                    Log(LanguageService.FormatLog("stages.full", MaxStages));
                    return;
                }
                int last = _stages[_stages.Count - 1];
                int pick = last + 200;
                if (pick > _dpiMax || _stages.Contains(pick))
                {
                    Log(LanguageService.FormatLog("stages.full", MaxStages));
                    return;
                }
                _stages.Add(pick);
                if (_stageNames == null) _stageNames = new List<string>();
                _stageNames.Add(string.Empty);
                RefreshStageUi();
                SaveUiProfileToSlot();
                RequestAutoApply(true);
            }
            catch { }
        }

    }
}

