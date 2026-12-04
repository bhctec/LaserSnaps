using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LaserSnaps.Services.Storage
{
    public static class CfgMigration
    {
        public const int CurrentVersion = 1;

        public const string ProfileVersionKey = "CFG_VERSION";
        public const string GeneralVersionKey = "CFG_SCHEMA";

        private const long MaxBytes = 65536;
        private const int MaxUnknownLines = 32;

        private static readonly object Gate = new object();
        private static bool _done;
        private static bool _running;

        public static void EnsureAll()
        {
            lock (Gate)
            {
                if (_done || _running) return;
                _running = true;
            }
            try
            {
                if (!AppPaths.IsDesignTime)
                {
                    string dir = AppPaths.SettingsDir;
                    if (Directory.Exists(dir))
                    {
                        foreach (string file in Directory.GetFiles(dir, "*.cfg"))
                        {
                            string name = Path.GetFileName(file);
                            if (string.Equals(name, "general.cfg", StringComparison.OrdinalIgnoreCase))
                                UpgradeOne(file, GeneralVersionKey);
                            else if (IsForeign(name))
                                continue;
                            else
                                UpgradeOne(file, ProfileVersionKey);
                        }
                        string slots = Path.Combine(dir, "profiles");
                        if (Directory.Exists(slots))
                        {
                            foreach (string file in Directory.GetFiles(slots, "*.cfg"))
                                UpgradeOne(file, ProfileVersionKey);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                try { DiagnosticLog.Warn("cfg.migrate_exception", ex); } catch { }
            }
            finally
            {
                lock (Gate) { _done = true; _running = false; }
            }
        }

        private static bool IsForeign(string name)
        {
            try
            {
                return string.Equals(name, "custom_colors.cfg", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, "lang.cfg", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static void UpgradeOne(string file, string versionKey)
        {
            string name = null;
            try
            {
                name = Path.GetFileName(file);
                string text = SafeFile.ReadTextFile(file, MaxBytes);
                if (string.IsNullOrEmpty(text)) return;

                string upgraded;
                if (!UpgradeText(text, versionKey, out upgraded)) return;

                int before = ReadVersion(Lines(text), versionKey);

                if (!SafeFile.WriteTextAtomic(file, upgraded))
                {
                    try { DiagnosticLog.Warn("cfg.migrate_failed " + name); } catch { }
                    return;
                }
                try
                {
                    DiagnosticLog.Info("cfg.migrate " + name
                        + " v" + before + "->v" + CurrentVersion);
                }
                catch { }
            }
            catch (Exception ex)
            {
                try { DiagnosticLog.Warn("cfg.migrate_failed " + name, ex); } catch { }
            }
        }

        public static bool UpgradeText(string text, string versionKey, out string result)
        {
            result = text;
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(versionKey)) return false;

            var lines = Lines(text);
            if (!LooksLikeConfig(lines)) return false;

            int version = ReadVersion(lines, versionKey);
            if (version >= CurrentVersion) return false;

            var upgraded = new List<string>(lines);
            if (version < 1) upgraded.Insert(0, versionKey + "=" + CurrentVersion);
            StripExtraVersions(upgraded, versionKey);

            string joined = Join(upgraded);
            if (string.Equals(joined, text, StringComparison.Ordinal)) return false;
            result = joined;
            return true;
        }

        public static List<string> UnknownLines(string text)
        {
            var list = new List<string>();
            try
            {
                if (string.IsNullOrEmpty(text)) return list;
                foreach (string raw in Lines(text))
                {
                    string t = raw.Trim();
                    if (t.Length == 0) continue;
                    int eq = t.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = t.Substring(0, eq).Trim().ToUpperInvariant();
                    if (key.Length == 0 || IsManagedKey(key)) continue;
                    if (list.Count >= MaxUnknownLines) break;
                    list.Add(t);
                }
            }
            catch { }
            return list;
        }

        public static bool IsManagedKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return true;
            switch (key)
            {
                case "NAME":
                case "DPI":
                case "HZ":
                case "ACTIVE":
                case "STAGE":
                case ProfileVersionKey:
                    return true;
            }
            return key.StartsWith("SN_", StringComparison.Ordinal)
                || key.StartsWith("BTN_", StringComparison.Ordinal)
                || key.StartsWith("LED_", StringComparison.Ordinal)
                || key.StartsWith("CAL_", StringComparison.Ordinal);
        }

        private static int ReadVersion(List<string> lines, string versionKey)
        {
            try
            {
                if (lines == null) return 0;
                foreach (string raw in lines)
                {
                    string t = raw.Trim();
                    int eq = t.IndexOf('=');
                    if (eq <= 0) continue;
                    if (!t.Substring(0, eq).Trim().Equals(versionKey, StringComparison.OrdinalIgnoreCase))
                        continue;
                    int v;
                    if (int.TryParse(t.Substring(eq + 1).Trim(), out v)) return v;
                    return 0;
                }
            }
            catch { }
            return 0;
        }

        private static void StripExtraVersions(List<string> lines, string versionKey)
        {
            try
            {
                bool seen = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    string t = (lines[i] ?? string.Empty).Trim();
                    int eq = t.IndexOf('=');
                    if (eq <= 0) continue;
                    if (!t.Substring(0, eq).Trim().Equals(versionKey, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (seen)
                    {
                        lines.RemoveAt(i);
                        i--;
                    }
                    else seen = true;
                }
            }
            catch { }
        }

        private static bool LooksLikeConfig(List<string> lines)
        {
            try
            {
                if (lines == null) return false;
                foreach (string raw in lines)
                {
                    string t = (raw ?? string.Empty).Trim();
                    if (t.Length < 3) continue;
                    int eq = t.IndexOf('=');
                    if (eq > 0) return true;
                }
            }
            catch { }
            return false;
        }

        private static List<string> Lines(string text)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(text)) return list;
            string normal = text.Replace("\r\n", "\n").Replace('\r', '\n');
            foreach (string raw in normal.Split('\n')) list.Add(raw);
            while (list.Count > 0 && list[list.Count - 1].Length == 0) list.RemoveAt(list.Count - 1);
            return list;
        }

        private static string Join(List<string> lines)
        {
            var sb = new StringBuilder(256);
            if (lines != null)
            {
                foreach (string line in lines) sb.Append(line).Append(Environment.NewLine);
            }
            return sb.ToString();
        }
    }
}

