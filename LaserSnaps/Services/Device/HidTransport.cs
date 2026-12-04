using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LaserSnaps.Services.Device
{
    public static class HidTransport
    {
        private const int DIGCF_PRESENT = 0x02;
        private const int DIGCF_DEVICEINTERFACE = 0x10;
        private const int ERROR_ACCESS_DENIED = 5;
        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_READ = 0x01;
        private const uint FILE_SHARE_WRITE = 0x02;
        private const uint OPEN_EXISTING = 3;
        private const ushort VendorPage = 0xFF00;
        private const string VendorFilter = "vid_" + UsbIds.Vendor;

        [StructLayout(LayoutKind.Sequential)]
        private struct IfData
        {
            public int cbSize;
            public Guid ClassGuid;
            public int Flags;
            public UIntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct Caps
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputLen;
            public ushort OutputLen;
            public ushort FeatureLen;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)]
            public ushort[] Tail;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct Attrs
        {
            public int Size;
            public ushort Vid;
            public ushort Pid;
            public ushort Version;
        }

        [DllImport("hid.dll")]
        private static extern void HidD_GetHidGuid(out Guid g);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, uint f);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, uint i, ref IfData f);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref IfData f, IntPtr d, uint ds, ref uint r, IntPtr i);

        [DllImport("setupapi.dll")]
        private static extern int SetupDiDestroyDeviceInfoList(IntPtr s);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetAttributes(SafeFileHandle h, ref Attrs a);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_FreePreparsedData(IntPtr p);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern int HidP_GetCaps(IntPtr p, ref Caps c);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int len);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int len);

        [DllImport("hid.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool HidD_GetManufacturerString(SafeFileHandle h, byte[] b, int len);

        [DllImport("hid.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool HidD_GetProductString(SafeFileHandle h, byte[] b, int len);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr q, uint d, uint f, IntPtr t);

        public sealed class HidDeviceInfo
        {
            public string Pid = string.Empty;
            public string Path = string.Empty;
            public string Manufacturer = string.Empty;
            public string Product = string.Empty;
        }

        private static readonly object CacheGate = new object();
        private static readonly Dictionary<string, string> PathCache =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static string GetCachedPath(string pid)
        {
            try
            {
                if (string.IsNullOrEmpty(pid)) return null;
                lock (CacheGate)
                {
                    string p;
                    if (PathCache.TryGetValue(pid, out p) && !string.IsNullOrEmpty(p) && p.Length <= 512) return p;
                }
            }
            catch { }
            return null;
        }

        public static void SetCachedPath(string pid, string path)
        {
            try
            {
                if (string.IsNullOrEmpty(pid) || string.IsNullOrEmpty(path) || path.Length > 512) return;
                lock (CacheGate)
                {
                    if (PathCache.Count >= 64) PathCache.Clear();
                    PathCache[pid] = path;
                }
            }
            catch { }
        }

        public static void DropCachedPath(string pid, string path)
        {
            try
            {
                if (string.IsNullOrEmpty(pid)) return;
                lock (CacheGate)
                {
                    string cur;
                    if (PathCache.TryGetValue(pid, out cur) && string.Equals(cur, path, StringComparison.OrdinalIgnoreCase))
                        PathCache.Remove(pid);
                }
            }
            catch { }
        }

        private static string HidString(SafeFileHandle h, bool maker)
        {
            try
            {
                byte[] buf = new byte[256];
                bool ok = maker ? HidD_GetManufacturerString(h, buf, buf.Length) : HidD_GetProductString(h, buf, buf.Length);
                if (!ok) return string.Empty;
                int len = 0;
                while (len + 1 < buf.Length)
                {
                    if (buf[len] == 0 && buf[len + 1] == 0) break;
                    len += 2;
                }
                if (len <= 0 || len > 254) return string.Empty;
                string s = Encoding.Unicode.GetString(buf, 0, len);
                var sb = new StringBuilder(128);
                foreach (char c in s.Trim())
                {
                    if (sb.Length >= 128) break;
                    sb.Append(char.IsControl(c) ? ' ' : c);
                }
                return sb.ToString().Trim();
            }
            catch { return string.Empty; }
        }

        public static List<HidDeviceInfo> GetVendorDevices(ushort vendor)
        {
            var found = new List<HidDeviceInfo>(8);
            try
            {
                if (vendor == 0) return found;
                EnumeratePaths(512, path =>
                {
                    if (found.Count >= 64) return false;
                    SafeFileHandle h = OpenDevice(path, false);
                    if (h == null) return true;
                    try { AddVendorDevice(found, h, vendor, path); }
                    finally { h.Dispose(); }
                    return true;
                });
            }
            catch { }
            return found;
        }

        private static void AddVendorDevice(List<HidDeviceInfo> found, SafeFileHandle h, ushort vendor, string path)
        {
            try
            {
                var a = new Attrs();
                a.Size = Marshal.SizeOf(typeof(Attrs));
                if (!HidD_GetAttributes(h, ref a)) return;
                if (a.Vid != vendor) return;
                string pid = a.Pid.ToString("X4");
                string addr = ExtractPathAddress(path);
                foreach (var f in found)
                {
                    if (!string.Equals(f.Pid, pid, StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.Equals(ExtractPathAddress(f.Path), addr, StringComparison.OrdinalIgnoreCase)) return;
                }
                var info = new HidDeviceInfo();
                info.Pid = pid;
                info.Path = path;
                info.Manufacturer = HidString(h, true);
                info.Product = HidString(h, false);
                found.Add(info);
            }
            catch { }
        }

        internal static string ExtractPathAddress(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return string.Empty;
                int first = path.IndexOf('#');
                if (first < 0) return string.Empty;
                int second = path.IndexOf('#', first + 1);
                if (second < 0) return string.Empty;
                int end = path.IndexOf('#', second + 1);
                if (end < 0) end = path.IndexOf('{', second + 1);
                if (end < 0) end = path.Length;
                return path.Substring(second + 1, end - second - 1);
            }
            catch { return string.Empty; }
        }

        private static SafeFileHandle OpenDevice(string path, bool deniedOnlyFallback)
        {
            SafeFileHandle h = null;
            try
            {
                h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                    IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                if (h != null && !h.IsInvalid) return h;
                if (h != null) { try { h.Dispose(); } catch { } h = null; }
                if (deniedOnlyFallback && Marshal.GetLastWin32Error() != ERROR_ACCESS_DENIED) return null;
                h = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE,
                    IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                if (h != null && !h.IsInvalid) return h;
                if (h != null) { try { h.Dispose(); } catch { } }
                return null;
            }
            catch
            {
                if (h != null) { try { h.Dispose(); } catch { } }
                return null;
            }
        }

        private static void EnumeratePaths(int maxScan, Func<string, bool> visit)
        {
            if (visit == null) return;
            Guid g;
            HidD_GetHidGuid(out g);
            IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero,
                DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (set == IntPtr.Zero || set.ToInt64() == -1) return;
            try
            {
                uint idx = 0;
                while (idx < (uint)maxScan)
                {
                    var d = new IfData();
                    d.cbSize = Marshal.SizeOf(typeof(IfData));
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, idx++, ref d)) break;
                    uint req = 0;
                    SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, ref req, IntPtr.Zero);
                    if (req == 0 || req > 4096) continue;
                    IntPtr buf = Marshal.AllocHGlobal((int)req);
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 4 + Marshal.SystemDefaultCharSize);
                        uint req2 = req;
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref d, buf, req, ref req2, IntPtr.Zero)) continue;
                        string path = Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4));
                        if (string.IsNullOrEmpty(path) || path.Length > 512) continue;
                        if (!visit(path)) return;
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }

        public static List<string> FindPaths(string pid)
        {
            var paths = new List<string>(4);
            if (string.IsNullOrEmpty(pid)) return paths;
            try
            {
                string needle = "pid_" + pid.ToLowerInvariant();
                EnumeratePaths(256, path =>
                {
                    if (paths.Count >= 16) return false;
                    string low = path.ToLowerInvariant();
                    if (low.Contains(VendorFilter) && low.Contains(needle)) paths.Add(path);
                    return true;
                });
            }
            catch { }
            return paths;
        }

        public static bool TryOpenVendor(string path, ushort pidValue, bool vendorOnly, out SafeFileHandle handle, out int featureLen, out bool hasReportId)
        {
            handle = null;
            featureLen = 0;
            hasReportId = false;
            SafeFileHandle h = null;
            bool ok = false;
            try
            {
                h = OpenDevice(path, true);
                if (h == null) return false;
                var a = new Attrs();
                a.Size = Marshal.SizeOf(typeof(Attrs));
                if (!HidD_GetAttributes(h, ref a)) return false;
                if (a.Vid != UsbIds.VendorValue || a.Pid != pidValue) return false;
                IntPtr pp;
                if (!HidD_GetPreparsedData(h, out pp) || pp == IntPtr.Zero) return false;
                try
                {
                    var c = new Caps();
                    c.Tail = new ushort[27];
                    if (HidP_GetCaps(pp, ref c) < 0) return false;
                    if (vendorOnly && c.UsagePage != VendorPage) return false;
                    if (c.FeatureLen < 90 || c.FeatureLen > 512) return false;
                    featureLen = c.FeatureLen;
                    hasReportId = featureLen >= 91;
                    handle = h;
                    ok = true;
                    return true;
                }
                finally { HidD_FreePreparsedData(pp); }
            }
            catch { return false; }
            finally { if (!ok && h != null) h.Dispose(); }
        }

        public static bool Exchange(SafeFileHandle h, int featureLen, bool hasReportId, byte[] request90, out byte[] response90)
        {
            response90 = null;
            try
            {
                if (h == null || h.IsInvalid) return false;
                if (request90 == null || request90.Length != 90) return false;
                byte[] w = new byte[featureLen];
                if (hasReportId)
                {
                    w[0] = 0;
                    Buffer.BlockCopy(request90, 0, w, 1, 90);
                }
                else Buffer.BlockCopy(request90, 0, w, 0, 90);
                if (!HidD_SetFeature(h, w, w.Length)) return false;
                System.Threading.Thread.Sleep(8);
                byte[] r = new byte[w.Length];
                if (!HidD_GetFeature(h, r, r.Length)) return false;
                byte[] resp = new byte[90];
                if (hasReportId) Buffer.BlockCopy(r, 1, resp, 0, 90);
                else Buffer.BlockCopy(r, 0, resp, 0, 90);
                response90 = resp;
                return true;
            }
            catch { return false; }
        }

        public static bool TryPidValue(string pid, out ushort value)
        {
            value = 0;
            try
            {
                if (string.IsNullOrEmpty(pid) || pid.Length != 4) return false;
                uint n = 0;
                foreach (char c in pid.ToUpperInvariant())
                {
                    n <<= 4;
                    if (c >= '0' && c <= '9') n |= (uint)(c - '0');
                    else if (c >= 'A' && c <= 'F') n |= (uint)(c - 'A' + 10);
                    else return false;
                }
                if (n > 0xFFFF) return false;
                value = (ushort)n;
                return true;
            }
            catch { return false; }
        }
    }
}


