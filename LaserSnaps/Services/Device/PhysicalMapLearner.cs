using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using LaserSnaps.Services.Input;

namespace LaserSnaps.Services.Device
{
    internal static class PhysicalMapLearner
    {
        private static readonly object Gate = new object();
        private static readonly HashSet<string> Busy =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Settled =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> TableDumped =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static readonly byte[] ExtraIndices = { 0x60, 0x6A };

        private static bool Declares(DeviceSpec spec, string id)
        {
            try
            {
                if (spec == null) return false;
                if (spec.ButtonIds != null)
                {
                    foreach (string b in spec.ButtonIds)
                        if (string.Equals(b, id, StringComparison.OrdinalIgnoreCase)) return true;
                }
                if (spec.SlotMap != null)
                {
                    foreach (var kv in spec.SlotMap)
                        if (string.Equals(kv.Key, id, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
            return false;
        }

        private static bool StaticHasTop(DeviceSpec spec)
        {
            try
            {
                if (spec == null || spec.Physical == null) return false;
                foreach (var kv in spec.Physical)
                {
                    if (string.Equals(kv.Value, MouseButtons.DpiPlus, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(kv.Value, MouseButtons.DpiMinus, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(kv.Value, MouseButtons.DpiTop, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(kv.Value, MouseButtons.ProfileBottom, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch { }
            return false;
        }

        public static void Ensure(string pid, int tid, string firmware)
        {
            try
            {
                if (string.IsNullOrEmpty(pid)) return;
                var spec = DeviceSpecs.Get(pid);
                if (spec == null) return;
                ButtonDiagnostics.Begin(pid);
                ButtonDiagnostics.Set("Device.Model", spec.Model);
                ButtonDiagnostics.Set("Device.Firmware", firmware ?? string.Empty);
                if (StaticHasTop(spec)) return;
                if (PhysicalMapStore.HasTop(pid)) return;
                lock (Gate)
                {
                    if (Settled.Contains(pid)) return;
                }

                bool dual = Declares(spec, MouseButtons.DpiPlus)
                    && Declares(spec, MouseButtons.DpiMinus);
                bool single = Declares(spec, MouseButtons.DpiTop);
                bool plusOnly = Declares(spec, MouseButtons.DpiPlus) && !dual;
                bool wantsProfile = Declares(spec, MouseButtons.ProfileBottom);
                if (!dual && !single && !plusOnly && !wantsProfile) return;

                lock (Gate)
                {
                    if (!Busy.Add(pid)) return;
                }
                try
                {
                    Learn(pid, tid, firmware ?? string.Empty, spec,
                        dual, single, plusOnly, wantsProfile);
                }
                finally
                {
                    lock (Gate)
                    {
                        Busy.Remove(pid);
                        if (Readable(pid, tid)) Settled.Add(pid);
                    }
                }
            }
            catch { }
        }

        public static void DumpTable(string pid, int tid)
        {
            try
            {
                if (string.IsNullOrEmpty(pid)) return;
                lock (Gate)
                {
                    if (!TableDumped.Add(pid)) return;
                }
                LogTable(pid, tid);
            }
            catch { }
        }

        public static void EnsureAsync(string pid, int tid, string firmware)
        {
            try
            {
                if (string.IsNullOrEmpty(pid)) return;
                Task.Run(() => { try { Ensure(pid, tid, firmware); } catch { } });
            }
            catch { }
        }

        private static void Learn(string pid, int tid, string firmware, DeviceSpec spec,
            bool dual, bool single, bool plusOnly, bool wantsProfile)
        {
            var found = new Dictionary<byte, string>();
            var dpi = new List<byte>();
            var profile = new List<byte>();
            string learnedBy = null;
            try
            {
                List<byte> plus;
                List<byte> minus;
                if (MouseProtocol.TryFindDpiSwitchButtons(pid, tid, out plus, out minus))
                {
                    foreach (byte b in plus) if (!dpi.Contains(b)) dpi.Add(b);
                    foreach (byte b in minus) if (!dpi.Contains(b)) dpi.Add(b);
                    if (dual)
                    {
                        foreach (byte b in plus)
                            if (!found.ContainsKey(b)) found[b] = MouseButtons.DpiPlus;
                        foreach (byte b in minus)
                            if (!found.ContainsKey(b)) found[b] = MouseButtons.DpiMinus;
                    }
                    else if (single && dpi.Count == 1)
                    {
                        found[dpi[0]] = MouseButtons.DpiTop;
                        learnedBy = "dpi";
                    }
                    else if (plusOnly && dpi.Count == 1)
                    {
                        found[dpi[0]] = MouseButtons.DpiPlus;
                        learnedBy = "dpi";
                    }
                }

                profile = CategoryIndices(pid, tid, MouseProtocol.BtnFuncProfileSwitch);

                if (wantsProfile && profile.Count == 1 && !found.ContainsKey(profile[0]))
                    found[profile[0]] = MouseButtons.ProfileBottom;

                bool singleKey = single && !Has(found, MouseButtons.DpiTop);
                bool plusKey = plusOnly && !Has(found, MouseButtons.DpiPlus);
                if (singleKey || plusKey)
                {
                    string id = singleKey ? MouseButtons.DpiTop : MouseButtons.DpiPlus;

                    var free = new List<byte>();
                    foreach (byte b in profile)
                        if (!found.ContainsKey(b)) free.Add(b);
                    if (free.Count == 1)
                    {
                        found[free[0]] = id;
                        learnedBy = "profile";
                    }
                    else
                    {
                        var dpiRows = CategoryIndices(pid, tid, MouseProtocol.BtnFuncDpiSwitch);
                        var rows = new List<byte>();
                        foreach (byte b in dpiRows)
                            if (!found.ContainsKey(b)) rows.Add(b);
                        if (rows.Count == 1)
                        {
                            found[rows[0]] = id;
                            learnedBy = "dpi_row";
                        }
                        else
                        {
                            var extras = UnclaimedIndices(pid, tid, found);
                            if (extras.Count == 1)
                            {
                                found[extras[0]] = id;
                                learnedBy = "index_table";
                            }
                            else if (extras.Count > 1)
                            {
                                try
                                {
                                    DiagnosticLog.Info("physical.learn_ambiguous " + pid
                                        + " " + Join(extras));
                                }
                                catch { }
                                ButtonDiagnostics.Set("Learn.Ambiguous", Join(extras));
                                ButtonDiagnostics.Issue(id + ".ambiguous_index " + Join(extras));
                            }
                        }
                    }
                }

                try
                {
                    DiagnosticLog.Info("physical.probe " + pid
                        + " dpi=" + Join(dpi) + " profile=" + Join(profile));
                    if (!string.IsNullOrEmpty(learnedBy))
                    {
                        foreach (var kv in found)
                        {
                            if (string.Equals(kv.Value, MouseButtons.DpiPlus,
                                    StringComparison.OrdinalIgnoreCase)
                                || string.Equals(kv.Value, MouseButtons.DpiTop,
                                    StringComparison.OrdinalIgnoreCase))
                            {
                                DiagnosticLog.Info("physical.learn_kind " + pid
                                    + " " + kv.Value + "=0x" + kv.Key.ToString("X2")
                                    + " " + learnedBy);
                            }
                        }
                    }
                    LogTable(pid, tid);
                }
                catch { }
            }
            catch { }

            if (found.Count == 0)
            {
                try { DiagnosticLog.Info("physical.learn_empty " + pid); } catch { }
                ButtonDiagnostics.Set("Learn.Rule", "none");
                MarkDeclared(spec, found);
                return;
            }

            bool complete = true;
            foreach (string id in new[]
            {
                MouseButtons.DpiPlus, MouseButtons.DpiMinus,
                MouseButtons.DpiTop, MouseButtons.ProfileBottom
            })
            {
                if (!Declares(spec, id)) continue;
                if (!Has(found, id)) complete = false;
            }
            string rule = learnedBy;
            if (string.IsNullOrEmpty(rule))
            {
                if (Has(found, MouseButtons.ProfileBottom)) rule = "profile";
                else if (Has(found, MouseButtons.DpiPlus) || Has(found, MouseButtons.DpiMinus))
                    rule = "dpi";
                else rule = "none";
            }
            ButtonDiagnostics.Set("Learn.Rule", rule);
            foreach (var kv in found)
                ButtonDiagnostics.Set("Learn." + kv.Value, "0x" + kv.Key.ToString("X2"));
            MarkDeclared(spec, found);
            PhysicalMapStore.Save(pid, firmware, found, complete);
        }

        private static void MarkDeclared(DeviceSpec spec, Dictionary<byte, string> found)
        {
            try
            {
                foreach (string id in new[]
                {
                    MouseButtons.DpiPlus, MouseButtons.DpiMinus,
                    MouseButtons.DpiTop, MouseButtons.ProfileBottom
                })
                {
                    if (!Declares(spec, id)) continue;
                    string issue = id + ".no_index";
                    if (Has(found, id))
                        ButtonDiagnostics.ClearIssue(issue);
                    else
                        ButtonDiagnostics.Issue(issue);
                }
            }
            catch { }
        }

        private static List<byte> UnclaimedIndices(string pid, int tid,
            Dictionary<byte, string> found)
        {
            var list = new List<byte>();
            try
            {
                foreach (byte b in MouseProtocol.GetButtonIndices(pid, tid))
                {
                    if (MouseProtocol.IsStandardButtonNumber(b)) continue;
                    if (found != null && found.ContainsKey(b)) continue;
                    list.Add(b);
                }
            }
            catch { }
            return list;
        }

        private static void LogTable(string pid, int tid)
        {
            try
            {
                var parts = new List<string>();
                var candidates = new List<byte>();
                for (int i = 0x01; i <= 0x2F; i++) candidates.Add((byte)i);
                foreach (byte b in ExtraIndices)
                    if (!candidates.Contains(b)) candidates.Add(b);
                foreach (byte b in candidates)
                {
                    int cat;
                    byte[] data;
                    byte[] raw;
                    if (!MouseProtocol.TryGetButtonFunction(pid, tid, 1, b, false,
                        out cat, out data, out raw))
                        continue;
                    string d = "-";
                    if (data != null && data.Length > 0)
                    {
                        var bytes = new string[data.Length];
                        for (int i = 0; i < data.Length; i++)
                            bytes[i] = data[i].ToString("X2");
                        d = string.Join(".", bytes);
                    }
                    parts.Add(b.ToString("X2") + ":" + cat.ToString("X2") + "/" + d);
                    if (parts.Count >= 64) break;
                }
                string text = parts.Count == 0 ? "-" : string.Join(",", parts.ToArray());
                DiagnosticLog.Info("physical.table " + pid + " " + text);
                ButtonDiagnostics.Set("Learn.Table", text);
            }
            catch { }
        }

        private static bool Has(Dictionary<byte, string> found, string id)
        {
            try
            {
                foreach (var kv in found)
                {
                    if (string.Equals(kv.Value, id, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch { }
            return false;
        }

        private static string Join(List<byte> values)
        {
            try
            {
                if (values == null || values.Count == 0) return "-";
                return string.Join(",", values.ConvertAll(
                    v => "0x" + v.ToString("X2")).ToArray());
            }
            catch { return "-"; }
        }

        private static List<byte> CategoryIndices(string pid, int tid, byte want)
        {
            var list = new List<byte>();
            try
            {
                var candidates = new List<byte>(ExtraIndices);
                for (int i = 0x06; i <= 0x2F; i++)
                {
                    byte b = (byte)i;
                    if (!candidates.Contains(b)) candidates.Add(b);
                }
                foreach (byte b in candidates)
                {
                    if (IsCategory(pid, tid, b, want) && !list.Contains(b)) list.Add(b);
                }
            }
            catch { }
            return list;
        }

        private static bool Readable(string pid, int tid)
        {
            try
            {
                int cat;
                byte[] data;
                byte[] raw;
                return MouseProtocol.TryGetButtonFunction(pid, tid, 1, 0x03, false,
                    out cat, out data, out raw);
            }
            catch { return false; }
        }

        private static bool IsCategory(string pid, int tid, byte button, byte want)
        {
            try
            {
                int cat;
                byte[] data;
                byte[] raw;
                if (!MouseProtocol.TryGetButtonFunction(pid, tid, 1, button, false,
                    out cat, out data, out raw))
                    return false;
                return cat == want;
            }
            catch { return false; }
        }
    }
}


