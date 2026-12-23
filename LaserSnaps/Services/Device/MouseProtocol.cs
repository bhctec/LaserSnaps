using System;
using System.Collections.Generic;
using Microsoft.Win32.SafeHandles;
using LaserSnaps.Services.Input;

namespace LaserSnaps.Services.Device
{
    public enum OpResult
    {
        Ok,
        NotSupported,
        Failed
    }

    public static partial class MouseProtocol
    {
        private const int MaxAttempts = 6;
        private const byte StorePersist = 0x01;

        private static readonly Dictionary<int, byte> PollV1ToCode = new Dictionary<int, byte>
        {
            { 1000, 0x01 },
            { 500, 0x02 },
            { 250, 0x04 },
            { 125, 0x08 }
        };

        private static readonly Dictionary<byte, int> PollV1FromCode = new Dictionary<byte, int>
        {
            { 0x01, 1000 },
            { 0x02, 500 },
            { 0x04, 250 },
            { 0x08, 125 }
        };

        private static readonly Dictionary<int, byte> PollV2ToCode = new Dictionary<int, byte>
        {
            { 8000, 0x01 },
            { 4000, 0x02 },
            { 2000, 0x04 },
            { 1000, 0x08 },
            { 500, 0x10 },
            { 250, 0x20 },
            { 125, 0x40 }
        };

        private static readonly Dictionary<byte, int> PollV2FromCode = new Dictionary<byte, int>
        {
            { 0x01, 8000 },
            { 0x02, 4000 },
            { 0x04, 2000 },
            { 0x08, 1000 },
            { 0x10, 500 },
            { 0x20, 250 },
            { 0x40, 125 }
        };

        private static int MaxDpiFor(string pid)
        {
            try
            {
                int max = DeviceSpecs.Get(pid).MaxDpi;
                if (max >= MouseSettingsService.MinDpi && max <= MouseSettingsService.MaxDpi) return max;
            }
            catch { }
            return MouseSettingsService.MaxDpi;
        }

        private static int ClampDpiFor(string pid, int dpi)
        {
            return Math.Max(MouseSettingsService.MinDpi, Math.Min(MaxDpiFor(pid), dpi));
        }

        private static bool InDpiRange(int value, int maxDpi)
        {
            return value >= MouseSettingsService.MinDpi && value <= maxDpi;
        }

        private static bool TryParseStageTable(byte[] r, int maxDpi, out int active, out List<int> stages)
        {
            active = 0;
            stages = null;
            if (r == null || r.Length < 3 + 7) return false;
            int count = r[2];
            if (count < 1 || count > 5) return false;
            if (r.Length < 3 + 7 * count) return false;
            var list = new List<int>(count);
            for (int i = 0; i < count; i++)
            {
                int o = 3 + 7 * i;
                int sx = r[o + 1] * 256 + r[o + 2];
                int sy = r[o + 3] * 256 + r[o + 4];
                if (!InDpiRange(sx, maxDpi) || !InDpiRange(sy, maxDpi)) return false;
                list.Add(sx);
            }
            int got = r[1];
            if (got < 1 || got > count) got = 1;
            active = got;
            stages = list;
            return true;
        }

        private static void WriteStageTable(byte[] a, IList<int> table, int active, int maxDpi)
        {
            int count = table != null ? Math.Min(table.Count, 5) : 0;
            a[0] = StorePersist;
            a[1] = (byte)Math.Max(1, Math.Min(active, Math.Max(1, count)));
            a[2] = (byte)count;
            for (int i = 0; i < count; i++)
            {
                int o = 3 + 7 * i;
                int v = Math.Max(MouseSettingsService.MinDpi, Math.Min(maxDpi, table[i]));
                a[o] = (byte)i;
                a[o + 1] = (byte)((v >> 8) & 0xFF);
                a[o + 2] = (byte)(v & 0xFF);
                a[o + 3] = (byte)((v >> 8) & 0xFF);
                a[o + 4] = (byte)(v & 0xFF);
                a[o + 5] = 0x00;
                a[o + 6] = 0x00;
            }
        }

        private static readonly object Gate = new object();
        private static readonly bool[] StrictFirst = { true, false };

        private static readonly object VarGate = new object();
        private static readonly Dictionary<string, int> VarPref =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        private static int VarStart(string pid, string tag, int count)
        {
            try
            {
                lock (VarGate)
                {
                    int v;
                    if (VarPref.TryGetValue((pid ?? string.Empty) + ":" + tag, out v))
                        return Math.Max(0, Math.Min(count - 1, v));
                }
            }
            catch { }
            return 0;
        }

        private static void VarNote(string pid, string tag, int idx)
        {
            try
            {
                lock (VarGate)
                {

                    if (VarPref.Count >= 256) VarPref.Clear();
                    VarPref[(pid ?? string.Empty) + ":" + tag] = idx;
                }
            }
            catch { }
        }

        private static bool TryOrdered(string pid, string tag, params Func<bool>[] attempts)
        {
            try
            {
                if (attempts == null || attempts.Length == 0) return false;
                int start = VarStart(pid, tag, attempts.Length);
                for (int k = 0; k < attempts.Length; k++)
                {
                    int v = (start + k) % attempts.Length;
                    bool ok = false;
                    try { ok = attempts[v](); } catch { ok = false; }
                    if (ok) { VarNote(pid, tag, v); return true; }
                }
            }
            catch { }
            return false;
        }

        private static OpResult Transact(string pid, int tid, byte cls, byte id, byte[] args, int size, out byte[] respArgs)
        {
            OpResult result = TransactCore(pid, tid, cls, id, args, size, out respArgs);
            if (ProtocolTrace.Enabled)
            {
                try { ProtocolTrace.Record(pid, tid, cls, id, args, size, result, respArgs); }
                catch { }
            }
            return result;
        }

        private static int _lastQuickDiscovery;

        private static bool QuickDiscoveryAllowed()
        {
            int now = Environment.TickCount;
            int last = System.Threading.Volatile.Read(ref _lastQuickDiscovery);
            if (last != 0 && unchecked(now - last) < 2000) return false;
            return System.Threading.Interlocked.CompareExchange(ref _lastQuickDiscovery, now, last) == last;
        }

        private static OpResult TransactQuick(string pid, int tid, byte cls, byte id, byte[] args, int size, out byte[] respArgs)
        {
            respArgs = null;
            ProtocolFrame frame;
            try { frame = ProtocolFrame.Request(tid, cls, id, args, size); }
            catch { return OpResult.Failed; }
            if (!HidTransport.TryPidValue(pid, out ushort pv)) return OpResult.Failed;

            OpResult result = OpResult.Failed;
            string cached = null;
            try { cached = HidTransport.GetCachedPath(pid); } catch { }
            if (!string.IsNullOrEmpty(cached))
            {
                lock (Gate)
                {
                    try { result = TryCachedPathOnce(pid, pv, frame, cached, out respArgs); }
                    catch { result = OpResult.Failed; respArgs = null; }
                }
            }
            if (result != OpResult.Ok && QuickDiscoveryAllowed())
            {
                result = TransactCore(pid, tid, cls, id, args, size, out respArgs);
            }
            if (ProtocolTrace.Enabled)
            {
                try { ProtocolTrace.Record(pid, tid, cls, id, args, size, result, respArgs); }
                catch { }
            }
            return result;
        }

        private static OpResult TransactCore(string pid, int tid, byte cls, byte id, byte[] args, int size, out byte[] respArgs)
        {
            respArgs = null;
            ProtocolFrame frame;
            try { frame = ProtocolFrame.Request(tid, cls, id, args, size); }
            catch { return OpResult.Failed; }
            if (!HidTransport.TryPidValue(pid, out ushort pv)) return OpResult.Failed;

            List<string> paths = null;
            lock (Gate)
            {
                string cached = null;
                try { cached = HidTransport.GetCachedPath(pid); } catch { }
                if (!string.IsNullOrEmpty(cached))
                {
                    OpResult fast = OpResult.Failed;
                    byte[] fastResp = null;
                    try { fast = TryCachedPath(pid, pv, frame, cached, out fastResp); }
                    catch { fast = OpResult.Failed; }
                    if (fast == OpResult.Ok) { respArgs = fastResp; return OpResult.Ok; }
                    if (fast == OpResult.NotSupported) return OpResult.NotSupported;
                    try { HidTransport.DropCachedPath(pid, cached); } catch { }
                }
                try { paths = HidTransport.FindPaths(pid); }
                catch { return OpResult.Failed; }
            }
            if (paths == null || paths.Count == 0) return OpResult.Failed;

            for (int attempt = 0; attempt < MaxAttempts; attempt++)
            {
                OpResult result;
                bool busy;
                lock (Gate)
                {
                    result = TransactPaths(pid, pv, frame, paths, out respArgs, out busy);
                }
                if (!busy) return result;
                try { System.Threading.Thread.Sleep(Math.Min(80, 5 << attempt)); }
                catch { }
            }
            return OpResult.Failed;
        }

        private enum ExchangeOutcome
        {
            Skipped,
            Ok,
            NotSupported,
            Busy,
            Failed
        }

        private static ExchangeOutcome ExchangeAt(string path, ushort pv, bool strict,
            ProtocolFrame frame, out byte[] respArgs)
        {
            respArgs = null;
            SafeFileHandle h;
            int featLen;
            bool hasId;
            try
            {
                if (!HidTransport.TryOpenVendor(path, pv, strict, out h, out featLen, out hasId)) return ExchangeOutcome.Skipped;
            }
            catch { return ExchangeOutcome.Skipped; }
            using (h)
            {
                byte[] raw;
                try
                {
                    if (!HidTransport.Exchange(h, featLen, hasId, frame.Raw, out raw)) return ExchangeOutcome.Skipped;
                }
                catch { return ExchangeOutcome.Skipped; }

                ProtocolFrame reply = ProtocolFrame.FromBytes(raw);
                if (reply == null || !reply.Accepts(frame)) return ExchangeOutcome.Skipped;

                switch (reply.ReadStatus())
                {
                    case ReplyStatus.Accepted:
                        respArgs = reply.CopyArguments();
                        return ExchangeOutcome.Ok;
                    case ReplyStatus.Unsupported:
                        return ExchangeOutcome.NotSupported;
                    case ReplyStatus.Busy:
                    case ReplyStatus.TimedOut:
                        return ExchangeOutcome.Busy;
                    default:
                        return ExchangeOutcome.Failed;
                }
            }
        }

        private static OpResult TransactPaths(string pid, ushort pv, ProtocolFrame frame, List<string> paths,
            out byte[] respArgs, out bool busy)
        {
            respArgs = null;
            busy = false;
            try
            {
                bool sawNotSupported = false;
                foreach (bool strict in StrictFirst)
                {
                    if (busy) break;
                    foreach (string path in paths)
                    {
                        ExchangeOutcome outcome = ExchangeAt(path, pv, strict, frame, out byte[] resp);
                        if (outcome == ExchangeOutcome.Ok)
                        {
                            respArgs = resp;
                            try { HidTransport.SetCachedPath(pid, path); } catch { }
                            return OpResult.Ok;
                        }
                        if (outcome == ExchangeOutcome.NotSupported) { sawNotSupported = true; continue; }
                        if (outcome == ExchangeOutcome.Busy) { busy = true; break; }
                        if (outcome == ExchangeOutcome.Failed) return OpResult.Failed;
                    }
                }
                if (busy) return OpResult.Failed;
                return sawNotSupported ? OpResult.NotSupported : OpResult.Failed;
            }
            catch { return OpResult.Failed; }
        }

        private static OpResult TryCachedPathOnce(string pid, ushort pv, ProtocolFrame frame, string path, out byte[] respArgs)
        {
            respArgs = null;
            try
            {
                if (string.IsNullOrEmpty(path)) return OpResult.Failed;
                foreach (bool strict in StrictFirst)
                {
                    ExchangeOutcome outcome = ExchangeAt(path, pv, strict, frame, out byte[] resp);
                    if (outcome == ExchangeOutcome.Ok) { respArgs = resp; return OpResult.Ok; }
                    if (outcome == ExchangeOutcome.Busy) return OpResult.Failed;
                }
                return OpResult.Failed;
            }
            catch { return OpResult.Failed; }
        }

        private static OpResult TryCachedPath(string pid, ushort pv, ProtocolFrame frame, string path, out byte[] respArgs)
        {
            respArgs = null;
            try
            {
                if (string.IsNullOrEmpty(path)) return OpResult.Failed;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    int notSupported = 0;
                    foreach (bool strict in StrictFirst)
                    {
                        ExchangeOutcome outcome = ExchangeAt(path, pv, strict, frame, out byte[] resp);
                        if (outcome == ExchangeOutcome.Ok) { respArgs = resp; return OpResult.Ok; }
                        if (outcome == ExchangeOutcome.NotSupported) { notSupported++; continue; }
                        if (outcome == ExchangeOutcome.Busy) break;
                    }
                    if (notSupported >= 2) return OpResult.NotSupported;
                    try { System.Threading.Thread.Sleep(10); } catch { }
                }
                return OpResult.Failed;
            }
            catch { return OpResult.Failed; }
        }

        public static bool TryHandshake(string pid, int tid, out string firmware)
        {
            firmware = string.Empty;
            try
            {
                if (Transact(pid, tid, 0x00, 0x81, new byte[80], 2, out byte[] r) != OpResult.Ok) return false;
                firmware = "v" + r[0] + "." + r[1];
                return true;
            }
            catch { return false; }
        }

        public static bool TryGetDpi(string pid, int tid, out int x, out int y)
        {
            return TryGetDpiCore(pid, tid, false, out x, out y);
        }

        public static bool TryGetDpiQuick(string pid, int tid, out int x, out int y)
        {
            return TryGetDpiCore(pid, tid, true, out x, out y);
        }

        private static bool TryGetDpiCore(string pid, int tid, bool quick, out int x, out int y)
        {
            x = 0;
            y = 0;
            try
            {
                byte[] a = new byte[80];
                a[0] = StorePersist;
                byte[] r = null;
                OpResult result = quick
                    ? TransactQuick(pid, tid, 0x04, 0x85, a, 7, out r)
                    : Transact(pid, tid, 0x04, 0x85, a, 7, out r);
                if (result != OpResult.Ok) return false;
                x = r[1] * 256 + r[2];
                y = r[3] * 256 + r[4];
                int max = MaxDpiFor(pid);
                if (x < MouseSettingsService.MinDpi || x > max || y < MouseSettingsService.MinDpi || y > max) return false;
                return true;
            }
            catch { return false; }
        }

        public static bool TryGetBattery(string pid, int tid, out int percent, out bool charging, out bool chargingKnown)
        {
            percent = 0;
            charging = false;
            chargingKnown = false;
            try
            {
                byte[] a = new byte[80];
                int[] tids = tid == 0x1F || tid == 0x3F
                    ? new[] { tid, 0xFF, 0x1F, 0x3F }
                    : new[] { tid, 0x1F, 0x3F, 0xFF };
                var tried = new bool[256];
                foreach (int t in tids)
                {
                    if (t < 1 || t > 255 || tried[t]) continue;
                    tried[t] = true;
                    if (Transact(pid, t, 0x07, 0x80, a, 2, out byte[] r) != OpResult.Ok) continue;
                    int raw = Math.Min(255, (int)r[1]);
                    percent = (raw * 100 + 127) / 255;
                    if (Transact(pid, t, 0x07, 0x84, a, 2, out byte[] c) == OpResult.Ok)
                    {
                        charging = c[1] != 0;
                        chargingKnown = true;
                    }
                    return true;
                }
                return false;
            }
            catch { return false; }
        }

        public static bool TrySetDpi(string pid, int tid, int dpi)
        {
            if (!DeviceSpecs.CanWrite(pid)) return false;
            try
            {
                dpi = ClampDpiFor(pid, dpi);
                byte[] a = new byte[80];
                a[0] = StorePersist;
                a[1] = (byte)((dpi >> 8) & 0xFF);
                a[2] = (byte)(dpi & 0xFF);
                a[3] = (byte)((dpi >> 8) & 0xFF);
                a[4] = (byte)(dpi & 0xFF);
                if (Transact(pid, tid, 0x04, 0x05, a, 7, out byte[] ignored) == OpResult.Ok)
                {
                    if (TryGetDpi(pid, tid, out int x, out int unused) && x == dpi) return true;
                }
                return TrySetDpiStages(pid, tid, dpi);
            }
            catch { return false; }
        }

        private static bool TrySetDpiStages(string pid, int tid, int dpi)
        {
            try
            {
                int maxDpi = MaxDpiFor(pid);
                dpi = ClampDpiFor(pid, dpi);
                byte[] g = new byte[80];
                g[0] = StorePersist;
                if (Transact(pid, tid, 0x04, 0x86, g, 0x26, out byte[] r) != OpResult.Ok) return false;
                if (!TryParseStageTable(r, maxDpi, out _, out List<int> slots) || slots == null) return false;

                int index = slots.IndexOf(dpi);
                if (index < 0) return false;
                byte[] a = new byte[80];
                WriteStageTable(a, slots, index + 1, maxDpi);
                if (Transact(pid, tid, 0x04, 0x06, a, 0x26, out byte[] ignored) != OpResult.Ok) return false;
                return TryGetDpi(pid, tid, out int x, out int unused) && x == dpi;
            }
            catch { return false; }
        }

        public static bool TrySetDpiStagesFull(string pid, int tid, System.Collections.Generic.IList<int> uiStages, int uiActiveIndex, int currentDpi, out List<int> writtenStages, out int writtenActive)
        {
            writtenStages = null;
            writtenActive = 0;
            if (!DeviceSpecs.CanWrite(pid)) return false;
            try
            {
                int active1 = uiActiveIndex + 1;
                var clean = WindowStageTable(pid, uiStages, ref active1);
                if (clean == null || clean.Count == 0) return false;
                if (!WriteStageTableVerified(pid, tid, clean, active1, verify: true)) return false;

                try { TrySetDpi(pid, tid, clean[active1 - 1]); } catch { }
                writtenStages = new List<int>(clean);
                writtenActive = active1;
                return true;
            }
            catch { return false; }
        }

        private static bool WriteStageTableVerified(string pid, int tid, IList<int> table, int active, bool verify)
        {
            try
            {
                if (table == null || table.Count < 1 || table.Count > 5) return false;
                active = Math.Max(1, Math.Min(active, table.Count));

                int maxDpi = MaxDpiFor(pid);
                byte[] a = new byte[80];
                WriteStageTable(a, table, active, maxDpi);
                if (Transact(pid, tid, 0x04, 0x06, a, 0x26, out byte[] ignored) != OpResult.Ok) return false;
                if (!verify) return true;
                if (!TryGetDpiStages(pid, tid, out int ra, out List<int> rs) || rs == null || rs.Count != table.Count) return false;
                if (ra != active) return false;
                for (int i = 0; i < table.Count; i++)
                    if (rs[i] != Math.Max(MouseSettingsService.MinDpi, Math.Min(maxDpi, table[i]))) return false;
                return true;
            }
            catch { return false; }
        }

        private const int MaxHwStages = 5;

        private static List<int> WindowStageTable(string pid, IList<int> stages, ref int active1Based)
        {
            try
            {
                if (stages == null || stages.Count < 1) return null;
                int maxDpi = MaxDpiFor(pid);
                var all = new List<int>(stages.Count);
                foreach (int stage in stages)
                {
                    int c = Math.Max(MouseSettingsService.MinDpi, Math.Min(maxDpi, stage));
                    if (!all.Contains(c)) all.Add(c);
                }
                if (all.Count == 0) return null;
                int active = Math.Max(0, Math.Min(active1Based - 1, all.Count - 1));
                int start = 0;
                if (all.Count > MaxHwStages)
                    start = Math.Max(0, Math.Min(active - MaxHwStages / 2, all.Count - MaxHwStages));
                var table = new List<int>(MaxHwStages);
                for (int i = start; i < all.Count && table.Count < MaxHwStages; i++)
                    table.Add(all[i]);
                active1Based = active - start + 1;
                return table;
            }
            catch { return null; }
        }

        public static bool TrySetDpiStageTable(string pid, int tid, IList<int> stages, int active)
        {
            if (!DeviceSpecs.CanWrite(pid)) return false;
            try
            {
                int active1 = active;
                var table = WindowStageTable(pid, stages, ref active1);
                return table != null && WriteStageTableVerified(pid, tid, table, active1, verify: true);
            }
            catch { return false; }
        }

        public static bool TrySetDpiStageTableFast(string pid, int tid, IList<int> stages, int active)
        {
            if (!DeviceSpecs.CanWrite(pid)) return false;
            try
            {
                int active1 = active;
                var table = WindowStageTable(pid, stages, ref active1);
                return table != null && WriteStageTableVerified(pid, tid, table, active1, verify: false);
            }
            catch { return false; }
        }

        public static bool TryGetDpiStages(string pid, int tid, out int active, out List<int> stages)
        {
            active = 0;
            stages = null;
            try
            {
                byte[] g = new byte[80];
                g[0] = StorePersist;
                if (Transact(pid, tid, 0x04, 0x86, g, 0x26, out byte[] r) != OpResult.Ok) return false;
                return TryParseStageTable(r, MaxDpiFor(pid), out active, out stages);
            }
            catch { return false; }
        }

        public static bool TryGetPolling(string pid, int tid, bool useV2, out int hz)
        {
            hz = 0;
            try
            {
                if (ReadPolling(pid, tid, useV2, out hz)) return true;
                if (ReadPolling(pid, tid, !useV2, out hz)) return true;
                return false;
            }
            catch { return false; }
        }

        private static bool ReadPolling(string pid, int tid, bool useV2, out int hz)
        {
            hz = 0;
            byte[] a = new byte[80];
            OpResult r;
            byte[] resp;
            if (useV2) r = Transact(pid, tid, 0x00, 0xC0, a, 1, out resp);
            else r = Transact(pid, tid, 0x00, 0x85, a, 1, out resp);
            if (r != OpResult.Ok) return false;
            if (useV2)
            {
                if (PollV2FromCode.TryGetValue(resp[1], out hz)) return true;
                if (PollV2FromCode.TryGetValue(resp[0], out hz)) return true;
                return false;
            }
            if (PollV1FromCode.TryGetValue(resp[0], out hz)) return true;
            return false;
        }

        public static bool TrySetPolling(string pid, int tid, bool useV2, int hz)
        {
            if (!DeviceSpecs.CanWrite(pid)) return false;
            try
            {
                if (WritePolling(pid, tid, useV2, hz)) return true;
                if (WritePolling(pid, tid, !useV2, hz)) return true;
                return false;
            }
            catch { return false; }
        }

        private static bool WritePolling(string pid, int tid, bool useV2, int hz)
        {
            byte[] a = new byte[80];
            byte cls = 0x00;
            byte id;
            int size;
            if (useV2)
            {
                if (!PollV2ToCode.TryGetValue(hz, out byte code)) return false;
                id = 0x40;
                size = 2;
                a[0] = 0x00;
                a[1] = code;
            }
            else
            {
                if (!PollV1ToCode.TryGetValue(hz, out byte code)) return false;
                id = 0x05;
                size = 1;
                a[0] = code;
            }
            if (Transact(pid, tid, cls, id, a, size, out byte[] ignored) != OpResult.Ok) return false;
            if (useV2)
            {
                a[0] = 0x01;
                if (Transact(pid, tid, cls, id, a, size, out byte[] follow) != OpResult.Ok) return false;
            }

            int read;
            if (!ReadPolling(pid, tid, useV2, out read)) return false;
            return read == hz;
        }

        public static bool TryLedStatic(string pid, int tid, byte led, byte r, byte g, byte b)
        {
            if (!DeviceSpecs.CanWriteLighting(pid)) return false;
            try
            {
                byte[] a = new byte[80];
                a[0] = StorePersist;
                a[1] = led;

                a[2] = 0x06;
                a[3] = r;
                a[4] = g;
                a[5] = b;
                byte[] x = new byte[80];
                x[0] = StorePersist;
                x[1] = led;
                x[2] = 0x01;
                x[3] = 0x00;
                x[4] = 0x00;
                x[5] = 0x01;
                x[6] = r;
                x[7] = g;
                x[8] = b;
                byte[] m = new byte[80];
                m[0] = 0x06;
                m[1] = r;
                m[2] = g;
                m[3] = b;
                byte[] e = new byte[80];
                e[0] = StorePersist;
                e[1] = led;
                e[2] = 0x00;
                byte[] s = new byte[80];
                s[0] = StorePersist;
                s[1] = led;
                s[2] = r;
                s[3] = g;
                s[4] = b;
                return LedOrdered(pid, "LEDSTATIC",
                    LedStep(pid, tid, 0x03, 0x0D, a, 6),
                    LedStep(pid, tid, 0x0F, 0x02, x, 9),
                    LedStep(pid, tid, 0x03, 0x0A, m, 4),
                    () =>
                    {
                        Transact(pid, tid, 0x03, 0x02, e, 3, out byte[] ie);
                        return Transact(pid, tid, 0x03, 0x01, s, 5, out byte[] is_) == OpResult.Ok;
                    });
            }
            catch { return false; }
        }

        private static Func<bool> LedStep(string pid, int tid, byte cls, byte id, byte[] args, int size)
        {
            return () => Transact(pid, tid, cls, id, args, size, out byte[] ignored) == OpResult.Ok;
        }

        private static bool LedOrdered(string pid, string name, params Func<bool>[] steps)
        {
            try { return TryOrdered(pid, name, steps); }
            catch { return false; }
        }

        private static bool TryLedSequence(string pid, int tid, string name, byte[] a, byte[] x, byte[] m)
        {
            return LedOrdered(pid, name,
                LedStep(pid, tid, 0x03, 0x0D, a, 3),
                LedStep(pid, tid, 0x0F, 0x02, x, 6),
                LedStep(pid, tid, 0x03, 0x0A, m, 1));
        }

        public static bool TryLedSpectrum(string pid, int tid, byte led)
        {
            if (!DeviceSpecs.CanWriteLighting(pid)) return false;
            try
            {
                byte[] a = new byte[80];
                a[0] = StorePersist;
                a[1] = led;
                a[2] = 0x04;
                byte[] x = new byte[80];
                x[0] = StorePersist;
                x[1] = led;
                x[2] = 0x03;
                byte[] m = new byte[80];
                m[0] = 0x04;
                return TryLedSequence(pid, tid, "LEDSPECTRUM", a, x, m);
            }
            catch { return false; }
        }

        public static bool TryLedWave(string pid, int tid, byte led, byte direction)
        {
            if (!DeviceSpecs.CanWriteLighting(pid)) return false;
            try
            {
                if (direction < 0x01 || direction > 0x02) direction = 0x02;
                byte[] a = new byte[80];
                a[0] = StorePersist;
                a[1] = led;
                a[2] = 0x01;
                a[3] = direction;
                byte[] x = new byte[80];
                x[0] = StorePersist;
                x[1] = led;
                x[2] = 0x04;
                x[3] = direction;
                x[4] = 0x28;
                byte[] m = new byte[80];
                m[0] = 0x01;
                m[1] = direction;
                return LedOrdered(pid, "LEDWAVE",
                    LedStep(pid, tid, 0x03, 0x0D, a, 4),
                    LedStep(pid, tid, 0x0F, 0x02, x, 6),
                    LedStep(pid, tid, 0x03, 0x0A, m, 2));
            }
            catch { return false; }
        }

        public static bool TryLedBreath(string pid, int tid, byte led, byte r, byte g, byte b)
        {
            if (!DeviceSpecs.CanWriteLighting(pid)) return false;
            try
            {
                byte[] a = new byte[80];
                a[0] = StorePersist;
                a[1] = led;
                a[2] = 0x03;
                a[3] = 0x01;

                a[4] = 0x00;
                a[5] = r;
                a[6] = g;
                a[7] = b;
                byte[] x = new byte[80];
                x[0] = StorePersist;
                x[1] = led;
                x[2] = 0x02;
                x[3] = 0x01;
                x[4] = 0x00;
                x[5] = 0x01;
                x[6] = r;
                x[7] = g;
                x[8] = b;
                byte[] m = new byte[80];
                m[0] = 0x03;
                m[1] = 0x01;
                m[2] = r;
                m[3] = g;
                m[4] = b;
                return LedOrdered(pid, "LEDBREATH",
                    LedStep(pid, tid, 0x03, 0x0D, a, 10),
                    LedStep(pid, tid, 0x0F, 0x02, x, 9),
                    LedStep(pid, tid, 0x03, 0x0A, m, 8));
            }
            catch { return false; }
        }

        public static bool TryLedReactive(string pid, int tid, byte led, byte speed, byte r, byte g, byte b)
        {
            if (!DeviceSpecs.CanWriteLighting(pid)) return false;
            try
            {
                if (speed < 1) speed = 1;
                if (speed > 4) speed = 4;
                byte[] a = new byte[80];
                a[0] = StorePersist;
                a[1] = led;
                a[2] = 0x02;
                a[3] = speed;
                a[4] = r;
                a[5] = g;
                a[6] = b;
                byte[] x = new byte[80];
                x[0] = StorePersist;
                x[1] = led;
                x[2] = 0x05;
                x[3] = 0x00;
                x[4] = speed;
                x[5] = 0x01;
                x[6] = r;
                x[7] = g;
                x[8] = b;
                byte[] m = new byte[80];
                m[0] = 0x02;
                m[1] = speed;
                m[2] = r;
                m[3] = g;
                m[4] = b;
                return LedOrdered(pid, "LEDREACTIVE",
                    LedStep(pid, tid, 0x03, 0x0D, a, 7),
                    LedStep(pid, tid, 0x0F, 0x02, x, 9),
                    LedStep(pid, tid, 0x03, 0x0A, m, 5));
            }
            catch { return false; }
        }

        public static bool TryLedOff(string pid, int tid, byte led)
        {
            if (!DeviceSpecs.CanWriteLighting(pid)) return false;
            try
            {
                byte[] a = new byte[80];
                a[0] = StorePersist;
                a[1] = led;
                a[2] = 0x00;
                byte[] x = new byte[80];
                x[0] = StorePersist;
                x[1] = led;
                x[2] = 0x00;
                byte[] m = new byte[80];
                m[0] = 0x00;
                return TryLedSequence(pid, tid, "LEDOFF", a, x, m);
            }
            catch { return false; }
        }

        public static bool TryGetActiveProfile(string pid, int tid, out int profile)
        {
            profile = 0;
            try
            {
                byte[] a = new byte[80];
                if (Transact(pid, tid, 0x05, 0x81, a, 1, out byte[] r) != OpResult.Ok) return false;
                for (int i = 1; i <= ButtonProfileCount; i++)
                {
                    int p = r[i];
                    if (p >= 1 && p <= ButtonProfileCount)
                    {
                        profile = p;
                        return true;
                    }
                }
                return false;
            }
            catch { return false; }
        }

        private static string HexText(byte[] data)
        {
            try
            {
                if (data == null || data.Length == 0) return "-";
                var parts = new string[data.Length];
                for (int i = 0; i < data.Length; i++)
                    parts[i] = data[i].ToString("X2");
                return string.Join(".", parts);
            }
            catch { return "-"; }
        }

        public static OpResult TrySetButtonMap(string pid, int tid, Dictionary<string, string> map,
            Dictionary<string, List<byte>> hardware, int profile, string onlyId)
        {
            if (!DeviceSpecs.CanWrite(pid)) return OpResult.Failed;
            try
            {
                if (map == null || hardware == null) return OpResult.Failed;
                bool single = profile >= 1 && profile <= ButtonProfileCount;
                int first = single ? profile : 1;
                int last = single ? profile : ButtonProfileCount;
                bool any = false;
                bool all = true;
                var written = new HashSet<byte>();
                foreach (string id in MouseButtons.Order)
                {
                    if (!string.IsNullOrEmpty(onlyId)
                        && !string.Equals(id, onlyId, StringComparison.OrdinalIgnoreCase))
                        continue;
                    List<byte> hw;
                    if (!hardware.TryGetValue(id, out hw) || hw == null || hw.Count == 0) continue;
                    string action;
                    if (!map.TryGetValue(id, out action)) continue;
                    string norm = MouseButtons.NormalizeAction(action);
                    ButtonDiagnostics.Set("Assigned." + id, norm);
                    if (norm == MouseButtons.Actions.DeviceDefault)
                    {
                        ButtonDiagnostics.Set("Write." + id, "skipped:device_default");
                        continue;
                    }
                    int category;
                    byte[] data;
                    bool dpiOnHookable = MouseButtons.IsHookable(id)
                        && (string.Equals(norm, MouseButtons.Actions.DpiNext, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(norm, MouseButtons.Actions.DpiPrev, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(norm, MouseButtons.Actions.DpiContinuous, StringComparison.OrdinalIgnoreCase));
                    if (dpiOnHookable)
                    {
                        string factory = MouseButtons.NormalizeAction(MouseButtons.FactoryAction(id));
                        if (!TryEncodeButtonAction(factory, out category, out data))
                        {
                            ButtonDiagnostics.Set("Write." + id, "skipped:no_encoding");
                            continue;
                        }
                        ButtonDiagnostics.Set("Write." + id + ".Mode", "software");
                    }
                    else if (!TryEncodeButtonAction(norm, out category, out data))
                    {
                        ButtonDiagnostics.Set("Write." + id, "skipped:no_encoding");
                        continue;
                    }
                    else
                    {
                        ButtonDiagnostics.Set("Write." + id + ".Mode", "firmware");
                    }
                    any = true;
                    bool idOk = true;
                    ButtonDiagnostics.Set("Write." + id + ".Target",
                        "index=0x" + hw[0].ToString("X2")
                        + " function=0x" + category.ToString("X2")
                        + "/" + HexText(data)
                        + " profiles=" + first + "-" + last);
                    foreach (byte hb in hw)
                    {
                        if (!written.Add(hb)) continue;
                        byte[] payload = data;
                        if (category == BtnFuncDpiSwitch)
                        {
                            try
                            {
                                DiagnosticLog.Info("buttons.dpi_write " + pid + " " + id
                                    + "=" + payload[0].ToString("X2"));
                            }
                            catch { }
                        }
                        for (int p = first; p <= last; p++)
                        {
                            if (!TrySetButtonFunction(pid, tid, p, hb, false, category, payload))
                            {
                                all = false;
                                idOk = false;
                            }
                        }
                    }
                    ButtonDiagnostics.Set("Write." + id, idOk ? "ok" : "failed");
                    if (idOk)
                    {
                        ButtonDiagnostics.ClearIssue(id + ".write_failed");
                    }
                    else
                    {
                        ButtonDiagnostics.Issue(id + ".write_failed");
                    }
                }
                if (!any) return OpResult.NotSupported;
                return all ? OpResult.Ok : OpResult.Failed;
            }
            catch { return OpResult.Failed; }
        }

        private const int ButtonProfileCount = 5;

        private sealed class BtnAction
        {
            public readonly int Category;
            public readonly byte[] Data;
            public BtnAction(int category, byte[] data)
            {
                Category = category;
                Data = data;
            }
        }

        private static readonly Dictionary<string, BtnAction> BtnActions =
            new Dictionary<string, BtnAction>(StringComparer.Ordinal)
        {
            { MouseButtons.Actions.Disabled, new BtnAction(BtnFuncDisabled, new byte[0]) },

            { MouseButtons.Actions.MouseLeft, new BtnAction(BtnFuncMouse, new byte[] { 0x01 }) },
            { MouseButtons.Actions.MouseRight, new BtnAction(BtnFuncMouse, new byte[] { 0x02 }) },
            { MouseButtons.Actions.MouseMiddle, new BtnAction(BtnFuncMouse, new byte[] { 0x03 }) },
            { MouseButtons.Actions.MouseBack, new BtnAction(BtnFuncMouse, new byte[] { 0x04 }) },
            { MouseButtons.Actions.MouseForward, new BtnAction(BtnFuncMouse, new byte[] { 0x05 }) },
            { MouseButtons.Actions.MouseScrollUp, new BtnAction(BtnFuncMouse, new byte[] { 0x09 }) },
            { MouseButtons.Actions.MouseScrollDown, new BtnAction(BtnFuncMouse, new byte[] { 0x0A }) },
            { MouseButtons.Actions.MouseScrollLeft, new BtnAction(BtnFuncMouse, new byte[] { 0x68 }) },
            { MouseButtons.Actions.MouseScrollRight, new BtnAction(BtnFuncMouse, new byte[] { 0x69 }) },
            { MouseButtons.Actions.DblClick, new BtnAction(BtnFuncDoubleClick, new byte[] { 0x01 }) },

            { MouseButtons.Actions.DpiNext, new BtnAction(BtnFuncDpiSwitch, new byte[] { 0x01 }) },
            { MouseButtons.Actions.DpiPrev, new BtnAction(BtnFuncDpiSwitch, new byte[] { 0x02 }) },

            { MouseButtons.Actions.ProfileNext, new BtnAction(BtnFuncProfileSwitch, new byte[] { 0x04 }) },
            { MouseButtons.Actions.ProfilePrev, new BtnAction(BtnFuncProfileSwitch, new byte[] { 0x05 }) },

            { MouseButtons.Actions.VolUp, new BtnAction(BtnFuncConsumer, new byte[] { 0x00, 0xE9 }) },
            { MouseButtons.Actions.VolDown, new BtnAction(BtnFuncConsumer, new byte[] { 0x00, 0xEA }) },
            { MouseButtons.Actions.Mute, new BtnAction(BtnFuncConsumer, new byte[] { 0x00, 0xE2 }) },
            { MouseButtons.Actions.PlayPause, new BtnAction(BtnFuncConsumer, new byte[] { 0x00, 0xCD }) },
            { MouseButtons.Actions.NextTrack, new BtnAction(BtnFuncConsumer, new byte[] { 0x00, 0xB5 }) },
            { MouseButtons.Actions.PrevTrack, new BtnAction(BtnFuncConsumer, new byte[] { 0x00, 0xB6 }) },
            { MouseButtons.Actions.StopTrack, new BtnAction(BtnFuncConsumer, new byte[] { 0x00, 0xB7 }) },

            { MouseButtons.Actions.Copy, new BtnAction(BtnFuncKeyboard, new byte[] { 0x01, 0x06 }) },
            { MouseButtons.Actions.Paste, new BtnAction(BtnFuncKeyboard, new byte[] { 0x01, 0x19 }) },
            { MouseButtons.Actions.Cut, new BtnAction(BtnFuncKeyboard, new byte[] { 0x01, 0x1B }) },
            { MouseButtons.Actions.Undo, new BtnAction(BtnFuncKeyboard, new byte[] { 0x01, 0x1D }) },
            { MouseButtons.Actions.Redo, new BtnAction(BtnFuncKeyboard, new byte[] { 0x01, 0x1C }) },
            { MouseButtons.Actions.SelectAll, new BtnAction(BtnFuncKeyboard, new byte[] { 0x01, 0x04 }) },
            { MouseButtons.Actions.Find, new BtnAction(BtnFuncKeyboard, new byte[] { 0x01, 0x09 }) },
            { MouseButtons.Actions.Enter, new BtnAction(BtnFuncKeyboard, new byte[] { 0x00, 0x28 }) },
            { MouseButtons.Actions.Esc, new BtnAction(BtnFuncKeyboard, new byte[] { 0x00, 0x29 }) },
            { MouseButtons.Actions.Space, new BtnAction(BtnFuncKeyboard, new byte[] { 0x00, 0x2C }) },
            { MouseButtons.Actions.Tab, new BtnAction(BtnFuncKeyboard, new byte[] { 0x00, 0x2B }) },
            { MouseButtons.Actions.Backspace, new BtnAction(BtnFuncKeyboard, new byte[] { 0x00, 0x2A }) },
            { MouseButtons.Actions.Delete, new BtnAction(BtnFuncKeyboard, new byte[] { 0x00, 0x4C }) },
            { MouseButtons.Actions.Up, new BtnAction(BtnFuncKeyboard, new byte[] { 0x00, 0x52 }) },
            { MouseButtons.Actions.Down, new BtnAction(BtnFuncKeyboard, new byte[] { 0x00, 0x51 }) },
            { MouseButtons.Actions.Left, new BtnAction(BtnFuncKeyboard, new byte[] { 0x00, 0x50 }) },
            { MouseButtons.Actions.Right, new BtnAction(BtnFuncKeyboard, new byte[] { 0x00, 0x4F }) },
            { MouseButtons.Actions.Home, new BtnAction(BtnFuncKeyboard, new byte[] { 0x00, 0x4A }) },
            { MouseButtons.Actions.End, new BtnAction(BtnFuncKeyboard, new byte[] { 0x00, 0x4D }) },
            { MouseButtons.Actions.PageUp, new BtnAction(BtnFuncKeyboard, new byte[] { 0x00, 0x4B }) },
            { MouseButtons.Actions.PageDown, new BtnAction(BtnFuncKeyboard, new byte[] { 0x00, 0x4E }) },

            { MouseButtons.Actions.WinShowDesktop, new BtnAction(BtnFuncKeyboard, new byte[] { 0x08, 0x07 }) },
            { MouseButtons.Actions.WinExplorer, new BtnAction(BtnFuncKeyboard, new byte[] { 0x08, 0x08 }) },
            { MouseButtons.Actions.WinLock, new BtnAction(BtnFuncKeyboard, new byte[] { 0x08, 0x0F }) },
            { MouseButtons.Actions.WinRun, new BtnAction(BtnFuncKeyboard, new byte[] { 0x08, 0x15 }) },
            { MouseButtons.Actions.WinTaskView, new BtnAction(BtnFuncKeyboard, new byte[] { 0x08, 0x2B }) },

            { MouseButtons.Actions.WinStart, new BtnAction(BtnFuncKeyboard, new byte[] { 0x01, 0x29 }) },
            { MouseButtons.Actions.SwitchApp, new BtnAction(BtnFuncKeyboard, new byte[] { 0x04, 0x2B }) },
            { MouseButtons.Actions.SwitchAppPrev, new BtnAction(BtnFuncKeyboard, new byte[] { 0x06, 0x2B }) },

            { MouseButtons.Actions.Save, new BtnAction(BtnFuncKeyboard, new byte[] { 0x01, 0x16 }) },
            { MouseButtons.Actions.Print, new BtnAction(BtnFuncKeyboard, new byte[] { 0x01, 0x13 }) },
            { MouseButtons.Actions.NewFile, new BtnAction(BtnFuncKeyboard, new byte[] { 0x01, 0x11 }) },
            { MouseButtons.Actions.OpenFile, new BtnAction(BtnFuncKeyboard, new byte[] { 0x01, 0x12 }) },
            { MouseButtons.Actions.CloseWindow, new BtnAction(BtnFuncKeyboard, new byte[] { 0x04, 0x3D }) },

            { MouseButtons.Actions.BrowserBack, new BtnAction(BtnFuncKeyboard, new byte[] { 0x04, 0x50 }) },
            { MouseButtons.Actions.BrowserForward, new BtnAction(BtnFuncKeyboard, new byte[] { 0x04, 0x4F }) },
            { MouseButtons.Actions.BrowserRefresh, new BtnAction(BtnFuncKeyboard, new byte[] { 0x00, 0x3E }) },
            { MouseButtons.Actions.BrowserHome, new BtnAction(BtnFuncKeyboard, new byte[] { 0x04, 0x4A }) },
            { MouseButtons.Actions.BrowserNewTab, new BtnAction(BtnFuncKeyboard, new byte[] { 0x01, 0x17 }) },
            { MouseButtons.Actions.BrowserCloseTab, new BtnAction(BtnFuncKeyboard, new byte[] { 0x01, 0x1A }) },
            { MouseButtons.Actions.BrowserReopenTab, new BtnAction(BtnFuncKeyboard, new byte[] { 0x03, 0x17 }) },
            { MouseButtons.Actions.BrowserAddress, new BtnAction(BtnFuncKeyboard, new byte[] { 0x01, 0x0F }) },

            { MouseButtons.Actions.WinSearch, new BtnAction(BtnFuncKeyboard, new byte[] { 0x08, 0x16 }) },
            { MouseButtons.Actions.WinSettings, new BtnAction(BtnFuncKeyboard, new byte[] { 0x08, 0x0C }) },
            { MouseButtons.Actions.WinQuickSettings, new BtnAction(BtnFuncKeyboard, new byte[] { 0x08, 0x04 }) },
            { MouseButtons.Actions.WinClipboard, new BtnAction(BtnFuncKeyboard, new byte[] { 0x08, 0x19 }) },
            { MouseButtons.Actions.WinProject, new BtnAction(BtnFuncKeyboard, new byte[] { 0x08, 0x13 }) },
            { MouseButtons.Actions.WinSnip, new BtnAction(BtnFuncKeyboard, new byte[] { 0x0A, 0x16 }) },
            { MouseButtons.Actions.WinQuickLink, new BtnAction(BtnFuncKeyboard, new byte[] { 0x08, 0x1B }) },
            { MouseButtons.Actions.PrintScreen, new BtnAction(BtnFuncKeyboard, new byte[] { 0x00, 0x46 }) },

            { MouseButtons.Actions.SecondaryLayer, new BtnAction(BtnFuncSecondaryLayer, new byte[] { 0x01 }) }
        };

        internal static bool TryEncodeButtonAction(string action, out int category, out byte[] data)
        {
            category = 0;
            data = null;
            try
            {
                BtnAction mapped;
                if (action != null && BtnActions.TryGetValue(action, out mapped))
                {
                    category = mapped.Category;
                    data = mapped.Data;
                    return true;
                }

                int mod;
                int usage;
                if (KeyboardHid.TryParseAction(action, out mod, out usage))
                {
                    category = BtnFuncKeyboard;
                    data = new byte[] { (byte)mod, (byte)usage };
                    return true;
                }
                return false;
            }
            catch { return false; }
        }

        public const byte BtnFuncDisabled = 0x00;
        public const byte BtnFuncMouse = 0x01;
        public const byte BtnFuncKeyboard = 0x02;
        public const byte BtnFuncDpiSwitch = 0x06;
        public const byte BtnFuncProfileSwitch = 0x07;
        public const byte BtnFuncConsumer = 0x0A;
        public const byte BtnFuncDoubleClick = 0x0B;
        public const byte BtnFuncSecondaryLayer = 0x0C;

        private static readonly byte[] DpiButtonPriority = { 0x6A, 0x60, 0x0E, 0x0F };

        public static bool IsStandardButtonNumber(byte b)
        {
            return (b >= 0x01 && b <= 0x05) || b == 0x09 || b == 0x0A || b == 0x34 || b == 0x35;
        }

        private static bool IsPriorityButton(byte b)
        {
            foreach (byte p in DpiButtonPriority) if (p == b) return true;
            return false;
        }

        private static bool ClassifyDpiButton(string pid, int tid, byte button,
            List<byte> plus, List<byte> minus, int profiles)
        {
            try
            {
                for (int profile = 1; profile <= profiles; profile++)
                {
                    int cat;
                    byte[] data;
                    byte[] raw;
                    if (!TryGetButtonFunction(pid, tid, profile, button, false,
                        out cat, out data, out raw))
                        continue;
                    if (cat != BtnFuncDpiSwitch || data == null || data.Length < 1) continue;
                    byte op = data[0];
                    if (op == 0x06 || op == 0x01)
                    {
                        if (!plus.Contains(button)) plus.Add(button);
                        return true;
                    }
                    if (op == 0x07 || op == 0x02)
                    {
                        if (!minus.Contains(button)) minus.Add(button);
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool TryFindDpiSwitchButtons(string pid, int tid,
            out List<byte> plus, out List<byte> minus)
        {
            plus = new List<byte>();
            minus = new List<byte>();
            try
            {
                foreach (byte b in DpiButtonPriority)
                {
                    if (!ClassifyDpiButton(pid, tid, b, plus, minus, 5)) continue;
                    if (plus.Count > 0 && minus.Count > 0) return true;
                }
                for (int i = 0x06; i <= 0x6F; i++)
                {
                    byte b = (byte)i;
                    if (IsStandardButtonNumber(b) || IsPriorityButton(b)) continue;
                    if (!ClassifyDpiButton(pid, tid, b, plus, minus, 1)) continue;
                    if (plus.Count > 0 && minus.Count > 0) return true;
                }
                return plus.Count > 0 || minus.Count > 0;
            }
            catch { return plus.Count > 0 || minus.Count > 0; }
        }

        private static readonly object MouseIndexGate = new object();

        private static readonly Dictionary<string, List<byte>> AllIndexCache =
            new Dictionary<string, List<byte>>(StringComparer.OrdinalIgnoreCase);

        public static List<byte> GetButtonIndices(string pid, int tid)
        {
            var found = new List<byte>();
            try
            {
                string key = (pid ?? string.Empty).Trim().ToUpperInvariant();
                lock (MouseIndexGate)
                {
                    List<byte> cached;
                    if (!string.IsNullOrEmpty(key) && AllIndexCache.TryGetValue(key, out cached))
                        return new List<byte>(cached);
                }

                var candidates = new List<byte>();
                for (int i = 0x01; i <= 0x2F; i++) candidates.Add((byte)i);
                foreach (byte b in DpiButtonPriority)
                    if (!candidates.Contains(b)) candidates.Add(b);

                for (int profile = 1; profile <= 5; profile++)
                {
                    foreach (byte b in candidates)
                    {
                        if (found.Contains(b)) continue;
                        int cat;
                        byte[] data;
                        byte[] raw;
                        if (TryGetButtonFunction(pid, tid, profile, b, false, out cat, out data, out raw))
                            found.Add(b);
                    }
                }
                found.Sort();
                if (found.Count > 0)
                {
                    lock (MouseIndexGate)
                    {
                        if (!string.IsNullOrEmpty(key)) AllIndexCache[key] = new List<byte>(found);
                    }
                }
            }
            catch { }
            return found;
        }

        public static void ClearMouseButtonIndexCache(string pid)
        {
            try
            {
                string key = (pid ?? string.Empty).Trim().ToUpperInvariant();
                lock (MouseIndexGate)
                {
                    if (!string.IsNullOrEmpty(key))
                    {
                        AllIndexCache.Remove(key);
                    }
                }
            }
            catch { }
        }

        public static bool TryGetButtonFunction(string pid, int tid, int profile, byte button,
            bool secondaryLayer, out int category, out byte[] data, out byte[] raw)
        {
            category = 0;
            data = null;
            raw = null;
            try
            {
                byte[] a = new byte[80];
                a[0] = (byte)Math.Max(1, Math.Min(5, profile));
                a[1] = button;
                a[2] = (byte)(secondaryLayer ? 1 : 0);
                if (Transact(pid, tid, 0x02, 0x8C, a, 3, out byte[] r) != OpResult.Ok) return false;
                raw = r;
                int cat = r[3];
                int len = r[4];
                if (cat < 0 || cat > 0x1F || len < 0 || len > 5) return false;
                byte[] d = new byte[len];
                if (len > 0) Buffer.BlockCopy(r, 5, d, 0, len);
                category = cat;
                data = d;
                return true;
            }
            catch { return false; }
        }

        public static bool TrySetButtonFunction(string pid, int tid, int profile, byte button,
            bool secondaryLayer, int category, byte[] data)
        {
            if (!DeviceSpecs.CanWrite(pid)) return false;
            try
            {
                byte[] a = new byte[80];
                a[0] = (byte)Math.Max(1, Math.Min(5, profile));
                a[1] = button;
                a[2] = (byte)(secondaryLayer ? 1 : 0);
                a[3] = (byte)(category & 0xFF);
                int len = data == null ? 0 : Math.Min(5, data.Length);
                a[4] = (byte)len;
                if (len > 0) Buffer.BlockCopy(data, 0, a, 5, len);
                if (Transact(pid, tid, 0x02, 0x0C, a, 0x0A, out byte[] ignored) != OpResult.Ok) return false;
                if (!TryGetButtonFunction(pid, tid, profile, button, secondaryLayer, out int rc, out byte[] rd, out byte[] raw)) return false;
                if (rc != category) return false;
                if ((rd == null ? 0 : rd.Length) != len) return false;
                for (int i = 0; i < len; i++)
                    if (rd[i] != data[i]) return false;
                return true;
            }
            catch { return false; }
        }

        public static bool TryApplyHandedness(string pid, int tid, bool leftHanded)
        {
            try
            {
                bool all = true;
                byte leftData = leftHanded ? (byte)0x02 : (byte)0x01;
                byte rightData = leftHanded ? (byte)0x01 : (byte)0x02;
                for (int profile = 1; profile <= ButtonProfileCount; profile++)
                {
                    if (!TrySetButtonFunction(pid, tid, profile, 0x01, false,
                        BtnFuncMouse, new byte[] { leftData })) all = false;
                    if (!TrySetButtonFunction(pid, tid, profile, 0x02, false,
                        BtnFuncMouse, new byte[] { rightData })) all = false;
                }
                return all;
            }
            catch { return false; }
        }

        public static bool TryLedBrightness(string pid, int tid, byte led, byte level)
        {
            if (!DeviceSpecs.CanWriteLighting(pid)) return false;
            try
            {
                byte[] a = new byte[80];
                a[0] = StorePersist;
                a[1] = led;
                a[2] = level;
                byte[] s = new byte[80];
                s[0] = StorePersist;
                s[1] = led;
                s[2] = level;
                if (TryOrdered(pid, "LEDBRIGHT",
                    () => Transact(pid, tid, 0x0F, 0x04, a, 3, out byte[] ia) == OpResult.Ok,
                    () => Transact(pid, tid, 0x03, 0x03, s, 3, out byte[] is_) == OpResult.Ok)) return true;
                return false;
            }
            catch { return false; }
        }

    }

    public enum TrackingMode
    {
        Off = 0,
        Smart = 1,
        Asymmetric = 2
    }

    public sealed class CalibrationState
    {
        public byte Param0;
        public byte Param1;
        public byte Param2;
        public byte Param7;

        public bool IsEmpty
        {
            get { return Param0 == 0 && Param1 == 0 && Param7 == 0; }
        }
    }

    public static partial class MouseProtocol
    {
        private const byte CalClass = 0x0B;
        private const byte CalSetMode = 0x03;
        private const byte CalGet = 0x85;
        private const byte CalSmart = 0x0B;

        private const byte TrackingParam = 0x01;
        private const byte LandingParam = 0x02;
        private const byte ArmParam = 0x04;

        public const int MinTrackingLevel = 0;
        public const int MaxTrackingLevel = 2;

        public static bool TryGetCalibration(string pid, int tid, out CalibrationState state)
        {
            state = null;
            try
            {
                byte[] args = new byte[11];
                args[0] = 0x00;
                args[1] = 0x04;

                byte[] resp;
                if (Transact(pid, tid, CalClass, CalGet, args, 0x0B, out resp) != OpResult.Ok) return false;
                if (resp == null || resp.Length < 11) return false;

                state = new CalibrationState
                {
                    Param0 = resp[2],
                    Param1 = resp[3],
                    Param2 = resp[4],
                    Param7 = resp[10]
                };
                return true;
            }
            catch
            {
                state = null;
                return false;
            }
        }

        public static OpResult TrySetCalibrationMode(string pid, int tid, bool enable)
        {
            if (!DeviceSpecs.CanWrite(pid)) return OpResult.NotSupported;
            try
            {
                byte[] args = new byte[3];
                args[0] = StorePersist;
                args[1] = 0x04;
                args[2] = enable ? (byte)0x01 : (byte)0x00;

                byte[] resp;
                return Transact(pid, tid, CalClass, CalSetMode, args, 3, out resp);
            }
            catch { return OpResult.Failed; }
        }

        public static OpResult TrySetSmartTracking(string pid, int tid, int level)
        {
            if (!DeviceSpecs.CanWrite(pid)) return OpResult.NotSupported;
            try
            {
                TrySetCalibrationMode(pid, tid, true);
                return WriteSmart(pid, tid, TrackingParam, ClampTrackingLevel(level));
            }
            catch { return OpResult.Failed; }
        }

        public static OpResult TrySetAsymmetricTracking(string pid, int tid, int liftLevel, int landingLevel)
        {
            if (!DeviceSpecs.CanWrite(pid)) return OpResult.NotSupported;
            try
            {
                TrySetCalibrationMode(pid, tid, true);

                int lift = ClampTrackingLevel(liftLevel);
                int landing = ClampTrackingLevel(landingLevel);

                OpResult liftResult = WriteSmart(pid, tid, TrackingParam, lift);

                WriteSmart(pid, tid, ArmParam, 0x01);
                OpResult landingResult = WriteSmart(pid, tid, LandingParam, landing);
                if (landingResult != OpResult.Ok)
                {
                    WriteSmart(pid, tid, ArmParam, 0x00);
                    landingResult = WriteSmart(pid, tid, LandingParam, landing);
                }

                if (landingResult == OpResult.Ok) return OpResult.Ok;
                if (liftResult == OpResult.NotSupported && landingResult == OpResult.NotSupported)
                    return OpResult.NotSupported;
                return landingResult != OpResult.Failed ? landingResult : liftResult;
            }
            catch { return OpResult.Failed; }
        }

        public static OpResult TryResetCalibration(string pid, int tid)
        {
            return TrySetCalibrationMode(pid, tid, false);
        }

        private static OpResult WriteSmart(string pid, int tid, byte parameter, int value)
        {
            try
            {
                byte[] args = new byte[4];
                args[0] = StorePersist;
                args[1] = 0x04;
                args[2] = parameter;
                args[3] = (byte)value;

                byte[] resp;
                return Transact(pid, tid, CalClass, CalSmart, args, 4, out resp);
            }
            catch { return OpResult.Failed; }
        }

        internal static int ClampTrackingLevel(int level)
        {
            if (level < MinTrackingLevel) return MinTrackingLevel;
            if (level > MaxTrackingLevel) return MaxTrackingLevel;
            return level;
        }
    }

    public static class CalibrationService
    {
        public static bool IsSupported(string pid)
        {
            try
            {
                DeviceSpec spec = DeviceSpecs.Get(pid);
                if (spec == null) return false;
                if (spec.Calibration != null) return spec.Calibration.Smart;
                return DeviceSpecs.Has(pid) && spec.MaxDpi >= 16000;
            }
            catch { return false; }
        }

        public static bool SupportsAsymmetric(string pid)
        {
            try
            {
                DeviceSpec spec = DeviceSpecs.Get(pid);
                return spec != null && spec.Calibration != null && spec.Calibration.Smart && spec.Calibration.Asymmetric;
            }
            catch { return false; }
        }

        public static bool TryRead(string pid, int tid, out CalibrationState state)
        {
            return MouseProtocol.TryGetCalibration(pid, tid, out state);
        }

        public static OpResult Apply(string pid, int tid, TrackingMode mode, int level, int landing, out bool verified)
        {
            verified = false;
            try
            {
                DeviceSpec spec = DeviceSpecs.Get(pid);
                if (!IsSupported(pid))
                    return OpResult.NotSupported;
                if (!DeviceSpecs.CanWrite(pid))
                    return OpResult.NotSupported;

                bool asymmetric = spec.Calibration != null && spec.Calibration.Asymmetric;
                if (mode == TrackingMode.Asymmetric && !asymmetric)
                    mode = TrackingMode.Smart;

                OpResult result;
                if (mode == TrackingMode.Off)
                {
                    result = MouseProtocol.TryResetCalibration(pid, tid);
                    return result;
                }

                if (mode == TrackingMode.Asymmetric)
                    result = MouseProtocol.TrySetAsymmetricTracking(pid, tid, level, landing);
                else
                    result = MouseProtocol.TrySetSmartTracking(pid, tid, level);

                CalibrationState state;
                if (MouseProtocol.TryGetCalibration(pid, tid, out state) && !state.IsEmpty)
                {
                    verified = mode == TrackingMode.Asymmetric
                        ? state.Param2 == 0x02
                        : state.Param2 == 0x01;
                }
                return result;
            }
            catch { return OpResult.Failed; }
        }
    }
}

