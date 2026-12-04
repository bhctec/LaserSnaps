using System;
using System.Collections.Generic;
using System.Text;
using LaserSnaps.Models;
using LaserSnaps.Services.Device;

namespace LaserSnaps.Services.Input
{
    public static class ButtonReport
    {
        private static readonly object Gate = new object();
        private static string _pid = string.Empty;
        private static string _model = string.Empty;
        private static string _firmware = string.Empty;
        private static string _functions = string.Empty;
        private static bool _hardwareOk;
        private static int _hwDpi;
        private static int _hwHz;
        private static int _hwStages;
        private static int _hwActive;
        private static DeviceSpec _spec;
        private static Dictionary<string, string> _map;

        public static void Capture(string pid, UsbDevice device, DeviceSpec spec,
            IDictionary<string, string> map)
        {
            try
            {
                lock (Gate)
                {
                    _pid = pid ?? string.Empty;
                    _model = device != null ? device.GuessModel ?? string.Empty : string.Empty;
                    _firmware = device != null ? device.Firmware ?? string.Empty : string.Empty;
                    _functions = device != null ? device.Functions ?? string.Empty : string.Empty;
                    _hardwareOk = device != null && device.HardwareOk;
                    _hwDpi = device != null ? device.HwDpi : 0;
                    _hwHz = device != null ? device.HwHz : 0;
                    _hwStages = device != null && device.HwStages != null ? device.HwStages.Count : 0;
                    _hwActive = device != null ? device.HwActive : 0;
                    _spec = spec;
                    _map = map == null
                        ? null
                        : new Dictionary<string, string>(map, StringComparer.OrdinalIgnoreCase);
                }
            }
            catch { }
        }

        public static string Build()
        {
            var sb = new StringBuilder(2048);
            try
            {
                string pid, model, firmware, functions;
                bool hardwareOk;
                int hwDpi, hwHz, hwStages, hwActive;
                DeviceSpec spec;
                Dictionary<string, string> map;
                lock (Gate)
                {
                    pid = _pid;
                    model = _model;
                    firmware = _firmware;
                    functions = _functions;
                    hardwareOk = _hardwareOk;
                    hwDpi = _hwDpi;
                    hwHz = _hwHz;
                    hwStages = _hwStages;
                    hwActive = _hwActive;
                    spec = _spec;
                    map = _map;
                }

                sb.AppendLine("[Button report]");
                sb.Append("report.pid = ").AppendLine(pid);
                sb.Append("report.known = ").AppendLine(DeviceSpecs.Has(pid) ? "yes" : "no");
                sb.Append("device.model = ").AppendLine(SpecModel(spec, model));
                sb.Append("device.firmware = ").AppendLine(firmware);
                sb.Append("device.functions = ").AppendLine(functions);
                sb.Append("device.hardware_ok = ").AppendLine(hardwareOk ? "yes" : "no");
                sb.Append("device.hw_dpi = ").AppendLine(hwDpi.ToString());
                sb.Append("device.hw_hz = ").AppendLine(hwHz.ToString());
                sb.Append("device.hw_stages = ").AppendLine(hwStages.ToString());
                sb.Append("device.hw_active = ").AppendLine(hwActive.ToString());

                if (spec == null)
                {
                    sb.AppendLine("spec.state = none");
                    return sb.ToString();
                }

                sb.Append("spec.verified = ").AppendLine(spec.Verified ? "yes" : "no");
                sb.Append("spec.write = ").AppendLine(DeviceSpecs.CanWrite(pid) ? "yes" : "no");
                sb.Append("spec.write.lighting = ")
                  .AppendLine(DeviceSpecs.CanWriteLighting(pid) ? "yes" : "no");
                sb.Append("spec.maxdpi = ").AppendLine(spec.MaxDpi.ToString());
                sb.Append("spec.tid = ").AppendLine("0x" + spec.Tid.ToString("X2"));
                sb.Append("spec.polling = ").AppendLine(Polling(spec));
                sb.Append("spec.buttons = ")
                  .AppendLine(spec.ButtonIds == null ? "0" : spec.ButtonIds.Count.ToString());
                sb.Append("spec.ids = ").AppendLine(Join(spec.ButtonIds));
                sb.Append("spec.layout = ")
                  .AppendLine(spec.Physical == null ? "0" : spec.Physical.Count.ToString());

                Layout(sb, pid, firmware, spec);
                Assignments(sb, spec, map);
                UiList(sb, spec);
                sb.Append("hook.installed = ")
                  .AppendLine(ButtonRemapService.HookInstalled ? "yes" : "no");
                sb.Append("hook.blocked = ").AppendLine(ButtonRemapService.BlockedList);
                sb.Append("trace.enabled = ")
                  .AppendLine(ProtocolTrace.Enabled ? "yes" : "no");
                sb.Append("trace.records = ").AppendLine(ProtocolTrace.Count.ToString());
            }
            catch (Exception ex)
            {
                try { sb.Append("report.error = ").AppendLine(ex.GetType().Name); } catch { }
            }
            string result;
            try
            {
                result = sb.ToString();
                if (result.Length == 0) result = "[Button report]\nreport.state = empty\n";
            }
            catch { result = "[Button report]\nreport.state = empty\n"; }
            return result;
        }

        private static string SpecModel(DeviceSpec spec, string model)
        {
            try
            {
                if (spec != null && !string.IsNullOrEmpty(spec.Model)) return spec.Model;
            }
            catch { }
            return model;
        }

        private static string Polling(DeviceSpec spec)
        {
            try
            {
                var sb = new StringBuilder(32);
                sb.Append(spec.PollV2 ? "v2" : "v1");
                sb.Append(' ').Append(spec.HasPolling ? "yes" : "no");
                sb.Append(' ').Append(Join(spec.Hz));
                return sb.ToString();
            }
            catch { return string.Empty; }
        }

        private static void Layout(StringBuilder sb, string pid, string firmware, DeviceSpec spec)
        {
            try
            {
                Dictionary<byte, string> learned = null;
                try { learned = PhysicalMapStore.Load(pid, firmware); } catch { }

                var indices = new List<int>();
                if (spec.Physical != null)
                    foreach (byte b in spec.Physical.Keys) indices.Add(b);
                if (learned != null)
                    foreach (byte b in learned.Keys) indices.Add(b);
                indices.Sort();

                int last = -1;
                foreach (int i in indices)
                {
                    if (i == last) continue;
                    last = i;
                    string id = null;
                    bool stat = false;
                    bool learn = false;
                    if (spec.Physical != null)
                    {
                        string s;
                        if (spec.Physical.TryGetValue((byte)i, out s)) { id = s; stat = true; }
                    }
                    if (learned != null)
                    {
                        string l;
                        if (learned.TryGetValue((byte)i, out l))
                        {
                            learn = true;
                            if (string.IsNullOrEmpty(id)) id = l;
                        }
                    }
                    sb.Append("layout.").Append(i.ToString("X2")).Append(" = ")
                      .Append(string.IsNullOrEmpty(id) ? "?" : id)
                      .Append(stat && learn ? " [static+learned]"
                          : stat ? " [static]" : " [learned]")
                      .AppendLine();
                }
            }
            catch { }
        }

        private static void Assignments(StringBuilder sb, DeviceSpec spec,
            Dictionary<string, string> map)
        {
            try
            {
                var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (spec.ButtonIds != null)
                    foreach (string id in spec.ButtonIds) declared.Add(id);

                foreach (string id in MouseButtons.Order)
                {
                    string action = string.Empty;
                    bool has = map != null && map.TryGetValue(id, out action);
                    if (!declared.Contains(id))
                    {
                        if (has && !IsFactory(id, action))
                            sb.Append("stale.").Append(id).Append(" = ").AppendLine(action);
                        continue;
                    }
                    if (!has)
                    {
                        sb.Append("assign.").Append(id).AppendLine(" = missing");
                        continue;
                    }
                    sb.Append("assign.").Append(id).Append(" = ").Append(action)
                      .AppendLine(IsFactory(id, action) ? " (default)" : " (changed)");
                }
            }
            catch { }
        }

        private static void UiList(StringBuilder sb, DeviceSpec spec)
        {
            try
            {
                var effective = MouseButtons.EffectiveButtons(spec.ButtonIds);
                sb.Append("ui.ids = ").AppendLine(Join(effective));

                var hidden = new List<string>();
                if (spec.ButtonIds != null)
                {
                    foreach (string id in spec.ButtonIds)
                        if (!effective.Contains(id)) hidden.Add(id);
                }
                if (hidden.Count > 0)
                    sb.Append("ui.hidden = ").AppendLine(Join(hidden));
            }
            catch { }
        }

        private static bool IsFactory(string id, string action)
        {
            try
            {
                return string.Equals(MouseButtons.FactoryAction(id),
                    MouseButtons.NormalizeAction(action), StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static string Join(IList<string> ids)
        {
            try
            {
                if (ids == null || ids.Count == 0) return string.Empty;
                var sb = new StringBuilder(64);
                for (int i = 0; i < ids.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(ids[i]);
                }
                return sb.ToString();
            }
            catch { return string.Empty; }
        }

        private static string Join(int[] values)
        {
            try
            {
                if (values == null || values.Length == 0) return string.Empty;
                return string.Join("/", Array.ConvertAll(values, v => v.ToString()));
            }
            catch { return string.Empty; }
        }
    }
}
