using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using LaserSnaps.Services.Input;
using LaserSnaps.Services.Lighting;

namespace LaserSnaps.Services.Storage
{
    public static class ProfileStore
    {
        public sealed class Profile
        {
            public int Dpi = MouseSettingsService.DefaultDpi;
            public int Hz = MouseSettingsService.DefaultHz;
            public List<int> Stages = new List<int>();
            public int Active;
            public List<string> StageNames = new List<string>();
            public Dictionary<string, string> Buttons = MouseButtons.Defaults();
            public LightingProfile Lighting = LightingDefaults();
            public int CalMode = 1;
            public int CalLevel = 1;
            public int CalAsym = 1;
            public string Name = string.Empty;
        }

        public sealed class LightingProfile
        {
            public Dictionary<string, string> Colors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public string Effect = LightingFx.Spectrum;
            public string Speed = LightingFx.Normal;
            public int Bright = 15;

            public int IdleMin = 0;
        }

        public static LightingProfile LightingDefaults()
        {
            return new LightingProfile();
        }

        public static LightingProfile SanitizeLighting(LightingProfile src)
        {
            var clean = LightingDefaults();
            if (src == null) return clean;
            try
            {
                if (src.Colors != null)
                {
                    foreach (var kv in src.Colors)
                    {
                        if (clean.Colors.Count >= LightZones.MaxZones) break;
                        string z = LightZones.Normalize(kv.Key);
                        string hex = LightZones.NormHex(kv.Value);
                        if (string.IsNullOrEmpty(z) || string.IsNullOrEmpty(hex)) continue;
                        clean.Colors[z] = hex;
                    }
                }

                if (string.Equals((src.Effect ?? string.Empty).Trim(), LightingFx.Off, StringComparison.OrdinalIgnoreCase))
                {
                    clean.Effect = LightingFx.Static;
                    clean.Bright = 0;
                    clean.Speed = LightingFx.NormalizeSpeed(src.Speed);
                    clean.IdleMin = ClampIdleMin(src.IdleMin);
                    return clean;
                }

                clean.Effect = LightingFx.NormalizeEffect(src.Effect);
                clean.Speed = LightingFx.NormalizeSpeed(src.Speed);
                clean.Bright = LightingFx.ClampBright(src.Bright);
                clean.IdleMin = ClampIdleMin(src.IdleMin);
            }
            catch { }
            return clean;
        }

        private static readonly object CacheGate = new object();
        private static readonly Dictionary<string, Profile> _builtInCache = new Dictionary<string, Profile>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Profile> _calibrationCache = new Dictionary<string, Profile>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, LightingProfile> _lastLightCache = new Dictionary<string, LightingProfile>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Profile> _slotCache = new Dictionary<string, Profile>(StringComparer.OrdinalIgnoreCase);

        private static Profile CloneProfile(Profile p)
        {
            if (p == null) return null;
            var c = new Profile();
            c.Dpi = p.Dpi;
            c.Hz = p.Hz;
            c.Active = p.Active;
            c.CalMode = p.CalMode;
            c.CalLevel = p.CalLevel;
            c.CalAsym = p.CalAsym;
            c.Name = p.Name ?? string.Empty;
            c.Stages = p.Stages != null ? new List<int>(p.Stages) : new List<int>();
            c.StageNames = p.StageNames != null ? new List<string>(p.StageNames) : new List<string>();
            c.Buttons = p.Buttons != null
                ? new Dictionary<string, string>(p.Buttons, StringComparer.OrdinalIgnoreCase)
                : MouseButtons.Defaults();
            c.Lighting = CloneLighting(p.Lighting);
            return c;
        }

        private static LightingProfile CloneLighting(LightingProfile l)
        {
            if (l == null) return null;
            var c = new LightingProfile();
            c.Effect = l.Effect;
            c.Speed = l.Speed;
            c.Bright = l.Bright;
            c.IdleMin = l.IdleMin;
            c.Colors = l.Colors != null
                ? new Dictionary<string, string>(l.Colors, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            return c;
        }

        private static void InvalidateCaches(string pid)
        {
            try
            {
                string key = SanitizePid(pid);
                lock (CacheGate)
                {
                    _builtInCache.Remove(key);
                    _calibrationCache.Remove(key);
                    _lastLightCache.Remove(key);
                    var remove = new List<string>();
                    foreach (string k in _slotCache.Keys)
                    {
                        if (k.StartsWith(key + ":", StringComparison.OrdinalIgnoreCase)) remove.Add(k);
                    }
                    foreach (string k in remove) _slotCache.Remove(k);
                }
            }
            catch { }
        }

        public static void InvalidateAllCaches()
        {
            lock (CacheGate)
            {
                _builtInCache.Clear();
                _calibrationCache.Clear();
                _lastLightCache.Clear();
                _slotCache.Clear();
            }
        }

        private const long MaxProfileBytes = 4096;

        public static List<int> DefaultStages()
        {
            return new List<int> { 400, 800, 1600, 2400, 3200 };
        }

        public static int DefaultActive()
        {
            var def = DefaultStages();
            int idx = def.IndexOf(MouseSettingsService.DefaultDpi);
            return idx >= 0 ? idx : 0;
        }

        public static int ClampIdleMin(int v)
        {
            if (v < 0) return 0;
            if (v > 120) return 120;
            return v;
        }

        private const int MaxProfileLines = 96;
        private const int MaxStages = 20;
        private const int MaxStageNameLen = 25;

        private static Profile CreateDefault()
        {
            try
            {
                var p = new Profile
                {
                    Stages = DefaultStages(),
                    Active = DefaultActive()
                };
                p.StageNames = NormalizeStageNames(null, p.Stages.Count);
                return p;
            }
            catch { return new Profile(); }
        }

        public static string SanitizeStageName(string s)
        {
            try
            {
                if (string.IsNullOrEmpty(s)) return string.Empty;
                var sb = new StringBuilder(MaxStageNameLen);
                foreach (char c in s.Trim())
                {
                    if (sb.Length >= MaxStageNameLen) break;
                    if (char.IsLetterOrDigit(c)) sb.Append(c);
                }
                return sb.ToString();
            }
            catch { return string.Empty; }
        }

        public static string SanitizeProfileName(string s)
        {
            try
            {
                if (string.IsNullOrEmpty(s)) return string.Empty;
                var sb = new StringBuilder(24);
                foreach (char c in s.Trim())
                {
                    if (sb.Length >= 24) break;
                    if (c == '=' || c == '\r' || c == '\n') continue;
                    if (char.IsControl(c)) continue;
                    sb.Append(c);
                }
                return sb.ToString().Trim();
            }
            catch { return string.Empty; }
        }

        public static List<string> SanitizeStageNames(List<string> src)
        {
            var list = new List<string>();
            try
            {
                if (src == null) return list;
                foreach (string s in src)
                {
                    if (list.Count >= MaxStages) break;
                    list.Add(SanitizeStageName(s));
                }
            }
            catch { }
            return list;
        }

        private static List<string> NormalizeStageNames(List<string> src, int count)
        {
            var list = SanitizeStageNames(src);
            while (list.Count < count) list.Add(string.Empty);
            if (list.Count > count) list = list.GetRange(0, count);
            return list;
        }

        private static string BaseDir()
        {
            AppPaths.EnsureMigrated();
            return AppPaths.SettingsDir;
        }

        private static string FileFor(string pid)
        {
            return Path.Combine(BaseDir(), "profile_" + SanitizePid(pid) + ".cfg");
        }

        private static string SanitizePid(string pid)
        {
            if (string.IsNullOrEmpty(pid)) return "default";
            var sb = new StringBuilder(4);
            foreach (char c in pid.ToUpperInvariant())
            {
                if ((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F'))
                    sb.Append(c);
                if (sb.Length >= 4) break;
            }
            return sb.Length == 4 ? sb.ToString() : "default";
        }

        public static bool Exists(string pid)
        {
            try { return File.Exists(FileFor(pid)); }
            catch { return false; }
        }

        public static void Clear(string pid)
        {
            try
            {
                string file = FileFor(pid);
                if (File.Exists(file)) File.Delete(file);
            }
            catch { }
            InvalidateCaches(pid);
        }

        public static void ClearBuiltIn(string pid)
        {
            try
            {
                string file = BuiltInFile(pid);
                if (!string.IsNullOrEmpty(file) && File.Exists(file)) File.Delete(file);
            }
            catch { }
            InvalidateCaches(pid);
        }

        public static bool HasLedLines(string pid)
        {
            try { return TextHasLedLines(SafeFile.ReadTextFile(FileFor(pid), MaxProfileBytes)); }
            catch { return false; }
        }

        private static bool TextHasLedLines(string text)
        {
            try
            {
                if (string.IsNullOrEmpty(text)) return false;
                foreach (string raw in text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string t = raw.Trim();
                    if (t.Length > 4 && t.StartsWith("LED_", StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
            return false;
        }

        public static string LastLightFile(string pid)
        {
            try { return BuiltInFile(pid); }
            catch { return null; }
        }

        private static string LegacyLastLightFile(string pid)
        {
            try { return Path.Combine(BaseDir(), "lastlight_" + SanitizePid(pid) + ".cfg"); }
            catch { return null; }
        }

        private static void MergeLegacyLastLight(string pid)
        {
            try
            {
                MigrateBuiltInFile(pid);
                MergeLegacyLastLightFile(pid, LegacyLastLightFile(pid));
            }
            catch { }
        }

        private static void MergeLegacyLastLightFile(string pid, string old)
        {
            try
            {
                if (string.IsNullOrEmpty(old) || !File.Exists(old)) return;
                var parsed = ParseProfile(SafeFile.ReadTextFile(old, MaxProfileBytes), true);
                var cur = parsed;
                if (cur != null)
                {
                    var builtIn = LoadBuiltIn(pid);
                    if (builtIn != null) cur = builtIn;
                    bool ok = SaveFull(pid, cur.Stages, cur.Active, cur.Hz, cur.Buttons,
                        SanitizeLighting(parsed.Lighting), cur.StageNames, cur.Name,
                        BuiltInFile(pid), cur.CalMode, cur.CalLevel, cur.CalAsym);
                    if (!ok) return;
                }
                File.Delete(old);
            }
            catch { }
        }

        public static void MergeLegacyLastLightFiles()
        {
            try
            {
                string dir = BaseDir();
                if (!Directory.Exists(dir)) return;
                foreach (string f in Directory.GetFiles(dir, "builtin_*.cfg"))
                {
                    string name = Path.GetFileNameWithoutExtension(f);
                    if (name.Length <= "builtin_".Length) continue;
                    MigrateBuiltInFile(name.Substring("builtin_".Length));
                }
                foreach (string f in Directory.GetFiles(dir, "lastlight_*.cfg"))
                {
                    string name = Path.GetFileNameWithoutExtension(f);
                    if (name.Length <= "lastlight_".Length) continue;
                    MergeLegacyLastLightFile(name.Substring("lastlight_".Length), f);
                }
            }
            catch { }
        }

        public static bool HasLastLighting(string pid)
        {
            try
            {
                MergeLegacyLastLight(pid);
                string f = LastLightFile(pid);
                return !string.IsNullOrEmpty(f) && TextHasLedLines(SafeFile.ReadTextFile(f, MaxProfileBytes));
            }
            catch { return false; }
        }

        public static bool SaveLastLighting(string pid, LightingProfile lighting)
        {
            try
            {
                string f = LastLightFile(pid);
                if (string.IsNullOrEmpty(f)) return false;
                MergeLegacyLastLight(pid);
                Profile cur = LoadBuiltIn(pid);
                if (cur == null) cur = Load(pid);
                return SaveFull(pid, cur.Stages, cur.Active, cur.Hz, cur.Buttons, lighting,
                    cur.StageNames, cur.Name, f, cur.CalMode, cur.CalLevel, cur.CalAsym);
            }
            catch { return false; }
        }

        public static LightingProfile LoadLastLighting(string pid)
        {
            try
            {
                string key = SanitizePid(pid);
                lock (CacheGate)
                {
                    LightingProfile cached;
                    if (_lastLightCache.TryGetValue(key, out cached)) return CloneLighting(cached);
                }
                MergeLegacyLastLight(pid);
                LightingProfile lp = null;
                string f = LastLightFile(pid);
                if (!string.IsNullOrEmpty(f) && File.Exists(f))
                {
                    var p = ParseProfile(SafeFile.ReadTextFile(f, MaxProfileBytes), true);
                    if (p != null) lp = SanitizeLighting(p.Lighting);
                }
                lock (CacheGate) { _lastLightCache[key] = CloneLighting(lp); }
                return CloneLighting(lp);
            }
            catch { return null; }
        }

        private static Profile ParseProfile(string text, bool requireLed)
        {
            if (string.IsNullOrEmpty(text)) return null;
            if (requireLed && !TextHasLedLines(text)) return null;
            var p = new Profile();
            ApplyLines(p, text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
            if (p.Stages.Count == 0) return null;
            FinishLoad(p);
            return p;
        }

        public static Profile Load(string pid)
        {
            var p = new Profile();
            try
            {
                string file = FileFor(pid);
                if (!File.Exists(file)) return CreateDefault();

                string text = SafeFile.ReadTextFile(file, MaxProfileBytes);
                if (text == null) return CreateDefault();

                ApplyLines(p, text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));

                if (p.Stages.Count == 0)
                {
                    p.Stages = DefaultStages();
                    p.Active = DefaultActive();
                    if (p.Dpi < MouseSettingsService.MinDpi || p.Dpi > MouseSettingsService.MaxDpi)
                        p.Dpi = MouseSettingsService.DefaultDpi;
                }
                FinishLoad(p);
                try
                {
                    if (HasUnsupportedLines(text, pid))
                        SaveFull(pid, p.Stages, p.Active, p.Hz, p.Buttons, p.Lighting,
                            p.StageNames, p.Name, null, p.CalMode, p.CalLevel, p.CalAsym);
                }
                catch { }
            }
            catch { }
            return p;
        }

        private static void FinishLoad(Profile p)
        {
            try
            {
                if (p == null) return;
                p.Active = Math.Max(0, Math.Min(p.Active, p.Stages.Count - 1));
                p.Buttons = MouseButtons.Sanitize(p.Buttons);
                p.Lighting = SanitizeLighting(p.Lighting);
                p.StageNames = NormalizeStageNames(p.StageNames, p.Stages.Count);
                p.CalMode = ClampCalibration(p.CalMode);
                p.CalLevel = ClampCalibration(p.CalLevel);
                p.CalAsym = ClampCalibration(p.CalAsym);
            }
            catch { }
        }

        public static int ClampCalibration(int v)
        {
            if (v < 0) return 0;
            if (v > 2) return 2;
            return v;
        }

        private static void ApplyLines(Profile p, string[] lines)
        {
            if (lines == null) return;
            int count = 0;
            foreach (var raw in lines)
            {
                if (++count > MaxProfileLines) break;
                if (string.IsNullOrWhiteSpace(raw) || raw.Length > 64) continue;
                int eq = raw.IndexOf('=');
                if (eq <= 0 || eq > 32) continue;
                string k = raw.Substring(0, eq).Trim().ToUpperInvariant();
                if (k.Length > 13 && !k.StartsWith("BTN_", StringComparison.Ordinal) && !k.StartsWith("LED_", StringComparison.Ordinal)) continue;
                string v = raw.Substring(eq + 1).Trim();
                bool isStageName = k.StartsWith("SN_", StringComparison.Ordinal);
                if (v.Length > (isStageName ? MaxStageNameLen : 16)) continue;
                if (k.StartsWith("BTN_", StringComparison.Ordinal))
                {
                    ApplyButtonValue(p, k.Substring(4), v);
                    continue;
                }
                if (k.StartsWith("LED_", StringComparison.Ordinal))
                {
                    ApplyLedValue(p, k.Substring(4), v);
                    continue;
                }
                if (k.StartsWith("SN_", StringComparison.Ordinal))
                {
                    ApplyStageNameValue(p, k.Substring(3), v);
                    continue;
                }
                if (k == "NAME")
                {
                    p.Name = SanitizeProfileName(v);
                    continue;
                }
                if (v.Length > 12) continue;
                if (!int.TryParse(v, out int n)) continue;
                ApplyValue(p, k, n);
            }
        }

        private static void ApplyButtonValue(Profile p, string btn, string action)
        {
            try
            {
                if (p == null || string.IsNullOrEmpty(btn)) return;
                string b = MouseButtons.NormalizeButton(btn);
                if (string.IsNullOrEmpty(b)) return;
                if (p.Buttons == null) p.Buttons = MouseButtons.Defaults();
                if (p.Buttons.Count >= 16 && !p.Buttons.ContainsKey(b)) return;
                p.Buttons[b] = MouseButtons.NormalizeAction(action);
            }
            catch { }
        }

        private static void ApplyLedValue(Profile p, string sub, string v)
        {
            try
            {
                if (p == null || string.IsNullOrEmpty(sub)) return;
                if (p.Lighting == null) p.Lighting = LightingDefaults();
                if (sub == "EFFECT")
                {
                    if (string.Equals((v ?? string.Empty).Trim(), LightingFx.Off, StringComparison.OrdinalIgnoreCase))
                    {
                        p.Lighting.Effect = LightingFx.Static;
                        p.Lighting.Bright = 0;
                        return;
                    }
                    p.Lighting.Effect = LightingFx.NormalizeEffect(v);
                    return;
                }
                if (sub == "SPEED") { p.Lighting.Speed = LightingFx.NormalizeSpeed(v); return; }
                if (sub == "BRIGHT")
                {
                    int b = 100;
                    try { b = Math.Max(0, Math.Min(100, int.Parse(v))); } catch { }
                    p.Lighting.Bright = LightingFx.ClampBright(b);
                    return;
                }
                if (sub == "IDLE")
                {
                    int m = 0;
                    try { m = Math.Max(0, Math.Min(120, int.Parse(v))); } catch { }
                    p.Lighting.IdleMin = ClampIdleMin(m);
                    return;
                }
                string z = LightZones.Normalize(sub);
                string hex = LightZones.NormHex(v);
                if (string.IsNullOrEmpty(z) || string.IsNullOrEmpty(hex)) return;
                if (p.Lighting.Colors.Count >= LightZones.MaxZones && !p.Lighting.Colors.ContainsKey(z)) return;
                p.Lighting.Colors[z] = hex;
            }
            catch { }
        }

        private static void ApplyStageNameValue(Profile p, string idxStr, string v)
        {
            try
            {
                if (p == null) return;
                int idx;
                if (!int.TryParse(idxStr, out idx) || idx < 0 || idx >= MaxStages) return;
                if (v != null && v.Length > 64) return;
                if (p.StageNames == null) p.StageNames = new List<string>();
                while (p.StageNames.Count <= idx) p.StageNames.Add(string.Empty);
                p.StageNames[idx] = SanitizeStageName(v);
            }
            catch { }
        }

        private static void ApplyValue(Profile p, string key, int n)
        {
            switch (key)
            {
                case "DPI": p.Dpi = MouseSettingsService.ClampDpi(n); break;
                case "HZ": p.Hz = MouseSettingsService.ClampHz(n); break;
                case "ACTIVE": p.Active = Math.Max(0, Math.Min(MaxStages - 1, n)); break;
                case "CAL_MODE": p.CalMode = ClampCalibration(n); break;
                case "CAL_LEVEL": p.CalLevel = ClampCalibration(n); break;
                case "CAL_ASYM": p.CalAsym = ClampCalibration(n); break;
                case "STAGE":
                    if (p.Stages.Count >= MaxStages) break;
                    int dpi = MouseSettingsService.ClampDpi(n);
                    if (!p.Stages.Contains(dpi)) p.Stages.Add(dpi);
                    break;
            }
        }

        public static bool SaveFull(string pid, List<int> stages, int active, int hz, Dictionary<string, string> buttons, LightingProfile lighting, List<string> stageNames, string profileName = null, string fileOverride = null, int calMode = 0, int calLevel = 1, int calAsym = 0, bool allButtons = false)
        {
            try
            {
                if (AppPaths.IsDesignTime) return false;
                var clean = new List<int>();
                if (stages != null)
                {
                    foreach (int v in stages)
                    {
                        int dpi = MouseSettingsService.ClampDpi(v);
                        if (!clean.Contains(dpi)) clean.Add(dpi);
                        if (clean.Count >= MaxStages) break;
                    }
                }
                if (clean.Count == 0) clean = DefaultStages();
                active = Math.Max(0, Math.Min(active, clean.Count - 1));
                var map = MouseButtons.Sanitize(buttons);
                LaserSnaps.Services.Device.DeviceSpec spec = null;
                try { spec = LaserSnaps.Services.Device.DeviceSpecs.Get(pid); } catch { }
                var supportedButtons = SupportedButtons(spec);
                var supportedZones = SupportedLightZones(spec);
                Directory.CreateDirectory(BaseDir());
                var sb = new StringBuilder(512);
                string nm = SanitizeProfileName(profileName);
                if (!string.IsNullOrEmpty(nm)) sb.Append("NAME=").Append(nm).Append(Environment.NewLine);
                sb.Append("DPI=").Append(clean[active]).Append(Environment.NewLine);
                if (spec == null || spec.HasPolling)
                    sb.Append("HZ=").Append(MouseSettingsService.ClampHz(hz)).Append(Environment.NewLine);
                sb.Append("ACTIVE=").Append(active).Append(Environment.NewLine);
                foreach (int s in clean) sb.Append("STAGE=").Append(s).Append(Environment.NewLine);
                var names = SanitizeStageNames(stageNames);
                for (int i = 0; i < names.Count && i < clean.Count; i++)
                {
                    if (!string.IsNullOrEmpty(names[i]))
                        sb.Append("SN_").Append(i).Append("=").Append(names[i]).Append(Environment.NewLine);
                }
                foreach (string b in MouseButtons.Order)
                {
                    if (!allButtons && supportedButtons != null && !supportedButtons.Contains(b)) continue;
                    string a = map.ContainsKey(b) ? map[b] : MouseButtons.FactoryAction(b);
                    sb.Append("BTN_").Append(b.ToUpperInvariant()).Append("=").Append(a).Append(Environment.NewLine);
                }
                var led = SanitizeLighting(lighting);
                if (supportedZones != null && supportedZones.Count > 0)
                {
                    sb.Append("LED_EFFECT=").Append(led.Effect).Append(Environment.NewLine);
                    sb.Append("LED_SPEED=").Append(led.Speed).Append(Environment.NewLine);
                    sb.Append("LED_BRIGHT=").Append(led.Bright).Append(Environment.NewLine);
                    sb.Append("LED_IDLE=").Append(led.IdleMin).Append(Environment.NewLine);
                    foreach (string z in LightZones.Order)
                    {
                        if (!ContainsZone(supportedZones, z)) continue;
                        if (led.Colors.TryGetValue(z, out string hex) && !string.IsNullOrEmpty(hex))
                            sb.Append("LED_").Append(z.ToUpperInvariant()).Append("=").Append(hex).Append(Environment.NewLine);
                    }
                }
                if (spec == null || spec.Calibration != null)
                {
                    sb.Append("CAL_MODE=").Append(ClampCalibration(calMode)).Append(Environment.NewLine);
                    sb.Append("CAL_LEVEL=").Append(ClampCalibration(calLevel)).Append(Environment.NewLine);
                    sb.Append("CAL_ASYM=").Append(ClampCalibration(calAsym)).Append(Environment.NewLine);
                }
                string dest = string.IsNullOrEmpty(fileOverride) ? FileFor(pid) : fileOverride;
                sb.Insert(0, CfgMigration.ProfileVersionKey + "="
                    + CfgMigration.CurrentVersion + Environment.NewLine);
                try
                {
                    foreach (string line in CfgMigration.UnknownLines(
                        SafeFile.ReadTextFile(dest, MaxProfileBytes)))
                    {
                        if (sb.Length + line.Length + 2 > MaxProfileBytes - 64) break;
                        sb.Append(line).Append(Environment.NewLine);
                    }
                }
                catch { }
                bool saved = SafeFile.WriteTextAtomic(dest, sb.ToString());
                if (saved) InvalidateCaches(pid);
                return saved;
            }
            catch { return false; }
        }

        private static HashSet<string> SupportedButtons(LaserSnaps.Services.Device.DeviceSpec spec)
        {
            try
            {
                if (spec == null) return null;
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (spec.ButtonIds != null)
                {
                    foreach (string b in spec.ButtonIds)
                    {
                        string id = MouseButtons.NormalizeButton(b);
                        if (id.Length > 0) set.Add(id);
                    }
                }
                if (spec.SlotMap != null)
                {
                    foreach (var kv in spec.SlotMap)
                    {
                        string id = MouseButtons.NormalizeButton(kv.Key);
                        if (id.Length > 0) set.Add(id);
                    }
                }
                return set.Count > 0 ? set : null;
            }
            catch { return null; }
        }

        private static List<string> SupportedLightZones(LaserSnaps.Services.Device.DeviceSpec spec)
        {
            try
            {
                if (spec == null) return null;
                if (spec.Lighting == null || spec.Lighting.Zones == null) return new List<string>();
                return spec.Lighting.Zones;
            }
            catch { return null; }
        }

        private static bool ContainsZone(List<string> zones, string zone)
        {
            if (zones == null || string.IsNullOrEmpty(zone)) return false;
            foreach (string z in zones)
                if (string.Equals(z, zone, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool HasUnsupportedLines(string text, string pid)
        {
            try
            {
                if (string.IsNullOrEmpty(text)) return false;
                var spec = LaserSnaps.Services.Device.DeviceSpecs.Get(pid);
                if (spec == null) return false;
                var buttons = SupportedButtons(spec);
                var zones = SupportedLightZones(spec);
                foreach (string raw in text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = raw.Substring(0, eq).Trim().ToUpperInvariant();
                    if (k.StartsWith("BTN_", StringComparison.Ordinal))
                    {
                        if (buttons == null) continue;
                        string id = MouseButtons.NormalizeButton(k.Substring(4));
                        if (id.Length == 0 || !buttons.Contains(id)) return true;
                    }
                    else if (k == "HZ")
                    {
                        if (!spec.HasPolling) return true;
                    }
                    else if (k.StartsWith("LED_", StringComparison.Ordinal))
                    {
                        if (zones == null) continue;
                        string z = k.Substring(4).ToLowerInvariant();
                        if (z == "effect" || z == "speed" || z == "bright" || z == "idle") continue;
                        if (!ContainsZone(zones, z)) return true;
                    }
                    else if (k.StartsWith("CAL_", StringComparison.Ordinal))
                    {
                        if (spec.Calibration == null) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public const int MaxProfileSlots = 10;

        public static string SlotDir()
        {
            try
            {
                AppPaths.EnsureMigrated();
                return Path.Combine(AppPaths.SettingsDir, "profiles");
            }
            catch { return "profiles"; }
        }

        public static string SlotPath(string pid, int slot)
        {
            try
            {
                if (slot < 1 || slot > MaxProfileSlots) return null;
                return Path.Combine(SlotDir(), "profile_" + SanitizePid(pid) + "_" + slot + ".cfg");
            }
            catch { return null; }
        }

        public static List<int> ListSlots(string pid)
        {
            var list = new List<int>();
            try
            {
                for (int n = 1; n <= MaxProfileSlots; n++)
                {
                    string f = SlotPath(pid, n);
                    if (!string.IsNullOrEmpty(f) && File.Exists(f)) list.Add(n);
                }
            }
            catch { }
            return list;
        }

        public static Profile DefaultBuiltIn()
        {
            return CreateDefault();
        }

        private static string BuiltInFile(string pid)
        {
            return Path.Combine(BaseDir(), SanitizePid(pid) + ".cfg");
        }

        private static string LegacyBuiltInFile(string pid)
        {
            try { return Path.Combine(BaseDir(), "builtin_" + SanitizePid(pid) + ".cfg"); }
            catch { return null; }
        }

        private static void MigrateBuiltInFile(string pid)
        {
            try
            {
                string old = LegacyBuiltInFile(pid);
                if (string.IsNullOrEmpty(old) || !File.Exists(old)) return;
                string target = BuiltInFile(pid);
                if (string.IsNullOrEmpty(target)) return;
                if (File.Exists(target)) File.Delete(old);
                else File.Move(old, target);
                InvalidateCaches(pid);
            }
            catch { }
        }

        public static bool HasBuiltIn(string pid)
        {
            try
            {
                string f = BuiltInFile(pid);
                return !string.IsNullOrEmpty(f) && File.Exists(f);
            }
            catch { return false; }
        }

        public static Profile LoadBuiltIn(string pid)
        {
            try
            {
                string key = SanitizePid(pid);
                lock (CacheGate)
                {
                    Profile cached;
                    if (_builtInCache.TryGetValue(key, out cached)) return CloneProfile(cached);
                }
                Profile parsed = null;
                string f = BuiltInFile(pid);
                if (!string.IsNullOrEmpty(f) && File.Exists(f))
                    parsed = ParseProfile(SafeFile.ReadTextFile(f, MaxProfileBytes), false);
                lock (CacheGate) { _builtInCache[key] = CloneProfile(parsed); }
                return CloneProfile(parsed);
            }
            catch { return null; }
        }

        public static bool SaveBuiltIn(string pid, Profile p)
        {
            try
            {
                if (p == null) return false;
                string f = BuiltInFile(pid);
                if (string.IsNullOrEmpty(f)) return false;
                return SaveFull(pid, p.Stages, p.Active, p.Hz, p.Buttons, p.Lighting,
                    p.StageNames, p.Name, f, p.CalMode, p.CalLevel, p.CalAsym);
            }
            catch { return false; }
        }

        public static string CalibrationFile(string pid)
        {
            try { return Path.Combine(BaseDir(), SanitizePid(pid) + "_calibration.cfg"); }
            catch { return null; }
        }

        public static Profile LoadCalibration(string pid)
        {
            try
            {
                string key = SanitizePid(pid);
                lock (CacheGate)
                {
                    Profile cached;
                    if (_calibrationCache.TryGetValue(key, out cached)) return CloneProfile(cached);
                }
                Profile parsed = null;
                string f = CalibrationFile(pid);
                if (!string.IsNullOrEmpty(f) && File.Exists(f))
                    parsed = ParseProfile(SafeFile.ReadTextFile(f, MaxProfileBytes), false);
                lock (CacheGate) { _calibrationCache[key] = CloneProfile(parsed); }
                return CloneProfile(parsed);
            }
            catch { return null; }
        }

        public static bool SaveCalibration(string pid, Profile p)
        {
            try
            {
                if (p == null) return false;
                string f = CalibrationFile(pid);
                if (string.IsNullOrEmpty(f)) return false;
                return SaveFull(pid, p.Stages, p.Active, p.Hz, p.Buttons, p.Lighting,
                    p.StageNames, p.Name, f, p.CalMode, p.CalLevel, p.CalAsym, true);
            }
            catch { return false; }
        }

        public static void ClearCalibration(string pid)
        {
            try
            {
                string f = CalibrationFile(pid);
                if (!string.IsNullOrEmpty(f) && File.Exists(f)) File.Delete(f);
            }
            catch { }
            InvalidateCaches(pid);
        }

        public static bool IsDefault(Profile p)
        {
            try
            {
                if (p == null) return true;
                var d = CreateDefault();
                if (p.Hz != d.Hz) return false;
                if (p.Stages == null || d.Stages == null || p.Stages.Count != d.Stages.Count) return false;
                for (int i = 0; i < d.Stages.Count; i++)
                {
                    if (p.Stages[i] != d.Stages[i]) return false;
                }
                if (p.StageNames != null)
                {
                    foreach (string s in p.StageNames)
                    {
                        if (!string.IsNullOrEmpty(SanitizeStageName(s))) return false;
                    }
                }
                var db = MouseButtons.Defaults();
                if (p.Buttons == null) return false;
                foreach (var kv in db)
                {
                    string v;
                    if (!p.Buttons.TryGetValue(kv.Key, out v)) return false;
                    if (!string.Equals(v, kv.Value, StringComparison.OrdinalIgnoreCase)) return false;
                }
                var dl = SanitizeLighting(LightingDefaults());
                var pl = SanitizeLighting(p.Lighting);
                if (!string.Equals(pl.Effect, dl.Effect, StringComparison.OrdinalIgnoreCase)) return false;
                if (!string.Equals(pl.Speed, dl.Speed, StringComparison.OrdinalIgnoreCase)) return false;
                if (pl.Bright != dl.Bright || pl.IdleMin != dl.IdleMin) return false;
                if (pl.Colors != null && pl.Colors.Count > 0) return false;
                if (p.CalMode != d.CalMode || p.CalLevel != d.CalLevel || p.CalAsym != d.CalAsym) return false;
                return true;
            }
            catch { return false; }
        }

        public static Profile LoadSlot(string pid, int slot)
        {
            try
            {
                if (slot < 1 || slot > MaxProfileSlots) return null;
                string key = SanitizePid(pid) + ":" + slot.ToString();
                lock (CacheGate)
                {
                    Profile cached;
                    if (_slotCache.TryGetValue(key, out cached)) return CloneProfile(cached);
                }
                Profile p = null;
                string f = SlotPath(pid, slot);
                if (!string.IsNullOrEmpty(f) && File.Exists(f))
                {
                    string text = SafeFile.ReadTextFile(f, MaxProfileBytes);
                    p = ParseProfile(text, false);
                    if (p != null && HasUnsupportedLines(text, pid)) SaveSlot(pid, slot, p);
                }
                lock (CacheGate) { _slotCache[key] = CloneProfile(p); }
                return CloneProfile(p);
            }
            catch { return null; }
        }

        public static bool SaveSlot(string pid, int slot, Profile p)
        {
            try
            {
                if (p == null) return false;
                string f = SlotPath(pid, slot);
                if (string.IsNullOrEmpty(f)) return false;
                return SaveFull(pid, p.Stages, p.Active, p.Hz, p.Buttons, p.Lighting, p.StageNames, p.Name, f, p.CalMode, p.CalLevel, p.CalAsym);
            }
            catch { return false; }
        }

        public static bool DeleteSlot(string pid, int slot)
        {
            try
            {
                string f = SlotPath(pid, slot);
                if (string.IsNullOrEmpty(f) || !File.Exists(f)) return false;
                File.Delete(f);
                return true;
            }
            catch { return false; }
        }

        public static void ClearSlots(string pid)
        {
            try
            {
                foreach (int n in ListSlots(pid))
                {
                    try { DeleteSlot(pid, n); } catch { }
                }
            }
            catch { }
        }

        public static string SlotDisplayName(Profile p, int slot)
        {
            try
            {
                string nm = p != null ? SanitizeProfileName(p.Name) : string.Empty;
                if (!string.IsNullOrEmpty(nm)) return nm;
            }
            catch { }
            return "Profile " + slot;
        }
    }
}


