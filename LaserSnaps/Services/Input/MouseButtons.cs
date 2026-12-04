using System;
using System.Collections.Generic;

namespace LaserSnaps.Services.Input
{
    public static class MouseButtons
    {
        public const string Wheel = "wheel";
        public const string Middle = Wheel;
        public const string X1 = "x1";
        public const string X2 = "x2";
        public const string TopForward = "top_forward";
        public const string TopBack = "top_back";
        public const string KeyBottom = "key_bottom";
        public const string DpiPlus = TopForward;
        public const string DpiMinus = TopBack;
        public const string DpiTop = KeyBottom;
        public const string Extra = "extra";
        public const string ProfileBottom = "profile_bottom";

        public const string PointerLeft = "pointer_left";
        public const string PointerRight = "pointer_right";

        public const string WheelLeft = "wheel_left";
        public const string WheelRight = "wheel_right";
        public const string Thumb1 = "thumb_1";
        public const string Thumb2 = "thumb_2";
        public const string Thumb3 = "thumb_3";
        public const string Thumb4 = "thumb_4";
        public const string Thumb5 = "thumb_5";
        public const string Thumb6 = "thumb_6";
        public const string Thumb7 = "thumb_7";
        public const string Thumb8 = "thumb_8";
        public const string Thumb9 = "thumb_9";
        public const string Thumb10 = "thumb_10";
        public const string Thumb11 = "thumb_11";
        public const string Thumb12 = "thumb_12";

        public const string EdgeForward = "edge_forward";
        public const string EdgeBack = "edge_back";

        private static readonly Dictionary<string, string> Aliases =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "side_back", X1 },
                { "side_forward", X2 },
                { "middle", Wheel },
                { "wheel", Wheel },
                { "dpi_up", DpiPlus },
                { "dpi_down", DpiMinus },
                { "dpi_plus", DpiPlus },
                { "dpi_minus", DpiMinus },
                { "dpi_single", DpiTop },
                { "dpi_top", DpiTop },
                { "top", DpiTop },
                { "key_bottom", KeyBottom },
                { "top_single", KeyBottom },
                { "thumb_extra", Extra },
                { "thumb", Extra },
                { "profile_bottom", ProfileBottom },
                { "bottom_profile", ProfileBottom },
                { "profile", ProfileBottom },
                { "profile_button", ProfileBottom }
            };

        public const string SignalMiddle = "middle";
        public const string SignalXButton1 = "xbutton1";
        public const string SignalXButton2 = "xbutton2";
        public const string SignalDpiUp = "dpi_up";
        public const string SignalDpiDown = "dpi_down";
        public const string SignalDpiCycle = "dpi_cycle";
        public const string SignalProfileSwitch = "profile_switch";
        public const string SignalKey = "keyboard";
        public const string SignalNone = "none";

        private static readonly Dictionary<string, string> SignalAliases =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "middle", SignalMiddle },
                { "wheel", SignalMiddle },
                { "mbutton", SignalMiddle },
                { "x1", SignalXButton1 },
                { "xbutton1", SignalXButton1 },
                { "back", SignalXButton1 },
                { "x2", SignalXButton2 },
                { "xbutton2", SignalXButton2 },
                { "forward", SignalXButton2 },
                { "dpi_up", SignalDpiUp },
                { "dpi_plus", SignalDpiUp },
                { "dpi_next", SignalDpiUp },
                { "dpi_down", SignalDpiDown },
                { "dpi_minus", SignalDpiDown },
                { "dpi_prev", SignalDpiDown },
                { "dpi_cycle", SignalDpiCycle },
                { "dpi_single", SignalDpiCycle },
                { "dpi_top", SignalDpiCycle },
                { "profile_switch", SignalProfileSwitch },
                { "profile", SignalProfileSwitch },
                { "keyboard", SignalKey },
                { "key", SignalKey },
                { "none", SignalNone },
                { "disabled", SignalNone }
            };

        public static string NormalizeSignal(string value)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(value)) return null;
                string sig;
                return SignalAliases.TryGetValue(value.Trim(), out sig) ? sig : null;
            }
            catch { return null; }
        }

        public static bool IsPointerButton(string id)
        {
            return id == PointerLeft || id == PointerRight;
        }

        public static readonly string[] Order =
        {
            Middle, X2, X1, DpiPlus, DpiTop, DpiMinus, Extra, ProfileBottom,
            EdgeForward, EdgeBack,
            WheelLeft, WheelRight,
            Thumb1, Thumb2, Thumb3, Thumb4, Thumb5, Thumb6,
            Thumb7, Thumb8, Thumb9, Thumb10, Thumb11, Thumb12
        };

        public static readonly string[] Conservative = { Middle };

        public static bool IsHookable(string id)
        {
            return id == Middle || id == X1 || id == X2;
        }

        public static string ButtonLabelKey(string id)
        {
            if (string.IsNullOrEmpty(id)) return "button.extra";
            switch (id)
            {
                case Middle:
                case "middle": return "button.wheel";
                case "left": return "button.left";
                case "right": return "button.right";
                case X1: return "button.x1";
                case X2: return "button.x2";
                case DpiPlus: return "button.top_forward";
                case DpiMinus: return "button.top_back";
                case DpiTop: return "button.key_bottom";
                case Extra: return "button.extra";
                case ProfileBottom: return "button.profile_bottom";
                case PointerLeft: return "button.left";
                case PointerRight: return "button.right";
                case WheelLeft: return "button.wheel_left";
                case WheelRight: return "button.wheel_right";
                case Thumb1: return "button.thumb_1";
                case Thumb2: return "button.thumb_2";
                case Thumb3: return "button.thumb_3";
                case Thumb4: return "button.thumb_4";
                case Thumb5: return "button.thumb_5";
                case Thumb6: return "button.thumb_6";
                case Thumb7: return "button.thumb_7";
                case Thumb8: return "button.thumb_8";
                case Thumb9: return "button.thumb_9";
                case Thumb10: return "button.thumb_10";
                case Thumb11: return "button.thumb_11";
                case Thumb12: return "button.thumb_12";
                case EdgeForward: return "button.edge_forward";
                case EdgeBack: return "button.edge_back";
                default: return "button." + id;
            }
        }

        public static class Categories
        {
            public const string Mouse = "cat.mouse";
            public const string Sensitivity = "cat.sensitivity";
            public const string Profile = "cat.profile";
            public const string Multimedia = "cat.multimedia";
            public const string Keyboard = "cat.keyboard";
            public const string Windows = "cat.windows";
            public const string Macro = "cat.macro";
            public const string Other = "cat.other";
        }

        public static class Actions
        {

            public const string CaptureKey = "__capture_key__";
            public const string CaptureWin = "__capture_win__";

            public const string DeviceDefault = "device_default";

            public const string Disabled = "disabled";

            public const string MouseLeft = "mouse_left";
            public const string MouseRight = "mouse_right";
            public const string MouseMiddle = "mouse_middle";
            public const string MouseBack = "mouse_back";
            public const string MouseForward = "mouse_forward";

            public const string MouseScrollUp = "wheel_up";
            public const string MouseScrollDown = "wheel_down";
            public const string MouseScrollLeft = "wheel_left";
            public const string MouseScrollRight = "wheel_right";
            public const string DblClick = "dblclick";

            public const string DpiNext = "dpi_next";
            public const string DpiPrev = "dpi_prev";
            public const string DpiContinuous = "dpi_continuous";

            public const string ProfileNext = "profile_next";
            public const string ProfilePrev = "profile_prev";

            public const string VolUp = "vol_up";
            public const string VolDown = "vol_down";
            public const string Mute = "mute";
            public const string PlayPause = "play_pause";
            public const string NextTrack = "next_track";
            public const string PrevTrack = "prev_track";
            public const string StopTrack = "stop_track";

            public const string Copy = "copy";
            public const string Paste = "paste";
            public const string Cut = "cut";
            public const string Undo = "undo";
            public const string Redo = "redo";
            public const string SelectAll = "select_all";
            public const string Find = "find";
            public const string Enter = "enter";
            public const string Esc = "esc";
            public const string Space = "space";
            public const string Tab = "tab";
            public const string Backspace = "backspace";
            public const string Delete = "delete";
            public const string Up = "up";
            public const string Down = "down";
            public const string Left = "left";
            public const string Right = "right";
            public const string Home = "home";
            public const string End = "end";
            public const string PageUp = "page_up";
            public const string PageDown = "page_down";

            public const string WinShowDesktop = "win_show_desktop";
            public const string WinExplorer = "win_explorer";
            public const string WinLock = "win_lock";
            public const string WinRun = "win_run";
            public const string WinTaskView = "win_task_view";

            public const string WinStart = "win_start";
            public const string SwitchApp = "switch_app";
            public const string SwitchAppPrev = "switch_app_prev";

            public const string Save = "save";
            public const string Print = "print";
            public const string NewFile = "new_file";
            public const string OpenFile = "open_file";
            public const string CloseWindow = "close_window";

            public const string BrowserBack = "browser_back";
            public const string BrowserForward = "browser_forward";
            public const string BrowserRefresh = "browser_refresh";
            public const string BrowserHome = "browser_home";
            public const string BrowserNewTab = "browser_new_tab";
            public const string BrowserCloseTab = "browser_close_tab";
            public const string BrowserReopenTab = "browser_reopen_tab";
            public const string BrowserAddress = "browser_address";

            public const string WinSearch = "win_search";
            public const string WinSettings = "win_settings";
            public const string WinQuickSettings = "win_quick_settings";
            public const string WinClipboard = "win_clipboard";
            public const string WinProject = "win_project";
            public const string WinSnip = "win_snip";
            public const string WinQuickLink = "win_quick_link";
            public const string PrintScreen = "print_screen";

            public const string SecondaryLayer = "secondary_layer";

            public static readonly string[] All =
            {
                Disabled,
                MouseLeft, MouseRight, MouseMiddle, MouseBack, MouseForward,
                MouseScrollUp, MouseScrollDown, MouseScrollLeft, MouseScrollRight, DblClick,
                DpiNext, DpiPrev, DpiContinuous,
                ProfileNext, ProfilePrev,
                VolUp, VolDown, Mute, PlayPause, NextTrack, PrevTrack, StopTrack,
                Copy, Paste, Cut, Undo, Redo, SelectAll, Find,
                Enter, Esc, Space, Tab, Backspace, Delete,
                Up, Down, Left, Right, Home, End, PageUp, PageDown,
                WinShowDesktop, WinExplorer, WinLock, WinRun, WinTaskView,
                WinStart, SwitchApp, SwitchAppPrev,
                Save, Print, NewFile, OpenFile, CloseWindow,
                BrowserBack, BrowserForward, BrowserRefresh, BrowserHome,
                BrowserNewTab, BrowserCloseTab, BrowserReopenTab, BrowserAddress,
                WinSearch, WinSettings, WinQuickSettings, WinClipboard,
                WinProject, WinSnip, WinQuickLink, PrintScreen,
                SecondaryLayer
            };

            private static readonly HashSet<string> Valid =
                new HashSet<string>(All, StringComparer.OrdinalIgnoreCase);

            public static bool IsValid(string a)
            {
                return !string.IsNullOrEmpty(a) && Valid.Contains(a);
            }
        }

        public sealed class MenuEntry
        {
            public bool Header;
            public string Key;
        }

        private static readonly string[] MouseActions =
        {
            Actions.MouseLeft, Actions.MouseRight, Actions.MouseMiddle,
            Actions.MouseBack, Actions.MouseForward,
            Actions.MouseScrollUp, Actions.MouseScrollDown,
            Actions.MouseScrollLeft, Actions.MouseScrollRight,
            Actions.DblClick
        };

        private static readonly string[] DpiActions =
        {
            Actions.DpiNext, Actions.DpiPrev
        };

        private static readonly string[] ProfileActions =
        {
            Actions.ProfileNext, Actions.ProfilePrev
        };

        private static readonly string[] MediaActions =
        {
            Actions.VolUp, Actions.VolDown, Actions.Mute, Actions.PlayPause,
            Actions.NextTrack, Actions.PrevTrack, Actions.StopTrack
        };

        private static readonly string[] KeyboardActions =
        {
            Actions.CaptureKey,
            Actions.Copy, Actions.Paste, Actions.Cut, Actions.Undo, Actions.Redo,
            Actions.SelectAll, Actions.Find,
            Actions.Enter, Actions.Esc, Actions.Space, Actions.Tab,
            Actions.Backspace, Actions.Delete,
            Actions.Up, Actions.Down, Actions.Left, Actions.Right,
            Actions.Home, Actions.End, Actions.PageUp, Actions.PageDown
        };

        private static readonly string[] WindowsActions =
        {
            Actions.CaptureWin,
            Actions.WinStart, Actions.SwitchApp, Actions.SwitchAppPrev,
            Actions.WinShowDesktop, Actions.WinExplorer, Actions.WinLock,
            Actions.WinRun, Actions.WinTaskView,
            Actions.WinSearch, Actions.WinSettings, Actions.WinQuickSettings,
            Actions.WinClipboard, Actions.WinProject, Actions.WinSnip,
            Actions.WinQuickLink, Actions.PrintScreen,
            Actions.Save, Actions.Print, Actions.NewFile, Actions.OpenFile,
            Actions.CloseWindow,
            Actions.BrowserBack, Actions.BrowserForward, Actions.BrowserRefresh,
            Actions.BrowserHome, Actions.BrowserNewTab, Actions.BrowserCloseTab,
            Actions.BrowserReopenTab, Actions.BrowserAddress
        };

        private static readonly string[] OtherActions =
        {
            Actions.SecondaryLayer, Actions.Disabled
        };

        private static void AddMacros(List<MenuEntry> list, string button)
        {
            try
            {
                if (!IsHookable(button)) return;
                var macros = MacroStore.All();
                if (macros.Count == 0) return;
                list.Add(new MenuEntry { Header = true, Key = Categories.Macro });
                foreach (var m in macros)
                    list.Add(new MenuEntry { Header = false, Key = MacroStore.MakeAction(m.Id) });
            }
            catch { }
        }

        private static void AddCategory(List<MenuEntry> list, string category, string[] actions)
        {
            list.Add(new MenuEntry { Header = true, Key = category });
            if (actions == null) return;
            foreach (string a in actions)
                list.Add(new MenuEntry { Header = false, Key = a });
        }

        public static List<MenuEntry> MenuFor(string button)
        {
            var list = new List<MenuEntry>();
            try
            {
                AddCategory(list, Categories.Keyboard, KeyboardActions);
                AddCategory(list, Categories.Mouse, MouseActions);
                AddCategory(list, Categories.Sensitivity, DpiActions);
                if (IsHookable(button))
                    list.Add(new MenuEntry { Header = false, Key = Actions.DpiContinuous });
                AddCategory(list, Categories.Profile, ProfileActions);
                AddCategory(list, Categories.Multimedia, MediaActions);
                AddCategory(list, Categories.Windows, WindowsActions);
                AddCategory(list, Categories.Other, OtherActions);
                AddMacros(list, button);
            }
            catch { }
            return list;
        }

        public static string FactoryAction(string button)
        {
            switch (NormalizeButton(button))
            {
                case Middle: return Actions.MouseMiddle;
                case X1: return Actions.MouseBack;
                case X2: return Actions.MouseForward;
                case DpiPlus: return Actions.DpiNext;
                case DpiMinus: return Actions.DpiPrev;
                case DpiTop: return Actions.DpiNext;
                case ProfileBottom: return Actions.Disabled;
                default: return Actions.DeviceDefault;
            }
        }

        public static string ActionLabelKey(string action)
        {
            string a = string.IsNullOrEmpty(action) ? string.Empty : action.Trim().ToLowerInvariant();
            switch (a)
            {
                case Actions.CaptureKey: return "act.capture_key";
                case Actions.CaptureWin: return "act.capture_win";
                case Actions.DeviceDefault: return "act.device_default";
                case Actions.MouseScrollUp: return "act.mouse_scroll_up";
                case Actions.MouseScrollDown: return "act.mouse_scroll_down";
                case Actions.MouseScrollLeft: return "act.mouse_scroll_left";
                case Actions.MouseScrollRight: return "act.mouse_scroll_right";
            }
            return Actions.IsValid(a) ? "act." + a : "act.device_default";
        }

        public static string KeyActionLabel(string action)
        {
            return KeyboardHid.IsKeyAction(action) ? KeyboardHid.Label(action) : null;
        }

        public static string NormalizeButton(string id)
        {
            if (string.IsNullOrEmpty(id)) return string.Empty;
            id = id.Trim().ToLowerInvariant();
            string alias;
            if (Aliases.TryGetValue(id, out alias)) return alias;
            foreach (string b in Order)
                if (b == id) return b;
            return string.Empty;
        }

        public static string NormalizeAction(string action)
        {
            if (string.IsNullOrEmpty(action)) return Actions.DeviceDefault;
            string a = action.Trim().ToLowerInvariant();
            if (a == Actions.DeviceDefault) return Actions.DeviceDefault;
            if (KeyboardHid.IsKeyAction(a)) return a;
            if (MacroStore.IsMacroAction(a)) return a;

            switch (a)
            {
                case "left": return Actions.MouseLeft;
                case "right": return Actions.MouseRight;
                case "middle": return Actions.MouseMiddle;
                case "back": return Actions.MouseBack;
                case "forward": return Actions.MouseForward;
                case "dpi_cycle": return Actions.DpiNext;
                case "mouse_scroll_up": return Actions.MouseScrollUp;
                case "mouse_scroll_down": return Actions.MouseScrollDown;
                case "mouse_scroll_left": return Actions.MouseScrollLeft;
                case "mouse_scroll_right": return Actions.MouseScrollRight;
            }
            if (Actions.IsValid(a)) return a;
            return Actions.DeviceDefault;
        }

        public static Dictionary<string, string> Defaults()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string b in Order) map[b] = FactoryAction(b);
            return map;
        }

        public static Dictionary<string, string> Sanitize(Dictionary<string, string> src)
        {
            var map = Defaults();
            if (src == null) return map;
            foreach (var kv in src)
            {
                string b = NormalizeButton(kv.Key);
                if (string.IsNullOrEmpty(b)) continue;
                string raw = kv.Value == null ? string.Empty : kv.Value.Trim().ToLowerInvariant();

                map[b] = (raw.Length == 0 || raw == "default" || raw == Actions.DeviceDefault)
                    ? FactoryAction(b)
                    : NormalizeAction(kv.Value);
            }
            return map;
        }

        public static List<string> SanitizeList(List<string> src)
        {
            var list = new List<string>();
            if (src == null) return list;
            foreach (string b in Order)
            {
                foreach (string x in src)
                {
                    if (NormalizeButton(x) == b && !list.Contains(b)) { list.Add(b); break; }
                }
            }
            return list;
        }

        public static List<string> EffectiveButtons(System.Collections.Generic.IList<string> ids)
        {
            var list = new List<string>();
            if (ids != null)
            {
                foreach (string b in Order)
                {
                    foreach (string x in ids)
                    {
                        if (string.Equals(b, x, StringComparison.OrdinalIgnoreCase)) { list.Add(b); break; }
                    }
                }
            }
            if (list.Count == 0) list.AddRange(Conservative);
            return list;
        }
    }
}

