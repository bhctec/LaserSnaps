using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using LaserSnaps.Services.Input;
using LaserSnaps.Services.Storage;

namespace LaserSnaps.Services.Device
{
    internal static class PhysicalMapStore
    {
        private static readonly string[] TopIds =
        {
            MouseButtons.DpiPlus, MouseButtons.DpiMinus, MouseButtons.DpiTop,
            MouseButtons.ProfileBottom
        };

        public static string Dir
        {
            get
            {
                try { return Path.Combine(AppPaths.SettingsDir, "physical"); }
                catch { return "physical"; }
            }
        }

        private static string Safe(string value)
        {
            try
            {
                if (string.IsNullOrEmpty(value)) return string.Empty;
                var sb = new StringBuilder(value.Length);
                foreach (char c in value)
                {
                    if (char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_') sb.Append(c);
                }
                return sb.ToString();
            }
            catch { return string.Empty; }
        }

        private static string FileFor(string pid, string firmware)
        {
            try
            {
                string p = Safe(pid).ToUpperInvariant();
                string f = Safe(firmware);
                if (f.Length == 0) f = "unknown";
                return Path.Combine(Dir, p + "-" + f + ".json");
            }
            catch { return null; }
        }

        private sealed class MapEntry
        {
            public Dictionary<byte, string> Map = new Dictionary<byte, string>();
            public bool Complete;
        }

        private static readonly object CacheGate = new object();
        private static readonly Dictionary<string, MapEntry> Cache = new Dictionary<string, MapEntry>(StringComparer.OrdinalIgnoreCase);

        private static string CacheKey(string pid, string firmware)
        {
            return Safe(pid).ToUpperInvariant() + "|" + Safe(firmware).ToLowerInvariant();
        }

        private static void InvalidateCache(string pid)
        {
            try
            {
                string prefix = Safe(pid).ToUpperInvariant() + "|";
                lock (CacheGate)
                {
                    var remove = new List<string>();
                    foreach (string k in Cache.Keys)
                        if (k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) remove.Add(k);
                    foreach (string k in remove) Cache.Remove(k);
                }
            }
            catch { }
        }

        public static Dictionary<byte, string> Load(string pid, string firmware, out bool complete)
        {
            complete = false;
            try
            {
                string key = CacheKey(pid, firmware);
                lock (CacheGate)
                {
                    MapEntry cached;
                    if (Cache.TryGetValue(key, out cached))
                    {
                        complete = cached.Complete;
                        return new Dictionary<byte, string>(cached.Map);
                    }
                }
                var map = LoadFromDisk(pid, firmware, out complete);
                var entry = new MapEntry();
                entry.Map = new Dictionary<byte, string>(map);
                entry.Complete = complete;
                lock (CacheGate) { Cache[key] = entry; }
                return map;
            }
            catch
            {
                complete = false;
                return new Dictionary<byte, string>();
            }
        }

        private static Dictionary<byte, string> LoadFromDisk(string pid, string firmware, out bool complete)
        {
            complete = false;
            var map = new Dictionary<byte, string>();
            try
            {
                string file = FileFor(pid, firmware);
                if (file == null || !File.Exists(file))
                {
                    file = Newest(pid);
                }
                if (file == null || !File.Exists(file)) return map;
                string text = File.ReadAllText(file, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(text)) return map;
                var root = new JavaScriptSerializer().DeserializeObject(text) as Dictionary<string, object>;
                if (root == null) return map;
                object raw;
                if (!root.TryGetValue("complete", out raw) || !(raw is bool)) complete = false;
                else complete = (bool)raw;
                object phys;
                if (!root.TryGetValue("physical", out phys)) return map;
                var entries = phys as Dictionary<string, object>;
                if (entries == null) return map;
                foreach (var kv in entries)
                {
                    byte index;
                    if (!TryIndex(kv.Key, out index)) continue;
                    if (map.ContainsKey(index)) continue;
                    string id = MouseButtons.NormalizeButton(kv.Value as string);
                    if (string.IsNullOrEmpty(id)) continue;
                    map[index] = id;
                }
            }
            catch { }
            return map;
        }

        public static Dictionary<byte, string> Load(string pid, string firmware)
        {
            bool ignored;
            return Load(pid, firmware, out ignored);
        }

        public static bool Has(string pid)
        {
            try { return Newest(pid) != null; }
            catch { return false; }
        }

        public static bool HasTop(string pid)
        {
            try
            {
                bool complete;
                var map = Load(pid, null, out complete);
                if (!complete) return false;
                foreach (var kv in map)
                {
                    foreach (string id in TopIds)
                        if (string.Equals(kv.Value, id, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
            return false;
        }

        public static void Save(string pid, string firmware, Dictionary<byte, string> map, bool complete)
        {
            try
            {
                if (map == null || map.Count == 0) return;
                string file = FileFor(pid, firmware);
                if (file == null) return;
                string dir = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var entries = new Dictionary<string, object>();
                foreach (var kv in map.OrderBy(x => x.Key))
                {
                    if (kv.Key < 0x01) continue;
                    string id = MouseButtons.NormalizeButton(kv.Value);
                    if (string.IsNullOrEmpty(id)) continue;
                    entries["0x" + kv.Key.ToString("X2", CultureInfo.InvariantCulture)] = id;
                }
                if (entries.Count == 0) return;
                var root = new Dictionary<string, object>();
                root["pid"] = (pid ?? string.Empty).Trim().ToUpperInvariant();
                root["firmware"] = firmware ?? string.Empty;
                root["complete"] = complete;
                root["physical"] = entries;
                string json = new JavaScriptSerializer().Serialize(root);
                File.WriteAllText(file, json, new UTF8Encoding(false));
                InvalidateCache(pid);
                try
                {
                    DiagnosticLog.Info("physical.saved " + pid + " fw=" + (firmware ?? "-")
                        + " count=" + entries.Count + " complete=" + complete);
                }
                catch { }
            }
            catch { }
        }

        public static void Forget(string pid)
        {
            InvalidateCache(pid);
            try
            {
                string dir = Dir;
                if (!Directory.Exists(dir)) return;
                foreach (string file in Directory.GetFiles(dir, Safe(pid).ToUpperInvariant() + "-*.json"))
                {
                    try { File.Delete(file); } catch { }
                }
            }
            catch { }
        }

        private static string Newest(string pid)
        {
            try
            {
                string dir = Dir;
                if (!Directory.Exists(dir)) return null;
                string prefix = Safe(pid).ToUpperInvariant() + "-";
                string best = null;
                DateTime bestTime = DateTime.MinValue;
                foreach (string file in Directory.GetFiles(dir, prefix + "*.json"))
                {
                    DateTime t;
                    try { t = File.GetLastWriteTimeUtc(file); } catch { continue; }
                    if (best == null || t > bestTime) { best = file; bestTime = t; }
                }
                return best;
            }
            catch { return null; }
        }

        private static bool TryIndex(string raw, out byte index)
        {
            index = 0;
            try
            {
                if (string.IsNullOrEmpty(raw)) return false;
                string s = raw.Trim();
                int v;
                if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    if (!int.TryParse(s.Substring(2), NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out v)) return false;
                }
                else if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                {
                    return false;
                }
                if (v < 0x01 || v > 0xFF) return false;
                index = (byte)v;
                return true;
            }
            catch { return false; }
        }
    }
}


