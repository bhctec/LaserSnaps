using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LaserSnaps.Services;
using LaserSnaps.Services.Input;

namespace LaserSnaps.Pages
{
    public partial class ButtonsView
    {
        private bool _macroUiLoading;
        private string _macroSelectedId;

        private sealed class MacroRow
        {
            public string Label;
            public int Delay;
            public MacroStep DelayStep;
            public List<MacroStep> Steps;
        }

        internal void InitMacrosCard()
        {
            try
            {
                BuildMacroModeChoices();
                UpdateMacroLanguage();
            }
            catch { }
        }

        private void BuildMacroModeChoices()
        {
            try
            {
                if (MacroModeBox == null || MacroModeBox.Items.Count > 0) return;
                AddMacroMode(MacroMode.Once, "macro.mode_once");
                AddMacroMode(MacroMode.Repeat, "macro.mode_repeat");
                AddMacroMode(MacroMode.Toggle, "macro.mode_toggle");
                AddMacroMode(MacroMode.Hold, "macro.mode_hold");
            }
            catch { }
        }

        private void AddMacroMode(MacroMode mode, string key)
        {
            MacroModeBox.Items.Add(new ComboBoxItem
            {
                Tag = mode,
                Content = LanguageService.Get(key)
            });
        }

        private void UpdateMacroLanguage()
        {
            try
            {
                if (MacroTitle != null)
                {
                    MacroTitle.Text = LanguageService.Get("macro.title");
                }
                if (MacroNewButton != null)
                {
                    MacroNewButton.Content = LanguageService.Get("macro.new");
                    MacroNewButton.ToolTip = LanguageService.Get("macro.new_hint");
                }
                if (MacroDeleteButton != null) MacroDeleteButton.Content = LanguageService.Get("macro.delete");
                if (MacroHelpIcon != null) UpdateMacroHint(MacroSelected());
                if (MacroNameLabel != null) MacroNameLabel.Text = LanguageService.Get("macro.name");
                if (MacroModeLabel != null) MacroModeLabel.Text = LanguageService.Get("macro.mode");
                if (MacroRepeatBox != null) MacroRepeatBox.ToolTip = LanguageService.Get("macro.repeat_hint");
                if (MacroAddKeyButton != null)
                    MacroAddKeyButton.Content = "+ " + LanguageService.Get("macro.add_key");
                if (MacroAddMouseButton != null)
                    MacroAddMouseButton.Content = "+ " + LanguageService.Get("macro.add_mouse");
                if (MacroAddDelayButton != null)
                    MacroAddDelayButton.Content = "+ " + LanguageService.Get("macro.add_delay");

                if (MacroModeBox != null)
                {
                    for (int i = 0; i < MacroModeBox.Items.Count; i++)
                    {
                        var item = MacroModeBox.Items[i] as ComboBoxItem;
                        if (item == null || !(item.Tag is MacroMode)) continue;
                        switch ((MacroMode)item.Tag)
                        {
                            case MacroMode.Repeat: item.Content = LanguageService.Get("macro.mode_repeat"); break;
                            case MacroMode.Toggle: item.Content = LanguageService.Get("macro.mode_toggle"); break;
                            case MacroMode.Hold: item.Content = LanguageService.Get("macro.mode_hold"); break;
                            default: item.Content = LanguageService.Get("macro.mode_once"); break;
                        }
                    }
                }
                RefreshMacrosUi();
            }
            catch { }
        }

        internal void RefreshMacrosUi(string preferredId = null)
        {
            try
            {
                if (MacroPicker == null) return;
                if (!_activated) return;
                var all = MacroStore.All();
                string keep = preferredId;
                if (string.IsNullOrEmpty(keep)) keep = _macroSelectedId;
                var selectedItem = MacroPicker.SelectedItem as ComboBoxItem;
                if (string.IsNullOrEmpty(keep) && selectedItem != null)
                    keep = selectedItem.Tag as string;

                _macroUiLoading = true;
                MacroPicker.Items.Clear();
                int selectedIndex = -1;
                for (int i = 0; i < all.Count; i++)
                {
                    MacroPicker.Items.Add(new ComboBoxItem { Content = all[i].Name, Tag = all[i].Id });
                    if (!string.IsNullOrEmpty(keep)
                        && string.Equals(all[i].Id, keep, StringComparison.OrdinalIgnoreCase))
                        selectedIndex = i;
                }
                if (selectedIndex < 0 && all.Count > 0) selectedIndex = 0;
                MacroPicker.SelectedIndex = selectedIndex;
                _macroUiLoading = false;

                MacroDefinition current = selectedIndex >= 0 && selectedIndex < all.Count
                    ? all[selectedIndex]
                    : null;
                LoadMacroIntoUi(current);
                UpdateMacroSummary(all);
                EnsureMacroRunWatch();
            }
            catch { }
        }

        private void UpdateMacroSummary(List<MacroDefinition> all)
        {
            try
            {
                if (MacroSummary == null) return;
                int assigned = 0;
                if (Shell != null && Shell.ButtonMap != null)
                {
                    foreach (var kv in Shell.ButtonMap)
                    {
                        if (MacroStore.IsMacroAction(kv.Value)) assigned++;
                    }
                }
                MacroSummary.Text = all.Count == 0
                    ? string.Empty
                    : string.Format(CultureInfo.CurrentCulture,
                        LanguageService.Get("macro.count"), all.Count, assigned);
            }
            catch { }
        }

        private void LoadMacroIntoUi(MacroDefinition macro)
        {
            try
            {
                _macroSelectedId = macro != null ? macro.Id : null;
                _macroUiLoading = true;

                MacroNameBox.Text = macro != null ? macro.Name : string.Empty;
                MacroNameBox.IsEnabled = macro != null;
                MacroDeleteButton.IsEnabled = macro != null;
                MacroPicker.IsEnabled = MacroStore.All().Count > 0;
                MacroAddKeyButton.IsEnabled = macro != null;
                MacroAddMouseButton.IsEnabled = macro != null;
                MacroAddDelayButton.IsEnabled = macro != null;
                MacroModeBox.IsEnabled = macro != null;

                bool repeat = macro != null && macro.Mode == MacroMode.Repeat;
                MacroRepeatSign.Visibility = repeat ? Visibility.Visible : Visibility.Collapsed;
                MacroRepeatBox.Visibility = repeat ? Visibility.Visible : Visibility.Collapsed;
                MacroRepeatBox.Text = macro != null
                    ? macro.Repeat.ToString(CultureInfo.CurrentCulture)
                    : "1";

                MacroModeBox.SelectedIndex = macro != null ? ModeIndex(macro.Mode) : -1;
                BuildMacroSteps(macro);
                UpdateMacroStatus(macro, BuildMacroRows(macro).Count);
                UpdateMacroHint(macro);
            }
            catch { }
            finally
            {
                _macroUiLoading = false;
            }
        }

        private static int ModeIndex(MacroMode mode)
        {
            switch (mode)
            {
                case MacroMode.Repeat: return 1;
                case MacroMode.Toggle: return 2;
                case MacroMode.Hold: return 3;
                default: return 0;
            }
        }

        private void UpdateMacroStatus(MacroDefinition macro, int rowCount)
        {
            try
            {
                if (MacroStatus == null) return;
                if (MacroPlaybackService.IsPlaying)
                {
                    var playing = MacroStore.Find(MacroPlaybackService.CurrentMacroId);
                    string name = playing != null
                        ? playing.Name
                        : (macro != null ? macro.Name : string.Empty);
                    string seconds = (MacroPlaybackService.ElapsedMs / 1000.0)
                        .ToString("0.0", CultureInfo.CurrentCulture);
                    MacroStatus.Text = "\u25B6 " + name + " \u00B7 " + seconds + " s";
                    return;
                }
                if (macro == null)
                {
                    MacroStatus.Text = string.Empty;
                    return;
                }
                if (macro.Steps.Count == 0)
                {
                    MacroStatus.Text = LanguageService.Get("macro.no_steps");
                    return;
                }
                double totalSeconds = Math.Max(0, macro.DurationMs) / 1000.0;
                MacroStatus.Text = string.Format(CultureInfo.CurrentCulture,
                    LanguageService.Get("macro.summary"), rowCount, totalSeconds.ToString("0.#"));
            }
            catch { }
        }

        private void UpdateMacroHint(MacroDefinition macro)
        {
            try
            {
                if (MacroHelpIcon == null) return;
                string hint = LanguageService.Get("macro.hint");
                if (macro != null && macro.Mode == MacroMode.Toggle)
                    hint = LanguageService.Get("macro.mode_toggle") + " \u00B7 "
                        + LanguageService.Get("macro.stop") + " \u2014 " + hint;
                var hintTip = MacroHelpIcon.ToolTip as ToolTip;
                if (hintTip != null) hintTip.Content = hint;
            }
            catch { }
        }

        private List<MacroRow> BuildMacroRows(MacroDefinition macro)
        {
            var rows = new List<MacroRow>();
            if (macro == null) return rows;
            var steps = macro.Steps;
            int i = 0;
            while (i < steps.Count)
            {
                var s = steps[i];
                if (s == null) { i++; continue; }

                if (s.Kind == MacroStepKind.KeyDown && i + 1 < steps.Count)
                {
                    var up = steps[i + 1];
                    if (up.Kind == MacroStepKind.KeyUp
                        && up.VirtualKey == s.VirtualKey
                        && up.ScanCode == s.ScanCode)
                    {
                        rows.Add(new MacroRow
                        {
                            Label = s.KeyLabel(),
                            Delay = s.DelayMs,
                            DelayStep = s,
                            Steps = new List<MacroStep> { s, up }
                        });
                        i += 2;
                        continue;
                    }
                }
                if (s.Kind == MacroStepKind.MouseDown && i + 1 < steps.Count)
                {
                    var up = steps[i + 1];
                    if (up.Kind == MacroStepKind.MouseUp
                        && string.Equals(up.MouseButton, s.MouseButton, StringComparison.OrdinalIgnoreCase))
                    {
                        rows.Add(new MacroRow
                        {
                            Label = LanguageService.Get(MouseButtons.ButtonLabelKey(s.MouseButton)),
                            Delay = s.DelayMs,
                            DelayStep = s,
                            Steps = new List<MacroStep> { s, up }
                        });
                        i += 2;
                        continue;
                    }
                }
                rows.Add(new MacroRow
                {
                    Label = s.Describe(),
                    Delay = s.DelayMs,
                    DelayStep = s,
                    Steps = new List<MacroStep> { s }
                });
                i++;
            }
            return rows;
        }

        private void BuildMacroSteps(MacroDefinition macro)
        {
            try
            {
                if (MacroStepList == null) return;
                MacroStepList.Children.Clear();
                var rows = BuildMacroRows(macro);

                foreach (var row in rows)
                {
                    var grid = new Grid { Height = 19, Margin = new Thickness(0, 0, 0, 1) };
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var label = new TextBlock
                    {
                        Text = row.Label,
                        FontSize = 11,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Foreground = BtnTheme("AppFg", 0xEC, 0xEC, 0xEC)
                    };
                    label.ToolTip = row.Label;
                    grid.Children.Add(label);

                    var delayBox = new TextBox
                    {
                        Width = 44,
                        Height = 18,
                        Padding = new Thickness(3, 0, 3, 0),
                        VerticalContentAlignment = VerticalAlignment.Center,
                        FontSize = 10.5,
                        Text = row.Delay.ToString(CultureInfo.CurrentCulture),
                        Background = BtnTheme("CardBg", 0x2B, 0x2B, 0x2B),
                        BorderBrush = BtnTheme("CardBorder", 0x3D, 0x3D, 0x3D),
                        Foreground = BtnTheme("AppFg", 0xEC, 0xEC, 0xEC),
                        ToolTip = LanguageService.Get("macro.delay_ms"),
                        Tag = row
                    };
                    delayBox.LostFocus += MacroDelayBox_LostFocus;
                    delayBox.KeyDown += MacroDelayBox_KeyDown;
                    Grid.SetColumn(delayBox, 1);
                    grid.Children.Add(delayBox);

                    var delayUnit = new TextBlock
                    {
                        Text = "ms",
                        Margin = new Thickness(3, 0, 0, 0),
                        FontSize = 10,
                        VerticalAlignment = VerticalAlignment.Center,
                        Foreground = BtnTheme("MutedFg", 0xA8, 0xA8, 0xA8)
                    };
                    Grid.SetColumn(delayUnit, 2);
                    grid.Children.Add(delayUnit);

                    var remove = new Button
                    {
                        Content = "\u2715",
                        Width = 18,
                        Height = 18,
                        MinWidth = 0,
                        Padding = new Thickness(0),
                        Margin = new Thickness(3, 0, 0, 0),
                        FontSize = 9,
                        Background = Brushes.Transparent,
                        BorderThickness = new Thickness(0),
                        Foreground = BtnTheme("MutedFg", 0xA8, 0xA8, 0xA8),
                        Cursor = Cursors.Hand,
                        ToolTip = LanguageService.Get("macro.delete_step"),
                        Tag = row
                    };
                    remove.Click += MacroRemoveRow_Click;
                    Grid.SetColumn(remove, 3);
                    grid.Children.Add(remove);

                    MacroStepList.Children.Add(grid);
                }

                UpdateMacroStatus(macro, rows.Count);
            }
            catch { }
        }

        private MacroDefinition MacroSelected()
        {
            return MacroStore.Find(_macroSelectedId);
        }

        private void CommitMacro(MacroDefinition macro)
        {
            if (macro == null) return;
            MacroStore.Upsert(macro);
            MacroStore.Save();
        }

        private void MacroNew_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var macro = MacroStore.CreateDefault();
                if (macro == null) return;
                MacroStore.Save();
                RefreshMacrosUi(macro.Id);
                if (MacroNameBox != null)
                {
                    MacroNameBox.Focus();
                    MacroNameBox.SelectAll();
                }
            }
            catch { }
        }

        private void MacroPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                if (_macroUiLoading) return;
                var item = MacroPicker.SelectedItem as ComboBoxItem;
                string id = item != null ? item.Tag as string : null;
                _macroUiLoading = true;
                LoadMacroIntoUi(MacroStore.Find(id));
            }
            catch { }
            finally { _macroUiLoading = false; }
        }

        private void MacroNameBox_LostFocus(object sender, RoutedEventArgs e)
        {
            CommitMacroName();
        }

        private void MacroNameBox_KeyDown(object sender, KeyEventArgs e)
        {
            try
            {
                if (e.Key != Key.Enter) return;
                CommitMacroName();
                e.Handled = true;
            }
            catch { }
        }

        private void CommitMacroName()
        {
            try
            {
                if (_macroUiLoading) return;
                var macro = MacroSelected();
                if (macro == null) return;
                if (string.Equals(macro.Name, MacroNameBox.Text, StringComparison.Ordinal)) return;
                macro.Name = MacroNameBox.Text;
                MacroStore.Upsert(macro);
                MacroStore.Save();
                MacroNameBox.Text = macro.Name;
                var item = MacroPicker.SelectedItem as ComboBoxItem;
                if (item != null) item.Content = macro.Name;
            }
            catch { }
        }

        private void MacroModeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                if (_macroUiLoading) return;
                var macro = MacroSelected();
                var item = MacroModeBox.SelectedItem as ComboBoxItem;
                if (macro == null || item == null || !(item.Tag is MacroMode)) return;
                macro.Mode = (MacroMode)item.Tag;
                CommitMacro(macro);
                UpdateMacroHint(macro);
                bool repeat = macro.Mode == MacroMode.Repeat;
                MacroRepeatSign.Visibility = repeat ? Visibility.Visible : Visibility.Collapsed;
                MacroRepeatBox.Visibility = repeat ? Visibility.Visible : Visibility.Collapsed;
                if (repeat) MacroRepeatBox.Text = macro.Repeat.ToString(CultureInfo.CurrentCulture);
            }
            catch { }
        }

        private void MacroRepeatBox_LostFocus(object sender, RoutedEventArgs e)
        {
            CommitMacroRepeat();
        }

        private void MacroRepeatBox_KeyDown(object sender, KeyEventArgs e)
        {
            try
            {
                if (e.Key != Key.Enter) return;
                CommitMacroRepeat();
                e.Handled = true;
            }
            catch { }
        }

        private void CommitMacroRepeat()
        {
            try
            {
                if (_macroUiLoading) return;
                var macro = MacroSelected();
                if (macro == null) return;
                int value;
                if (!int.TryParse(MacroRepeatBox.Text, NumberStyles.Integer,
                    CultureInfo.CurrentCulture, out value)) value = macro.Repeat;
                value = MacroStore.ClampRepeat(value);
                MacroRepeatBox.Text = value.ToString(CultureInfo.CurrentCulture);
                if (value == macro.Repeat) return;
                macro.Repeat = value;
                CommitMacro(macro);
            }
            catch { }
        }

        private void MacroDelayBox_LostFocus(object sender, RoutedEventArgs e)
        {
            CommitMacroDelay(sender as TextBox);
        }

        private void MacroDelayBox_KeyDown(object sender, KeyEventArgs e)
        {
            try
            {
                if (e.Key != Key.Enter) return;
                CommitMacroDelay(sender as TextBox);
                e.Handled = true;
            }
            catch { }
        }

        private void CommitMacroDelay(TextBox box)
        {
            try
            {
                if (_macroUiLoading || box == null) return;
                var row = box.Tag as MacroRow;
                var macro = MacroSelected();
                if (row == null || macro == null || row.DelayStep == null) return;
                int value;
                if (!int.TryParse(box.Text, NumberStyles.Integer,
                    CultureInfo.CurrentCulture, out value)) value = row.Delay;
                if (value < MacroStore.MinStepDelayMs) value = MacroStore.MinStepDelayMs;
                if (value > MacroStore.MaxDelayMs) value = MacroStore.MaxDelayMs;
                box.Text = value.ToString(CultureInfo.CurrentCulture);
                if (row.DelayStep.DelayMs == value) return;
                row.DelayStep.DelayMs = value;
                CommitMacro(macro);
                UpdateMacroStatus(macro, BuildMacroRows(macro).Count);
            }
            catch { }
        }

        private void MacroRemoveRow_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var button = sender as Button;
                var row = button != null ? button.Tag as MacroRow : null;
                var macro = MacroSelected();
                if (row == null || macro == null) return;
                foreach (var step in row.Steps)
                {
                    macro.Steps.Remove(step);
                }
                CommitMacro(macro);
                BuildMacroSteps(macro);
            }
            catch { }
        }

        private void MacroAddKey_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var macro = MacroSelected();
                if (macro == null) return;
                string captured = CaptureKeyAction(false);
                int modBits;
                int usage;
                if (string.IsNullOrEmpty(captured)
                    || !KeyboardHid.TryParseAction(captured, out modBits, out usage))
                    return;
                Key key;
                if (!KeyboardHid.TryKey((byte)usage, out key))
                {
                    if (MacroStatus != null)
                        MacroStatus.Text = LanguageService.Get("macro.key_unsupported");
                    return;
                }
                int vk = KeyInterop.VirtualKeyFromKey(key);
                var steps = new List<MacroStep>();
                steps.Add(new MacroStep
                {
                    Kind = MacroStepKind.KeyDown,
                    VirtualKey = vk,
                    Usage = (byte)usage,
                    ModBits = (byte)modBits,
                    DelayMs = 40
                });
                steps.Add(new MacroStep
                {
                    Kind = MacroStepKind.KeyUp,
                    VirtualKey = vk,
                    Usage = (byte)usage,
                    ModBits = (byte)modBits,
                    DelayMs = 0
                });
                AppendSteps(macro, steps);
            }
            catch { }
        }

        private void MacroAddMouse_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var menu = new ContextMenu();
                AddMouseMenuItem(menu, "left", LanguageService.Get("button.left"));
                AddMouseMenuItem(menu, "right", LanguageService.Get("button.right"));
                AddMouseMenuItem(menu, "middle", LanguageService.Get("button.wheel"));
                AddMouseMenuItem(menu, "x1", LanguageService.Get("button.x1"));
                AddMouseMenuItem(menu, "x2", LanguageService.Get("button.x2"));
                AddMouseMenuItem(menu, "wheel+", LanguageService.Get("macro.step_wheel") + " \u2191");
                AddMouseMenuItem(menu, "wheel-", LanguageService.Get("macro.step_wheel") + " \u2193");
                menu.PlacementTarget = MacroAddMouseButton;
                menu.IsOpen = true;
            }
            catch { }
        }

        private void AddMouseMenuItem(ContextMenu menu, string tag, string label)
        {
            var item = new MenuItem { Header = label, Tag = tag };
            item.Click += MacroAddMouseItem_Click;
            menu.Items.Add(item);
        }

        private void MacroAddMouseItem_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var item = sender as MenuItem;
                var macro = MacroSelected();
                if (item == null || macro == null || item.Tag == null) return;
                string tag = item.Tag.ToString();
                var steps = new List<MacroStep>();
                if (tag == "wheel+") steps.Add(MakeWheelStep(120));
                else if (tag == "wheel-") steps.Add(MakeWheelStep(-120));
                else
                {
                    steps.Add(MakeMouseStep(MacroStepKind.MouseDown, tag, 30));
                    steps.Add(MakeMouseStep(MacroStepKind.MouseUp, tag, 0));
                }
                AppendSteps(macro, steps);
            }
            catch { }
        }

        private static MacroStep MakeMouseStep(MacroStepKind kind, string button, int delay)
        {
            return new MacroStep { Kind = kind, MouseButton = button, DelayMs = delay };
        }

        private static MacroStep MakeWheelStep(int delta)
        {
            return new MacroStep { Kind = MacroStepKind.Wheel, WheelDelta = delta };
        }

        private void MacroAddDelay_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var macro = MacroSelected();
                if (macro == null) return;
                AppendSteps(macro, new List<MacroStep>
                {
                    new MacroStep { Kind = MacroStepKind.Delay, DelayMs = 120 }
                });
            }
            catch { }
        }

        private void AppendSteps(MacroDefinition macro, List<MacroStep> steps)
        {
            if (macro == null || steps == null || steps.Count == 0) return;
            int room = MacroStore.MaxSteps - macro.Steps.Count;
            if (room <= 0)
            {
                if (MacroStatus != null)
                    MacroStatus.Text = LanguageService.Get("macro.limit_steps");
                return;
            }
            if (steps.Count > room) steps.RemoveRange(room, steps.Count - room);
            macro.Steps.AddRange(steps);
            CommitMacro(macro);
            BuildMacroSteps(macro);
        }

        private void MacroDelete_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var macro = MacroSelected();
                if (macro == null || Shell == null) return;
                var answer = MessageBox.Show(
                    Window.GetWindow(this),
                    LanguageService.Get("macro.delete_confirm"),
                    LanguageService.Get("macro.delete_title"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes) return;

                string action = MacroStore.MakeAction(macro.Id);
                if (Shell.ButtonMap != null)
                {
                    foreach (string b in ActiveButtonIds())
                    {
                        if (!MouseButtons.IsHookable(b)) continue;
                        string current;
                        if (!Shell.ButtonMap.TryGetValue(b, out current)) continue;
                        if (!string.Equals(current, action, StringComparison.OrdinalIgnoreCase)) continue;
                        Shell.ButtonMap[b] = MouseButtons.FactoryAction(b);
                    }
                }
                MacroStore.Delete(macro.Id);
                MacroStore.Save();

                SyncButtonBlocking();
                RebuildButtonsCombos();
                try { Shell.SaveButtonsToSlot(); } catch { }
                try { WriteButtonMapToDevice(); } catch { }
                RefreshMacrosUi();
            }
            catch { }
        }

        private DispatcherTimer _macroRunWatchTimer;
        private bool _macroWasPlaying;

        private void EnsureMacroRunWatch()
        {
            try
            {
                if (_macroRunWatchTimer != null) return;
                _macroRunWatchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                _macroRunWatchTimer.Tick += MacroRunWatch_Tick;
                _macroRunWatchTimer.Start();
            }
            catch { }
        }

        private void MacroRunWatch_Tick(object sender, EventArgs e)
        {
            try
            {
                bool playing = MacroPlaybackService.IsPlaying;
                if (!playing && !_macroWasPlaying) return;
                _macroWasPlaying = playing;
                var macro = MacroSelected();
                int rows = macro != null ? BuildMacroRows(macro).Count : 0;
                UpdateMacroStatus(macro, rows);
            }
            catch { }
        }

        private void StopMacroRunWatch()
        {
            try
            {
                if (_macroRunWatchTimer == null) return;
                _macroRunWatchTimer.Stop();
                _macroRunWatchTimer.Tick -= MacroRunWatch_Tick;
                _macroRunWatchTimer = null;
            }
            catch { }
        }

        internal void ShutdownMacros()
        {
            try { StopMacroRunWatch(); } catch { }
            try { MacroPlaybackService.StopAndWait(500); } catch { }
        }
    }
}
