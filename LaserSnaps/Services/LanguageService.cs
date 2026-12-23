using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;
using LaserSnaps.Services.Storage;

namespace LaserSnaps.Services
{
    public static class LanguageService
    {
        public const string DefaultCode = "en";
        public const string SystemCode = "system";
        public const string SeparatorCode = "-";

        internal static string Developer
        {
            get
            {
                try
                {
                    object[] attrs = Assembly.GetExecutingAssembly()
                        .GetCustomAttributes(typeof(AssemblyCompanyAttribute), false);
                    if (attrs != null && attrs.Length > 0)
                    {
                        string company = ((AssemblyCompanyAttribute)attrs[0]).Company;
                        if (!string.IsNullOrWhiteSpace(company)) return company.Trim();
                    }
                }
                catch { }
                return "LaserSnaps";
            }
        }

        private static readonly Dictionary<string, string> BuiltIn = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "lang.name", "English" },
            { "lang.system", "System" },
            { "a11y.minimize", "Minimize" },
            { "a11y.close", "Close" },
            { "crash.unexpected", "An unexpected error occurred. Your mouse settings are preserved.\n\nDetails: {0}" },
            { "crash.unknown", "unknown" },
            { "crash.start_failed", "LaserSnaps could not start.\n\n{0}" },
            { "crash.unknown_error", "Unknown error." },
            { "about.license", "License notice" },
            { "about.license_title", "License notice" },
            { "about.license_continue", "Accept and continue" },
            { "menu.delete", "Delete" },
            { "menu.mouse", "Settings" },
            { "menu.update", "Update" },
            { "menu.home", "Home" },
            { "menu.language", "Language" },
            { "menu.exit", "Exit" },
            { "tray.show", "Show" },
            { "tray.hide", "Hide" },
            { "settings.theme", "Theme" },
            { "settings.theme.system", "System" },
            { "settings.theme.dark", "Dark" },
            { "settings.theme.light", "Light" },
            { "settings.autostart", "Run automatically at startup" },
            { "settings.autostart_fail", "Startup setting could not be written." },
            { "status.connected", "Connected" },
            { "status.connected_count", "Connected ({0})" },
            { "status.readonly", "read-only (unverified model)" },
            { "status.disconnected", "Not connected" },
            { "btn.refresh", "Refresh" },
            { "group.device", "Device" },
            { "lbl.dpi", "DPI" },
            { "group.hz", "Polling rate (Hz)" },
            { "hz.description", "Polling rate is how many times per second the mouse reports its position to the computer.\n\nHigher values make cursor movement smoother and more responsive, but every report is processed as a HID interrupt, so CPU usage and power consumption can rise. The effect is most noticeable on low-power systems, with demanding background apps, or when combined with a high display refresh rate." },
            { "group.detail", "Details" },
            { "group.tracking", "Tracking" },
            { "tracking.description", "Smart Tracking is a sensor technology that automatically stabilises the mouse's lift-off distance (LOD) on different surfaces." },
            { "tracking.mode", "Mode" },
            { "tracking.mode_off", "Off" },
            { "tracking.mode_smart", "Smart Tracking" },
            { "tracking.mode_asym", "Asymmetric cut-off" },
            { "tracking.distance", "Lift-off distance" },
            { "tracking.landing", "Landing distance" },
            { "tracking.low", "Low" },
            { "tracking.medium", "Medium" },
            { "tracking.high", "High" },
            { "tracking.mm", "{0} mm" },
            { "log.tracking_ok", "Tracking setting applied." },
            { "log.tracking_fail", "Tracking setting could not be applied." },
            { "lbl.name", "Name:" },
            { "lbl.manufacturer", "Maker:" },
            { "lbl.state", "Status:" },
            { "lbl.iface", "Interface:" },
            { "lbl.funcs", "Functions:" },
            { "lbl.deviceid", "Device ID:" },
            { "lbl.vidpid", "VID/PID:" },
            { "device.rename", "Change name" },
            { "device.reset", "Reset" },
            { "device.name_reset", "Device name reset." },
            { "device.name_title", "Change device name" },
            { "btn.ok", "OK" },
            { "btn.cancel", "Cancel" },
            { "kind.mouse", "Mouse" },
            { "kind.device", "Device" },
            { "log.nodevice", "No compatible device found." },
            { "log.scan_error", "Scan error." },
            { "log.applied", "Applied: {0} DPI, {1} Hz." },
            { "log.applied_nosave", "Profile not saved." },
            { "log.verify_mismatch", "Verification mismatch." },
            { "log.readonly", "This model is read-only until verified." },
            { "about.body", "Enables programming the physical buttons and customizing profile settings on green-colored mice. It uses system resources efficiently and performs only its intended function." },
            { "stages.full", "No more stages can be added (max {0})." },
            { "stages.invalid", "Invalid DPI value." },
            { "menu.buttons", "Buttons" },
            { "buttons.reset", "Reset" },
            { "buttons.reset_confirm", "All button assignments will return to their defaults; macro assignments and the calibration profile will be removed. Continue?" },
            { "buttons.reset_title", "Reset button assignments" },
            { "buttons.calibrate", "Calibration" },
            { "buttons.calibrate_exit", "Exit calibration" },
            { "buttons.calibrate_hint", "Shows every button in the mouse design so you can set up buttons this model does not declare." },
            { "buttons.calibrate_saved", "Calibration profile saved." },
            { "buttons.reset_done", "Button map reset to defaults." },
            { "buttons.onboard_ok", "Button map written to device memory." },
            { "buttons.onboard_unsupported", "Device not supported; profile saved." },
            { "buttons.onboard_failed", "Button map could not be written; try again." },
            { "buttons.dpi_unresolved", "Top DPI button was not written to the device." },
            { "buttons.assign_title", "Button assignments" },
            { "buttons.all_categories", "All" },
            { "buttons.close", "Close" },
            { "macro.title", "Mouse macros" },
            { "macro.new", "New" },
            { "macro.new_hint", "Create a new macro" },
            { "macro.delete", "Delete" },
            { "macro.name", "Name" },
            { "macro.stop", "Stop" },
            { "macro.no_steps", "No steps yet. Start with + Key, + Mouse or + Wait." },
            { "macro.deleted_ref", "Deleted macro" },
            { "macro.step_wheel", "Wheel" },
            { "macro.step_delay", "Wait" },
            { "macro.add_key", "Key" },
            { "macro.add_mouse", "Mouse" },
            { "macro.add_delay", "Wait" },
            { "macro.mode", "Runs" },
            { "macro.mode_once", "Once" },
            { "macro.mode_repeat", "Several times" },
            { "macro.mode_toggle", "Start / stop" },
            { "macro.mode_hold", "While held" },
            { "macro.repeat_hint", "How many times the macro runs" },
            { "macro.delay_ms", "Wait after this step (ms)" },
            { "macro.delete_step", "Remove this step" },
            { "macro.key_unsupported", "This key is not supported." },
            { "macro.limit_steps", "You can add up to 200 steps." },
            { "macro.hint", "Macros run while LaserSnaps is open and only on the middle, Back and Forward buttons. The device keeps its normal function when LaserSnaps is closed." },
            { "macro.count", "{0} macros · {1} assigned to a button" },
            { "macro.summary", "{0} steps · {1} s" },
            { "macro.delete_confirm", "Delete this macro? The button it is assigned to goes back to its normal function." },
            { "macro.delete_title", "Delete macro" },
            { "hand.left", "Left" },
            { "hand.right", "Right" },
            { "button.wheel", "Wheel click" },
            { "button.wheel_left", "Wheel tilt left" },
            { "button.wheel_right", "Wheel tilt right" },
            { "button.thumb_1", "Thumb 1" },
            { "button.thumb_2", "Thumb 2" },
            { "button.thumb_3", "Thumb 3" },
            { "button.thumb_4", "Thumb 4" },
            { "button.thumb_5", "Thumb 5" },
            { "button.thumb_6", "Thumb 6" },
            { "button.thumb_7", "Thumb 7" },
            { "button.thumb_8", "Thumb 8" },
            { "button.thumb_9", "Thumb 9" },
            { "button.thumb_10", "Thumb 10" },
            { "button.thumb_11", "Thumb 11" },
            { "button.thumb_12", "Thumb 12" },
            { "button.x1", "Side Back" },
            { "button.x2", "Side Forward" },
            { "button.top_forward", "Top Forward" },
            { "button.top_back", "Top Back" },
            { "button.edge_forward", "Left side upper (DPI +)" },
            { "button.edge_back", "Left side lower (DPI -)" },
            { "button.key_bottom", "Top" },
            { "button.dpi_bottom", "Bottom" },
            { "button.profile_bottom", "Profile" },
            { "button.extra", "Extra thumb button" },
            { "button.left", "Left click" },
            { "button.right", "Right click" },
            { "cat.keyboard", "Keyboard Function" },
            { "cat.mouse", "Mouse Function" },
            { "cat.sensitivity", "Sensitivity" },
            { "cat.profile", "Profile Switching" },
            { "cat.multimedia", "Multimedia" },
            { "cat.windows", "Operating system shortcuts" },
            { "cat.other", "Other" },
            { "cat.macro", "Macros" },
            { "act.device_default", "Current device function" },
            { "act.capture_key", "Capture key..." },
            { "act.capture_win", "Capture shortcut..." },
            { "act.disabled", "Disabled" },
            { "act.mouse_left", "Left click" },
            { "act.mouse_right", "Right click" },
            { "act.mouse_middle", "Middle click" },
            { "act.mouse_back", "Back" },
            { "act.mouse_forward", "Forward" },
            { "act.mouse_scroll_up", "Scroll up" },
            { "act.mouse_scroll_down", "Scroll down" },
            { "act.mouse_scroll_left", "Scroll left" },
            { "act.mouse_scroll_right", "Scroll right" },
            { "act.dblclick", "Double click" },
            { "act.dpi_next", "Next DPI stage" },
            { "act.dpi_prev", "Previous DPI stage" },
            { "act.dpi_continuous", "Continuous DPI cycle" },
            { "act.profile_next", "Next profile" },
            { "act.profile_prev", "Previous profile" },
            { "act.vol_up", "Volume up" },
            { "act.vol_down", "Volume down" },
            { "act.mute", "Mute" },
            { "act.play_pause", "Play / Pause" },
            { "act.next_track", "Next track" },
            { "act.prev_track", "Previous track" },
            { "act.stop_track", "Stop" },
            { "act.copy", "Copy (Ctrl+C)" },
            { "act.paste", "Paste (Ctrl+V)" },
            { "act.cut", "Cut (Ctrl+X)" },
            { "act.undo", "Undo (Ctrl+Z)" },
            { "act.redo", "Redo (Ctrl+Y)" },
            { "act.select_all", "Select all (Ctrl+A)" },
            { "act.find", "Find (Ctrl+F)" },
            { "act.enter", "Enter" },
            { "act.esc", "Esc" },
            { "act.space", "Space" },
            { "act.tab", "Tab" },
            { "act.backspace", "Backspace" },
            { "act.delete", "Delete" },
            { "act.up", "Up arrow" },
            { "act.down", "Down arrow" },
            { "act.left", "Left arrow" },
            { "act.right", "Right arrow" },
            { "act.home", "Home" },
            { "act.end", "End" },
            { "act.page_up", "Page up" },
            { "act.page_down", "Page down" },
            { "act.win_show_desktop", "Show desktop (Win+D)" },
            { "act.win_explorer", "File Explorer (Win+E)" },
            { "act.win_lock", "Lock PC (Win+L)" },
            { "act.win_run", "Run dialog (Win+R)" },
            { "act.win_task_view", "Task view (Win+Tab)" },
            { "act.win_start", "Start menu (Ctrl+Esc)" },
            { "act.switch_app", "Switch application (Alt+Tab)" },
            { "act.switch_app_prev", "Switch back (Alt+Shift+Tab)" },
            { "act.save", "Save (Ctrl+S)" },
            { "act.print", "Print (Ctrl+P)" },
            { "act.new_file", "New (Ctrl+N)" },
            { "act.open_file", "Open (Ctrl+O)" },
            { "act.close_window", "Close window (Alt+F4)" },
            { "act.browser_back", "Browser back (Alt+Left)" },
            { "act.browser_forward", "Browser forward (Alt+Right)" },
            { "act.browser_refresh", "Refresh (F5)" },
            { "act.browser_home", "Browser home (Alt+Home)" },
            { "act.browser_new_tab", "New tab (Ctrl+T)" },
            { "act.browser_close_tab", "Close tab (Ctrl+W)" },
            { "act.browser_reopen_tab", "Reopen tab (Ctrl+Shift+T)" },
            { "act.browser_address", "Address bar (Ctrl+L)" },
            { "act.win_search", "Search (Win+S)" },
            { "act.win_settings", "Settings (Win+I)" },
            { "act.win_quick_settings", "Quick settings (Win+A)" },
            { "act.win_clipboard", "Clipboard history (Win+V)" },
            { "act.win_project", "Project (Win+P)" },
            { "act.win_snip", "Screen snip (Win+Shift+S)" },
            { "act.win_quick_link", "Quick link menu (Win+X)" },
            { "act.print_screen", "Screenshot (PrtSc)" },
            { "act.secondary_layer", "Secondary layer (hold)" },
            { "capture.title", "Assign key" },
            { "capture.prompt_key", "Press the key or key combination to assign." },
            { "capture.prompt_win", "Press the operating system shortcut to assign." },
            { "capture.preview_empty", "Waiting..." },
            { "capture.hint", "Esc cancels. Modifier-only presses are ignored." },
            { "capture.unsupported", "This key cannot be written to the device." },
            { "menu.color", "Color" },
            { "color.zone", "Zone" },
            { "color.custom_title", "My colors" },
            { "color.custom_full", "Custom colors full (max {0})." },
            { "profile.builtin", "Built-in Default" },
            { "profile.rename", "Name" },
            { "profile.rename_title", "Profile name" },
            { "profile.renamed", "Profile renamed: {0}" },
            { "profile.reset_confirm", "The default profile, saved profiles and all mouse settings (DPI, buttons, macros, lighting, colors, calibration, device name, handedness) will return to their defaults. Your application settings are kept. Continue?" },
            { "profile.reset_title", "Reset default profile" },
            { "profile.reset_done", "Default profile and settings were reset." },
            { "profile.loaded", "Profile loaded: {0}" },
            { "profile.created", "Profile created: {0}" },
            { "profile.full", "Profile slots full (max {0})." },
            { "profile.deleted", "Profile deleted: {0}" },
            { "profile.follow", "Hardware profile detected: {0}" },
            { "color.effect", "Effect" },
            { "color.speed", "Speed" },
            { "color.brightness", "Brightness" },
            { "color.idle", "Idle timeout" },
            { "color.idle_unit", "minutes" },
            { "zone.logo", "Logo" },
            { "zone.wheel", "Scroll wheel" },
            { "zone.left", "Left side" },
            { "zone.right", "Right side" },
            { "zone.strip", "Light strip" },
            { "zone.underglow", "Underglow" },
            { "zone.all", "All" },
            { "fx.off", "Off" },
            { "fx.static", "Static" },
            { "fx.breath", "Breathing" },
            { "fx.spectrum", "Spectrum cycle" },
            { "fx.reactive", "Reactive" },
            { "fx.wave", "Wave" },
            { "speed.slow", "Slow" },
            { "speed.fast", "Fast" },
            { "osd.macro_running", "Macro running" },
            { "osd.macro_stopped", "Macro stopped" },
            { "settings.osd", "DPI notification duration" },
            { "settings.osd_unit", "seconds" },
            { "settings.osd_pos", "DPI notification position" },
            { "settings.osd_pos.top", "Top center" },
            { "settings.osd_pos.top_left", "Top left corner" },
            { "settings.osd_pos.top_right", "Top right corner" },
            { "settings.osd_pos.bottom", "Bottom center" },
            { "settings.osd_pos.bottom_left", "Bottom left corner" },
            { "settings.osd_pos.bottom_right", "Bottom right corner" },
            { "settings.osd_pos.center", "Center" },
            { "settings.osd_pos.center_left", "Center left" },
            { "settings.osd_pos.center_right", "Center right" },
            { "log.button", "Create log" },
            { "battery.charging", "Charging" },
            { "battery.idle", "On battery" },
            { "battery.tooltip", "Battery {0}% - {1}" },
            { "battery.tooltip.plain", "Battery {0}%" },
            { "log.saved", "Log saved: {0}" },
            { "log.fail", "Could not create the log." },
            { "calib.title", "Calibration" },
            { "calib.no_device", "No device is connected." },
            { "calib.scanning", "Reading device data... you can press the buttons now." },
            { "calib.press", "Press every button on the mouse, one after another. You may press several at the same time; all presses are recorded." },
            { "calib.waiting", "Waiting for button presses..." },
            { "calib.activity", "{0} reports recorded, {1} buttons recognized." },
            { "calib.ready", "Ready. Press the buttons now." },
            { "calib.scan_failed", "Device data could not be read; button presses are still recorded." },
            { "calib.scan_timeout", "Reading device data took too long; button presses are still recorded." },
            { "calib.done", "Calibration log saved: {0}" },
            { "calib.finish", "Finish and create log" },
            { "calib.close", "Close" },
            { "calib.device_known", "This model is defined in devices.json." },
            { "calib.device_unknown", "This model is not defined in devices.json." },
            { "settings.updates", "Automatic updates" },
            { "update.title", "Software update" },
            { "update.interval_6h", "Every 6 hours" },
            { "update.interval_12h", "Every 12 hours" },
            { "update.interval_24h", "Every 24 hours" },
            { "update.interval_3d", "Every 3 days" },
            { "update.interval_7d", "Every 7 days" },
            { "update.current", "Installed version: {0}" },
            { "update.available", "Update ready. Install it now?" },
            { "update.install", "Update now" },
            { "update.later", "Cancel" },
            { "update.cancel", "Cancel" },
            { "update.close", "Close" },
            { "update.failed", "Update failed:" },
            { "update.phase_check", "Checking for updates" },
            { "update.phase_download", "Downloading package" },
            { "update.phase_verify", "Verifying package" },
            { "update.phase_extract", "Extracting files" },
            { "update.phase_apply", "Installing files" },
            { "update.phase_error", "Update failed" }
        };

        private static Dictionary<string, string> _active = new Dictionary<string, string>(BuiltIn, StringComparer.Ordinal);
        private static string _current = DefaultCode;
        private static bool _systemDefault;

        public static string Current => _current;
        public static bool UsesSystemDefault => _systemDefault;

        private static readonly HashSet<string> RtlLanguages = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ar", "he", "fa", "ur", "ps", "sd", "ug", "prs", "dv", "yi"
        };

        public static bool IsRightToLeft
        {
            get
            {
                string code = _current;
                if (string.IsNullOrEmpty(code)) return false;
                if (RtlLanguages.Contains(code)) return true;
                int dash = code.IndexOf('-');
                if (dash > 0) return RtlLanguages.Contains(code.Substring(0, dash));
                return false;
            }
        }

        public static string LangsDir
        {
            get
            {
                try { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Languages"); }
                catch { return "Languages"; }
            }
        }

        private const string EmbeddedPrefix = "LaserSnaps.Languages.";

        private static string EmbeddedName(string code)
        {
            return string.IsNullOrEmpty(code) ? null : EmbeddedPrefix + code + ".json";
        }

        private static string ReadEmbedded(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            try
            {
                using (Stream stream = typeof(LanguageService).Assembly
                    .GetManifestResourceStream(name))
                {
                    if (stream == null) return null;
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                        return reader.ReadToEnd();
                }
            }
            catch { return null; }
        }

        private static string[] EmbeddedNames()
        {
            try { return typeof(LanguageService).Assembly.GetManifestResourceNames(); }
            catch { return new string[0]; }
        }

        private static string EmbeddedCode(string resourceName)
        {
            if (string.IsNullOrEmpty(resourceName)) return string.Empty;
            if (!resourceName.StartsWith(EmbeddedPrefix, StringComparison.Ordinal)) return string.Empty;
            if (!resourceName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return string.Empty;
            return SanitizeCode(resourceName.Substring(
                EmbeddedPrefix.Length,
                resourceName.Length - EmbeddedPrefix.Length - 5));
        }

        public static string Get(string key)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;
            if (string.Equals(key, "app.developer", StringComparison.Ordinal)) return Developer;
            if (_active != null && _active.TryGetValue(key, out string v) && !string.IsNullOrEmpty(v)) return v;
            if (BuiltIn.TryGetValue(key, out string b)) return b;
            return key;
        }

        public static string Format(string key, params object[] args)
        {
            string fmt = Get(key);
            try
            {
                if (args == null || args.Length == 0) return fmt;
                return string.Format(fmt, args);
            }
            catch { return fmt; }
        }

        public static string GetLog(string key)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;
            if (BuiltIn.TryGetValue(key, out string v)) return v;
            return key;
        }

        public static string FormatLog(string key, params object[] args)
        {
            string fmt = GetLog(key);
            try
            {
                if (args == null || args.Length == 0) return fmt;
                return string.Format(fmt, args);
            }
            catch { return fmt; }
        }

        public static List<KeyValuePair<string, string>> Available()
        {
            var list = new List<KeyValuePair<string, string>>();
            list.Add(new KeyValuePair<string, string>(SystemCode, Get("lang.system")));
            list.Add(new KeyValuePair<string, string>(SeparatorCode, string.Empty));
            var languages = new List<KeyValuePair<string, string>>();
            languages.Add(new KeyValuePair<string, string>(DefaultCode, BuiltIn["lang.name"]));
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            seen.Add(DefaultCode);
            try
            {
                string dir = LangsDir;
                if (Directory.Exists(dir))
                {
                    string[] files = Directory.GetFiles(dir, "*.json");
                    foreach (string f in files)
                    {
                        string code = SanitizeCode(Path.GetFileNameWithoutExtension(f));
                        if (string.IsNullOrEmpty(code) || !seen.Add(code)) continue;
                        string name = ReadNameField(f) ?? code;
                        languages.Add(new KeyValuePair<string, string>(code, name));
                    }
                }
            }
            catch { }
            try
            {
                foreach (string resource in EmbeddedNames())
                {
                    string code = EmbeddedCode(resource);
                    if (string.IsNullOrEmpty(code) || !seen.Add(code)) continue;
                    string name = ReadNameFieldFromText(ReadEmbedded(resource)) ?? code;
                    languages.Add(new KeyValuePair<string, string>(code, name));
                }
            }
            catch { }
            SortByDisplayName(languages);
            list.AddRange(languages);
            return list;
        }

        private static void SortByDisplayName(List<KeyValuePair<string, string>> list)
        {
            try
            {
                if (list == null || list.Count < 2) return;
                CompareInfo compare = CultureInfo.InvariantCulture.CompareInfo;
                list.Sort((a, b) =>
                {
                    int byName = compare.Compare(a.Value, b.Value, CompareOptions.IgnoreCase);
                    return byName != 0 ? byName : string.CompareOrdinal(a.Key, b.Key);
                });
            }
            catch { }
        }

        public static bool Load(string code)
        {
            code = SanitizeCode(code);
            if (string.IsNullOrEmpty(code)) code = DefaultCode;
            bool systemDefault = string.Equals(code, SystemCode, StringComparison.OrdinalIgnoreCase);
            if (systemDefault) code = DetectSystem();
            if (code == DefaultCode)
            {
                _active = new Dictionary<string, string>(BuiltIn, StringComparer.Ordinal);
                _current = DefaultCode;
                _systemDefault = systemDefault;
                return true;
            }
            try
            {
                var parsed = ReadFile(Path.Combine(LangsDir, code + ".json"));
                if (parsed == null || parsed.Count == 0)
                    parsed = ReadJson(ReadEmbedded(EmbeddedName(code)));
                if (parsed == null || parsed.Count == 0) return false;
                var merged = new Dictionary<string, string>(BuiltIn, StringComparer.Ordinal);
                foreach (var kv in parsed)
                    if (!string.IsNullOrEmpty(kv.Value)) merged[kv.Key] = kv.Value;
                _active = merged;
                _current = code;
                _systemDefault = systemDefault;
                return true;
            }
            catch { return false; }
        }

        public static string LoadSaved()
        {
            MigrateSystemDefault();
            try
            {
                string code = SanitizeCode(GeneralStore.Get("LANG", string.Empty));
                if (!string.IsNullOrEmpty(code)) return code;

                string legacy = Path.Combine(AppPaths.SettingsDir, "lang.cfg");
                if (File.Exists(legacy))
                {
                    try
                    {
                        var fi = new FileInfo(legacy);
                        if (fi.Length > 0 && fi.Length <= 32)
                        {
                            code = SanitizeCode(File.ReadAllText(legacy, Encoding.UTF8));
                            if (!string.IsNullOrEmpty(code)) return code;
                        }
                    }
                    catch { }
                }
                return SystemCode;
            }
            catch { return DefaultCode; }
        }

        private static void MigrateSystemDefault()
        {
            try
            {
                if (GeneralStore.Get("LANG_SYSTEM_MIGRATED", null) != null) return;
                GeneralStore.Set("LANG_SYSTEM_MIGRATED", "1");
                string code = SanitizeCode(GeneralStore.Get("LANG", string.Empty));
                if (string.IsNullOrEmpty(code) || string.Equals(code, SystemCode, StringComparison.OrdinalIgnoreCase)) return;
                if (!string.Equals(code, DetectSystem(), StringComparison.OrdinalIgnoreCase)) return;
                GeneralStore.Set("LANG", SystemCode);
            }
            catch { }
        }

        public static string DetectSystem()
        {
            try
            {
                string code = MatchCulture(CultureInfo.CurrentUICulture);
                if (!string.IsNullOrEmpty(code)) return code;
            }
            catch { }
            try
            {
                string code = MatchCulture(CultureInfo.InstalledUICulture);
                if (!string.IsNullOrEmpty(code)) return code;
            }
            catch { }
            return DefaultCode;
        }

        private static string MatchCulture(CultureInfo culture)
        {
            if (culture == null || culture == CultureInfo.InvariantCulture) return null;
            try
            {
                CultureInfo current = culture;
                for (int depth = 0; depth < 8 && current != null; depth++)
                {
                    string code = SanitizeCode(current.Name);
                    if (!string.IsNullOrEmpty(code) && Exists(code)) return code;
                    current = current.Parent;
                }
            }
            catch { }
            return null;
        }

        private static bool Exists(string code)
        {
            if (string.IsNullOrEmpty(code)) return false;
            if (code == DefaultCode) return true;
            try
            {
                if (File.Exists(Path.Combine(LangsDir, code + ".json"))) return true;
                return ReadEmbedded(EmbeddedName(code)) != null;
            }
            catch { return false; }
        }

        public static void SaveSelected(string code)
        {
            try
            {
                code = SanitizeCode(code);
                if (string.IsNullOrEmpty(code)) code = DefaultCode;
                GeneralStore.Set("LANG", code);
                GeneralStore.RemoveLegacyLang();
            }
            catch { }
        }

        public static string SanitizeCode(string code)
        {
            if (string.IsNullOrEmpty(code)) return string.Empty;
            code = code.Trim().Replace('_', '-');
            if (code.Length < 2 || code.Length > 8) return string.Empty;
            var sb = new StringBuilder(code.Length);
            foreach (char c in code)
            {
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'))
                    sb.Append(char.ToLowerInvariant(c));
                else if ((c >= '0' && c <= '9') || c == '-')
                    sb.Append(c);
                else
                    return string.Empty;
            }
            string s = sb.ToString().Trim('-');
            if (s.Length < 2 || s.Length > 8) return string.Empty;
            return s;
        }

        private static string ReadNameField(string file)
        {
            try { return ReadNameFieldFromText(SafeFile.ReadTextFile(file, 262144)); }
            catch { return null; }
        }

        private static string ReadNameFieldFromText(string text)
        {
            try
            {
                var d = ReadJson(text);
                if (d != null && d.TryGetValue("lang.name", out string v) && !string.IsNullOrWhiteSpace(v))
                {
                    v = v.Trim();
                    return v.Length > 32 ? v.Substring(0, 32) : v;
                }
            }
            catch { }
            return null;
        }

        private static Dictionary<string, string> ReadFile(string file)
        {
            try { return ReadJson(SafeFile.ReadTextFile(file, 262144)); }
            catch { return null; }
        }

        private static Dictionary<string, string> ReadJson(string text)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(text)) return null;
                object parsed = new JavaScriptSerializer().DeserializeObject(text);
                Dictionary<string, object> root = parsed as Dictionary<string, object>;
                if (root == null) return null;
                var dict = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var kv in root)
                {
                    if (dict.Count >= 500) break;
                    if (string.IsNullOrEmpty(kv.Key) || kv.Key.Length > 64) continue;
                    if (kv.Key.StartsWith("_")) continue;
                    string s = kv.Value as string;
                    if (s == null) continue;
                    s = s.Trim();
                    if (s.Length == 0 || s.Length > 2048) continue;
                    dict[kv.Key] = s;
                }
                return dict;
            }
            catch { return null; }
        }
    }
}

