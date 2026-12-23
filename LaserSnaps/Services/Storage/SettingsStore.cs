using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text;
using LaserSnaps.Services;
using LaserSnaps.Services.Lighting;

namespace LaserSnaps.Services.Storage
{
    public static class AppPaths
    {
        private static string _settingsDir;

        public static string SettingsDir
        {
            get
            {
                try
                {
                    if (!string.IsNullOrEmpty(_settingsDir)) return _settingsDir;
                    string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings");
                    if (!IsDesignMode())
                    {
                        try { Directory.CreateDirectory(dir); } catch { }
                    }
                    _settingsDir = dir;
                    return dir;
                }
                catch { return "settings"; }
            }
        }

        private static bool? _designMode;

        private static bool IsDesignMode()
        {
            try
            {
                if (_designMode.HasValue) return _designMode.Value;
            }
            catch { }
            bool design = false;
            try
            {
                if (LicenseManager.UsageMode == LicenseUsageMode.Designtime) design = true;
            }
            catch { }
            if (!design)
            {
                try
                {
                    string process = System.Diagnostics.Process.GetCurrentProcess().ProcessName;
                    design = process.IndexOf("XDesProc", StringComparison.OrdinalIgnoreCase) >= 0;
                }
                catch { }
            }
            try { _designMode = design; } catch { }
            return design;
        }

        internal static bool IsDesignTime
        {
            get { return IsDesignMode(); }
        }

        private static bool _ensured;

        public static void EnsureMigrated()
        {
            if (_ensured) return;
            _ensured = true;
            try
            {
                if (IsDesignMode()) return;
                Directory.CreateDirectory(SettingsDir);
            }
            catch { return; }
            try { CfgMigration.EnsureAll(); } catch { }
            try { GeneralStore.InvalidateCache(); } catch { }
            try { ProfileStore.InvalidateAllCaches(); } catch { }
        }
    }

    public static class SafeFile
    {
        public static string ReadTextFile(string file, long maxBytes)
        {
            try
            {
                if (string.IsNullOrEmpty(file) || maxBytes < 16) return null;
                FileInfo fi;
                try { fi = new FileInfo(file); }
                catch { return null; }
                if (!fi.Exists) return null;
                if (fi.Length <= 0 || fi.Length > maxBytes) return null;
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fs.Length <= 0 || fs.Length > maxBytes) return null;
                    int cap = (int)Math.Min(fs.Length, maxBytes) + 1;
                    byte[] buf = new byte[cap];
                    int read = 0;
                    int n;
                    while (read < buf.Length && (n = fs.Read(buf, read, buf.Length - read)) > 0) read += n;
                    if (read > maxBytes) return null;
                    string s;
                    try { s = Encoding.UTF8.GetString(buf, 0, read); }
                    catch { return null; }
                    if (s.Length > 0 && s[0] == '\uFEFF') s = s.Substring(1);
                    return s;
                }
            }
            catch { return null; }
        }

        public static bool WriteTextAtomic(string file, string content)
        {
            try
            {
                if (string.IsNullOrEmpty(file)) return false;
                if (content == null) content = string.Empty;
                string dir = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string tmp = file + ".tmp";
                File.WriteAllText(tmp, content, Encoding.UTF8);
                try
                {
                    if (File.Exists(file))
                        File.Replace(tmp, file, null);
                    else
                        File.Move(tmp, file);
                }
                catch
                {
                    try
                    {
                        if (File.Exists(tmp))
                        {
                            File.Copy(tmp, file, true);
                            File.Delete(tmp);
                        }
                    }
                    catch
                    {
                        DiagnosticLog.Warn("write.atomic " + Path.GetFileName(file));
                        return false;
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                DiagnosticLog.Warn("write.atomic " + (file == null ? "?" : Path.GetFileName(file)), ex);
                return false;
            }
        }
    }

    public static class GeneralStore
    {
        private const string FileName = "general.cfg";
        private const int MaxLines = 128;

        private const long MaxReadBytes = 32768;

        private static readonly object CacheGate = new object();
        private static Dictionary<string, string> _cache;

        private static string FilePath()
        {
            try { return Path.Combine(AppPaths.SettingsDir, FileName); }
            catch { return FileName; }
        }

        public static void InvalidateCache()
        {
            lock (CacheGate) { _cache = null; }
        }

        private static Dictionary<string, string> LoadLocked()
        {
            if (_cache != null) return _cache;
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string file = FilePath();
                if (File.Exists(file))
                {
                    string text = SafeFile.ReadTextFile(file, MaxReadBytes);
                    if (!string.IsNullOrEmpty(text))
                    {
                        foreach (string raw in text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            if (string.IsNullOrWhiteSpace(raw)) continue;
                            int eq = raw.IndexOf('=');
                            if (eq <= 0) continue;
                            string k = raw.Substring(0, eq).Trim();
                            if (k.Length == 0) continue;
                            map[k] = raw.Substring(eq + 1).Trim();
                        }
                    }
                }
            }
            catch { }
            _cache = map;
            return map;
        }

        public static string Get(string key, string fallback)
        {
            try
            {
                if (string.IsNullOrEmpty(key)) return fallback;
                lock (CacheGate)
                {
                    string v;
                    if (LoadLocked().TryGetValue(key, out v))
                        return string.IsNullOrEmpty(v) ? fallback : v;
                }
            }
            catch { }
            return fallback;
        }

        public static bool Set(string key, string value)
        {
            try
            {
                if (AppPaths.IsDesignTime) return false;
                if (string.IsNullOrEmpty(key)) return false;
                if (value == null) value = string.Empty;
                AppPaths.EnsureMigrated();
                string file = FilePath();
                var lines = new List<string>();
                if (File.Exists(file))
                {
                    try
                    {
                        string text = SafeFile.ReadTextFile(file, MaxReadBytes);
                        if (!string.IsNullOrEmpty(text))
                            lines.AddRange(text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
                    }
                    catch { }
                }
                bool done = false;
                var clean = new List<string>();
                if (lines.Count > MaxLines)
                {
                    try { DiagnosticLog.Warn("settings.truncated lines=" + lines.Count); } catch { }
                }
                foreach (string raw in lines)
                {
                    if (clean.Count >= MaxLines) break;
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = raw.Substring(0, eq).Trim();
                    if (k.Equals(key, StringComparison.OrdinalIgnoreCase))
                    {
                        if (done) continue;
                        clean.Add(key + "=" + value.Trim());
                        done = true;
                    }
                    else clean.Add(raw.Trim());
                }
                if (!done)
                {
                    if (clean.Count >= MaxLines)
                    {
                        try { DiagnosticLog.Warn("settings.full key=" + key + " lines=" + clean.Count); } catch { }
                        return false;
                    }
                    clean.Add(key + "=" + value.Trim());
                }
                var sb = new StringBuilder(clean.Count * 24);
                foreach (string l in clean) sb.Append(l).Append(Environment.NewLine);
                bool saved = SafeFile.WriteTextAtomic(file, sb.ToString());
                if (!saved)
                {
                    try { DiagnosticLog.Warn("settings.write_failed key=" + key); } catch { }
                }
                else
                {
                    InvalidateCache();
                }
                return saved;
            }
            catch { return false; }
        }

        public static void RemoveLegacyLang()
        {
            try
            {
                string f = Path.Combine(AppPaths.SettingsDir, "lang.cfg");
                if (File.Exists(f)) File.Delete(f);
            }
            catch { }
        }
    }

    public static class CustomColors
    {
        public const int Max = 10;

        private const long MaxFileBytes = 256;

        private static readonly object CacheGate = new object();
        private static List<string> _cache;

        private static string FilePath()
        {
            try
            {
                AppPaths.EnsureMigrated();
                return Path.Combine(AppPaths.SettingsDir, "custom_colors.cfg");
            }
            catch { return string.Empty; }
        }

        private static void InvalidateCache()
        {
            lock (CacheGate) { _cache = null; }
        }

        private static List<string> LoadLocked()
        {
            if (_cache != null) return _cache;
            var list = new List<string>();
            try
            {
                string file = FilePath();
                string text = SafeFile.ReadTextFile(file, MaxFileBytes);
                if (text != null)
                {
                    string[] lines = text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (string raw in lines)
                    {
                        if (list.Count >= Max) break;
                        string hex = LightZones.NormHex(raw);
                        if (string.IsNullOrEmpty(hex) || list.Contains(hex)) continue;
                        list.Add(hex);
                    }
                }
            }
            catch { }
            _cache = list;
            return list;
        }

        public static List<string> Load()
        {
            lock (CacheGate)
            {
                return new List<string>(LoadLocked());
            }
        }

        private static bool Save(List<string> hexes)
        {
            try
            {
                string file = FilePath();
                if (string.IsNullOrEmpty(file)) return false;
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                var sb = new StringBuilder(128);
                if (hexes != null)
                {
                    foreach (string raw in hexes)
                    {
                        if (sb.Length >= MaxFileBytes) break;
                        string hex = LightZones.NormHex(raw);
                        if (string.IsNullOrEmpty(hex)) continue;
                        sb.Append(hex).Append(Environment.NewLine);
                    }
                }
                bool saved = SafeFile.WriteTextAtomic(file, sb.ToString());
                if (saved) InvalidateCache();
                return saved;
            }
            catch { return false; }
        }

        public static bool Add(string hex)
        {
            try
            {
                hex = LightZones.NormHex(hex);
                if (string.IsNullOrEmpty(hex)) return false;
                var list = Load();
                if (list.Contains(hex)) return false;
                if (list.Count >= Max) return false;
                list.Add(hex);
                return Save(list);
            }
            catch { return false; }
        }

        public static bool Remove(string hex)
        {
            try
            {
                hex = LightZones.NormHex(hex);
                if (string.IsNullOrEmpty(hex)) return false;
                var list = Load();
                if (!list.Remove(hex)) return false;
                return Save(list);
            }
            catch { return false; }
        }

        public static bool Clear()
        {
            try
            {
                string file = FilePath();
                if (string.IsNullOrEmpty(file)) return false;
                if (File.Exists(file)) File.Delete(file);
                return true;
            }
            catch { return false; }
        }
    }
}

