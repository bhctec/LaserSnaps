using System;
using System.Collections.Generic;
using System.Windows.Media;
using LaserSnaps.Services.Device;

namespace LaserSnaps.Services.Lighting
{
    public sealed class LightingInfo
    {

        public List<string> Zones;

        public List<string> Effects;

        public string ColorsMode = "rgb";

        public string Fixed = string.Empty;

        public bool OnboardLighting;

        public bool Indicator;
    }

    public static class LightingPersistence
    {
        public static bool NeedsSoftwareRestore(LightingInfo info)
        {
            try
            {
                if (info != null && info.OnboardLighting) return false;
            }
            catch { }
            return true;
        }
    }

    public static class LightZones
    {
        public const string Logo = "logo";
        public const string Wheel = "wheel";
        public const string Left = "left";
        public const string Right = "right";
        public const string Strip = "strip";
        public const string Underglow = "underglow";
        public const string All = "all";

        public static readonly string[] Order = { Logo, Wheel, Left, Right, Strip, Underglow };
        public static readonly string[] Generic = { Logo, Wheel };
        public const int MaxZones = 6;

        public static string Normalize(string zone)
        {
            if (string.IsNullOrEmpty(zone)) return string.Empty;
            zone = zone.Trim().ToLowerInvariant();
            foreach (string z in Order)
                if (z == zone) return z;
            return string.Empty;
        }

        public static string LabelKey(string zone)
        {
            switch (Normalize(zone))
            {
                case Wheel: return "zone.wheel";
                case Left: return "zone.left";
                case Right: return "zone.right";
                case Strip: return "zone.strip";
                case Underglow: return "zone.underglow";
                default: return "zone.logo";
            }
        }

        public static List<string> Sanitize(List<string> src)
        {
            var list = new List<string>();
            if (src == null) return list;
            foreach (string z in Order)
            {
                if (list.Count >= MaxZones) break;
                foreach (string x in src)
                {
                    if (Normalize(x) == z && !list.Contains(z)) { list.Add(z); break; }
                }
            }
            return list;
        }

        public static bool IsHexColor(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length != 6) return false;
            foreach (char c in s)
            {
                bool ok = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f');
                if (!ok) return false;
            }
            return true;
        }

        public static string NormHex(string s)
        {
            try
            {
                if (string.IsNullOrEmpty(s)) return string.Empty;
                s = s.Trim();
                if (s.StartsWith("#")) s = s.Substring(1);
                if (!IsHexColor(s)) return string.Empty;
                return s.ToUpperInvariant();
            }
            catch { return string.Empty; }
        }
    }

    public static class LightingSupport
    {
        public static List<string> Zones(DeviceSpec spec, string pid, bool isMouse)
        {
            try
            {
                if (spec != null && spec.Lighting != null)
                {
                    return spec.Lighting.Zones != null
                        ? new List<string>(spec.Lighting.Zones)
                        : new List<string>();
                }

                if (isMouse && !string.IsNullOrEmpty(pid) && DeviceSpecs.Has(pid))
                    return new List<string>(LightZones.Generic);
            }
            catch { }
            return new List<string>();
        }

        public static bool Supports(DeviceSpec spec, string pid, bool isMouse)
        {
            return DeviceSpecs.CanWriteLighting(pid) && Zones(spec, pid, isMouse).Count > 0;
        }
    }

    public static class LightingFx
    {

        public const string Off = "off";
        public const string Static = "static";
        public const string Breath = "breath";
        public const string Spectrum = "spectrum";
        public const string Reactive = "reactive";
        public const string Wave = "wave";

        public static readonly string[] Core = { Static, Breath, Spectrum, Reactive };
        public static readonly string[] All = { Static, Breath, Spectrum, Reactive, Wave };

        public static string NormalizeEffect(string v)
        {
            if (string.IsNullOrEmpty(v)) return Static;
            v = v.Trim().ToLowerInvariant();
            foreach (string e in All)
                if (e == v) return e;
            return Static;
        }

        public static string EffectLabelKey(string v)
        {
            switch (NormalizeEffect(v))
            {
                case Off: return "fx.off";
                case Breath: return "fx.breath";
                case Spectrum: return "fx.spectrum";
                case Reactive: return "fx.reactive";
                case Wave: return "fx.wave";
                default: return "fx.static";
            }
        }

        public const string Slow = "slow";
        public const string Normal = "normal";
        public const string Fast = "fast";


        public const int MinSpeed = 1;
        public const int MaxSpeed = 100;
        public const int DefaultSpeed = 50;

        public static int ClampSpeed(int v)
        {
            if (v < MinSpeed) return MinSpeed;
            if (v > MaxSpeed) return MaxSpeed;
            return v;
        }

        public static int SpeedValue(string v)
        {
            try
            {
                if (string.IsNullOrEmpty(v)) return DefaultSpeed;
                string t = v.Trim().ToLowerInvariant();
                if (t == Slow) return MaxSpeed;
                if (t == Fast) return MinSpeed;
                if (t == Normal) return DefaultSpeed;
                int n;
                if (int.TryParse(t, out n)) return ClampSpeed(n);
                return DefaultSpeed;
            }
            catch { return DefaultSpeed; }
        }

        public static string NormalizeSpeed(string v)
        {
            try { return SpeedValue(v).ToString(); }
            catch { return DefaultSpeed.ToString(); }
        }

        public static byte SpeedHardwareByte(int user)
        {
            try
            {
                int u = ClampSpeed(user);
                if (u <= 25) return 1;
                if (u <= 50) return 2;
                if (u <= 75) return 3;
                return 4;
            }
            catch { return 2; }
        }

        public static List<string> SanitizeEffects(List<string> src)
        {
            return CanonicalEffects(src);
        }

        private static List<string> CanonicalEffects(IEnumerable<string> ids)
        {
            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (ids != null)
            {
                foreach (string x in ids)
                {
                    if (x == null) continue;
                    try { wanted.Add(x.Trim()); } catch { }
                }
            }

            var list = new List<string>();
            foreach (string e in All)
                if (wanted.Contains(e)) list.Add(e);
            return list;
        }

        public static string FallbackEffect(System.Collections.Generic.IList<string> supported, string want)
        {
            try
            {
                string w = NormalizeEffect(want);
                if (supported != null)
                {
                    foreach (string x in supported)
                    {
                        if (string.Equals(w, x, StringComparison.OrdinalIgnoreCase)) return w;
                    }
                    if (supported.Contains(Static)) return Static;
                    if (supported.Count > 0) return supported[0];
                }
            }
            catch { }
            return Static;
        }

        public static List<string> EffectiveEffects(System.Collections.Generic.IList<string> ids)
        {
            var list = CanonicalEffects(ids);
            if (list.Count == 0) list.AddRange(Core);
            return list;
        }

        public static int ClampBright(int v)
        {
            if (v < 0) return 0;
            if (v > 100) return 100;
            return v;
        }

        public static string ResolveZoneHex(string fixedHex, string storedHex, string memoryHex)
        {
            try
            {
                string f = LightZones.NormHex(fixedHex);
                if (!string.IsNullOrEmpty(f)) return f;
                string s = LightZones.NormHex(storedHex);
                if (!string.IsNullOrEmpty(s)) return s;
                string m = LightZones.NormHex(memoryHex);
                if (!string.IsNullOrEmpty(m)) return m;
            }
            catch { }
            return "00FF00";
        }
    }

    public static class ColorSpaces
    {
        public static string ToHex(byte r, byte g, byte b)
        {
            try { return r.ToString("X2") + g.ToString("X2") + b.ToString("X2"); }
            catch { return "FFFFFF"; }
        }

        public static bool TryParseHex(string s, out byte r, out byte g, out byte b)
        {
            r = 255; g = 255; b = 255;
            try
            {
                string hex = LightZones.NormHex(s);
                if (hex.Length != 6) return false;
                r = Convert.ToByte(hex.Substring(0, 2), 16);
                g = Convert.ToByte(hex.Substring(2, 2), 16);
                b = Convert.ToByte(hex.Substring(4, 2), 16);
                return true;
            }
            catch { return false; }
        }

        public static void RgbToHsv(byte r, byte g, byte b, out double h, out double s, out double v)
        {
            h = 0; s = 0; v = 0;
            try
            {
                double rd = r / 255.0;
                double gd = g / 255.0;
                double bd = b / 255.0;
                double max = Math.Max(rd, Math.Max(gd, bd));
                double min = Math.Min(rd, Math.Min(gd, bd));
                double d = max - min;
                v = max;
                if (max <= 0) return;
                s = d / max;
                if (d <= 0) return;
                if (max == rd) h = 60.0 * (((gd - bd) / d) % 6.0);
                else if (max == gd) h = 60.0 * (((bd - rd) / d) + 2.0);
                else h = 60.0 * (((rd - gd) / d) + 4.0);
                if (h < 0) h += 360.0;
                if (h >= 360.0) h -= 360.0;
            }
            catch { h = 0; s = 0; v = 0; }
        }

        public static void HsvToRgb(double h, double s, double v, out byte r, out byte g, out byte b)
        {
            r = 0; g = 0; b = 0;
            try
            {
                h = h % 360.0;
                if (h < 0) h += 360.0;
                s = Math.Max(0.0, Math.Min(1.0, s));
                v = Math.Max(0.0, Math.Min(1.0, v));
                double c = v * s;
                double x = c * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0));
                double m = v - c;
                double rd = 0, gd = 0, bd = 0;
                if (h < 60.0) { rd = c; gd = x; }
                else if (h < 120.0) { rd = x; gd = c; }
                else if (h < 180.0) { gd = c; bd = x; }
                else if (h < 240.0) { gd = x; bd = c; }
                else if (h < 300.0) { rd = x; bd = c; }
                else { rd = c; bd = x; }
                r = (byte)Math.Round((rd + m) * 255.0);
                g = (byte)Math.Round((gd + m) * 255.0);
                b = (byte)Math.Round((bd + m) * 255.0);
            }
            catch { r = 0; g = 0; b = 0; }
        }
    }

    public static class LightingColors
    {
        public static bool TryParseHex(string value, out Color color)
        {
            color = Colors.White;
            try
            {
                byte r, g, b;
                if (!ColorSpaces.TryParseHex(value, out r, out g, out b)) return false;
                color = Color.FromRgb(r, g, b);
                return true;
            }
            catch { return false; }
        }

        public static string ToHex(Color color)
        {
            try { return ColorSpaces.ToHex(color.R, color.G, color.B); }
            catch { return "FFFFFF"; }
        }
    }

    public sealed class LedResult
    {
        public int OkZones;
        public int TotalZones;
        public bool BrightOk = true;

        public int SkippedZones;

        public bool Persisted;
    }

    public static class MouseLighting
    {

        private static readonly object _cacheGate = new object();
        private static readonly object ApplyGate = new object();
        private static readonly Dictionary<string, string> _lastSent =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static string CacheKey(string pid, byte led, string zone)
        {
            try
            {

                string z = LightZones.Normalize(zone);
                if (string.IsNullOrEmpty(z)) z = "all";
                return ((pid ?? string.Empty).Trim().ToUpperInvariant() + ":" + led.ToString("X2") + ":" + z);
            }
            catch { return led.ToString("X2"); }
        }

        private static bool Cached(string key, string kind, string sig)
        {
            try
            {
                lock (_cacheGate)
                {
                    string old;
                    return _lastSent.TryGetValue(key + "|" + kind, out old) && old == sig;
                }
            }
            catch { return false; }
        }

        private static void Record(string key, string kind, string sig)
        {
            try
            {
                lock (_cacheGate)
                {
                    if (_lastSent.Count >= 512) _lastSent.Clear();
                    _lastSent[key + "|" + kind] = sig;
                }
            }
            catch { }
        }

        public static void Invalidate(string pid)
        {
            try
            {
                string prefix = ((pid ?? string.Empty).Trim().ToUpperInvariant() + ":");
                lock (_cacheGate)
                {
                    var dead = new List<string>();
                    foreach (string k in _lastSent.Keys)
                    {
                        if (k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) dead.Add(k);
                    }
                    foreach (string k in dead) _lastSent.Remove(k);
                }
            }
            catch { }
        }

        public static void InvalidateAll()
        {
            try { lock (_cacheGate) { _lastSent.Clear(); } }
            catch { }
        }

        public static byte LedIdFor(string zone)
        {
            try
            {
                switch (LightZones.Normalize(zone))
                {
                    case LightZones.Wheel: return 0x01;
                    case LightZones.Logo: return 0x04;
                    case LightZones.Right: return 0x10;
                    case LightZones.Left: return 0x11;
                    case LightZones.Strip: return 0x05;
                    case LightZones.Underglow: return 0x05;
                    default: return 0x04;
                }
            }
            catch { return 0x04; }
        }

        public static byte SpeedByte(string speed)
        {
            try { return LightingFx.SpeedHardwareByte(LightingFx.SpeedValue(speed)); }
            catch { return 2; }
        }

        public static byte BrightByte(int pct)
        {
            try
            {
                pct = LightingFx.ClampBright(pct);
                return (byte)((pct * 255 + 50) / 100);
            }
            catch { return 255; }
        }

        public static LedResult ApplyProfile(string pid, int tid, List<string> zones, Dictionary<string, string> hexByZone, string effect, string speed, int brightPct)
        {
            return ApplyProfile(pid, tid, zones, hexByZone, effect, speed, brightPct, null, false);
        }

        public static bool ApplyZone(string pid, int tid, string zone, string effect, string hex, string speed, int brightPct)
        {
            try
            {
                lock (ApplyGate)
                {
                    byte led = LedIdFor(zone);
                    string fx = LightingFx.NormalizeEffect(effect);
                    int brightVal = LightingFx.ClampBright(brightPct);
                    if (brightVal <= 0) fx = LightingFx.Off;
                    byte r = 255, g = 255, b = 255;
                    ColorSpaces.TryParseHex(hex, out r, out g, out b);
                    bool ok = ApplyEffect(pid, tid, led, fx, SpeedByte(speed), r, g, b);
                    try { MouseProtocol.TryLedBrightness(pid, tid, led, BrightByte(brightVal)); } catch { }
                    return ok;
                }
            }
            catch { return false; }
        }

        public static bool NeedsSoftwareRestore(string pid)
        {
            try
            {
                var spec = DeviceSpecs.Get(pid);
                return LightingPersistence.NeedsSoftwareRestore(spec != null ? spec.Lighting : null);
            }
            catch { return true; }
        }

        public static LedResult ApplyProfile(string pid, int tid, List<string> zones, Dictionary<string, string> hexByZone, string effect, string speed, int brightPct, Action<int, int> progress)
        {
            return ApplyProfile(pid, tid, zones, hexByZone, effect, speed, brightPct, progress, false);
        }

        public static LedResult ApplyProfile(string pid, int tid, List<string> zones, Dictionary<string, string> hexByZone, string effect, string speed, int brightPct, Action<int, int> progress, bool force)
        {
            lock (ApplyGate)
            {
                return ApplyProfileCore(pid, tid, zones, hexByZone, effect, speed, brightPct, progress, force);
            }
        }

        private static LedResult ApplyProfileCore(string pid, int tid, List<string> zones, Dictionary<string, string> hexByZone, string effect, string speed, int brightPct, Action<int, int> progress, bool force)
        {
            var res = new LedResult();
            try
            {

                try { res.Persisted = !NeedsSoftwareRestore(pid); } catch { res.Persisted = false; }
                if (zones == null) return res;
                res.TotalZones = zones.Count;
                if (res.TotalZones == 0) return res;
                string fx = LightingFx.NormalizeEffect(effect);
                int brightVal = LightingFx.ClampBright(brightPct);

                if (brightVal <= 0) fx = LightingFx.Off;
                byte spd = SpeedByte(speed);
                byte level = BrightByte(brightVal);

                int n = zones.Count;
                var leds = new byte[n];
                var keys = new string[n];
                var fxOk = new bool[n];
                var fxSkipped = new bool[n];
                var brSkipped = new bool[n];
                bool allBright = true;
                int done = 0;
                for (int i = 0; i < n; i++)
                {
                    string zone = zones[i];
                    try
                    {
                        string hex = null;
                        if (hexByZone != null) hexByZone.TryGetValue(zone, out hex);
                        byte r = 255;
                        byte g = 255;
                        byte b = 255;
                        if (!string.IsNullOrEmpty(hex))
                            ColorSpaces.TryParseHex(hex, out r, out g, out b);
                        byte led = LedIdFor(zone);
                        leds[i] = led;
                        string key = CacheKey(pid, led, zone);
                        keys[i] = key;
                        string fxSig = fx + "|" + spd + "|" + r + "," + g + "," + b;
                        bool fxSame = !force && Cached(key, "FX", fxSig);
                        if (fxSame)
                        {
                            fxOk[i] = true;
                            fxSkipped[i] = true;
                        }
                        else
                        {
                            bool ok = ApplyEffect(pid, tid, led, fx, spd, r, g, b);
                            fxOk[i] = ok;
                            fxSkipped[i] = false;
                            if (ok)
                            {
                                Record(key, "FX", fxSig);
                                res.OkZones++;
                            }
                            else
                            {

                                try { Invalidate(pid); } catch { }
                            }
                        }
                    }
                    catch { fxOk[i] = false; fxSkipped[i] = false; }
                    done++;
                    try { if (progress != null) progress(done, res.TotalZones); } catch { }
                }

                if (fx != LightingFx.Off)
                {
                    for (int i = 0; i < n; i++)
                    {
                        try
                        {
                            string key = keys[i];
                            if (key == null) { allBright = false; continue; }
                            bool brSame = !force && Cached(key, "BR", level.ToString());
                            brSkipped[i] = brSame;
                            if (brSame && fxOk[i]) continue;
                            bool brightOk;
                            try { brightOk = MouseProtocol.TryLedBrightness(pid, tid, leds[i], level); }
                            catch { brightOk = false; }
                            if (brightOk) Record(key, "BR", level.ToString());
                            else
                            {
                                try { Invalidate(pid); } catch { }
                                allBright = false;
                            }
                        }
                        catch { allBright = false; }
                    }
                }

                try
                {
                    int skipped = 0;
                    for (int i = 0; i < n; i++)
                    {
                        if (!fxSkipped[i] || !fxOk[i]) continue;
                        if (fx == LightingFx.Off) { skipped++; continue; }
                        if (brSkipped[i]) skipped++;
                    }
                    res.SkippedZones = skipped;
                }
                catch { }
                res.BrightOk = allBright;
            }
            catch { }
            return res;
        }

        private static bool ApplyEffect(string pid, int tid, byte led, string fx, byte speed, byte r, byte g, byte b)
        {
            try
            {
                if (fx == LightingFx.Off) return MouseProtocol.TryLedOff(pid, tid, led);
                if (fx == LightingFx.Spectrum) return MouseProtocol.TryLedSpectrum(pid, tid, led);
                if (fx == LightingFx.Wave) return MouseProtocol.TryLedWave(pid, tid, led, 0x02);
                if (fx == LightingFx.Breath) return MouseProtocol.TryLedBreath(pid, tid, led, r, g, b);
                if (fx == LightingFx.Reactive) return MouseProtocol.TryLedReactive(pid, tid, led, speed, r, g, b);
                return MouseProtocol.TryLedStatic(pid, tid, led, r, g, b);
            }
            catch { return false; }
        }
    }
}


