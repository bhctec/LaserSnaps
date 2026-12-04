using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using LaserSnaps.Services.Input;
using LaserSnaps.Services.Lighting;
using LaserSnaps.Services.Storage;

namespace LaserSnaps.Services.Device
{
    public sealed class CalibrationSpec
    {
        public bool Smart;
        public bool Asymmetric;
    }

    public sealed class DeviceSpec
    {
        public string Model = string.Empty;
        public int MaxDpi = MouseSettingsService.MaxDpi;
        public int[] Hz = MouseSettingsService.AllowedHz;
        public int Tid = 0xFF;
        public bool PollV2;
        public bool HasPolling;
        public int Order = int.MaxValue;
        public List<string> ButtonIds;
        public Dictionary<string, string> SlotMap;
        public Dictionary<string, string> ButtonSignals;
        public Dictionary<byte, string> Physical;
        public LightingInfo Lighting;
        public CalibrationSpec Calibration;
        public bool Battery;
        public bool Verified;
    }

    public static class DeviceSpecs
    {
        private static Dictionary<string, DeviceSpec> _map =
            new Dictionary<string, DeviceSpec>(StringComparer.OrdinalIgnoreCase);

        public static string DbFile
        {
            get
            {
                try { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "devices.json"); }
                catch { return "devices.json"; }
            }
        }

        private static string ReadEmbeddedJson()
        {
            try
            {
                using (Stream stream = typeof(DeviceSpecs).Assembly
                    .GetManifestResourceStream("LaserSnaps.devices.json"))
                {
                    if (stream == null) return null;
                    using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8))
                        return reader.ReadToEnd();
                }
            }
            catch { return null; }
        }

        public static void Load()
        {
            var fresh = new Dictionary<string, DeviceSpec>(StringComparer.OrdinalIgnoreCase);
            try
            {

                LoadLegacyJson(fresh);
            }
            catch (Exception ex)
            {
                DiagnosticLog.Warn("devices.load", ex);
            }
            _map = fresh;
            if (fresh.Count == 0) DiagnosticLog.Warn("devices.empty");
        }

        private static void LoadLegacyJson(Dictionary<string, DeviceSpec> fresh)
        {
            try
            {
                if (fresh == null) return;
                string file = DbFile;
                string text = SafeFile.ReadTextFile(file, 262144);
                if (string.IsNullOrWhiteSpace(text)) text = ReadEmbeddedJson();
                if (string.IsNullOrWhiteSpace(text)) return;
                object parsed = new JavaScriptSerializer().DeserializeObject(text);
                Dictionary<string, object> root = parsed as Dictionary<string, object>;
                if (root == null) return;
                var def = ReadDefaults(root);
                var shared = ReadShared(root);
                var profiles = ReadProfiles(root);

                Dictionary<string, object> container = root;
                object devNode;
                Dictionary<string, object> devObj = null;
                if (root.TryGetValue("devices", out devNode)) devObj = devNode as Dictionary<string, object>;
                if (devObj != null) container = devObj;
                foreach (var kv in container)
                {
                    if (fresh.Count >= 256) break;

                    if (string.IsNullOrEmpty(kv.Key) || kv.Key.StartsWith("_")) continue;
                    if (kv.Key == "defaults" || kv.Key == "defs" || kv.Key == "presets" || kv.Key == "definitions" || kv.Key == "profiles"
                        || kv.Key == "devices" || kv.Key == "version" || kv.Key == "schema"
                        || kv.Key == "compatibility" || kv.Key == "verified" || kv.Key == "tested") continue;

                    object node = kv.Value;
                    Dictionary<string, object> raw = node as Dictionary<string, object>;
                    if (raw != null)
                    {
                        Dictionary<string, object> merged = MergeProfile(raw, profiles);
                        if (merged != null) node = merged;
                    }
                    var obj = ToObject(node, shared);
                    if (obj == null) continue;

                    string[] parts = kv.Key.Split(';');
                    foreach (string part in parts)
                    {
                        if (fresh.Count >= 256) break;
                        string pid = NormalizePid(part);
                        if (string.IsNullOrEmpty(pid)) continue;
                        if (fresh.ContainsKey(pid)) continue;
                        fresh[pid] = Build(obj, def, shared);
                    }
                }
                ApplySequentialOrder(fresh);
                ApplyWritePolicy(root, container, fresh);
            }
            catch { }
        }

        private static readonly HashSet<string> _lightingBlocked =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static bool CanWrite(string pid)
        {
            try
            {
                string key = NormalizePid(pid);
                if (string.IsNullOrEmpty(key)) return false;
                DeviceSpec spec;
                return _map.TryGetValue(key, out spec) && spec != null;
            }
            catch { return false; }
        }

        public static bool CanWriteLighting(string pid)
        {
            try
            {
                if (!CanWrite(pid)) return false;
                string key = NormalizePid(pid);
                lock (_lightingBlocked) return !_lightingBlocked.Contains(key);
            }
            catch { return false; }
        }

        private static void ApplyWritePolicy(Dictionary<string, object> root,
            Dictionary<string, object> container, Dictionary<string, DeviceSpec> map)
        {
            try
            {
                object raw = null;
                if (!root.TryGetValue("tested", out raw))
                {
                    if (container == null || container == root
                        || !container.TryGetValue("tested", out raw)) raw = null;
                }
                var tested = raw as object[];
                if (tested != null)
                {
                    foreach (object item in tested)
                    {
                        string pid = NormalizePid(item as string);
                        if (string.IsNullOrEmpty(pid)) continue;
                        DeviceSpec spec;
                        if (map.TryGetValue(pid, out spec) && spec != null) spec.Verified = true;
                    }
                }

                lock (_lightingBlocked)
                {
                    _lightingBlocked.Clear();
                    object blocked = null;
                    if (!root.TryGetValue("lightingUntested", out blocked))
                    {
                        if (container == null || container == root
                            || !container.TryGetValue("lightingUntested", out blocked)) blocked = null;
                    }
                    var list = blocked as object[];
                    if (list == null) return;
                    foreach (object item in list)
                    {
                        string pid = NormalizePid(item as string);
                        if (!string.IsNullOrEmpty(pid)) _lightingBlocked.Add(pid);
                    }
                }
            }
            catch { }
        }


        private static void ApplySequentialOrder(Dictionary<string, DeviceSpec> map)
        {
            try
            {
                if (map == null || map.Count == 0) return;
                int rank = 1;
                foreach (var kv in map)
                {
                    if (kv.Value == null || kv.Value.Order == int.MaxValue) continue;
                    if (kv.Value.Order >= rank) rank = kv.Value.Order + 1;
                }
                var rest = new List<KeyValuePair<string, DeviceSpec>>();
                foreach (var kv in map)
                {
                    if (kv.Value != null && kv.Value.Order == int.MaxValue) rest.Add(kv);
                }
                rest.Sort((a, b) =>
                {
                    int c = PidOrder(a.Key).CompareTo(PidOrder(b.Key));
                    if (c != 0) return c;
                    return string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase);
                });
                foreach (var kv in rest)
                {
                    if (rank == int.MaxValue) break;
                    kv.Value.Order = rank++;
                }
            }
            catch { }
        }


        private static int PidOrder(string pid)
        {
            try
            {
                int n;
                if (!string.IsNullOrEmpty(pid)
                    && int.TryParse(pid, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n))
                    return n;
            }
            catch { }
            return int.MaxValue;
        }

        public static bool Has(string pid)
        {
            try
            {
                string key = NormalizePid(pid);
                return !string.IsNullOrEmpty(key) && _map.ContainsKey(key);
            }
            catch { return false; }
        }

        public static int Count
        {
            get { try { return _map.Count; } catch { return 0; } }
        }

        internal static void RegisterDesignSample(string pid, DeviceSpec spec)
        {
            try
            {
                string key = NormalizePid(pid);
                if (string.IsNullOrEmpty(key) || spec == null) return;
                _map[key] = spec;
            }
            catch { }
        }

        public static DeviceSpec Get(string pid)
        {
            try
            {
                string key = NormalizePid(pid);
                if (!string.IsNullOrEmpty(key))
                {
                    if (_map.TryGetValue(key, out DeviceSpec s) && s != null)
                    {

                        if (string.IsNullOrEmpty(s.Model)) s.Model = "USB Mouse " + key;
                        return s;
                    }
                    return Neutral(key);
                }
            }
            catch { }
            return new DeviceSpec();
        }

        private static DeviceSpec Neutral(string key)
        {
            try { return new DeviceSpec { Model = "USB Mouse " + key }; }
            catch { return new DeviceSpec(); }
        }

        private static string NormalizePid(string pid)
        {
            if (string.IsNullOrEmpty(pid)) return string.Empty;
            pid = pid.Trim().ToUpperInvariant();
            if (pid.Length != 4) return string.Empty;
            foreach (char c in pid)
            {
                bool ok = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F');
                if (!ok) return string.Empty;
            }
            return pid;
        }

        private sealed class FileDefaults
        {
            public int MaxDpi = MouseSettingsService.MaxDpi;
            public int[] Hz = new int[] { 125, 500, 1000 };
        }

        private static int ClampMaxDpi(long value)
        {
            long bounded = Math.Max(0, Math.Min(1000000, value));
            return (int)Math.Max(100, Math.Min(MouseSettingsService.MaxDpi, bounded));
        }

        private static int[] NormalizeHz(IEnumerable<long> values)
        {
            var hz = new List<int>();
            if (values != null)
            {
                foreach (long h in values)
                {
                    int v = (int)h;
                    if (v < 1 || v > 8000 || hz.Contains(v)) continue;
                    hz.Add(v);
                }
            }
            if (hz.Count == 0) return null;
            hz.Sort();
            return hz.ToArray();
        }

        private static FileDefaults ReadDefaults(Dictionary<string, object> root)
        {
            var def = new FileDefaults();
            try
            {
                if (root != null)
                {
                    object v;
                    Dictionary<string, object> obj = root.TryGetValue("defaults", out v)
                        ? v as Dictionary<string, object>
                        : null;
                    if (obj != null)
                    {
                        def.MaxDpi = ClampMaxDpi(GetNum(obj, "maxDpi", MouseSettingsService.MaxDpi));
                        int[] hz = NormalizeHz(GetNumListAny(obj, "pollingHz", "hz", 16));
                        if (hz != null) def.Hz = hz;
                    }
                }
            }
            catch { }
            return def;
        }

        private static Dictionary<string, object> ToObject(object node, Dictionary<string, object> shared)
        {
            try
            {
                Dictionary<string, object> direct = node as Dictionary<string, object>;
                if (direct != null) return direct;
                object[] arr = node as object[];
                if (arr == null) return null;
                var map = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (object e in arr)
                {
                    object item = e;
                    string s = e as string;
                    if (s != null)
                    {
                        object rv = ResolveShared(shared, s);
                        if (rv == null) continue;
                        item = rv;
                    }
                    long num;
                    if (TryToLong(item, out num) && !map.ContainsKey("maxDpi")) map["maxDpi"] = num;
                    else if (item is object[] && !map.ContainsKey("hz")) map["hz"] = item;
                    else
                    {
                        Dictionary<string, object> d = item as Dictionary<string, object>;
                        if (d != null)
                        {
                            foreach (var kv in d)
                                if (!map.ContainsKey(kv.Key)) map[kv.Key] = kv.Value;
                        }
                    }
                    if (map.Count >= 8) break;
                }
                return map;
            }
            catch { return null; }
        }

        private static readonly string[] SharedKeys = { "definitions", "presets", "defs" };

        private static Dictionary<string, object> ReadShared(Dictionary<string, object> root)
        {
            var shared = new Dictionary<string, object>(StringComparer.Ordinal);
            try
            {
                if (root == null) return shared;
                Dictionary<string, object> d = null;
                foreach (string key in SharedKeys)
                {
                    object v;
                    if (!root.TryGetValue(key, out v)) continue;
                    d = v as Dictionary<string, object>;
                    if (d != null) break;
                }
                if (d == null) return shared;
                foreach (var kv in d)
                {
                    if (shared.Count >= 128) break;
                    if (string.IsNullOrEmpty(kv.Key) || kv.Key.Length > 32) continue;
                    if (kv.Key.StartsWith("_")) continue;

                    Dictionary<string, object> group = kv.Value as Dictionary<string, object>;
                    if (group != null && IsPresetGroup(kv.Key))
                    {
                        foreach (var inner in group)
                        {
                            if (shared.Count >= 128) break;
                            if (string.IsNullOrEmpty(inner.Key) || inner.Key.Length > 32) continue;
                            if (inner.Key.StartsWith("_")) continue;
                            if (!shared.ContainsKey(inner.Key)) shared[inner.Key] = inner.Value;
                        }
                    }
                    else if (!shared.ContainsKey(kv.Key))
                    {
                        shared[kv.Key] = kv.Value;
                    }
                }
            }
            catch { }
            return shared;
        }

        private static Dictionary<string, Dictionary<string, object>> ReadProfiles(Dictionary<string, object> root)
        {
            var profiles = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
            try
            {
                if (root == null) return profiles;
                object v;
                if (!root.TryGetValue("profiles", out v)) return profiles;
                Dictionary<string, object> d = v as Dictionary<string, object>;
                if (d == null) return profiles;
                foreach (var kv in d)
                {
                    if (profiles.Count >= 64) break;
                    string name = (kv.Key ?? string.Empty).Trim();
                    if (name.Length == 0 || name.Length > 64) continue;
                    if (name.StartsWith("_")) continue;
                    Dictionary<string, object> fields = kv.Value as Dictionary<string, object>;
                    if (fields == null) continue;
                    if (!profiles.ContainsKey(name)) profiles[name] = fields;
                }
            }
            catch { }
            return profiles;
        }

        private static Dictionary<string, object> MergeProfile(Dictionary<string, object> raw, Dictionary<string, Dictionary<string, object>> profiles)
        {
            try
            {
                if (raw == null) return null;
                string pname = null;
                try
                {
                    object pv;
                    if (raw.TryGetValue("profile", out pv)) pname = (pv as string ?? string.Empty).Trim();
                }
                catch { pname = null; }
                if (string.IsNullOrEmpty(pname)) return raw;
                Dictionary<string, object> baseFields = null;
                if (profiles != null) profiles.TryGetValue(pname, out baseFields);
                var merged = new Dictionary<string, object>(StringComparer.Ordinal);
                if (baseFields != null)
                {
                    foreach (var f in baseFields)
                    {
                        if (merged.Count >= 32) break;
                        if (string.IsNullOrEmpty(f.Key)) continue;
                        if (f.Key == "profile") continue;
                        if (!merged.ContainsKey(f.Key)) merged[f.Key] = f.Value;
                    }
                }
                foreach (var kv in raw)
                {
                    if (merged.Count >= 32) break;
                    if (string.IsNullOrEmpty(kv.Key)) continue;
                    if (kv.Key == "profile") continue;
                    merged[kv.Key] = kv.Value;
                }
                return merged;
            }
            catch { return raw; }
        }

        private static bool IsPresetGroup(string key)
        {
            try
            {
                if (string.IsNullOrEmpty(key)) return false;
                string k = key.Trim().ToLowerInvariant();
                return k == "hz" || k == "polling"
                    || k == "buttons" || k == "button"
                    || k == "zones" || k == "zone"
                    || k == "lighting" || k == "lights" || k == "light";
            }
            catch { return false; }
        }

        private static object ResolveShared(Dictionary<string, object> shared, string name)
        {
            try
            {
                if (string.IsNullOrEmpty(name) || shared == null) return null;
                object v;
                if (shared.TryGetValue(name, out v)) return v;
            }
            catch { }
            return null;
        }

        private static bool TryToLong(object v, out long n)
        {
            n = 0;
            try
            {
                if (v is int) { n = (int)v; return true; }
                if (v is long) { n = (long)v; return true; }
            }
            catch { }
            return false;
        }

        private static bool TryParsePhysicalIndex(string raw, out byte index)
        {
            index = 0;
            try
            {
                if (string.IsNullOrEmpty(raw)) return false;
                string s = raw.Trim();
                bool hex = false;
                if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    hex = true;
                    s = s.Substring(2);
                }
                else
                {
                    foreach (char c in s)
                    {
                        if ((c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f')) { hex = true; break; }
                    }
                }
                int v;
                if (!int.TryParse(s,
                    hex ? NumberStyles.HexNumber : NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out v)) return false;
                if (v < 1 || v > 0x6F) return false;
                index = (byte)v;
                return true;
            }
            catch { return false; }
        }

        private static string GetStr(Dictionary<string, object> obj, string key, int maxLen)
        {
            try
            {
                if (obj == null || key == null) return string.Empty;
                object v;
                if (!obj.TryGetValue(key, out v)) return string.Empty;
                string s = v as string;
                if (s == null) return string.Empty;
                s = s.Trim();
                return s.Length > maxLen ? s.Substring(0, maxLen) : s;
            }
            catch { return string.Empty; }
        }

        private static long GetNum(Dictionary<string, object> obj, string key, long fallback)
        {
            try
            {
                if (obj == null || key == null) return fallback;
                object v;
                if (!obj.TryGetValue(key, out v)) return fallback;
                long n;
                if (TryToLong(v, out n)) return n;
            }
            catch { }
            return fallback;
        }

        private static List<long> GetNumList(Dictionary<string, object> obj, string key, int maxItems)
        {
            var result = new List<long>();
            try
            {
                if (obj == null || key == null) return result;
                object v;
                if (!obj.TryGetValue(key, out v)) return result;
                object[] arr = v as object[];
                if (arr == null) return result;
                return GetNumListFromArray(arr, maxItems);
            }
            catch { }
            return result;
        }

        private static long GetNumAny(Dictionary<string, object> obj, string primary, string alias, long fallback)
        {
            try
            {
                if (obj == null) return fallback;
                if (!string.IsNullOrEmpty(primary) && obj.ContainsKey(primary))
                    return GetNum(obj, primary, fallback);
                if (!string.IsNullOrEmpty(alias) && obj.ContainsKey(alias))
                    return GetNum(obj, alias, fallback);
            }
            catch { }
            return fallback;
        }

        private static List<long> GetNumListAny(Dictionary<string, object> obj, string primary, string alias, int maxItems)
        {
            try
            {
                if (obj == null) return new List<long>();
                if (!string.IsNullOrEmpty(primary) && obj.ContainsKey(primary))
                {
                    var r = GetNumList(obj, primary, maxItems);
                    if (r.Count > 0) return r;
                }
                if (!string.IsNullOrEmpty(alias) && obj.ContainsKey(alias))
                    return GetNumList(obj, alias, maxItems);
            }
            catch { }
            return new List<long>();
        }

        private static bool TryGetValueAny(Dictionary<string, object> obj, string primary, string alias, out object value)
        {
            value = null;
            try
            {
                if (obj == null) return false;
                if (!string.IsNullOrEmpty(primary) && obj.TryGetValue(primary, out value)) return true;
                if (!string.IsNullOrEmpty(alias) && obj.TryGetValue(alias, out value)) return true;
            }
            catch { value = null; }
            return false;
        }

        private static List<long> GetNumListFromArray(object[] arr, int maxItems)
        {
            var result = new List<long>();
            try
            {
                if (arr == null) return result;
                foreach (object e in arr)
                {
                    if (result.Count >= maxItems) break;
                    long n;
                    if (TryToLong(e, out n) && n > 0 && n <= 100000)
                        result.Add(n);
                }
            }
            catch { }
            return result;
        }

        private static List<string> GetStrList(Dictionary<string, object> obj, Dictionary<string, object> shared, string key, int maxItems)
        {
            try
            {
                if (obj == null || key == null) return new List<string>();
                object v;
                if (!obj.TryGetValue(key, out v)) return new List<string>();
                object[] arr = v as object[];
                if (arr == null)
                {
                    string reference = v as string;
                    if (reference != null) arr = ResolveShared(shared, reference) as object[];
                }
                return arr == null ? new List<string>() : StrListOf(arr, maxItems);
            }
            catch { return new List<string>(); }
        }

        private static List<string> StrListOf(object[] arr, int maxItems)
        {
            var result = new List<string>();
            try
            {
                if (arr == null) return result;
                foreach (object e in arr)
                {
                    if (result.Count >= maxItems) break;
                    string s = e as string;
                    if (s == null) continue;
                    s = s.Trim();
                    if (s.Length == 0 || s.Length > 32) continue;
                    result.Add(s);
                }
            }
            catch { }
            return result;
        }

        private static List<long> GetNumListShared(Dictionary<string, object> obj, Dictionary<string, object> shared,
            string primary, string alias, int maxItems)
        {
            try
            {
                object raw;
                if (!TryGetValueAny(obj, primary, alias, out raw)) return null;
                object[] arr = raw as object[];
                if (arr == null)
                {
                    string reference = raw as string;
                    if (reference != null) arr = ResolveShared(shared, reference) as object[];
                }
                return arr == null ? null : GetNumListFromArray(arr, maxItems);
            }
            catch { return null; }
        }

        private static bool ToBool(object value, bool allowText)
        {
            try
            {
                if (value is bool) return (bool)value;
                long n;
                if (TryToLong(value, out n)) return n != 0;
                if (!allowText) return false;
                string s = value as string;
                if (s == null) return false;
                s = s.Trim();
                return string.Equals(s, "true", StringComparison.OrdinalIgnoreCase) || s == "1";
            }
            catch { return false; }
        }

        private static string DefaultSignal(string id)
        {
            try
            {
                if (string.Equals(id, MouseButtons.Wheel, StringComparison.OrdinalIgnoreCase))
                    return MouseButtons.SignalMiddle;
                if (string.Equals(id, MouseButtons.X1, StringComparison.OrdinalIgnoreCase))
                    return MouseButtons.SignalXButton1;
                if (string.Equals(id, MouseButtons.X2, StringComparison.OrdinalIgnoreCase))
                    return MouseButtons.SignalXButton2;
                if (string.Equals(id, MouseButtons.DpiPlus, StringComparison.OrdinalIgnoreCase))
                    return MouseButtons.SignalDpiUp;
                if (string.Equals(id, MouseButtons.DpiMinus, StringComparison.OrdinalIgnoreCase))
                    return MouseButtons.SignalDpiDown;
                if (string.Equals(id, MouseButtons.DpiTop, StringComparison.OrdinalIgnoreCase))
                    return MouseButtons.SignalDpiCycle;
                if (string.Equals(id, MouseButtons.ProfileBottom, StringComparison.OrdinalIgnoreCase))
                    return MouseButtons.SignalProfileSwitch;
            }
            catch { }
            return null;
        }

        private static DeviceSpec Build(Dictionary<string, object> obj, FileDefaults def, Dictionary<string, object> shared)
        {
            var spec = new DeviceSpec();
            spec.Model = GetStr(obj, "model", 64);
            int fallDpi = def != null ? def.MaxDpi : MouseSettingsService.MaxDpi;
            spec.MaxDpi = ClampMaxDpi(GetNum(obj, "maxDpi", fallDpi));
            long tid = GetNumAny(obj, "transactionId", "tid", 0xFF);
            spec.Tid = (int)Math.Max(1, Math.Min(255, tid));
            spec.PollV2 = GetNumAny(obj, "pollingV2", "pollV2", 0) != 0;
            object battery;
            if (obj.TryGetValue("battery", out battery)) spec.Battery = ToBool(battery, false);
            long order = GetNumAny(obj, "order", "priority", int.MaxValue);
            spec.Order = (int)Math.Max(0, Math.Min((long)int.MaxValue, order));

            int[] hz = NormalizeHz(GetNumListShared(obj, shared, "pollingHz", "hz", 16));
            if (hz != null)
            {
                spec.Hz = hz;
                spec.HasPolling = true;
            }
            else if (def != null && def.Hz != null && def.Hz.Length > 0)
            {
                spec.Hz = (int[])def.Hz.Clone();
            }

            var btns = MouseButtons.SanitizeList(GetStrList(obj, shared, "buttons", 8));
            spec.ButtonIds = btns.Count > 0 ? btns : null;

            spec.SlotMap = null;
            spec.ButtonSignals = null;
            try
            {
                object raw;
                if (obj.TryGetValue("buttonMap", out raw) || obj.TryGetValue("slotMap", out raw))
                {
                    string reference = raw as string;
                    object value = reference != null ? ResolveShared(shared, reference) : raw;
                    var map = value as Dictionary<string, object>;
                    if (map != null)
                    {
                        var slots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        var signals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var kv in map)
                        {
                            string id = MouseButtons.NormalizeButton(kv.Key);
                            string slot;
                            if (string.IsNullOrEmpty(id)) continue;

                            string slotName = kv.Value as string;
                            var detail = kv.Value as Dictionary<string, object>;
                            if (detail != null)
                            {
                                slotName = GetStr(detail, "slot", 32);
                                if (slotName.Length == 0) slotName = GetStr(detail, "map", 32);
                            }
                            if (!MouseSlots.TryNormalize(slotName, out slot)) continue;
                            if (MouseSlots.IsPointerSlot(slot) || used.Contains(slot)) continue;
                            slots[id] = slot;
                            used.Add(slot);
                            if (detail == null) continue;
                            string signal = MouseButtons.NormalizeSignal(GetStr(detail, "signal", 32));
                            if (signal == null) signal = MouseButtons.NormalizeSignal(GetStr(detail, "input", 32));
                            if (signal != null) signals[id] = signal;
                        }
                        if (slots.Count > 0) spec.SlotMap = slots;
                        foreach (var kv in slots)
                        {
                            if (signals.ContainsKey(kv.Key)) continue;
                            string signal = DefaultSignal(kv.Key);
                            if (signal != null) signals[kv.Key] = signal;
                        }
                        if (signals.Count > 0) spec.ButtonSignals = signals;
                    }
                }
            }
            catch { spec.SlotMap = null; spec.ButtonSignals = null; }

            spec.Physical = null;
            try
            {
                object physRaw;
                if (obj.TryGetValue("physical", out physRaw))
                {
                    string reference = physRaw as string;
                    object physValue = reference != null ? ResolveShared(shared, reference) : physRaw;
                    var physMap = physValue as Dictionary<string, object>;
                    if (physMap != null)
                    {
                        var phys = new Dictionary<byte, string>();
                        foreach (var kv in physMap)
                        {
                            byte index;
                            if (!TryParsePhysicalIndex(kv.Key, out index)) continue;
                            string id = MouseButtons.NormalizeButton(kv.Value as string);
                            if (string.IsNullOrEmpty(id)) continue;
                            if (phys.ContainsKey(index)) continue;
                            phys[index] = id;
                        }
                        var seenId = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        if (spec.ButtonIds != null)
                            foreach (string id in spec.ButtonIds) declared.Add(id);
                        if (spec.SlotMap != null)
                            foreach (var kv in spec.SlotMap) declared.Add(kv.Key);
                        var clean = new Dictionary<byte, string>();
                        foreach (var kv in phys.OrderBy(x => x.Key))
                        {
                            if (declared.Count > 0 && !declared.Contains(kv.Value))
                            {
                                try
                                {
                                    DiagnosticLog.Info("physical.undeclared " + (spec.Model ?? "device")
                                        + " 0x" + kv.Key.ToString("X2") + " " + kv.Value);
                                }
                                catch { }
                                continue;
                            }
                            if (seenId.Contains(kv.Value))
                            {
                                try
                                {
                                    DiagnosticLog.Info("physical.duplicate " + (spec.Model ?? "device")
                                        + " 0x" + kv.Key.ToString("X2") + " " + kv.Value);
                                }
                                catch { }
                                continue;
                            }
                            seenId.Add(kv.Value);
                            clean[kv.Key] = kv.Value;
                        }
                        if (clean.Count > 0) spec.Physical = clean;
                    }
                }
            }
            catch { spec.Physical = null; }

            spec.Calibration = null;
            try
            {
                object calRaw;
                if (obj.TryGetValue("calibration", out calRaw))
                {
                    string calName = calRaw as string;
                    object calValue = calName != null ? ResolveShared(shared, calName) : calRaw;
                    Dictionary<string, object> co = calValue as Dictionary<string, object>;
                    if (co != null)
                    {
                        var info = new CalibrationSpec();
                        info.Smart = GetNumAny(co, "smart", "smartTracking", 0) != 0;
                        info.Asymmetric = GetNumAny(co, "asymmetric", "asym", 0) != 0;
                        if (!info.Smart) info.Asymmetric = false;
                        if (info.Smart) spec.Calibration = info;
                    }
                }
            }
            catch { spec.Calibration = null; }

            spec.Lighting = null;
            try
            {
                object raw;
                if (!obj.TryGetValue("lighting", out raw)) return spec;
                string ls = raw as string;
                object lv = ls != null ? ResolveShared(shared, ls) : raw;
                Dictionary<string, object> lo = lv as Dictionary<string, object>;
                if (lo == null) return spec;

                var info = new LightingInfo();
                info.Zones = LightZones.Sanitize(GetStrList(lo, shared, "zones", LightZones.MaxZones));
                var ef = LightingFx.SanitizeEffects(GetStrList(lo, shared, "effects", 8));
                info.Effects = ef.Count > 0 ? ef : null;
                string cm = GetStr(lo, "colors", 64).ToLowerInvariant();
                info.ColorsMode = cm == "single" ? "single" : "rgb";
                info.Fixed = info.ColorsMode == "single" ? LightZones.NormHex(GetStr(lo, "fixed", 64)) : string.Empty;

                object ov;
                if (lo.TryGetValue("onboardLighting", out ov)) info.OnboardLighting = ToBool(ov, true);
                else if (lo.TryGetValue("onboard", out ov)) info.OnboardLighting = ToBool(ov, false);

                object iv;
                if (lo.TryGetValue("indicator", out iv)) info.Indicator = ToBool(iv, false);

                spec.Lighting = info;
            }
            catch { spec.Lighting = null; }
            return spec;
        }
    }
}



