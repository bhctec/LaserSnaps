using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using LaserSnaps;
using LaserSnaps.Services;
using LaserSnaps.Services.Device;
using LaserSnaps.Services.Input;
using LaserSnaps.Services.Lighting;
using LaserSnaps.Services.Storage;

namespace LaserSnaps.Pages
{
    public partial class ButtonsView : UserControl, IPage
    {
        internal MainWindow Shell;

        public ButtonsView()
        {
            InitializeComponent();
        }

        internal ButtonsView(MainWindow shell)
        {
            Shell = shell;
            InitializeComponent();
            if (ButtonActionsCard != null) ButtonActionsCard.Visibility = Visibility.Collapsed;
        }
    }

    public partial class ButtonsView
    {
        private Dictionary<string, List<byte>> _hardwareCache;
        private string _hardwareCachePid = string.Empty;
        private readonly object _hardwareCacheLock = new object();
        private bool _buttonsComboLoading;
        private CancellationTokenSource _dpiListenCts;
        private CancellationTokenSource _indicatorCts;
        private int _dpiListenBaseline = -1;
        private string _dpiListenPid = string.Empty;
        private List<int> _dpiGuardStages;
        private int _dpiGuardStagesActive;
        private string _dpiGuardPid = string.Empty;
        private DateTime _dpiGuardCaptureAt = DateTime.MinValue;
        private bool _dpiGuardBusy;
        private bool _dpiLoopRunning;
        private int _dpiPendingRead;
        private bool _dpiResyncRequested;
        private readonly object _handednessWriteLock = new object();
        private volatile int _handednessWriteGen;
        private readonly object _buttonMapWriteLock = new object();
        private volatile int _buttonMapWriteGen;
        private bool _initDone;
        private bool _activated;

        internal void InitButtons()
        {
            if (_initDone) return;
            _initDone = true;
            try
            {
                HookBlockedButtons();
                ApplyButtonMap(Shell.CurrentSlotProfile().Buttons);
                SyncButtonBlocking();
                SyncButtonsAutoListen();
                InitMacrosCard();
                if (_activated) RefreshButtonsLanguage();
            }
            catch { }
        }

        public void OnActivated()
        {
            try
            {
                _activated = true;
                if (!_initDone) { InitButtons(); return; }
                RefreshButtonsLanguage();
                RefreshMacrosUi();
            }
            catch { }
        }

        public void OnDeactivated() { }

        public void RefreshTexts()
        {
            if (!_activated) return;
            try { RefreshButtonsLanguage(); } catch { }
        }

        private static bool _blockedPressedHooked;
        private void HookBlockedButtons()
        {
            try
            {
                if (_blockedPressedHooked) return;
                _blockedPressedHooked = true;
                ButtonRemapService.ButtonPressed += OnBlockedButtonPressed;
                ButtonRemapService.ButtonReleased += OnBlockedButtonReleased;
            }
            catch { }
        }

        private void OnBlockedButtonPressed(string button)
        {
            try
            {
                string macroAction;
                if (ButtonRemapService.TryGetMacroAction(button, out macroAction))
                {
                    if (MacroTrigger.StopPlaying(macroAction)) return;
                    var macro = MacroStore.Find(macroAction);
                    if (macro == null || macro.Mode != MacroMode.Hold || ButtonRemapService.IsButtonDown(button))
                        MacroTrigger.Press(macroAction);
                    if (macro != null && macro.Mode == MacroMode.Hold
                        && !ButtonRemapService.IsButtonDown(button))
                        MacroTrigger.Release(macroAction);
                    return;
                }
                var shell = Shell;
                if (shell == null || shell.IsClosed) return;
                shell.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        string a;
                        if (shell.ButtonMap == null || !shell.ButtonMap.TryGetValue(button, out a)) return;
                        if (string.Equals(a, MouseButtons.Actions.DpiNext, StringComparison.OrdinalIgnoreCase))
                            shell.StepStage(1);
                        else if (string.Equals(a, MouseButtons.Actions.DpiPrev, StringComparison.OrdinalIgnoreCase))
                            shell.StepStage(-1);
                        else if (string.Equals(a, MouseButtons.Actions.DpiContinuous, StringComparison.OrdinalIgnoreCase))
                            shell.StepStageContinuous(1);
                    }
                    catch { }
                }));
            }
            catch { }
        }

        private void OnBlockedButtonReleased(string button)
        {
            try
            {
                string macroAction;
                if (ButtonRemapService.TryGetMacroAction(button, out macroAction))
                    MacroTrigger.Release(macroAction);
            }
            catch { }
        }

        private sealed class ButtonNodeUi
        {
            public Border Row;
            public ComboBox Combo;
        }

        private static readonly Brush MousePartSelBg = FrozenBrush(0x00, 0x55, 0x00);

        internal static Brush FrozenBrush(byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromRgb(r, g, b));
            br.Freeze();
            return br;
        }

        private readonly Dictionary<string, ButtonNodeUi> _buttonNodes = new Dictionary<string, ButtonNodeUi>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Border> _mouseParts = new Dictionary<string, Border>(StringComparer.OrdinalIgnoreCase);
        private bool _calibrationMode;
        private string _selectedButtonId;
        private string _actionTargetButton;
        private string _actionCategory = string.Empty;
        private Border _compactRow;
        private ComboBox _compactCombo;
        private TextBlock _compactTitle;
        private string _compactButton;

        private static readonly HashSet<string> CompactButtons = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            MouseButtons.WheelLeft, MouseButtons.WheelRight,
            MouseButtons.Thumb1, MouseButtons.Thumb2, MouseButtons.Thumb3,
            MouseButtons.Thumb4, MouseButtons.Thumb5, MouseButtons.Thumb6,
            MouseButtons.Thumb7, MouseButtons.Thumb8, MouseButtons.Thumb9,
            MouseButtons.Thumb10, MouseButtons.Thumb11, MouseButtons.Thumb12
        };

        private static bool IsCompactButton(string id)
        {
            return !string.IsNullOrEmpty(id) && CompactButtons.Contains(id);
        }

        private Dictionary<string, string> ActiveSlotMap()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var spec = DeviceSpecs.Get(Shell.ActivePid());
                if (spec.SlotMap != null)
                {
                    foreach (var kv in spec.SlotMap)
                    {
                        string id = MouseButtons.NormalizeButton(kv.Key);
                        string slot;
                        if (string.IsNullOrEmpty(id)) continue;
                        if (!MouseSlots.TryNormalize(kv.Value, out slot)) continue;
                        if (MouseSlots.IsPointerSlot(slot) || map.ContainsKey(slot)) continue;
                        map[slot] = id;
                    }
                }

                if (map.Count == 0)
                {
                    foreach (string id in MouseButtons.EffectiveButtons(spec.ButtonIds))
                    {
                        string slot = MouseSlots.DefaultFor(id);
                        if (string.IsNullOrEmpty(slot) || map.ContainsKey(slot)) continue;
                        map[slot] = id;
                    }
                }

                if (_calibrationMode)
                {
                    foreach (string slot in MouseSlots.All)
                    {
                        if (MouseSlots.IsPointerSlot(slot) || map.ContainsKey(slot)) continue;
                        string id = MouseSlots.DefaultButtonFor(slot);
                        if (string.IsNullOrEmpty(id) || HasMappedButton(map, id)) continue;
                        map[slot] = id;
                    }
                }
            }
            catch { }
            if (map.Count == 0) map[MouseSlots.Middle] = MouseButtons.Middle;
            return map;
        }

        private static bool HasMappedButton(Dictionary<string, string> map, string id)
        {
            try
            {
                foreach (var kv in map)
                {
                    if (string.Equals(kv.Value, id, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
            return false;
        }

        private List<string> ActiveButtonIds()
        {
            try
            {
                var map = ActiveSlotMap();
                var list = new List<string>();
                foreach (string id in MouseButtons.Order)
                {
                    foreach (var kv in map)
                    {
                        if (string.Equals(kv.Value, id, StringComparison.OrdinalIgnoreCase))
                        {
                            list.Add(id);
                            break;
                        }
                    }
                }
                if (list.Count == 0) list.AddRange(MouseButtons.Conservative);
                return list;
            }
            catch { return new List<string>(MouseButtons.Conservative); }
        }

        private static readonly string[] DrawnSlots =
        {
            MouseSlots.PointerLeft, MouseSlots.PointerRight,
            MouseSlots.Middle, MouseSlots.WheelLeft, MouseSlots.WheelRight,
            MouseSlots.TopFront, MouseSlots.TopBack, MouseSlots.SideUpper,
            MouseSlots.SideLower, MouseSlots.DpiBottom,
            MouseSlots.ProfileBottom, MouseSlots.ThumbExtra,
            MouseSlots.EdgeForward, MouseSlots.EdgeBack,
            MouseSlots.Thumb1, MouseSlots.Thumb2, MouseSlots.Thumb3,
            MouseSlots.Thumb4, MouseSlots.Thumb5, MouseSlots.Thumb6,
            MouseSlots.Thumb7, MouseSlots.Thumb8, MouseSlots.Thumb9,
            MouseSlots.Thumb10, MouseSlots.Thumb11, MouseSlots.Thumb12
        };

        private void BuildButtonRows()
        {
            try
            {
                if (!_activated) return;
                if (ButtonsRightList == null) return;
                _buttonNodes.Clear();
                _mouseParts.Clear();
                _selectedButtonId = null;
                ButtonsRightList.Children.Clear();

                var map = ActiveSlotMap();

                foreach (string slot in DrawnSlots)
                {
                    Border part = SlotBorder(slot);
                    if (part == null) continue;

                    if (MouseSlots.IsPointerSlot(slot))
                    {
                        part.Visibility = Visibility.Visible;
                        part.Tag = slot;
                        _mouseParts[slot] = part;
                        continue;
                    }

                    string id;
                    bool mapped = map.TryGetValue(slot, out id) && !string.IsNullOrEmpty(id);
                    part.Visibility = mapped ? Visibility.Visible : Visibility.Collapsed;
                    if (!mapped) continue;

                    part.Tag = id;
                    part.ToolTip = LanguageService.Get(ButtonLabelKey(slot, id));
                    _mouseParts[id] = part;
                }

                foreach (string slot in DrawnSlots)
                {
                    if (MouseSlots.IsPointerSlot(slot)) continue;
                    if (!_calibrationMode && IsCompactButton(slot)) continue;
                    string id;
                    if (!map.TryGetValue(slot, out id) || string.IsNullOrEmpty(id)) continue;
                    if (_buttonNodes.ContainsKey(id)) continue;
                    AddButtonRow(ButtonsRightList, slot, id);
                }

                BuildCompactRow();
                if (_calibrationMode) HideCompactRow();
                SelectButtonNode(null);
                WarmButtonHardware();
            }
            catch { }
        }

        private Border SlotBorder(string slot)
        {
            switch (slot)
            {
                case MouseSlots.PointerLeft: return SlotPointerLeft;
                case MouseSlots.PointerRight: return SlotPointerRight;
                case MouseSlots.Middle: return SlotMiddle;
                case MouseSlots.TopFront: return SlotTopFront;
                case MouseSlots.TopBack: return SlotTopBack;
                case MouseSlots.SideUpper: return SlotSideUpper;
                case MouseSlots.SideLower: return SlotSideLower;
                case MouseSlots.DpiBottom: return SlotDpiBottom;
                case MouseSlots.ProfileBottom: return SlotDpiBottom;
                case MouseSlots.ThumbExtra: return SlotThumbExtra;
                case MouseSlots.WheelLeft: return SlotWheelLeft;
                case MouseSlots.WheelRight: return SlotWheelRight;
                case MouseSlots.Thumb1: return SlotThumb1;
                case MouseSlots.Thumb2: return SlotThumb2;
                case MouseSlots.Thumb3: return SlotThumb3;
                case MouseSlots.Thumb4: return SlotThumb4;
                case MouseSlots.Thumb5: return SlotThumb5;
                case MouseSlots.Thumb6: return SlotThumb6;
                case MouseSlots.Thumb7: return SlotThumb7;
                case MouseSlots.Thumb8: return SlotThumb8;
                case MouseSlots.Thumb9: return SlotThumb9;
                case MouseSlots.Thumb10: return SlotThumb10;
                case MouseSlots.Thumb11: return SlotThumb11;
                case MouseSlots.Thumb12: return SlotThumb12;
                case MouseSlots.EdgeForward: return SlotEdgeForward;
                case MouseSlots.EdgeBack: return SlotEdgeBack;
                default: return null;
            }
        }

        private void AddButtonRow(StackPanel panel, string slot, string id)
        {
            try
            {
                if (panel == null || string.IsNullOrEmpty(id)) return;

                string tip = LanguageService.Get(ButtonLabelKey(slot, id));

                var combo = new ComboBox
                {
                    Width = 132,
                    FontSize = 11.5,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    MaxDropDownHeight = 820,
                    Tag = id
                };
                combo.SelectionChanged += ButtonsCombo_SelectionChanged;
                combo.GotFocus += ButtonsCombo_GotFocus;
                combo.DropDownOpened += ButtonsCombo_DropDownOpened;

                var content = new Grid();
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var title = MakeRowTitle(LanguageService.Get(ButtonLabelKey(slot, id)));
                Grid.SetColumn(title, 0);
                Grid.SetColumn(combo, 1);
                content.Children.Add(title);
                content.Children.Add(combo);

                var row = new Border
                {
                    Child = content,
                    Height = 32,
                    Margin = new Thickness(0, 0, 0, 4),
                    Padding = new Thickness(6, 0, 6, 0),
                    CornerRadius = new CornerRadius(6),
                    Background = Brushes.Transparent,
                    BorderBrush = Brushes.Transparent,
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand,
                    Tag = id,
                    ToolTip = tip
                };
                row.MouseLeftButtonDown += ButtonRow_Click;
                row.MouseEnter += ButtonRow_Enter;
                row.MouseLeave += ButtonRow_Leave;

                panel.Children.Add(row);
                _buttonNodes[id] = new ButtonNodeUi { Row = row, Combo = combo };
            }
            catch { }
        }

        private TextBlock MakeRowTitle(string text)
        {
            var title = new TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 8, 0),
                Opacity = 0.85
            };
            var fg = TryFindResource("AppFg") as Brush;
            if (fg != null) title.Foreground = fg;
            return title;
        }

        private void BuildCompactRow()
        {
            try
            {
                if (ButtonsRightList == null) return;
                _compactButton = null;
                _compactCombo = new ComboBox
                {
                    Width = 132,
                    FontSize = 11.5,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    MaxDropDownHeight = 820
                };
                _compactCombo.SelectionChanged += ButtonsCombo_SelectionChanged;
                _compactCombo.GotFocus += ButtonsCombo_GotFocus;

                _compactTitle = MakeRowTitle(string.Empty);
                var content = new Grid();
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(_compactTitle, 0);
                Grid.SetColumn(_compactCombo, 1);
                content.Children.Add(_compactTitle);
                content.Children.Add(_compactCombo);

                _compactRow = new Border
                {
                    Child = content,
                    Height = 32,
                    Margin = new Thickness(0, 0, 0, 4),
                    Padding = new Thickness(6, 0, 6, 0),
                    CornerRadius = new CornerRadius(6),
                    Background = Brushes.Transparent,
                    BorderBrush = Brushes.Transparent,
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand,
                    Visibility = Visibility.Collapsed
                };
                _compactRow.MouseLeftButtonDown += CompactRow_Click;
                ButtonsRightList.Children.Add(_compactRow);
            }
            catch { }
        }

        private void CompactRow_Click(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (_compactCombo == null) return;
                e.Handled = true;
                _compactCombo.Focus();
                _compactCombo.IsDropDownOpen = true;
            }
            catch { }
        }

        private void ShowCompactRow(string id)
        {
            try
            {
                if (_calibrationMode)
                {
                    HideCompactRow();
                    return;
                }
                if (_compactRow == null || _compactCombo == null || !IsCompactButton(id))
                {
                    HideCompactRow();
                    return;
                }

                _compactButton = id;
                _compactRow.Tag = id;
                _compactCombo.Tag = id;

                if (_compactTitle != null)
                    _compactTitle.Text = LanguageService.Get(MouseButtons.ButtonLabelKey(id));

                _compactRow.ToolTip = LanguageService.Get(MouseButtons.ButtonLabelKey(id));

                bool prev = _buttonsComboLoading;
                _buttonsComboLoading = true;
                try { FillButtonCombo(_compactCombo, id); }
                finally { _buttonsComboLoading = prev; }

                _compactRow.Visibility = Visibility.Visible;
            }
            catch { }
        }

        private void HideCompactRow()
        {
            try
            {
                _compactButton = null;
                if (_compactCombo != null) _compactCombo.Tag = null;
                if (_compactTitle != null) _compactTitle.Text = string.Empty;
                if (_compactRow != null)
                {
                    _compactRow.Tag = null;
                    _compactRow.Visibility = Visibility.Collapsed;
                }
            }
            catch { }
        }
        private static string ButtonLabelKey(string slot, string id)
        {
            if (string.Equals(slot, MouseSlots.DpiBottom, StringComparison.OrdinalIgnoreCase))
                return "button.dpi_bottom";
            if (string.Equals(slot, MouseSlots.ProfileBottom, StringComparison.OrdinalIgnoreCase))
                return "button.profile_bottom";
            return MouseButtons.ButtonLabelKey(id);
        }

        private void WarmButtonHardware()
        {
            try
            {
                if (Shell.CurrentPage != PageId.Buttons)
                    return;

                string pid = Shell.ActivePid();
                if (string.IsNullOrEmpty(pid)) return;
                lock (_hardwareCacheLock)
                {
                    if (_hardwareCache != null
                        && string.Equals(_hardwareCachePid, pid, StringComparison.OrdinalIgnoreCase))
                        return;
                }
                int tid = DeviceSpecs.Get(pid).Tid;
                Task.Run(() => { try { ResolveButtonHardware(pid, tid); } catch { } });
            }
            catch { }
        }

        private Brush BtnTheme(string key, byte r, byte g, byte b)
        {
            try
            {
                var br = TryFindResource(key) as Brush;
                if (br != null) return br;
            }
            catch { }
            return FrozenBrush(r, g, b);
        }

        internal void ButtonsPage_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (string.IsNullOrEmpty(_selectedButtonId)) return;
                if (IsButtonSelectionTarget(e.OriginalSource as DependencyObject)) return;
                CloseActionCard();
            }
            catch { }
        }

        private bool IsButtonSelectionTarget(DependencyObject source)
        {
            try
            {
                while (source != null)
                {
                    if (ButtonActionsCard != null && ReferenceEquals(source, ButtonActionsCard))
                        return true;
                    if (source is Button || source is ComboBox || source is ScrollBar)
                        return true;
                    var fe = source as FrameworkElement;
                    if (fe != null && fe.Tag is string id && !string.IsNullOrEmpty(id))
                    {
                        if (_buttonNodes.ContainsKey(id) || _mouseParts.ContainsKey(id))
                            return true;
                    }
                    source = ParentElement(source);
                }
            }
            catch { }
            return false;
        }

        private static DependencyObject ParentElement(DependencyObject source)
        {
            try
            {
                if (source is Visual) return VisualTreeHelper.GetParent(source);
            }
            catch { }
            try
            {
                var fce = source as FrameworkContentElement;
                if (fce != null) return fce.Parent;
            }
            catch { }
            try { return LogicalTreeHelper.GetParent(source); }
            catch { return null; }
        }

        private void ButtonRow_Click(object sender, MouseButtonEventArgs e)
        {
            try
            {
                var row = sender as Border;
                if (row == null || row.Tag == null) return;
                FocusButtonCombo(row.Tag.ToString());
            }
            catch { }
        }

        private void ButtonRow_Enter(object sender, MouseEventArgs e) { RowHover(sender, true); }
        private void ButtonRow_Leave(object sender, MouseEventArgs e) { RowHover(sender, false); }

        private void RowHover(object sender, bool enter)
        {
            try
            {
                var row = sender as Border;
                if (row == null || row.Tag == null) return;
                HoverButton(row.Tag.ToString(), enter);
            }
            catch { }
        }

        private void MousePart_Enter(object sender, MouseEventArgs e) { PartHover(sender, true); }
        private void MousePart_Leave(object sender, MouseEventArgs e) { PartHover(sender, false); }

        private void PartHover(object sender, bool enter)
        {
            try
            {
                var part = sender as Border;
                if (part == null || part.Tag == null) return;
                HoverButton(part.Tag.ToString(), enter);
            }
            catch { }
        }

        private void HoverButton(string id, bool enter)
        {
            try
            {
                if (string.IsNullOrEmpty(id)) return;
                if (string.Equals(_selectedButtonId, id, StringComparison.OrdinalIgnoreCase)) return;
                if (_buttonNodes.TryGetValue(id, out ButtonNodeUi node))
                    node.Row.Background = enter ? BtnTheme("ItemHoverBg", 0x3A, 0x3A, 0x3A) : Brushes.Transparent;
            }
            catch { }
        }

        private void MousePart_Click(object sender, MouseButtonEventArgs e)
        {
            try
            {
                var part = sender as FrameworkElement;
                if (part == null || part.Tag == null) return;
                e.Handled = true;
                FocusButtonCombo(part.Tag.ToString());
            }
            catch { }
        }

        private void SelectButtonNode(string id)
        {
            try
            {
                _selectedButtonId = string.IsNullOrEmpty(id) ? null : id;
                Brush sel = BtnTheme("Accent", 0x00, 0xFF, 0x00);
                Brush rowSelBg = BtnTheme("ItemSelectedBg", 0x4A, 0x4A, 0x4A);
                if (_calibrationMode && !string.IsNullOrEmpty(id)
                    && _buttonNodes.TryGetValue(id, out ButtonNodeUi selectedNode))
                {
                    try { selectedNode.Row.BringIntoView(); } catch { }
                }
                foreach (var kv in _buttonNodes)
                {
                    bool on = !string.IsNullOrEmpty(id) && string.Equals(kv.Key, id, StringComparison.OrdinalIgnoreCase);
                    kv.Value.Row.BorderBrush = on ? sel : Brushes.Transparent;
                    kv.Value.Row.Background = on ? rowSelBg : Brushes.Transparent;
                }
                if (string.IsNullOrEmpty(id) || !IsCompactButton(id))
                {
                    if (_compactRow != null)
                    {
                        _compactButton = null;
                        _compactCombo.Tag = null;
                        if (_compactTitle != null) _compactTitle.Text = string.Empty;
                        _compactRow.Tag = null;
                        _compactRow.Visibility = Visibility.Collapsed;
                    }
                }
                foreach (var kv in _mouseParts)
                {

                    if (MouseButtons.IsPointerButton(kv.Key)) continue;
                    bool on = !string.IsNullOrEmpty(id) && string.Equals(kv.Key, id, StringComparison.OrdinalIgnoreCase);
                    kv.Value.BorderBrush = on ? sel : BtnTheme("SlotBorder", 0x4A, 0x4A, 0x4A);
                    kv.Value.BorderThickness = new Thickness(on ? 2 : 1.5);
                    kv.Value.Background = on ? MousePartSelBg : Brushes.Transparent;
                }
            }
            catch { }
        }

        private void FocusButtonCombo(string id)
        {
            try
            {
                if (string.IsNullOrEmpty(id)) return;
                SelectButtonNode(id);
                if (!_calibrationMode && IsCompactButton(id))
                {
                    _actionTargetButton = null;
                    if (ButtonActionsCard != null) ButtonActionsCard.Visibility = Visibility.Collapsed;
                    ShowCompactRow(id);
                    return;
                }
                OpenActionCard(id);
            }
            catch { }
        }

        private void ButtonsCombo_GotFocus(object sender, RoutedEventArgs e)
        {
            try
            {
                var combo = sender as ComboBox;
                if (combo == null || combo.Tag == null) return;
                SelectButtonNode(combo.Tag.ToString());
            }
            catch { }
        }

        private void ButtonsCombo_DropDownOpened(object sender, EventArgs e)
        {
            try
            {
                var combo = sender as ComboBox;
                if (combo == null || combo.Tag == null) return;
                string id = combo.Tag.ToString();
                try { combo.IsDropDownOpen = false; } catch { }
                Dispatcher.BeginInvoke(new Action(() => OpenActionCard(id)), DispatcherPriority.Background);
            }
            catch { }
        }

        private ComboBox ButtonsComboFor(string button)
        {
            try
            {
                if (string.IsNullOrEmpty(button)) return null;
                if (_buttonNodes.TryGetValue(button, out ButtonNodeUi node)) return node.Combo;
                if (_compactCombo != null && !string.IsNullOrEmpty(_compactButton)
                    && string.Equals(MouseButtons.NormalizeButton(_compactButton),
                        MouseButtons.NormalizeButton(button), StringComparison.OrdinalIgnoreCase))
                    return _compactCombo;
            }
            catch { }
            return null;
        }

        private void OpenActionCard(string button)
        {
            try
            {
                if (string.IsNullOrEmpty(button)) return;
                bool wasVisible = ButtonActionsCard != null
                    && ButtonActionsCard.Visibility == Visibility.Visible;
                double actionOffset = 0;
                double categoryOffset = 0;
                if (wasVisible)
                {
                    RememberActionScroll(out actionOffset, out categoryOffset);
                }

                _actionTargetButton = button;
                SelectButtonNode(button);

                string category = _actionCategory ?? string.Empty;
                if (!wasVisible || (!string.IsNullOrEmpty(category) && !CategoryExists(button, category)))
                    category = string.Empty;
                _actionCategory = category;

                if (ButtonActionsCard != null) ButtonActionsCard.Visibility = Visibility.Visible;
                if (MacroCard != null) MacroCard.Visibility = Visibility.Collapsed;
                SetCardRows(true);
                if (ButtonActionsClose != null)
                    ButtonActionsClose.ToolTip = LanguageService.Get("buttons.close");
                BuildButtonCategoryPanel();
                BuildButtonActionList();
                if (wasVisible)
                {
                    RestoreActionScroll(actionOffset, categoryOffset);
                }
                else
                {
                    if (ButtonActionScroll != null)
                    {
                        try { ButtonActionScroll.ScrollToTop(); } catch { }
                    }
                    if (ButtonActionsCard != null)
                    {
                        try { ButtonActionsCard.BringIntoView(); } catch { }
                    }
                }
            }
            catch { }
        }

        private static bool CategoryExists(string button, string category)
        {
            try
            {
                foreach (MouseButtons.MenuEntry entry in MouseButtons.MenuFor(button))
                {
                    if (entry.Header && string.Equals(entry.Key, category, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch { }
            return false;
        }

        private void RememberActionScroll(out double action, out double category)
        {
            action = 0;
            category = 0;
            try { if (ButtonActionScroll != null) action = ButtonActionScroll.VerticalOffset; } catch { }
            try { if (ButtonCategoryScroll != null) category = ButtonCategoryScroll.HorizontalOffset; } catch { }
        }

        private void RestoreActionScroll(double action, double category)
        {
            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { if (ButtonActionScroll != null) ButtonActionScroll.ScrollToVerticalOffset(action); } catch { }
                    try { if (ButtonCategoryScroll != null) ButtonCategoryScroll.ScrollToHorizontalOffset(category); } catch { }
                }), DispatcherPriority.Loaded);
            }
            catch { }
        }

        private void SetCardRows(bool actionsVisible)
        {
            try
            {
                if (MacroRowDef != null)
                    MacroRowDef.Height = actionsVisible
                        ? new GridLength(0)
                        : new GridLength(1, GridUnitType.Star);
                if (ActionsRowDef != null)
                    ActionsRowDef.Height = actionsVisible
                        ? new GridLength(1, GridUnitType.Star)
                        : GridLength.Auto;
            }
            catch { }
        }

        private void CloseActionCard()
        {
            try
            {
                if (ButtonActionsCard != null) ButtonActionsCard.Visibility = Visibility.Collapsed;
                if (MacroCard != null) MacroCard.Visibility = Visibility.Visible;
                SetCardRows(false);
                _actionTargetButton = null;
                SelectButtonNode(null);
            }
            catch { }
        }

        private void RefreshActionCard()
        {
            try
            {
                if (ButtonActionsCard == null
                    || ButtonActionsCard.Visibility != Visibility.Visible
                    || string.IsNullOrEmpty(_actionTargetButton)) return;
                double actionOffset;
                double categoryOffset;
                RememberActionScroll(out actionOffset, out categoryOffset);
                BuildButtonCategoryPanel();
                BuildButtonActionList();
                RestoreActionScroll(actionOffset, categoryOffset);
            }
            catch { }
        }

        private void BuildButtonCategoryPanel()
        {
            try
            {
                if (ButtonCategoryPanel == null) return;
                ButtonCategoryPanel.Children.Clear();
                ButtonCategoryPanel.Children.Add(
                    MakeCategoryChip(string.Empty, LanguageService.Get("buttons.all_categories")));
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (MouseButtons.MenuEntry entry in MouseButtons.MenuFor(_actionTargetButton))
                {
                    if (!entry.Header) continue;
                    if (!seen.Add(entry.Key)) continue;
                    ButtonCategoryPanel.Children.Add(
                        MakeCategoryChip(entry.Key, LanguageService.Get(entry.Key)));
                }
                try
                {
                    Dispatcher.BeginInvoke(
                        new Action(() => ApplyCompactScrollBar(ButtonCategoryScroll)),
                        DispatcherPriority.Loaded);
                }
                catch { }
            }
            catch { }
        }

        private Border MakeCategoryChip(string key, string label)
        {
            string k = key ?? string.Empty;
            bool active = string.Equals(k, _actionCategory ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            var chip = new Border
            {
                Width = 36,
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(0, 0, 4, 0),
                Padding = new Thickness(0, 6, 0, 6),
                Cursor = Cursors.Hand,
                Background = active ? BtnTheme("ItemSelectedBg", 0x4A, 0x4A, 0x4A) : Brushes.Transparent,
                BorderBrush = active ? BtnTheme("Accent", 0x00, 0xFF, 0x00) : BtnTheme("CardBorder", 0x3D, 0x3D, 0x3D),
                BorderThickness = new Thickness(1),
                Tag = k,
                ToolTip = label
            };
            var icon = new Path
            {
                Data = ButtonCategoryIcons.Get(k),
                Fill = BtnTheme("AppFg", 0xEC, 0xEC, 0xEC),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            chip.Child = icon;
            AutomationProperties.SetName(chip, label);
            chip.MouseLeftButtonDown += ButtonCategoryChip_Click;
            return chip;
        }

        private void BuildButtonActionList()
        {
            try
            {
                if (ButtonActionPanel == null) return;
                ButtonActionPanel.Children.Clear();
                if (string.IsNullOrEmpty(_actionTargetButton)) return;
                string current = ButtonActionOf(_actionTargetButton);
                var menu = MouseButtons.MenuFor(_actionTargetButton);
                int index = 0;
                while (index < menu.Count)
                {
                    MouseButtons.MenuEntry header = menu[index];
                    if (!header.Header) { index++; continue; }
                    int end = index + 1;
                    while (end < menu.Count && !menu[end].Header) end++;
                    bool show = string.IsNullOrEmpty(_actionCategory)
                        || string.Equals(_actionCategory, header.Key, StringComparison.OrdinalIgnoreCase);
                    if (show)
                    {
                        ButtonActionPanel.Children.Add(new TextBlock
                        {
                            Text = LanguageService.Get(header.Key),
                            FontWeight = FontWeights.Bold,
                            FontSize = 11,
                            Foreground = BtnTheme("MutedFg", 0xA8, 0xA8, 0xA8),
                            Margin = new Thickness(0, 6, 0, 4)
                        });
                        var actions = new List<string>();
                        for (int i = index + 1; i < end; i++) actions.Add(menu[i].Key);
                        actions.Sort((a, b) => string.Compare(
                            ButtonActionLabel(a), ButtonActionLabel(b),
                            StringComparison.CurrentCultureIgnoreCase));
                        var group = new WrapPanel();
                        foreach (string action in actions)
                        {
                            var chip = MakeActionChip(action, current);
                            if (chip != null) group.Children.Add(chip);
                        }
                        ButtonActionPanel.Children.Add(group);
                    }
                    index = end;
                }
            }
            catch { }
        }

        private Border MakeActionChip(string action, string current)
        {
            if (string.IsNullOrEmpty(action)) return null;
            bool active = string.Equals(action, current, StringComparison.OrdinalIgnoreCase);
            var chip = new Border
            {
                MaxWidth = 200,
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(0, 0, 4, 4),
                Padding = new Thickness(7, 3, 7, 3),
                Cursor = Cursors.Hand,
                Background = active ? BtnTheme("ItemSelectedBg", 0x4A, 0x4A, 0x4A) : BtnTheme("CardBg", 0x2B, 0x2B, 0x2B),
                BorderBrush = active ? BtnTheme("Accent", 0x00, 0xFF, 0x00) : BtnTheme("CardBorder", 0x3D, 0x3D, 0x3D),
                BorderThickness = new Thickness(1),
                Tag = action
            };
            chip.Child = new TextBlock
            {
                Text = ButtonActionLabel(action),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = BtnTheme("AppFg", 0xEC, 0xEC, 0xEC)
            };
            chip.MouseEnter += ActionChip_Enter;
            chip.MouseLeave += ActionChip_Leave;
            chip.MouseLeftButtonDown += ButtonActionChip_Click;
            return chip;
        }

        private bool IsCurrentActionChip(Border chip)
        {
            try
            {
                if (chip == null || chip.Tag == null) return false;
                string action = chip.Tag as string;
                return !string.IsNullOrEmpty(action)
                    && string.Equals(action, ButtonActionOf(_actionTargetButton), StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private void ActionChip_Enter(object sender, MouseEventArgs e)
        {
            try
            {
                var chip = sender as Border;
                if (chip == null || IsCurrentActionChip(chip)) return;
                chip.Background = BtnTheme("ItemHoverBg", 0x3A, 0x3A, 0x3A);
            }
            catch { }
        }

        private void ActionChip_Leave(object sender, MouseEventArgs e)
        {
            try
            {
                var chip = sender as Border;
                if (chip == null || IsCurrentActionChip(chip)) return;
                chip.Background = BtnTheme("CardBg", 0x2B, 0x2B, 0x2B);
            }
            catch { }
        }

        private void ButtonCategoryChip_Click(object sender, MouseButtonEventArgs e)
        {
            try
            {
                var chip = sender as FrameworkElement;
                if (chip == null) return;
                e.Handled = true;
                _actionCategory = chip.Tag as string ?? string.Empty;
                BuildButtonCategoryPanel();
                BuildButtonActionList();
                if (ButtonActionScroll != null)
                {
                    try { ButtonActionScroll.ScrollToTop(); } catch { }
                }
            }
            catch { }
        }

        private void ButtonActionChip_Click(object sender, MouseButtonEventArgs e)
        {
            try
            {
                var chip = sender as FrameworkElement;
                if (chip == null) return;
                string action = chip.Tag as string;
                if (string.IsNullOrEmpty(action)) return;
                e.Handled = true;
                string button = _actionTargetButton;
                if (string.IsNullOrEmpty(button)) return;
                ApplyButtonAction(button, action);
            }
            catch { }
        }

        private void ButtonActionsClose_Click(object sender, RoutedEventArgs e)
        {
            CloseActionCard();
        }

        private void ButtonCategoryScroll_Loaded(object sender, RoutedEventArgs e)
        {
            ApplyCompactScrollBar(sender as ScrollViewer);
        }

        private static void ApplyCompactScrollBar(ScrollViewer sv)
        {
            try
            {
                if (sv == null) return;
                sv.ApplyTemplate();
                var vert = sv.Template.FindName("PART_VerticalScrollBar", sv) as ScrollBar;
                if (vert != null)
                {
                    vert.Width = 6;
                    vert.MinWidth = 6;
                }
                var horiz = sv.Template.FindName("PART_HorizontalScrollBar", sv) as ScrollBar;
                if (horiz != null)
                {
                    horiz.Height = 6;
                    horiz.MinHeight = 6;
                }
            }
            catch { }
        }

        internal void RefreshButtonsLanguage()
        {
            try
            {
                if (ButtonsAssignTitle == null) return;
                string keep = _actionTargetButton;
                ButtonsAssignTitle.Text = LanguageService.Get("buttons.assign_title");
                if (HandLeftButton != null) HandLeftButton.Content = LanguageService.Get("hand.left");
                if (HandRightButton != null) HandRightButton.Content = LanguageService.Get("hand.right");
                if (ButtonsReset != null) ButtonsReset.Content = LanguageService.Get("buttons.reset");
                UpdateCalibrateButton();
                UpdateHandToggle();
                BuildButtonRows();
                RebuildButtonsCombos();
                UpdateMacroLanguage();
                if (!string.IsNullOrEmpty(keep) && _buttonNodes.ContainsKey(keep))
                {
                    _actionTargetButton = keep;
                    BuildButtonCategoryPanel();
                    BuildButtonActionList();
                }
            }
            catch { }
        }

        private void UpdateHandToggle()
        {
            try
            {
                if (Shell == null) return;
                Brush idle = TryFindResource("AppFg") as Brush;
                if (idle == null) idle = Brushes.White;
                Brush active = BtnTheme("ItemSelectedBg", 0x4A, 0x4A, 0x4A);
                SetHandButton(HandLeftButton, Shell.LeftHanded, active, idle);
                SetHandButton(HandRightButton, !Shell.LeftHanded, active, idle);
            }
            catch { }
        }

        private static void SetHandButton(Button b, bool on, Brush active, Brush idle)
        {
            try
            {
                if (b == null) return;
                b.Background = on ? active : Brushes.Transparent;
                b.Foreground = idle;
                b.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            }
            catch { }
        }

        internal void LoadHandedness(string pid)
        {
            try
            {
                string v = string.IsNullOrEmpty(pid)
                    ? "right"
                    : GeneralStore.Get("HAND_" + pid, "right");
                Shell.LeftHanded = string.Equals(v, "left", StringComparison.OrdinalIgnoreCase);
            }
            catch { Shell.LeftHanded = false; }
            UpdateHandToggle();
        }

        internal void HandSideButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var fe = sender as FrameworkElement;
                bool left = string.Equals(fe != null ? fe.Tag as string : null, "left",
                    StringComparison.OrdinalIgnoreCase);
                Shell.LeftHanded = left;
                UpdateHandToggle();
                string pid = Shell.ActivePid();
                try
                {
                    if (!string.IsNullOrEmpty(pid)) GeneralStore.Set("HAND_" + pid, left ? "left" : "right");
                }
                catch { }
                try { Shell.SaveButtonsToSlot(); } catch { }
                ApplyHandednessToDevice(pid, left);
            }
            catch { }
        }

        private void UpdateCalibrateButton()
        {
            try
            {
                if (ButtonsCalibrate == null) return;
                ButtonsCalibrate.Content = LanguageService.Get(
                    _calibrationMode ? "buttons.calibrate_exit" : "buttons.calibrate");
                ButtonsCalibrate.ToolTip = LanguageService.Get("buttons.calibrate_hint");
            }
            catch { }
        }

        private void ButtonsCalibrate_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string pid = Shell.ActivePid();
                if (string.IsNullOrEmpty(pid))
                {
                    try { Shell.Log(LanguageService.GetLog("calib.no_device")); } catch { }
                    return;
                }
                _calibrationMode = !_calibrationMode;
                UpdateCalibrateButton();
                BuildButtonRows();
                RebuildButtonsCombos();
                SelectButtonNode(null);
                CloseActionCard();
                try
                {
                    Shell.SaveCalibrationProfile();
                    if (!_calibrationMode) Shell.Log(LanguageService.Get("buttons.calibrate_saved"));
                }
                catch { }
            }
            catch { }
        }

        internal void ResetDeviceOverrides(string pid)
        {
            try
            {
                if (string.IsNullOrEmpty(pid)) return;
                ClearPhysicalOverride(pid);
                ClearIndexChecks();
                MouseProtocol.ClearMouseButtonIndexCache(pid);
                InvalidateHardwareCache();
                _calibrationMode = false;
                UpdateCalibrateButton();
                try { GeneralStore.Set("HAND_" + pid, "right"); } catch { }
                LoadHandedness(pid);
                try { ApplyHandednessToDevice(pid, false); } catch { }
            }
            catch { }
        }


        private void ButtonsReset_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var answer = MessageBox.Show(
                    Window.GetWindow(this),
                    LanguageService.Get("buttons.reset_confirm"),
                    LanguageService.Get("buttons.reset_title"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes) return;

                string pid = Shell.ActivePid();
                if (!string.IsNullOrEmpty(pid))
                {
                    ClearPhysicalOverride(pid);
                    ClearIndexChecks();
                    MouseProtocol.ClearMouseButtonIndexCache(pid);
                    InvalidateHardwareCache();
                    ProfileStore.ClearCalibration(pid);
                }
                _calibrationMode = false;
                UpdateCalibrateButton();
                Shell.ButtonMap = MouseButtons.Defaults();
                try { Shell.SaveButtonsToSlot(); } catch { }
                BuildButtonRows();
                SyncButtonBlocking();
                RebuildButtonsCombos();
                CloseActionCard();
                SelectButtonNode(null);
                try { WriteButtonMapToDevice(); } catch { }
                try { Shell.Log(LanguageService.GetLog("buttons.reset_done")); } catch { }
            }
            catch { }
        }

        private void ApplyHandednessToDevice(string pid, bool left)
        {
            try
            {
                if (string.IsNullOrEmpty(pid)) return;
                var dev = Shell.ActiveDevice;
                if (dev == null || !dev.HardwareOk) return;
                int tid = DeviceSpecs.Get(pid).Tid;
                int gen = ++_handednessWriteGen;
                _ = Task.Run(() =>
                {
                    lock (_handednessWriteLock)
                    {
                        if (gen != _handednessWriteGen) return;
                        bool ok = false;
                        try { ok = MouseProtocol.TryApplyHandedness(pid, tid, left); } catch { }
                        try
                        {
                            Dispatcher.BeginInvoke(new Action(() =>
                            {
                                try
                                {
                                    if (gen == _handednessWriteGen)
                                        Shell.Log(LanguageService.GetLog(ok
                                            ? "buttons.onboard_ok"
                                            : "buttons.onboard_unsupported"));
                                }
                                catch { }
                            }));
                        }
                        catch { }
                    }
                });
            }
            catch { }
        }

        private string ButtonActionOf(string button)
        {
            try
            {
                string a;
                if (Shell.ButtonMap != null && Shell.ButtonMap.TryGetValue(button, out a)
                    && !string.IsNullOrEmpty(a))
                    return MouseButtons.NormalizeAction(a);
            }
            catch { }
            return MouseButtons.FactoryAction(button);
        }

        private string ButtonActionLabel(string action)
        {
            string macro = MacroStore.Label(action);
            if (macro != null) return macro;
            string key = MouseButtons.KeyActionLabel(action);
            if (key != null) return key;
            return StripShortcutHint(LanguageService.Get(MouseButtons.ActionLabelKey(action)));
        }

        private static string StripShortcutHint(string label)
        {
            if (string.IsNullOrEmpty(label)) return label;
            int open;
            if (label.EndsWith(")", StringComparison.Ordinal))
            {
                open = label.LastIndexOf(" (", StringComparison.Ordinal);
            }
            else if (label.EndsWith("\uFF09", StringComparison.Ordinal))
            {
                open = label.LastIndexOf(" \uFF08", StringComparison.Ordinal);
            }
            else
            {
                return label;
            }
            if (open <= 0) return label;
            string hint = label.Substring(open + 2, label.Length - open - 3).Trim();
            return LooksLikeShortcut(hint) ? label.Substring(0, open) : label;
        }

        private static bool LooksLikeShortcut(string hint)
        {
            if (string.IsNullOrEmpty(hint)) return false;
            if (hint.IndexOf('+') >= 0) return true;
            if (hint.Length >= 2 && hint.Length <= 3 && (hint[0] == 'F' || hint[0] == 'f'))
            {
                int number;
                if (int.TryParse(hint.Substring(1), out number) && number >= 1 && number <= 24) return true;
            }
            switch (hint.ToLowerInvariant())
            {
                case "prtsc":
                case "print screen":
                case "esc":
                case "escape":
                case "tab":
                case "enter":
                case "space":
                case "backspace":
                case "delete":
                case "del":
                case "insert":
                case "home":
                case "end":
                case "page up":
                case "page down":
                case "up":
                case "down":
                case "left":
                case "right":
                    return true;
                default:
                    return false;
            }
        }

        private void RebuildButtonsCombos()
        {
            try
            {
                if (!_activated) return;
                _buttonsComboLoading = true;
                foreach (string b in ActiveButtonIds())
                {
                    var combo = ButtonsComboFor(b);
                    if (combo == null) continue;
                    FillButtonCombo(combo, b);
                }

                if (_compactRow != null && _compactRow.Visibility == Visibility.Visible
                    && _compactCombo != null && !string.IsNullOrEmpty(_compactButton))
                    FillButtonCombo(_compactCombo, _compactButton);
            }
            catch { }
            finally { _buttonsComboLoading = false; }
        }

        private void FillButtonCombo(ComboBox combo, string b)
        {
            try
            {
                if (combo == null || string.IsNullOrEmpty(b)) return;
                combo.Items.Clear();

                var items = new List<ComboBoxItem>();
                var menu = MouseButtons.MenuFor(b);
                int index = 0;
                while (index < menu.Count)
                {
                    MouseButtons.MenuEntry header = menu[index];
                    if (!header.Header) { index++; continue; }
                    int end = index + 1;
                    while (end < menu.Count && !menu[end].Header) end++;
                    string head = LanguageService.Get(header.Key);
                    items.Add(new ComboBoxItem
                    {
                        Content = TrimmedMenuItem(head, true),
                        ToolTip = head,
                        Tag = null,

                        IsHitTestVisible = false,
                        Focusable = false,
                        FontSize = 11.5,

                        Background = BtnTheme("WellBg", 0x24, 0x24, 0x24),
                        Foreground = BtnTheme("MutedFg", 0xA8, 0xA8, 0xA8),
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        Padding = new Thickness(6, 3, 6, 3)
                    });
                    var actions = new List<string>();
                    for (int i = index + 1; i < end; i++) actions.Add(menu[i].Key);
                    actions.Sort((x, y) => string.Compare(
                        ButtonActionLabel(x), ButtonActionLabel(y),
                        StringComparison.CurrentCultureIgnoreCase));
                    foreach (string action in actions)
                    {
                        string label = ButtonActionLabel(action);
                        items.Add(new ComboBoxItem
                        {
                            Content = TrimmedMenuItem(label, false),
                            ToolTip = label,
                            Tag = action,
                            HorizontalContentAlignment = HorizontalAlignment.Stretch,
                            Padding = new Thickness(6, 0, 6, 0)
                        });
                    }
                    index = end;
                }

                string cur = ButtonActionOf(b);

                bool factory = string.Equals(cur, MouseButtons.Actions.DeviceDefault,
                    StringComparison.OrdinalIgnoreCase);
                combo.ToolTip = factory
                    ? LanguageService.Get("act.device_default")
                    : null;
                bool curListed = false;
                foreach (ComboBoxItem item in items)
                {
                    if (item.Tag is string t
                        && string.Equals(t, cur, StringComparison.OrdinalIgnoreCase))
                    { curListed = true; break; }
                }

                if (!curListed && !factory)
                {
                    string label = ButtonActionLabel(cur);
                    items.Add(new ComboBoxItem
                    {
                        Content = TrimmedMenuItem(label, false),
                        ToolTip = label,
                        Tag = cur,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        Padding = new Thickness(6, 0, 6, 0)
                    });
                }

                ApplyCompactDropDown(combo);
                foreach (ComboBoxItem item in items) combo.Items.Add(item);

                if (!factory)
                {
                    foreach (ComboBoxItem item in items)
                    {
                        if (item.Tag is string t
                            && string.Equals(t, cur, StringComparison.OrdinalIgnoreCase))
                        { combo.SelectedItem = item; break; }
                    }
                }
            }
            catch { }
        }

        private static TextBlock TrimmedMenuItem(string text, bool bold)
        {
            return new TextBlock
            {
                Text = text,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal
            };
        }

        private static void ApplyCompactDropDown(ComboBox combo)
        {
            try
            {
                var f = new FrameworkElementFactory(typeof(StackPanel));
                f.SetValue(FrameworkElement.WidthProperty, combo.Width);
                combo.ItemsPanel = new ItemsPanelTemplate(f);
            }
            catch { }
        }

        private string CaptureKeyAction(bool windowsMode)
        {
            try
            {
                var owner = Window.GetWindow(this);
                var dlg = new KeyCaptureWindow(windowsMode);
                if (owner != null) dlg.Owner = owner;
                bool? ok = dlg.ShowDialog();
                if (ok == true && !string.IsNullOrEmpty(dlg.ActionCode))
                    return dlg.ActionCode;
            }
            catch { }
            return null;
        }

        internal void ApplyButtonMap(Dictionary<string, string> map)
        {
            try
            {
                var clean = MouseButtons.Sanitize(map);
                try
                {
                    string pid = Shell.ActivePid();
                    var calibration = ProfileStore.LoadCalibration(pid);
                    if (calibration != null && calibration.Buttons != null)
                    {
                        foreach (var kv in calibration.Buttons)
                        {
                            if (DeviceHasButton(pid, kv.Key)) continue;
                            clean[kv.Key] = kv.Value;
                        }
                    }
                }
                catch { }
                Shell.ButtonMap = clean;
                BuildButtonRows();
                RebuildButtonsCombos();
                _actionTargetButton = null;
                if (ButtonActionsCard != null) ButtonActionsCard.Visibility = Visibility.Collapsed;
                SetCardRows(false);
                SyncButtonBlocking();
                InvalidateDpiSnapshot();
                SyncDpiWatch();
                RefreshMacrosUi();
            }
            catch { }
        }



        private void ButtonsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_buttonsComboLoading) return;
            try
            {
                var combo = sender as ComboBox;
                if (combo == null || combo.Tag == null) return;
                string button = MouseButtons.NormalizeButton(combo.Tag.ToString());
                if (string.IsNullOrEmpty(button)) return;
                var item = combo.SelectedItem as ComboBoxItem;
                if (item == null || !(item.Tag is string raw) || raw.Length == 0)
                {

                    RebuildButtonsCombos();
                    return;
                }
                ApplyButtonAction(button, raw);
            }
            catch { }
        }

        private void ApplyButtonAction(string button, string selected)
        {
            try
            {
                button = MouseButtons.NormalizeButton(button);
                if (string.IsNullOrEmpty(button) || string.IsNullOrEmpty(selected)) return;

                if (selected == MouseButtons.Actions.CaptureKey
                    || selected == MouseButtons.Actions.CaptureWin)
                {
                    try
                    {
                        var c = ButtonsComboFor(button);
                        if (c != null) c.IsDropDownOpen = false;
                    }
                    catch { }
                    string captured = CaptureKeyAction(selected == MouseButtons.Actions.CaptureWin);
                    if (string.IsNullOrEmpty(captured))
                    {
                        RebuildButtonsCombos();
                        RefreshActionCard();
                        return;
                    }
                    selected = captured;
                }

                string action = MouseButtons.NormalizeAction(selected);
                if (Shell.ButtonMap == null) Shell.ButtonMap = MouseButtons.Defaults();
                Shell.ButtonMap[button] = action;
                if (MouseButtons.IsHookable(button)) SyncButtonBlocking();
                if (button == MouseButtons.DpiPlus || button == MouseButtons.DpiMinus
                    || button == MouseButtons.DpiTop
                    || button == MouseButtons.EdgeForward || button == MouseButtons.EdgeBack)
                {
                    InvalidateDpiSnapshot();
                    InvalidateHardwareCache();
                    SyncDpiWatch();
                }

                RebuildButtonsCombos();
                try { Shell.SaveButtonsToSlot(); } catch { }
                if (_calibrationMode) { try { Shell.SaveCalibrationProfile(); } catch { } }
                try { WriteButtonMapToDevice(button); } catch { }

                _actionTargetButton = button;
                RefreshActionCard();
                RefreshMacrosUi();
            }
            catch { }
        }

        private static bool DeviceHasButton(string pid, string id)
        {
            try
            {
                var spec = DeviceSpecs.Get(pid);
                if (spec == null) return false;
                var ids = spec.ButtonIds;
                if (ids != null)
                {
                    foreach (string x in ids)
                        if (string.Equals(x, id, StringComparison.OrdinalIgnoreCase)) return true;
                }
                if (spec.SlotMap != null)
                {
                    foreach (var kv in spec.SlotMap)
                        if (string.Equals(MouseButtons.NormalizeButton(kv.Key), id,
                            StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
            return false;
        }

        private static string DeclaredIdForSignal(string pid, string signal)
        {
            try
            {
                var spec = DeviceSpecs.Get(pid);
                if (spec == null || spec.ButtonSignals == null) return null;
                foreach (var kv in spec.ButtonSignals)
                {
                    if (!string.Equals(kv.Value, signal, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!DeviceHasButton(pid, kv.Key)) continue;
                    return MouseButtons.NormalizeButton(kv.Key);
                }
            }
            catch { }
            return null;
        }


        private string _diagPid = string.Empty;

        private void EnsurePhysicalMap(string pid, int tid)
        {
            try
            {
                string firmware = string.Empty;
                var dev = Shell.ActiveDevice;
                if (dev != null && string.Equals(dev.Pid, pid, StringComparison.OrdinalIgnoreCase))
                    firmware = dev.Firmware;
                if (!string.Equals(_diagPid, pid, StringComparison.OrdinalIgnoreCase))
                {
                    ButtonDiagnostics.Begin(pid);
                    _diagPid = pid;
                }
                ButtonDiagnostics.Set("Device.Firmware", firmware);
                if (dev != null) ButtonDiagnostics.Set("Device.Model", dev.GuessModel);
                PhysicalMapLearner.Ensure(pid, tid, firmware);
                PhysicalMapLearner.DumpTable(pid, tid);
            }
            catch { }
        }

        private Dictionary<string, List<byte>> ResolveButtonHardware(string pid, int tid)
        {
            lock (_hardwareCacheLock)
            {
                if (_hardwareCache != null
                    && string.Equals(_hardwareCachePid, pid, StringComparison.OrdinalIgnoreCase))
                    return _hardwareCache;
            }

            EnsurePhysicalMap(pid, tid);

            var hardware = new Dictionary<string, List<byte>>(StringComparer.OrdinalIgnoreCase);
            var claimed = new HashSet<byte>();
            try
            {
                try
                {
                    var schema = SchemaButtons(pid);
                    foreach (var kv in schema)
                    {
                        if (!DeviceHasButton(pid, kv.Key)) continue;
                        if (kv.Value < 0x01 || claimed.Contains(kv.Value)) continue;
                        hardware[kv.Key] = new List<byte> { kv.Value };
                        claimed.Add(kv.Value);
                    }
                }
                catch { }

                AssignHardware(hardware, claimed, pid, MouseButtons.Middle, 0x03);
                AssignHardware(hardware, claimed, pid, MouseButtons.X1, 0x04);
                AssignHardware(hardware, claimed, pid, MouseButtons.X2, 0x05);

                VerifyHardware(pid, tid, hardware);
            }
            catch { }

            bool complete = true;
            var missing = new List<string>();
            foreach (string id in new[]
            {
                MouseButtons.DpiPlus, MouseButtons.DpiTop, MouseButtons.DpiMinus, MouseButtons.ProfileBottom
            })
            {
                if (!DeviceHasButton(pid, id)) continue;
                List<byte> hw;
                if (!hardware.TryGetValue(id, out hw) || hw == null || hw.Count == 0)
                {
                    complete = false;
                    missing.Add(id);
                }
            }

            try
            {
                foreach (string id in MouseButtons.Order)
                    ButtonDiagnostics.Set("Declared." + id, DeviceHasButton(pid, id) ? "yes" : "no");
                foreach (var kv in hardware)
                    if (kv.Value != null && kv.Value.Count > 0)
                        ButtonDiagnostics.Set("Resolved." + kv.Key, "0x" + kv.Value[0].ToString("X2"));
                foreach (string id in new[]
                {
                    MouseButtons.DpiPlus, MouseButtons.DpiMinus,
                    MouseButtons.DpiTop, MouseButtons.ProfileBottom
                })
                {
                    List<byte> topHw;
                    if (!hardware.TryGetValue(id, out topHw) || topHw == null || topHw.Count == 0) continue;
                    int cat;
                    byte[] data;
                    byte[] raw;
                    if (!MouseProtocol.TryGetButtonFunction(pid, tid, 1, topHw[0], false,
                        out cat, out data, out raw)) continue;
                    ButtonDiagnostics.Set("Function." + id,
                        "0x" + topHw[0].ToString("X2") + " category=0x" + cat.ToString("X2")
                        + " " + CategoryWord(cat));
                }
                ButtonDiagnostics.Set("Layout.Complete", complete ? "yes" : "no");
                foreach (string id in new[]
                {
                    MouseButtons.DpiPlus, MouseButtons.DpiMinus,
                    MouseButtons.DpiTop, MouseButtons.ProfileBottom
                })
                {
                    if (!DeviceHasButton(pid, id)) continue;
                    List<byte> hw;
                    string issue = id + ".no_index";
                    if (hardware.TryGetValue(id, out hw) && hw != null && hw.Count > 0)
                        ButtonDiagnostics.ClearIssue(issue);
                    else
                        ButtonDiagnostics.Issue(issue);
                }
            }
            catch { }

            if (!complete)
            {
                try
                {
                    DiagnosticLog.Info("buttons.map_missing " + pid
                        + " " + string.Join(",", missing));
                }
                catch { }
            }
            else
            {
                try
                {
                    foreach (string id in new[]
                    {
                        MouseButtons.DpiPlus, MouseButtons.DpiTop, MouseButtons.DpiMinus, MouseButtons.ProfileBottom
                    })
                    {
                        List<byte> hw;
                        if (!hardware.TryGetValue(id, out hw) || hw == null || hw.Count == 0)
                            continue;
                        DiagnosticLog.Info("buttons.map " + pid + " " + id + "="
                            + hw[0].ToString("X2"));
                    }
                }
                catch { }
            }

            if (complete)
            {
                lock (_hardwareCacheLock)
                {
                    _hardwareCache = hardware;
                    _hardwareCachePid = pid;
                }
            }
            return hardware;
        }

        private void InvalidateHardwareCache()
        {
            lock (_hardwareCacheLock)
            {
                _hardwareCache = null;
                _hardwareCachePid = string.Empty;
            }
        }

        private static void AssignHardware(Dictionary<string, List<byte>> hardware,
            HashSet<byte> claimed, string pid, string id, byte index)
        {
            if (hardware.ContainsKey(id)) return;
            if (!DeviceHasButton(pid, id)) return;
            if (claimed.Contains(index)) return;
            hardware[id] = new List<byte> { index };
            claimed.Add(index);
        }


        private static Dictionary<string, byte> SchemaButtons(string pid)
        {
            var map = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
            var used = new HashSet<byte>();
            bool hasStatic = false;
            bool hasLearned = false;
            try
            {
                var spec = DeviceSpecs.Get(pid);
                if (spec != null && spec.Physical != null)
                {
                    foreach (var kv in spec.Physical)
                    {
                        string id = MouseButtons.NormalizeButton(kv.Value);
                        if (string.IsNullOrEmpty(id)) continue;
                        if (map.ContainsKey(id) || used.Contains(kv.Key)) continue;
                        map[id] = kv.Key;
                        used.Add(kv.Key);
                        hasStatic = true;
                    }
                }
                foreach (var kv in PhysicalMapStore.Load(pid, null))
                {
                    if (used.Contains(kv.Key)) continue;
                    string id = MouseButtons.NormalizeButton(kv.Value);
                    if (string.IsNullOrEmpty(id)) continue;
                    if (map.ContainsKey(id)) continue;
                    map[id] = kv.Key;
                    used.Add(kv.Key);
                    hasLearned = true;
                }
                if (!hasStatic && !hasLearned)
                {
                    foreach (var kv in LoadPhysicalOverride(pid))
                    {
                        if (used.Contains(kv.Key)) continue;
                        string id = MouseButtons.NormalizeButton(kv.Value);
                        if (string.IsNullOrEmpty(id)) continue;
                        if (map.ContainsKey(id)) continue;
                        map[id] = kv.Key;
                        used.Add(kv.Key);
                    }
                }
            }
            catch { }
            return map;
        }

        private static readonly object _indexCheckLock = new object();
        private static readonly HashSet<string> _indexPresent =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _indexMissing =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static string IndexKey(string pid, int tid, byte index)
        {
            return (pid ?? string.Empty).Trim().ToUpperInvariant()
                + ":" + tid.ToString("X2") + ":" + index.ToString("X2");
        }

        private static void VerifyHardware(string pid, int tid,
            Dictionary<string, List<byte>> hardware)
        {
            if (hardware == null || hardware.Count == 0) return;
            var remove = new List<string>();
            foreach (var kv in hardware)
            {
                if (kv.Value == null || kv.Value.Count == 0) continue;
                if (IndexMissing(pid, tid, kv.Value[0])) remove.Add(kv.Key);
            }
            foreach (string id in remove)
            {
                List<byte> hw;
                if (!hardware.TryGetValue(id, out hw) || hw == null || hw.Count == 0) continue;
                byte index = hw[0];
                hardware.Remove(id);
                try
                {
                    DiagnosticLog.Info("physical.missing " + pid + " "
                        + id + "=0x" + index.ToString("X2"));
                }
                catch { }
                ButtonDiagnostics.Set("Resolved." + id,
                    "none:no_answer_0x" + index.ToString("X2"));
                ButtonDiagnostics.Issue(id + ".not_exposed");
            }
        }

        private static string CategoryWord(int cat)
        {
            switch (cat)
            {
                case 0x00: return "disabled";
                case 0x01: return "mouse button";
                case 0x02: return "keyboard key";
                case 0x06: return "DPI switch";
                case 0x07: return "profile switch";
                case 0x0A: return "consumer key";
                case 0x0B: return "double click";
                case 0x0C: return "secondary layer";
                default: return "other";
            }
        }

        private static void ClearIndexChecks()
        {
            lock (_indexCheckLock)
            {
                _indexPresent.Clear();
                _indexMissing.Clear();
            }
        }

        private static bool IndexMissing(string pid, int tid, byte index)
        {
            if (index <= 0x01) return false;
            string key = IndexKey(pid, tid, index);
            lock (_indexCheckLock)
            {
                if (_indexPresent.Contains(key)) return false;
                if (_indexMissing.Contains(key)) return true;
            }
            if (!ControlReadable(pid, tid)) return false;
            if (IndexReadable(pid, tid, index)) return false;
            if (!ControlReadable(pid, tid)) return false;
            if (IndexReadable(pid, tid, index)) return false;
            lock (_indexCheckLock) { _indexMissing.Add(key); }
            return true;
        }

        private static bool ControlReadable(string pid, int tid)
        {
            for (int profile = 1; profile <= 5; profile++)
            {
                int cat;
                byte[] data;
                byte[] raw;
                if (MouseProtocol.TryGetButtonFunction(pid, tid, profile, 0x01, false,
                    out cat, out data, out raw))
                    return true;
            }
            return false;
        }

        private static bool IndexReadable(string pid, int tid, byte index)
        {
            string key = IndexKey(pid, tid, index);
            lock (_indexCheckLock)
            {
                if (_indexPresent.Contains(key)) return true;
            }
            for (int profile = 1; profile <= 5; profile++)
            {
                int cat;
                byte[] data;
                byte[] raw;
                if (!MouseProtocol.TryGetButtonFunction(pid, tid, profile, index, false,
                    out cat, out data, out raw))
                    continue;
                lock (_indexCheckLock) { _indexPresent.Add(key); }
                return true;
            }
            return false;
        }


        private static string PhysicalKey(string pid)
        {
            return "PHYS_" + (pid ?? string.Empty).Trim().ToUpperInvariant();
        }


        private static Dictionary<byte, string> LoadPhysicalOverride(string pid)
        {
            var map = new Dictionary<byte, string>();
            try
            {
                string s = GeneralStore.Get(PhysicalKey(pid), null);
                if (string.IsNullOrEmpty(s)) return map;
                foreach (string part in s.Split(','))
                {
                    string t = part.Trim();
                    if (t.Length == 0) continue;
                    int colon = t.IndexOf(':');
                    if (colon <= 0) continue;
                    int v;
                    if (!int.TryParse(t.Substring(0, colon).Trim(),
                            NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v))
                        continue;
                    if (v < 0x06 || v > 0xFF) continue;
                    string id = MouseButtons.NormalizeButton(t.Substring(colon + 1).Trim());
                    if (string.IsNullOrEmpty(id)) continue;
                    map[(byte)v] = id;
                }
            }
            catch { }
            return map;
        }

        private static void ClearPhysicalOverride(string pid)
        {
            try
            {
                if (string.IsNullOrEmpty(pid)) return;
                GeneralStore.Set(PhysicalKey(pid), string.Empty);
            }
            catch { }
        }



        private static bool DpiAssignmentUnwritten(string pid, Dictionary<string, string> map,
            Dictionary<string, List<byte>> hardware)
        {
            try
            {
                foreach (string b in new[] { MouseButtons.DpiPlus, MouseButtons.DpiTop, MouseButtons.DpiMinus, MouseButtons.ProfileBottom })
                {
                    if (!DeviceHasButton(pid, b)) continue;
                    List<byte> hw;
                    if (hardware != null && hardware.TryGetValue(b, out hw)
                        && hw != null && hw.Count > 0) continue;
                    string a;
                    if (map == null || !map.TryGetValue(b, out a)) continue;
                    if (string.Equals(b, MouseButtons.DpiTop, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(b, MouseButtons.ProfileBottom,
                            StringComparison.OrdinalIgnoreCase))
                        return true;
                    if (string.Equals(MouseButtons.NormalizeAction(a),
                        MouseButtons.FactoryAction(b), StringComparison.OrdinalIgnoreCase)) continue;
                    return true;
                }
            }
            catch { }
            return false;
        }

        internal void ApplyStoredButtonMap()
        {
            try { WriteButtonMapToDevice(); } catch { }
        }

        private void WriteButtonMapToDevice(string onlyId = null)
        {
            try
            {
                var dev = Shell.ActiveDevice;
                if (dev == null || !dev.HardwareOk) return;
                string pid = Shell.ActivePid();
                if (string.IsNullOrEmpty(pid)) return;
                int tid = DeviceSpecs.Get(pid).Tid;
                bool leftHanded = Shell.LeftHanded;
                Dictionary<string, string> map = null;
                try { map = MouseButtons.Sanitize(Shell.ButtonMap); } catch { map = null; }
                if (map == null) map = MouseButtons.Defaults();
                try
                {
                    var activeIds = ActiveButtonIds();
                    foreach (string b in MouseButtons.Order)
                    {
                        if (!activeIds.Contains(b)) continue;
                        string a;
                        if (!map.TryGetValue(b, out a)) continue;
                        if (MacroStore.IsMacroAction(a))
                            map[b] = MouseButtons.FactoryAction(b);
                        else if (MouseButtons.NormalizeAction(a) == MouseButtons.Actions.DeviceDefault)
                            map[b] = MouseButtons.FactoryAction(b);
                    }
                }
                catch { }
                var snapshot = map;
                int gen = ++_buttonMapWriteGen;

                _ = Task.Run(() =>
                {
                    OpResult r = OpResult.Failed;
                    Dictionary<string, List<byte>> hardware = null;
                    bool dpiUnwritten = false;
                    lock (_buttonMapWriteLock)
                    {
                        if (gen != _buttonMapWriteGen) return;
                        try
                        {
                            try { RepairScrollButtons(pid, tid); } catch { }
                            try { MouseProtocol.TryApplyHandedness(pid, tid, leftHanded); } catch { }
                            try
                            {
                                hardware = ResolveButtonHardware(pid, tid);
                                int profile;
                                if (!MouseProtocol.TryGetActiveProfile(pid, tid, out profile))
                                    profile = 0;
                                r = MouseProtocol.TrySetButtonMap(pid, tid, snapshot, hardware, profile, onlyId);
                            }
                            catch { r = OpResult.Failed; }
                            try { dpiUnwritten = DpiAssignmentUnwritten(pid, snapshot, hardware); } catch { }
                        }
                        catch { }
                    }

                    try
                    {
                        Shell.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            try
                            {
                                if (gen != _buttonMapWriteGen) return;
                                if (r == OpResult.Ok)
                                    Shell.Log(LanguageService.GetLog("buttons.onboard_ok"));
                                else if (r == OpResult.NotSupported)
                                    Shell.Log(LanguageService.GetLog("buttons.onboard_unsupported"));
                                else
                                    Shell.Log(LanguageService.GetLog("buttons.onboard_failed"));

                                if (dpiUnwritten)
                                    Shell.Log(LanguageService.GetLog("buttons.dpi_unresolved"));
                            }
                            catch { }
                        }));
                    }
                    catch { }
                });
            }
            catch { }
        }

        private string AssignedButtonAction(string button)
        {
            try
            {
                if (Shell.ButtonMap != null)
                {
                    string a;
                    if (Shell.ButtonMap.TryGetValue(button, out a)) return a ?? string.Empty;
                }
            }
            catch { }
            return string.Empty;
        }

        private static bool IsDpiAction(string a)
        {
            return string.Equals(a, MouseButtons.Actions.DpiNext, StringComparison.OrdinalIgnoreCase)
                || string.Equals(a, MouseButtons.Actions.DpiPrev, StringComparison.OrdinalIgnoreCase)
                || string.Equals(a, MouseButtons.Actions.DpiContinuous, StringComparison.OrdinalIgnoreCase);
        }

        private string TopIdForDpiAction(string pid, bool plus)
        {
            try
            {
                string want = plus ? MouseButtons.Actions.DpiNext : MouseButtons.Actions.DpiPrev;
                string found = null;
                foreach (string id in new[]
                {
                    MouseButtons.DpiPlus, MouseButtons.DpiMinus, MouseButtons.Extra,
                    MouseButtons.X1, MouseButtons.X2
                })
                {
                    if (!DeviceHasButton(pid, id)) continue;
                    string action = AssignedButtonAction(id);
                    if (string.IsNullOrEmpty(action)) continue;
                    if (string.Equals(MouseButtons.NormalizeAction(action),
                            MouseButtons.Actions.DeviceDefault, StringComparison.OrdinalIgnoreCase))
                        action = MouseButtons.FactoryAction(id);
                    if (!string.Equals(MouseButtons.NormalizeAction(action), want,
                            StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (found != null) return null;
                    found = id;
                }
                return found;
            }
            catch { return null; }
        }

        private string ButtonFromDpiChange(int oldVal, int read, string pid, int tid)
        {
            try
            {
                var s = _dpiGuardStages;
                if (s != null && s.Count >= 2)
                {
                    int a = s.IndexOf(oldVal);
                    int b = s.IndexOf(read);
                    if (a >= 0 && b >= 0 && a != b)
                    {
                        int n = s.Count;
                        int fwd = (b - a + n) % n;
                        int back = (a - b + n) % n;
                        if (DeviceHasButton(pid, MouseButtons.DpiTop))
                            return MouseButtons.DpiTop;
                        return TopIdForDpiDirection(pid, tid, fwd <= back);
                    }
                }
            }
            catch { }
            if (DeviceHasButton(Shell.ActivePid(), MouseButtons.DpiTop))
                return MouseButtons.DpiTop;
            return TopIdForDpiDirection(pid, tid, read > oldVal);
        }

        private string TopIdForDpiDirection(string pid, int tid, bool plus)
        {
            try
            {
                if (DeviceHasButton(pid, MouseButtons.DpiTop))
                    return MouseButtons.DpiTop;

                string declared = DeclaredIdForSignal(pid,
                    plus ? MouseButtons.SignalDpiUp : MouseButtons.SignalDpiDown);
                if (!string.IsNullOrEmpty(declared)) return declared;

                string byAction = TopIdForDpiAction(pid, plus);
                if (!string.IsNullOrEmpty(byAction)) return byAction;

                Dictionary<string, List<byte>> hw = null;
                try
                {
                    lock (_hardwareCacheLock)
                    {
                        if (_hardwareCache != null
                            && string.Equals(_hardwareCachePid, pid, StringComparison.OrdinalIgnoreCase))
                            hw = _hardwareCache;
                    }
                }
                catch { }

                if (hw != null)
                {
                    List<byte> cached;
                    if (hw.TryGetValue(plus ? MouseButtons.DpiPlus : MouseButtons.DpiMinus, out cached)
                        && cached != null && cached.Count > 0)
                    {
                        byte target = cached[0];
                        foreach (var kv in hw)
                        {
                            if (kv.Value == null || kv.Value.Count == 0) continue;
                            if (kv.Value[0] != target) continue;
                            if (!DeviceHasButton(pid, kv.Key)) continue;
                            return kv.Key;
                        }
                    }
                }
            }
            catch { }
            return plus ? MouseButtons.DpiPlus : MouseButtons.DpiMinus;
        }

        private bool DpiGuardWanted()
        {
            try
            {
                if (Shell.IsClosed || Shell.ActiveDevice == null) return false;

                if (DeviceHasButton(Shell.ActivePid(), MouseButtons.DpiTop))
                    return !IsDpiAction(EffectiveButtonAction(MouseButtons.DpiTop));
                return !IsDpiAction(EffectiveButtonAction(MouseButtons.DpiPlus))
                    || !IsDpiAction(EffectiveButtonAction(MouseButtons.DpiMinus));
            }
            catch { return false; }
        }

        private string EffectiveButtonAction(string button)
        {
            string a = MouseButtons.NormalizeAction(AssignedButtonAction(button));
            if (string.IsNullOrEmpty(a)
                || string.Equals(a, MouseButtons.Actions.DeviceDefault, StringComparison.OrdinalIgnoreCase))
                a = MouseButtons.FactoryAction(button);
            return a;
        }

        private bool DpiWatchWanted()
        {
            try { return !Shell.IsClosed && Shell.ActiveDevice != null; }
            catch { return false; }
        }

        private void SyncDpiWatch()
        {
            try
            {
                if (!DpiWatchWanted()) { StopDpiListen(); return; }
                if (!_dpiLoopRunning) StartDpiListen();
            }
            catch { }
        }

        internal bool DpiWatcherActive
        {
            get
            {
                try { return _dpiLoopRunning && DpiWatchWanted(); }
                catch { return false; }
            }
        }

        private void SyncButtonBlocking()
        {
            try
            {
                var blocked = new List<string>();
                var macros = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var active = ActiveButtonIds();
                if (Shell.ButtonMap != null)
                {
                    foreach (string b in MouseButtons.Order)
                    {
                        if (!MouseButtons.IsHookable(b)) continue;
                        string a;
                        if (!Shell.ButtonMap.TryGetValue(b, out a)) continue;
                        if (MacroStore.IsMacroAction(a)) macros[b] = a;
                        if (!active.Contains(b)) continue;
                        if (string.Equals(a, MouseButtons.Actions.Disabled, StringComparison.OrdinalIgnoreCase)
                                || string.Equals(a, MouseButtons.Actions.DpiNext, StringComparison.OrdinalIgnoreCase)
                                || string.Equals(a, MouseButtons.Actions.DpiPrev, StringComparison.OrdinalIgnoreCase)
                                || string.Equals(a, MouseButtons.Actions.DpiContinuous, StringComparison.OrdinalIgnoreCase)
                                || MacroStore.IsMacroAction(a))
                            blocked.Add(b);
                    }
                }
                ButtonRemapService.SetMacroButtons(macros);
                ButtonRemapService.SetBlockedButtons(blocked);
            }
            catch { }
        }

        private const int HwProfileCount = 5;


        private static void RepairScrollButtons(string pid, int tid)
        {
            try
            {
                for (int profile = 1; profile <= HwProfileCount; profile++)
                {
                    RepairScrollButton(pid, tid, profile, 0x09);
                    RepairScrollButton(pid, tid, profile, 0x0A);
                }
            }
            catch { }
        }

        private static void RepairScrollButton(string pid, int tid, int profile, byte button)
        {
            try
            {
                int cat;
                byte[] data;
                byte[] raw;
                if (!MouseProtocol.TryGetButtonFunction(pid, tid, profile, button, false,
                    out cat, out data, out raw))
                    return;

                if (cat == MouseProtocol.BtnFuncMouse
                    && data != null && data.Length >= 1 && data[0] == button) return;
                MouseProtocol.TrySetButtonFunction(pid, tid, profile, button, false,
                    MouseProtocol.BtnFuncMouse, new byte[] { button });
            }
            catch { }
        }

        internal void InvalidateDpiSnapshot()
        {
            try
            {
                _dpiGuardStages = null;
                _dpiGuardStagesActive = 0;
                _dpiGuardPid = string.Empty;
                _dpiGuardCaptureAt = DateTime.MinValue;
            }
            catch { }
        }

        private async Task CaptureDpiSnapshotAsync(string pid, int tid)
        {
            try
            {
                _dpiGuardCaptureAt = DateTime.UtcNow;
                List<int> stages = null;
                int active = 0;
                await Task.Run(() =>
                {
                    try
                    {
                        int a;
                        List<int> s;
                        if (MouseProtocol.TryGetDpiStages(pid, tid, out a, out s) && s != null && s.Count > 0)
                        {
                            active = a;
                            stages = s;
                        }
                    }
                    catch { }
                });
                if (stages != null)
                {
                    _dpiGuardStages = stages;
                    _dpiGuardStagesActive = active;
                    _dpiGuardPid = pid;
                    try
                    {
                        string activePid = Shell.ActivePid();
                        var dev = Shell.ActiveDevice;
                        if (dev != null
                            && string.Equals(activePid, pid, StringComparison.OrdinalIgnoreCase))
                        {
                            dev.HwStages = stages;
                            dev.HwActive = active;
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private async Task<bool> RestoreDpiAsync(string pid, int tid, int oldDpi)
        {
            List<int> usedStages = null;
            int usedActive = 0;
            bool ok = false;
            try
            {
                await Task.Run(() =>
                {
                    try
                    {
                        List<int> snap = _dpiGuardStages;
                        int snapActive = _dpiGuardStagesActive;
                        bool samePid = string.Equals(_dpiGuardPid, pid, StringComparison.OrdinalIgnoreCase);
                        if (samePid && snap != null && snap.Count > 0)
                            ok = MouseProtocol.TrySetDpiStageTable(pid, tid, snap, snapActive);
                        if (!ok)
                        {
                            int a;
                            List<int> s;
                            if (MouseProtocol.TryGetDpiStages(pid, tid, out a, out s) && s != null && s.Count > 0)
                            {
                                int idx = s.IndexOf(oldDpi);
                                if (idx >= 0)
                                {
                                    ok = idx + 1 == a
                                        || MouseProtocol.TrySetDpiStageTable(pid, tid, s, idx + 1);
                                    if (ok) { usedStages = s; usedActive = idx + 1; }
                                }
                            }
                        }
                    }
                    catch { }
                });

                if (!ok)
                {
                    try { ok = MouseProtocol.TrySetDpi(pid, tid, oldDpi); } catch { ok = false; }
                }
                if (ok && usedStages != null)
                {
                    _dpiGuardStages = usedStages;
                    _dpiGuardStagesActive = usedActive;
                    _dpiGuardPid = pid;
                }
                return ok;
            }
            catch { return false; }
        }

        private void StartDpiListen()
        {
            try
            {
                StopDpiListen();
                _dpiListenPid = Shell.ActivePid();
                _dpiListenBaseline = -1;
                InvalidateDpiSnapshot();
                var cts = new CancellationTokenSource();
                _dpiListenCts = cts;
                _dpiLoopRunning = true;
                try { DiagnosticLog.Info("dpi.watch start " + _dpiListenPid); } catch { }
                _ = DpiListenLoopAsync(cts);
                _ = WarmDpiBaselineAsync(cts.Token);
            }
            catch { }
        }

        private static async Task<int?> ReadDpiAsync(string pid, int tid)
        {
            int read = 0;
            bool ok = false;
            await Task.Run(() =>
            {
                try
                {
                    int x, y;
                    if (MouseProtocol.TryGetDpiQuick(pid, tid, out x, out y)) { read = x; ok = true; }
                }
                catch { }
            });
            return ok ? (int?)read : null;
        }

        private async Task WarmDpiBaselineAsync(CancellationToken token)
        {
            try
            {
                string pid = Shell.ActivePid();
                var dev = Shell.ActiveDevice;
                if (dev == null || string.IsNullOrEmpty(pid)) return;
                int tid = DeviceSpecs.Get(pid).Tid;

                try { await CaptureDpiSnapshotAsync(pid, tid); } catch { }

                int? dpiRead = await ReadDpiAsync(pid, tid);
                if (token.IsCancellationRequested || Shell.IsClosed || !DpiWatchWanted()) return;
                if (!string.Equals(Shell.ActivePid(), pid, StringComparison.OrdinalIgnoreCase)) return;
                if (dpiRead.HasValue)
                {
                    int read = dpiRead.Value;
                    try { _dpiListenBaseline = read; } catch { }
                    if (dev.HwDpi <= 0) { try { dev.HwDpi = read; } catch { } }
                }
            }
            catch { }
        }

        private readonly object _indicatorGate = new object();

        private void FlashIndicator(string pid, int tid)
        {
            try
            {
                var spec = DeviceSpecs.Get(pid);
                if (spec == null || spec.Lighting == null || !spec.Lighting.Indicator) return;
                if (Shell.LightZones == null || !Shell.LightZones.Contains(LightZones.Wheel)) return;
                var device = Shell.ActiveDevice;
                if (device == null) return;

                string zone = LightZones.Wheel;
                string fx = Shell.LightEffect;
                string speed = Shell.LightSpeed;
                int bright = Shell.LightBrightness;
                string restore = "FFFFFF";
                Color current;
                if (Shell.LightColors != null && Shell.LightColors.TryGetValue(zone, out current))
                    restore = LightingColors.ToHex(current);

                CancellationTokenSource old;
                var cts = new CancellationTokenSource();
                lock (_indicatorGate) { old = _indicatorCts; _indicatorCts = cts; }
                if (old != null) { try { old.Cancel(); } catch { } }

                Task.Run(async delegate
                {
                    try
                    {
                        string hex = StatusLight.ColorFor(device);
                        if (!MouseLighting.ApplyZone(pid, tid, zone, LightingFx.Static, hex, speed, bright)) return;
                        await Task.Delay(900, cts.Token).ConfigureAwait(false);
                        MouseLighting.ApplyZone(pid, tid, zone, fx, restore, speed, bright);
                        try { MouseLighting.Invalidate(pid); } catch { }
                    }
                    catch (OperationCanceledException) { }
                    catch { }
                });
            }
            catch { }
        }

        internal void ShowStatusLight()
        {
            try
            {
                string pid = Shell != null ? Shell.ActivePid() : null;
                if (string.IsNullOrEmpty(pid)) return;
                var spec = DeviceSpecs.Get(pid);
                if (spec == null) return;
                FlashIndicator(pid, spec.Tid);
            }
            catch { }
        }

        private void StopDpiListen()
        {
            try
            {
                var cts = _dpiListenCts;
                _dpiListenCts = null;
                _dpiLoopRunning = false;
                if (cts != null)
                {
                    try { cts.Cancel(); } catch { }
                    try { cts.Dispose(); } catch { }
                }
            }
            catch { }
        }

        internal void SyncButtonsAutoListen()
        {
            try
            {
                bool want = !Shell.IsClosed
                    && Shell.CurrentPage == PageId.Buttons
                    && Shell.ActiveDevice != null;
                if (want)
                {
                    InvalidateHardwareCache();
                    WarmButtonHardware();
                }
                SyncDpiWatch();
            }
            catch { }
        }

        internal void RefreshButtonHardware()
        {
            try
            {
                InvalidateHardwareCache();
                BuildButtonRows();
            }
            catch { }
        }

        internal void OnShellShown()
        {
            try
            {
                if (Shell == null || Shell.IsClosed) return;
                int pending = _dpiPendingRead;
                _dpiPendingRead = 0;
                try
                {
                    if (pending > 0 && Shell.DpiIntentDpi > 0
                        && pending != Shell.DpiIntentDpi
                        && (DateTime.UtcNow - Shell.DpiIntentAt).TotalSeconds < 3.0)
                        pending = 0;
                }
                catch { }
                if (pending > 0)
                {
                    bool followed = false;
                    string pid = Shell.ActivePid();
                    try { followed = Shell.FollowProfileByHwDpi(pid, pending); } catch { }
                    if (!followed) { try { Shell.AdoptHardwareDpi(pending); } catch { } }
                }
                _dpiResyncRequested = true;
                SyncDpiWatch();
            }
            catch { }
        }

        private async Task DpiListenLoopAsync(CancellationTokenSource cts)
        {
            CancellationToken token;
            try { token = cts.Token; }
            catch { return; }
            try
            {
                long workMs = 0;
                while (!token.IsCancellationRequested && !Shell.IsClosed && DpiWatchWanted())
                {
                    int poll = !Shell.ShownOnScreen
                        ? 250
                        : (Shell.CurrentPage == PageId.Buttons ? 100 : 150);
                    int wait = (int)Math.Max(10, poll - workMs);
                    try { await Task.Delay(wait, token).ConfigureAwait(false); }
                    catch { break; }
                    if (token.IsCancellationRequested || Shell.IsClosed || !DpiWatchWanted()) break;
                    var work = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        string pid = Shell.ActivePid();
                        var dev = Shell.ActiveDevice;
                        if (dev == null || string.IsNullOrEmpty(pid)) continue;
                        if (!string.Equals(pid, _dpiListenPid, StringComparison.OrdinalIgnoreCase))
                        {
                            _dpiListenPid = pid;
                            _dpiListenBaseline = dev.HwDpi > 0 ? dev.HwDpi : -1;
                            _dpiPendingRead = 0;
                            InvalidateDpiSnapshot();
                            continue;
                        }
                        int tid = DeviceSpecs.Get(pid).Tid;
                        if (token.IsCancellationRequested) break;

                        if (_dpiPendingRead > 0 && !Shell.HardwareBusy && !_dpiGuardBusy)
                        {
                            int pending = _dpiPendingRead;
                            _dpiPendingRead = 0;
                            try
                            {
                                await Dispatcher.BeginInvoke(new Action(() =>
                                {
                                    bool followed = false;
                                    try { followed = Shell.FollowProfileByHwDpi(pid, pending); } catch { }
                                    if (!followed)
                                    {
                                        try { Shell.AdoptHardwareDpi(pending); } catch { }
                                    }
                                }));
                            }
                            catch { }
                        }
                        bool needSnap = !string.Equals(_dpiGuardPid, pid, StringComparison.OrdinalIgnoreCase)
                            || (_dpiGuardStages == null
                                && (DateTime.UtcNow - _dpiGuardCaptureAt).TotalSeconds > 10);
                        if (needSnap) await CaptureDpiSnapshotAsync(pid, tid);
                        if (token.IsCancellationRequested) break;
                        int? dpiRead = await ReadDpiAsync(pid, tid);
                        if (token.IsCancellationRequested || !dpiRead.HasValue || dpiRead.Value <= 0) continue;
                        int read = dpiRead.Value;
                        if (_dpiResyncRequested)
                        {
                            _dpiResyncRequested = false;
                            _dpiListenBaseline = read;
                            try { dev.HwDpi = read; } catch { }
                            try
                            {
                                await Dispatcher.BeginInvoke(new Action(() =>
                                {
                                    if (Shell.IsClosed) return;
                                    bool freshIntent = false;
                                    try
                                    {
                                        freshIntent = Shell.DpiIntentDpi > 0
                                            && Shell.UiDpi != read
                                            && read != Shell.DpiIntentDpi
                                            && (DateTime.UtcNow - Shell.DpiIntentAt).TotalSeconds < 3.0;
                                    }
                                    catch { }
                                    if (Shell.UiDpi != read && !freshIntent)
                                    {
                                        bool followed = false;
                                        try { followed = Shell.FollowProfileByHwDpi(pid, read); } catch { }
                                        if (!followed)
                                        {
                                            try { Shell.AdoptHardwareDpi(read); } catch { }
                                        }
                                    }
                                    try { Shell.SyncHwTexts(); } catch { }
                                }));
                            }
                            catch { }
                            continue;
                        }
                        if (_dpiListenBaseline <= 0) { _dpiListenBaseline = read; continue; }
                        if (read == _dpiListenBaseline) continue;

                        int old = _dpiListenBaseline;
                        _dpiListenBaseline = read;
                        try { dev.HwDpi = read; } catch { }

                        bool appWrite = false;
                        try
                        {
                            appWrite = Shell.LastAppDpiWriteValue == read
                                && (DateTime.UtcNow - Shell.LastAppDpiWrite).TotalSeconds < 0.8;
                        }
                        catch { }

                        if (appWrite) continue;

                        try { DiagnosticLog.Info("dpi.change " + pid + " " + old + "->" + read); }
                        catch { }
                        ButtonDiagnostics.Count("Dpi.Changes");
                        ButtonDiagnostics.Set("Dpi.Last", old + "->" + read);
                        FlashIndicator(pid, tid);

                        bool guardWanted = DpiGuardWanted();
                        string dir = null;
                        if (guardWanted)
                        {
                            dir = await Task.Run(() => ButtonFromDpiChange(old, read, pid, tid));
                        }
                        bool resolved = !string.IsNullOrEmpty(dir);
                        bool assignedDpi = resolved
                            && IsDpiAction(EffectiveButtonAction(dir));
                        bool restore = guardWanted && resolved && !assignedDpi
                            && !Shell.WasRecentAppDpi(old)
                            && !Shell.WasRecentAppDpi(read);

                        Action showDpi = () =>
                        {
                            try { Shell.ShowDpiOsd(read, Shell.CurrentProfileNote()); } catch { }
                            if (Shell.ShownOnScreen)
                            {
                                try { Shell.AdoptHardwareDpi(read); } catch { }
                            }
                        };

                        if (!restore)
                        {
                            try { await Dispatcher.BeginInvoke(showDpi); } catch { }
                        }

                        if (Shell.HardwareBusy || _dpiGuardBusy)
                        {
                            _dpiPendingRead = read;
                            continue;
                        }

                        if (restore)
                        {
                            _dpiGuardBusy = true;
                            bool restored;
                            try { restored = await RestoreDpiAsync(pid, tid, old); }
                            finally { _dpiGuardBusy = false; }
                            if (restored)
                            {
                                _dpiListenBaseline = old;
                                _dpiPendingRead = 0;
                                try { dev.HwDpi = old; } catch { }
                                await Dispatcher.BeginInvoke(new Action(() =>
                                {
                                    try { Shell.SyncHwTexts(); } catch { }
                                    try { Shell.RefreshStageUi(); } catch { }
                                }));
                                continue;
                            }
                            try { await Dispatcher.BeginInvoke(showDpi); } catch { }
                        }

                        if (!Shell.ShownOnScreen)
                        {
                            _dpiPendingRead = read;
                            continue;
                        }

                        try
                        {
                            await Dispatcher.BeginInvoke(new Action(() =>
                            {
                                bool followed = false;
                                try { followed = Shell.FollowProfileByHwDpi(pid, read); } catch { }
                                if (!followed)
                                {
                                    try { Shell.AdoptHardwareDpi(read); } catch { }
                                }
                            }));
                        }
                        catch { }
                    }
                    catch { }
                    finally { workMs = work.ElapsedMilliseconds; }
                }
            }
            catch { }
            finally
            {
                try
                {

                    if (ReferenceEquals(_dpiListenCts, cts))
                    {
                        _dpiListenCts = null;
                        _dpiLoopRunning = false;
                        try { DiagnosticLog.Info("dpi.watch stop " + _dpiListenPid); } catch { }
                    }
                }
                catch { }
            }
        }

        internal void Shutdown()
        {
            try { StopDpiListen(); } catch { }
            try { ShutdownMacros(); } catch { }
        }
    }
}
