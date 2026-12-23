using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using LaserSnaps.Services;
using LaserSnaps.Services.Storage;

namespace LaserSnaps.Services.Input
{
    public enum MacroStepKind
    {
        KeyDown,
        KeyUp,
        MouseDown,
        MouseUp,
        Wheel,
        Delay
    }

    public enum MacroMode
    {
        Once,
        Repeat,
        Toggle,
        Hold
    }

    public sealed class MacroStep
    {
        public MacroStepKind Kind;
        public byte ModBits;
        public byte Usage;
        public int VirtualKey;
        public int ScanCode;
        public bool Extended;
        public string MouseButton = string.Empty;
        public int WheelDelta;
        public int DelayMs;

        public string Describe()
        {
            string label;
            switch (Kind)
            {
                case MacroStepKind.KeyDown:
                case MacroStepKind.KeyUp:
                    label = KeyLabel();
                    label += Kind == MacroStepKind.KeyDown ? " \u2193" : " \u2191";
                    break;
                case MacroStepKind.MouseDown:
                case MacroStepKind.MouseUp:
                    label = LanguageService.Get(MouseButtons.ButtonLabelKey(MouseButton))
                        + (Kind == MacroStepKind.MouseDown ? " \u2193" : " \u2191");
                    break;
                case MacroStepKind.Wheel:
                    label = LanguageService.Get("macro.step_wheel") + " "
                        + (WheelDelta >= 0 ? "\u2191" : "\u2193") + " "
                        + Math.Abs(WheelDelta).ToString(CultureInfo.InvariantCulture);
                    break;
                default:
                    label = LanguageService.Get("macro.step_delay");
                    break;
            }
            return label;
        }

        public string KeyLabel()
        {
            if (Usage > 0)
                return KeyboardHid.Label(KeyboardHid.BuildAction(ModBits, Usage));
            switch (VirtualKey)
            {
                case 0x11: return "Ctrl";
                case 0x10: return "Shift";
                case 0x12: return "Alt";
                case 0x5B: return "Win";
                case 0xA2: return "Ctrl";
                case 0xA0: return "Shift";
                case 0xA4: return "Alt";
            }
            try { return KeyInterop.KeyFromVirtualKey(VirtualKey).ToString(); }
            catch { return "0x" + VirtualKey.ToString("X2"); }
        }
    }

    public sealed class MacroDefinition
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public MacroMode Mode = MacroMode.Once;
        public int Repeat = 1;
        public double Speed = 1.0;
        public List<MacroStep> Steps = new List<MacroStep>();

        public int DurationMs
        {
            get
            {
                int total = 0;
                for (int i = 0; i < Steps.Count; i++) total += Steps[i].DelayMs;
                return total;
            }
        }
    }

    public static class MacroStore
    {
        public const string Prefix = "macro:";
        public const int MaxMacros = 30;
        public const int MaxSteps = 200;
        public const int MaxName = 48;
        public const int MaxDelayMs = 60000;
        public const int MinStepDelayMs = 30;
        public const int MaxRepeat = 10;

        private const string VersionLine = "MACRO_VERSION=2";
        private const string DefaultNameFormat = "Macro {0}";
        private static readonly object Gate = new object();
        private static List<MacroDefinition> _cache;

        private static string FilePath()
        {
            try { return Path.Combine(AppPaths.SettingsDir, "macros.cfg"); }
            catch { return "macros.cfg"; }
        }

        public static List<MacroDefinition> All()
        {
            lock (Gate)
            {
                EnsureLocked();
                return new List<MacroDefinition>(_cache);
            }
        }

        public static MacroDefinition Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            lock (Gate)
            {
                EnsureLocked();
                foreach (var m in _cache)
                    if (string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)) return m;
            }
            return null;
        }

        public static MacroDefinition CreateDefault()
        {
            lock (Gate)
            {
                EnsureLocked();
                if (_cache.Count >= MaxMacros) return null;
                var m = new MacroDefinition
                {
                    Id = NewIdLocked(),
                    Name = NextNameLocked(),
                    Mode = MacroMode.Once
                };
                _cache.Add(m);
                return m;
            }
        }

        public static void Upsert(MacroDefinition macro)
        {
            if (macro == null) return;
            lock (Gate)
            {
                EnsureLocked();
                macro.Id = SanitizeId(macro.Id);
                if (macro.Id.Length == 0) macro.Id = NewIdLocked();
                macro.Name = SanitizeName(macro.Name);
                if (macro.Name.Length == 0) macro.Name = NextNameLocked();
                macro.Repeat = ClampRepeat(macro.Repeat);
                macro.Speed = ClampSpeed(macro.Speed);
                macro.Mode = ClampMode(macro.Mode);
                SanitizeSteps(macro);
                for (int i = 0; i < _cache.Count; i++)
                {
                    if (!string.Equals(_cache[i].Id, macro.Id, StringComparison.OrdinalIgnoreCase)) continue;
                    _cache[i] = macro;
                    return;
                }
                if (_cache.Count < MaxMacros) _cache.Add(macro);
            }
        }

        public static bool Delete(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            lock (Gate)
            {
                EnsureLocked();
                for (int i = 0; i < _cache.Count; i++)
                {
                    if (!string.Equals(_cache[i].Id, id, StringComparison.OrdinalIgnoreCase)) continue;
                    _cache.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        public static void ClearAll()
        {
            lock (Gate)
            {
                EnsureLocked();
                _cache.Clear();
                WriteSnapshot(_cache);
            }
        }

        public static void Save()
        {
            try
            {
                if (AppPaths.IsDesignTime) return;
                List<MacroDefinition> snapshot;
                lock (Gate)
                {
                    EnsureLocked();
                    snapshot = new List<MacroDefinition>(_cache);
                }
                WriteSnapshot(snapshot);
            }
            catch (Exception ex) { DiagnosticLog.Warn("macro.save", ex); }
        }

        private static void WriteSnapshot(List<MacroDefinition> snapshot)
        {
            try
            {
                if (AppPaths.IsDesignTime) return;
                var sb = new StringBuilder(512);
                sb.Append(VersionLine).Append(Environment.NewLine);
                foreach (var m in snapshot)
                {
                    sb.Append("M=").Append(m.Id).Append(';')
                      .Append(m.Name).Append(';')
                      .Append(m.Repeat.ToString(CultureInfo.InvariantCulture)).Append(';')
                      .Append(m.Speed.ToString("0.##", CultureInfo.InvariantCulture)).Append(';')
                      .Append(ModeToken(m.Mode))
                      .Append(Environment.NewLine);
                    for (int i = 0; i < m.Steps.Count; i++)
                    {
                        var s = m.Steps[i];
                        sb.Append("S=").Append(m.Id).Append(';')
                          .Append(KindToken(s.Kind)).Append(';')
                          .Append(s.ModBits.ToString(CultureInfo.InvariantCulture)).Append(';')
                          .Append(s.Usage.ToString(CultureInfo.InvariantCulture)).Append(';')
                          .Append(s.VirtualKey.ToString(CultureInfo.InvariantCulture)).Append(';')
                          .Append(s.ScanCode.ToString(CultureInfo.InvariantCulture)).Append(';')
                          .Append(s.Extended ? "1" : "0").Append(';')
                          .Append(s.MouseButton).Append(';')
                          .Append(s.WheelDelta.ToString(CultureInfo.InvariantCulture)).Append(';')
                          .Append(s.DelayMs.ToString(CultureInfo.InvariantCulture))
                          .Append(Environment.NewLine);
                    }
                }
                SafeFile.WriteTextAtomic(FilePath(), sb.ToString());
            }
            catch (Exception ex) { DiagnosticLog.Warn("macro.save", ex); }
        }

        public static bool TryParseAction(string action, out string id)
        {
            id = null;
            if (string.IsNullOrEmpty(action)) return false;
            string a = action.Trim().ToLowerInvariant();
            if (!a.StartsWith(Prefix, StringComparison.Ordinal)) return false;
            string value = a.Substring(Prefix.Length);
            if (value.Length != 8) return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            }
            id = value;
            return true;
        }

        public static bool IsMacroAction(string action)
        {
            string id;
            return TryParseAction(action, out id);
        }

        public static string MakeAction(string id)
        {
            return Prefix + (id ?? string.Empty);
        }

        public static string Label(string action)
        {
            string id;
            if (!TryParseAction(action, out id)) return null;
            var m = Find(id);
            return m != null ? m.Name : LanguageService.Get("macro.deleted_ref");
        }

        public static int ClampRepeat(int value)
        {
            if (value < 1) return 1;
            if (value > MaxRepeat) return MaxRepeat;
            return value;
        }

        public static double ClampSpeed(double value)
        {
            if (value < 0.5) return 0.5;
            if (value > 2.0) return 2.0;
            return value;
        }

        public static MacroMode ClampMode(MacroMode mode)
        {
            switch (mode)
            {
                case MacroMode.Repeat:
                case MacroMode.Toggle:
                case MacroMode.Hold:
                    return mode;
                default:
                    return MacroMode.Once;
            }
        }

        private static void SanitizeSteps(MacroDefinition macro)
        {
            var clean = new List<MacroStep>();
            foreach (var step in macro.Steps)
            {
                if (step == null) continue;
                if (clean.Count >= MaxSteps) break;
                step.DelayMs = Math.Max(MinStepDelayMs, Math.Min(MaxDelayMs, step.DelayMs));
                step.WheelDelta = Math.Max(-120, Math.Min(120, step.WheelDelta));
                if (step.Kind == MacroStepKind.MouseDown || step.Kind == MacroStepKind.MouseUp)
                {
                    string b = NormalizeMouseButton(step.MouseButton);
                    if (b.Length == 0) continue;
                    step.MouseButton = b;
                }
                clean.Add(step);
            }
            macro.Steps = clean;
        }

        private static string NormalizeMouseButton(string value)
        {
            string b = (value ?? string.Empty).Trim().ToLowerInvariant();
            if (b == "left" || b == "right" || b == "middle" || b == "x1" || b == "x2") return b;
            return string.Empty;
        }

        private static string SanitizeName(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var sb = new StringBuilder(value.Length);
            foreach (char c in value)
            {
                if (c == ';' || c == '\r' || c == '\n' || char.IsControl(c)) continue;
                sb.Append(c);
                if (sb.Length >= MaxName) break;
            }
            return sb.ToString().Trim();
        }

        private static string SanitizeId(string id)
        {
            if (string.IsNullOrEmpty(id)) return string.Empty;
            string value = id.Trim().ToLowerInvariant();
            if (value.Length != 8) return string.Empty;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return string.Empty;
            }
            return value;
        }

        private static string NewIdLocked()
        {
            while (true)
            {
                string id = Guid.NewGuid().ToString("N").Substring(0, 8);
                bool used = false;
                foreach (var m in _cache)
                {
                    if (!string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)) continue;
                    used = true;
                    break;
                }
                if (!used) return id;
            }
        }

        private static string DefaultMacroName(int index)
        {
            return string.Format(CultureInfo.InvariantCulture, DefaultNameFormat, index);
        }

        private static string NextNameLocked()
        {
            for (int n = 1; n < _cache.Count + MaxMacros + 2; n++)
            {
                string name = DefaultMacroName(n);
                bool used = false;
                foreach (var m in _cache)
                {
                    if (!string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                    used = true;
                    break;
                }
                if (!used) return name;
            }
            return DefaultMacroName(_cache.Count + 1);
        }

        private static void EnsureLocked()
        {
            if (_cache != null) return;
            _cache = Read();
        }

        private static List<MacroDefinition> Read()
        {
            var list = new List<MacroDefinition>();
            bool normalized = false;
            try
            {
                string text = SafeFile.ReadTextFile(FilePath(), 128 * 1024);
                if (string.IsNullOrEmpty(text)) return list;
                var byId = new Dictionary<string, MacroDefinition>(StringComparer.OrdinalIgnoreCase);
                foreach (string raw in text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = raw.Trim();
                    if (line.Length < 3) continue;
                    if (line.StartsWith("M=", StringComparison.Ordinal))
                    {
                        string[] p = line.Substring(2).Split(';');
                        if (p.Length < 4) continue;
                        var m = new MacroDefinition();
                        m.Id = SanitizeId(p[0]);
                        if (m.Id.Length == 0) continue;
                        m.Name = SanitizeName(p[1]);
                        int repeat;
                        if (int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out repeat))
                            m.Repeat = ClampRepeat(repeat);
                        double speed;
                        if (double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out speed))
                            m.Speed = ClampSpeed(speed);
                        if (p.Length >= 5) m.Mode = ParseMode(p[4]);
                        if (m.Name.Length == 0) m.Name = DefaultMacroName(list.Count + 1);
                        if (!string.Equals(m.Name, p[1], StringComparison.Ordinal)) normalized = true;
                        if (!byId.ContainsKey(m.Id))
                        {
                            byId[m.Id] = m;
                            list.Add(m);
                        }
                    }
                    else if (line.StartsWith("S=", StringComparison.Ordinal))
                    {
                        string[] p = line.Substring(2).Split(';');
                        if (p.Length < 10) continue;
                        MacroDefinition owner;
                        if (!byId.TryGetValue(SanitizeId(p[0]), out owner)) continue;
                        if (owner.Steps.Count >= MaxSteps) continue;
                        var s = new MacroStep();
                        s.Kind = ParseKind(p[1]);
                        s.ModBits = ParseByte(p[2]);
                        s.Usage = ParseByte(p[3]);
                        s.VirtualKey = ParseInt(p[4]);
                        s.ScanCode = ParseInt(p[5]);
                        s.Extended = p[6] == "1";
                        s.MouseButton = NormalizeMouseButton(p[7]);
                        s.WheelDelta = Math.Max(-120, Math.Min(120, ParseInt(p[8])));
                        s.DelayMs = Math.Max(MinStepDelayMs, Math.Min(MaxDelayMs, ParseInt(p[9])));
                        if ((s.Kind == MacroStepKind.MouseDown || s.Kind == MacroStepKind.MouseUp)
                            && s.MouseButton.Length == 0) continue;
                        owner.Steps.Add(s);
                    }
                }
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    if (list[i].Steps.Count == 0 && list[i].Name.Length == 0) list.RemoveAt(i);
                }
                if (list.Count > MaxMacros) list.RemoveRange(MaxMacros, list.Count - MaxMacros);
                if (normalized) WriteSnapshot(list);
            }
            catch (Exception ex) { DiagnosticLog.Warn("macro.read", ex); }
            return list;
        }

        private static string KindToken(MacroStepKind kind)
        {
            switch (kind)
            {
                case MacroStepKind.KeyDown: return "KD";
                case MacroStepKind.KeyUp: return "KU";
                case MacroStepKind.MouseDown: return "MD";
                case MacroStepKind.MouseUp: return "MU";
                case MacroStepKind.Wheel: return "WH";
                default: return "DL";
            }
        }

        private static MacroStepKind ParseKind(string token)
        {
            switch ((token ?? string.Empty).Trim().ToUpperInvariant())
            {
                case "KD": return MacroStepKind.KeyDown;
                case "KU": return MacroStepKind.KeyUp;
                case "MD": return MacroStepKind.MouseDown;
                case "MU": return MacroStepKind.MouseUp;
                case "WH": return MacroStepKind.Wheel;
                default: return MacroStepKind.Delay;
            }
        }

        private static string ModeToken(MacroMode mode)
        {
            switch (mode)
            {
                case MacroMode.Repeat: return "repeat";
                case MacroMode.Toggle: return "toggle";
                case MacroMode.Hold: return "hold";
                default: return "once";
            }
        }

        private static MacroMode ParseMode(string token)
        {
            switch ((token ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "repeat": return MacroMode.Repeat;
                case "toggle": return MacroMode.Toggle;
                case "hold": return MacroMode.Hold;
                default: return MacroMode.Once;
            }
        }

        private static byte ParseByte(string value)
        {
            int n = ParseInt(value);
            if (n < 0) return 0;
            if (n > 255) return 255;
            return (byte)n;
        }

        private static int ParseInt(string value)
        {
            int n;
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0;
        }
    }

    public static class MacroPlaybackService
    {
        private const int MaxTotalMs = 300000;
        private static readonly object Gate = new object();
        private static ManualResetEventSlim _cancel = new ManualResetEventSlim(false);
        private static volatile bool _playing;
        private static volatile string _currentId;
        private static int _generation;
        private static Thread _thread;
        private static Stopwatch _clock;

        internal static event Action<string, bool> StateChanged;

        public static bool IsPlaying
        {
            get { return _playing; }
        }

        public static string CurrentMacroId
        {
            get { return _currentId; }
        }

        public static int ElapsedMs
        {
            get
            {
                try
                {
                    var clock = _clock;
                    if (clock == null) return 0;
                    long ms = clock.ElapsedMilliseconds;
                    return ms > int.MaxValue ? int.MaxValue : (int)ms;
                }
                catch { return 0; }
            }
        }

        public static void Play(MacroDefinition macro)
        {
            Start(macro);
        }

        private static void Start(MacroDefinition macro)
        {
            if (macro == null || macro.Steps == null || macro.Steps.Count == 0) return;
            StopAndWait(500);
            ManualResetEventSlim cancel;
            int generation;
            Thread thread;
            lock (Gate)
            {
                _cancel = new ManualResetEventSlim(false);
                cancel = _cancel;
                _currentId = macro.Id;
                _playing = true;
                _clock = Stopwatch.StartNew();
                generation = ++_generation;
                thread = new Thread(delegate () { Run(macro, cancel, generation); });
                thread.IsBackground = true;
                thread.Name = "LaserSnaps.MacroPlayback";
                _thread = thread;
                thread.Start();
            }
            if (Notifies(macro.Mode)) RaiseState(macro.Name, true);
        }

        private static bool Notifies(MacroMode mode)
        {
            return mode == MacroMode.Toggle || mode == MacroMode.Hold;
        }

        private static void RaiseState(string name, bool running)
        {
            Action<string, bool> handler = StateChanged;
            if (handler == null) return;
            try { handler(name ?? string.Empty, running); } catch { }
        }

        public static void Stop()
        {
            try
            {
                ManualResetEventSlim cancel;
                lock (Gate)
                {
                    cancel = _cancel;
                    _playing = false;
                    _currentId = null;
                    _clock = null;
                }
                if (cancel != null) cancel.Set();
            }
            catch { }
        }

        public static bool StopAndWait(int timeoutMs)
        {
            try
            {
                Stop();
                Thread thread;
                lock (Gate) { thread = _thread; }
                if (thread == null) return true;
                return thread.Join(Math.Max(0, timeoutMs));
            }
            catch { return false; }
        }

        private static void Run(MacroDefinition macro, ManualResetEventSlim cancel, int generation)
        {
            var pressed = new List<MacroStep>();
            var clock = Stopwatch.StartNew();
            try
            {
                long maxMs = MaxTotalMs;
                int cycles = macro.Mode == MacroMode.Repeat
                    ? MacroStore.ClampRepeat(macro.Repeat)
                    : 1;
                bool continuous = macro.Mode == MacroMode.Toggle || macro.Mode == MacroMode.Hold;
                double speed = MacroStore.ClampSpeed(macro.Speed);
                for (long c = 0; continuous || c < cycles; c++)
                {
                    if (cancel.IsSet) break;
                    if (!continuous && clock.ElapsedMilliseconds > maxMs) break;
                    foreach (var step in macro.Steps)
                    {
                        if (cancel.IsSet) break;
                        if (!continuous && clock.ElapsedMilliseconds > maxMs) break;
                        Execute(step, pressed);
                        int delay = (int)Math.Round(step.DelayMs / speed);
                        if (delay < MacroStore.MinStepDelayMs) delay = MacroStore.MinStepDelayMs;
                        if (cancel.Wait(delay)) break;
                    }
                    if (cancel.IsSet) break;
                    if (macro.DurationMs <= 0 && cycles > 1) cancel.Wait(MacroStore.MinStepDelayMs);
                }
            }
            catch (Exception ex) { DiagnosticLog.Warn("macro.play", ex); }
            finally
            {
                ReleaseAll(pressed);
                bool notify = false;
                lock (Gate)
                {
                    if (_generation == generation)
                    {
                        _playing = false;
                        _currentId = null;
                        _thread = null;
                        _clock = null;
                        notify = true;
                    }
                }
                if (notify && Notifies(macro.Mode)) RaiseState(macro.Name, false);
            }
        }

        private static void Execute(MacroStep step, List<MacroStep> pressed)
        {
            switch (step.Kind)
            {
                case MacroStepKind.KeyDown:
                    SendModifiers(step.ModBits, false);
                    SendKey(step, false);
                    pressed.Add(step);
                    break;
                case MacroStepKind.KeyUp:
                    SendKey(step, true);
                    SendModifiers(step.ModBits, true);
                    RemoveKey(pressed, step);
                    break;
                case MacroStepKind.MouseDown:
                    SendMouse(step, false);
                    pressed.Add(step);
                    break;
                case MacroStepKind.MouseUp:
                    SendMouse(step, true);
                    RemoveMouse(pressed, step);
                    break;
                case MacroStepKind.Wheel:
                    SendWheel(step.WheelDelta);
                    break;
            }
        }

        private static void RemoveKey(List<MacroStep> pressed, MacroStep up)
        {
            for (int i = pressed.Count - 1; i >= 0; i--)
            {
                var s = pressed[i];
                if (s.Kind != MacroStepKind.KeyDown) continue;
                if (s.VirtualKey != up.VirtualKey || s.ScanCode != up.ScanCode) continue;
                pressed.RemoveAt(i);
                return;
            }
        }

        private static void RemoveMouse(List<MacroStep> pressed, MacroStep up)
        {
            for (int i = pressed.Count - 1; i >= 0; i--)
            {
                var s = pressed[i];
                if (s.Kind != MacroStepKind.MouseDown) continue;
                if (!string.Equals(s.MouseButton, up.MouseButton, StringComparison.OrdinalIgnoreCase)) continue;
                pressed.RemoveAt(i);
                return;
            }
        }

        private static void ReleaseAll(List<MacroStep> pressed)
        {
            for (int i = pressed.Count - 1; i >= 0; i--)
            {
                var s = pressed[i];
                try
                {
                    if (s.Kind == MacroStepKind.KeyDown)
                    {
                        SendKey(s, true);
                        SendModifiers(s.ModBits, true);
                    }
                    else if (s.Kind == MacroStepKind.MouseDown) SendMouse(s, true);
                }
                catch { }
            }
            pressed.Clear();
        }

        private static void SendModifiers(int modBits, bool up)
        {
            if ((modBits & 0x08) != 0) SendKeyRaw(0x5B, up);
            if ((modBits & 0x04) != 0) SendKeyRaw(0x12, up);
            if ((modBits & 0x02) != 0) SendKeyRaw(0x10, up);
            if ((modBits & 0x01) != 0) SendKeyRaw(0x11, up);
        }

        private static void SendKeyRaw(int vk, bool up)
        {
            var input = new INPUT();
            input.type = INPUT_KEYBOARD;
            input.U.ki.wVk = (ushort)vk;
            input.U.ki.dwFlags = up ? KEYEVENTF_KEYUP : 0;
            input.U.ki.dwExtraInfo = ExtraInfoSignature;
            SendInput(1, ref input, Marshal.SizeOf(typeof(INPUT)));
        }

        private static void SendKey(MacroStep step, bool up)
        {
            var input = new INPUT();
            input.type = INPUT_KEYBOARD;
            input.U.ki.wVk = (ushort)step.VirtualKey;
            input.U.ki.wScan = (ushort)step.ScanCode;
            uint flags = 0;
            if (step.ScanCode > 0)
            {
                flags |= KEYEVENTF_SCANCODE;
                input.U.ki.wVk = 0;
                if (step.Extended) flags |= KEYEVENTF_EXTENDEDKEY;
            }
            if (up) flags |= KEYEVENTF_KEYUP;
            input.U.ki.dwFlags = flags;
            input.U.ki.dwExtraInfo = ExtraInfoSignature;
            SendInput(1, ref input, Marshal.SizeOf(typeof(INPUT)));
        }

        private static void SendMouse(MacroStep step, bool up)
        {
            var input = new INPUT();
            input.type = INPUT_MOUSE;
            switch ((step.MouseButton ?? string.Empty).ToLowerInvariant())
            {
                case "right":
                    input.U.mi.dwFlags = up ? MOUSEEVENTF_RIGHTUP : MOUSEEVENTF_RIGHTDOWN;
                    break;
                case "middle":
                    input.U.mi.dwFlags = up ? MOUSEEVENTF_MIDDLEUP : MOUSEEVENTF_MIDDLEDOWN;
                    break;
                case "x1":
                    input.U.mi.dwFlags = up ? MOUSEEVENTF_XUP : MOUSEEVENTF_XDOWN;
                    input.U.mi.mouseData = XBUTTON1;
                    break;
                case "x2":
                    input.U.mi.dwFlags = up ? MOUSEEVENTF_XUP : MOUSEEVENTF_XDOWN;
                    input.U.mi.mouseData = XBUTTON2;
                    break;
                default:
                    input.U.mi.dwFlags = up ? MOUSEEVENTF_LEFTUP : MOUSEEVENTF_LEFTDOWN;
                    break;
            }
            input.U.mi.dwExtraInfo = ExtraInfoSignature;
            SendInput(1, ref input, Marshal.SizeOf(typeof(INPUT)));
        }

        private static void SendWheel(int delta)
        {
            var input = new INPUT();
            input.type = INPUT_MOUSE;
            input.U.mi.dwFlags = MOUSEEVENTF_WHEEL;
            input.U.mi.mouseData = (uint)delta;
            input.U.mi.dwExtraInfo = ExtraInfoSignature;
            SendInput(1, ref input, Marshal.SizeOf(typeof(INPUT)));
        }

        private const int INPUT_MOUSE = 0;
        private const int INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_SCANCODE = 0x0008;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
        private const uint MOUSEEVENTF_XDOWN = 0x0080;
        private const uint MOUSEEVENTF_XUP = 0x0100;
        private const uint MOUSEEVENTF_WHEEL = 0x0800;
        private const uint XBUTTON1 = 0x0001;
        private const uint XBUTTON2 = 0x0002;

        private static readonly IntPtr ExtraInfoSignature = new IntPtr(0x4C534E50);

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, ref INPUT pInputs, int cbSize);
    }

    public static class MacroTrigger
    {
        private const int StopCooldownMs = 400;
        private static volatile int _lastStopTick;

        public static bool StopPlaying(string action)
        {
            try
            {
                if (!MacroPlaybackService.IsPlaying) return false;
                string id;
                if (!MacroStore.TryParseAction(action, out id)) return false;
                if (!string.Equals(MacroPlaybackService.CurrentMacroId, id, StringComparison.OrdinalIgnoreCase)) return false;
                var macro = MacroStore.Find(id);
                if (macro != null && macro.Mode == MacroMode.Hold) return false;
                _lastStopTick = Environment.TickCount;
                MacroPlaybackService.Stop();
                return true;
            }
            catch { return false; }
        }

        public static void Press(string action)
        {
            string id;
            if (!MacroStore.TryParseAction(action, out id)) return;
            if (StopPlaying(action)) return;
            int gap = unchecked(Environment.TickCount - _lastStopTick);
            if (_lastStopTick != 0 && gap >= 0 && gap < StopCooldownMs) return;
            var macro = MacroStore.Find(id);
            if (macro == null || macro.Steps == null || macro.Steps.Count == 0) return;
            if (macro.Mode == MacroMode.Hold
                && MacroPlaybackService.IsPlaying
                && string.Equals(MacroPlaybackService.CurrentMacroId, id, StringComparison.OrdinalIgnoreCase))
                return;
            MacroPlaybackService.Play(macro);
        }

        public static void Release(string action)
        {
            string id;
            if (!MacroStore.TryParseAction(action, out id)) return;
            var macro = MacroStore.Find(id);
            if (macro == null || macro.Mode != MacroMode.Hold) return;
            if (!MacroPlaybackService.IsPlaying) return;
            if (!string.Equals(MacroPlaybackService.CurrentMacroId, id, StringComparison.OrdinalIgnoreCase)) return;
            MacroPlaybackService.Stop();
        }
    }
}
