using System;
using System.Collections.Generic;
using System.Globalization;
using System.Management;
using System.Text.RegularExpressions;
using LaserSnaps.Models;

namespace LaserSnaps.Services.Device
{
    public static class UsbIds
    {
        public const string Vendor = "1532";
        public const ushort VendorValue = 0x1532;
        public const string VendorTag = "VID_" + Vendor;
    }

    public static class UsbDeviceService
    {
        private const int MaxDevices = 64;

        private static readonly Regex VidPidRegex = new Regex(
            @"VID_([0-9A-Fa-f]{4}).*?PID_([0-9A-Fa-f]{4})",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex MiRegex = new Regex(
            @"MI_([0-9A-Fa-f]{2})",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private sealed class RawRow
        {
            public string Name = string.Empty;
            public string DeviceId = string.Empty;
            public string Manufacturer = string.Empty;
            public string Status = string.Empty;
            public string Pid = string.Empty;
            public string Mi = string.Empty;
            public string Address = string.Empty;
        }

        public static List<UsbDevice> GetDevices()
        {
            var rows = QueryRows();
            var grouped = GroupByPhysicalDevice(rows);
            try { MergeHidDevices(grouped); } catch { }
            grouped.Sort(Compare);

            if (grouped.Count > MaxDevices)
            {
                try { grouped.RemoveRange(MaxDevices, grouped.Count - MaxDevices); } catch { }
            }
            return grouped;
        }

        private static void MergeHidDevices(List<UsbDevice> list)
        {
            try
            {
                if (list == null) return;
                var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var dev in list)
                {
                    if (!string.IsNullOrEmpty(dev.Pid)) have.Add(dev.Pid);
                }
                List<HidTransport.HidDeviceInfo> found = null;
                try { found = HidTransport.GetVendorDevices(UsbIds.VendorValue); } catch { }
                if (found == null) return;
                foreach (var h in found)
                {
                    try
                    {
                        if (h == null || string.IsNullOrEmpty(h.Pid)) continue;
                        if (have.Contains(h.Pid)) continue;
                        string name = string.IsNullOrEmpty(h.Product) ? "USB device" : h.Product;
                        string mfr = string.IsNullOrEmpty(h.Manufacturer) ? "Unknown" : h.Manufacturer;
                        list.Add(new UsbDevice
                        {
                            Name = name,
                            DeviceId = string.Empty,
                            Manufacturer = mfr,
                            Status = string.Empty,
                            Vid = UsbIds.Vendor,
                            Pid = h.Pid,
                            Address = HidTransport.ExtractPathAddress(h.Path),
                            Interface = "HID",
                            GuessModel = DeviceSpecs.Get(h.Pid).Model,
                            IsMouse = DeviceSpecs.Has(h.Pid) || (IsHidMouse(name) && !IsKeyboardDevice(name)),
                            FunctionCount = 1,
                            Functions = string.Empty
                        });
                        have.Add(h.Pid);
                    }
                    catch { continue; }
                }
            }
            catch { }
        }

        private static bool IsHidMouse(string name)
        {
            return ContainsAny(name, "MOUSE", "MICE", "POINTER");
        }

        private static List<RawRow> QueryRows()
        {
            var rows = new List<RawRow>(16);
            try
            {
                var options = new EnumerationOptions
                {
                    ReturnImmediately = true,
                    Rewindable = false,
                    Timeout = TimeSpan.FromSeconds(8)
                };
                const string query =
                    "SELECT Name, DeviceID, Manufacturer, Status FROM Win32_PnPEntity WHERE PNPDeviceID LIKE '%" + UsbIds.VendorTag + "%'";
                using (var searcher = new ManagementObjectSearcher("root\\CIMV2", query, options))
                using (var results = searcher.Get())
                {
                    foreach (ManagementObject mo in results)
                    {
                        try
                        {
                            var row = FromObject(mo);
                            if (row != null) rows.Add(row);
                        }
                        catch { continue; }
                        finally { try { ((IDisposable)mo).Dispose(); } catch { } }
                    }
                }
            }
            catch { }
            return rows;
        }

        private static List<UsbDevice> GroupByPhysicalDevice(List<RawRow> rows)
        {
            var byKey = new Dictionary<string, List<RawRow>>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {

                string key;
                if (!string.IsNullOrEmpty(row.Address)) key = "ADDR:" + row.Address;
                else if (!string.IsNullOrEmpty(row.Pid)) key = "PID:" + row.Pid;
                else key = "RAW:" + row.DeviceId;
                if (!byKey.TryGetValue(key, out var bucket))
                {
                    bucket = new List<RawRow>(4);
                    byKey[key] = bucket;
                }
                bucket.Add(row);
            }
            var list = new List<UsbDevice>(byKey.Count);
            foreach (var bucket in byKey.Values)
            {
                var dev = MergeBucket(bucket);
                if (dev != null) list.Add(dev);
            }
            return list;
        }

        private static UsbDevice MergeBucket(List<RawRow> bucket)
        {
            if (bucket == null || bucket.Count == 0) return null;
            RawRow rep = PickRepresentative(bucket);
            string pid = rep.Pid;
            bool isMouse = DeviceSpecs.Has(pid);
            bool anyOk = false;
            var mis = new List<string>();
            foreach (var r in bucket)
            {
                if (!isMouse && IsMouseDevice(r.Name + " " + r.DeviceId) && !IsKeyboardDevice(r.Name + " " + r.DeviceId)) isMouse = true;
                if (r.Status == "OK") anyOk = true;
                if (!string.IsNullOrEmpty(r.Mi) && !mis.Contains(r.Mi)) mis.Add(r.Mi);
            }
            mis.Sort(StringComparer.Ordinal);
            return new UsbDevice
            {
                Name = string.IsNullOrEmpty(rep.Name) ? "USB device" : rep.Name,
                DeviceId = rep.DeviceId,
                Manufacturer = string.IsNullOrEmpty(rep.Manufacturer) ? "Unknown" : rep.Manufacturer,
                Status = anyOk ? "OK" : rep.Status,
                Vid = UsbIds.Vendor,
                Pid = pid,
                Address = rep.Address,
                Interface = bucket.Count > 1 ? ("USB (" + bucket.Count + " functions)") : "USB",
                GuessModel = DeviceSpecs.Get(pid).Model,
                IsMouse = isMouse,
                FunctionCount = bucket.Count,
                Functions = mis.Count > 0 ? string.Join(", ", mis.ToArray()) : string.Empty
            };
        }

        private static RawRow PickRepresentative(List<RawRow> bucket)
        {
            foreach (var r in bucket)
                if (r.Mi == "00" && r.DeviceId.StartsWith("USB", StringComparison.OrdinalIgnoreCase)) return r;
            foreach (var r in bucket)
                if (r.Mi == "00" && !IsKeyboardDevice(r.Name + " " + r.DeviceId)) return r;
            foreach (var r in bucket)
                if (string.IsNullOrEmpty(r.Mi)) return r;
            foreach (var r in bucket)
                if (!IsKeyboardDevice(r.Name + " " + r.DeviceId)) return r;
            return bucket[0];
        }

        private static int Compare(UsbDevice a, UsbDevice b)
        {
            int c = Rank(a).CompareTo(Rank(b));
            if (c != 0) return c;
            c = b.IsMouse.CompareTo(a.IsMouse);
            if (c != 0) return c;
            return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        }

        private static int Rank(UsbDevice d)
        {
            try
            {
                if (d != null && !string.IsNullOrEmpty(d.Pid))
                {
                    DeviceSpec spec = DeviceSpecs.Get(d.Pid);
                    if (spec != null) return spec.Order;
                }
            }
            catch { }
            return int.MaxValue;
        }

        private static RawRow FromObject(ManagementObject mo)
        {
            string devId = Clean(mo["DeviceID"], 256);
            if (string.IsNullOrEmpty(devId)) return null;
            return new RawRow
            {
                Name = Clean(mo["Name"], 128),
                DeviceId = devId,
                Manufacturer = Clean(mo["Manufacturer"], 64),
                Status = Clean(mo["Status"], 32),
                Pid = ParsePid(devId),
                Mi = ParseMi(devId),
                Address = ReadContainerId(devId)
            };
        }

        private const string EnumRoot = @"SYSTEM\CurrentControlSet\Enum\";

        private static string ReadContainerId(string deviceId)
        {
            try
            {
                if (string.IsNullOrEmpty(deviceId)) return string.Empty;
                using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(EnumRoot + deviceId))
                {
                    if (key == null) return string.Empty;
                    object value = key.GetValue("ContainerID");
                    return value == null ? string.Empty : Convert.ToString(value, CultureInfo.InvariantCulture);
                }
            }
            catch { return string.Empty; }
        }

        private static string ParsePid(string devId)
        {
            if (string.IsNullOrEmpty(devId)) return string.Empty;
            var m = VidPidRegex.Match(devId);
            if (!m.Success) return string.Empty;
            string pid = m.Groups[2].Value.ToUpperInvariant();
            return IsHex(pid) ? pid : string.Empty;
        }

        private static string ParseMi(string devId)
        {
            if (string.IsNullOrEmpty(devId)) return string.Empty;
            var m = MiRegex.Match(devId);
            return m.Success ? m.Groups[1].Value.ToUpperInvariant() : string.Empty;
        }

        private static bool IsMouseDevice(string haystack)
        {
            return ContainsAny(haystack, "MOUSE", "MICE", "HID", "POINTER");
        }

        private static bool IsKeyboardDevice(string name)
        {
            return ContainsAny(name, "KEYBOARD", "KLAVYE", "KBD", "CLAVIER", "TASTATUR", "TECLADO");
        }

        private static bool ContainsAny(string value, params string[] terms)
        {
            try
            {
                string upper = (value ?? string.Empty).ToUpperInvariant();
                foreach (string term in terms)
                    if (upper.Contains(term)) return true;
            }
            catch { }
            return false;
        }

        private static string Clean(object value, int maxLen)
        {
            if (value == null) return string.Empty;
            string s = (value.ToString() ?? string.Empty).Trim();
            if (s.Length > maxLen) s = s.Substring(0, maxLen);
            var chars = s.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (char.IsControl(chars[i])) chars[i] = ' ';
            return new string(chars).Trim();
        }

        private static bool IsHex(string s)
        {
            if (s == null || s.Length != 4) return false;
            foreach (char c in s)
            {
                bool ok = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f');
                if (!ok) return false;
            }
            return true;
        }
    }
}



