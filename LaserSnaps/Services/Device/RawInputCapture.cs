using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace LaserSnaps.Services.Device
{
    public sealed class RawInputEvent
    {
        public long Ms;
        public char Kind;
        public string Detail;
        public byte[] Raw;
        public int Button;
        public bool Down;
        public bool IsWheel;
        public int WheelDelta;
    }

    public static class RawInputCapture
    {
        private const uint WM_INPUT = 0x00FF;
        private const uint WM_QUIT = 0x0012;
        private const uint RID_INPUT = 0x10000003;
        private const uint RIDI_DEVICENAME = 0x20000007;
        private const uint RIDEV_REMOVE = 0x00000001;
        private const uint RIDEV_INPUTSINK = 0x00000100;
        private static readonly IntPtr HWND_MESSAGE = new IntPtr(-3);
        private const int GWLP_WNDPROC = -4;

        private const int RIM_TYPEMOUSE = 0;

        private const ushort RI_MOUSE_LEFT_BUTTON_DOWN = 0x0001;
        private const ushort RI_MOUSE_LEFT_BUTTON_UP = 0x0002;
        private const ushort RI_MOUSE_RIGHT_BUTTON_DOWN = 0x0004;
        private const ushort RI_MOUSE_RIGHT_BUTTON_UP = 0x0008;
        private const ushort RI_MOUSE_MIDDLE_BUTTON_DOWN = 0x0010;
        private const ushort RI_MOUSE_MIDDLE_BUTTON_UP = 0x0020;
        private const ushort RI_MOUSE_BUTTON_4_DOWN = 0x0040;
        private const ushort RI_MOUSE_BUTTON_4_UP = 0x0080;
        private const ushort RI_MOUSE_BUTTON_5_DOWN = 0x0100;
        private const ushort RI_MOUSE_BUTTON_5_UP = 0x0200;
        private const ushort RI_MOUSE_WHEEL = 0x0400;
        private const ushort RI_MOUSE_HWHEEL = 0x0800;

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTDEVICE
        {
            public ushort usUsagePage;
            public ushort usUsage;
            public uint dwFlags;
            public IntPtr hwndTarget;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWMOUSE
        {
            public ushort usFlags;
            public ushort Pad;
            public ushort usButtonFlags;
            public ushort usButtonData;
            public uint ulRawButtons;
            public int lLastX;
            public int lLastY;
            public uint ulExtraInformation;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int ptX;
            public int ptY;
        }

        private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputData(IntPtr hRawInput, uint command, IntPtr data, ref uint size, uint headerSize);

        [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint command, StringBuilder data, ref uint size);

        [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW", SetLastError = true)]
        private static extern uint GetRawInputDeviceInfoSize(IntPtr hDevice, uint command, IntPtr data, ref uint size);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName,
            int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr hWnd);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int index, IntPtr value);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowLong32(IntPtr hWnd, int index, int value);

        [DllImport("user32.dll")]
        private static extern IntPtr CallWindowProc(IntPtr prev, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG msg);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(ref MSG msg);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr GetModuleHandle(string name);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        private static readonly object Gate = new object();
        private static readonly ConcurrentQueue<RawInputEvent> Queue = new ConcurrentQueue<RawInputEvent>();
        private static readonly Dictionary<IntPtr, bool> DeviceCache = new Dictionary<IntPtr, bool>();
        private static readonly ManualResetEventSlim Ready = new ManualResetEventSlim(false);

        private static Thread _thread;
        private static uint _threadId;
        private static IntPtr _hwnd;
        private static IntPtr _oldProc;
        private static WndProcDelegate _proc;
        private static string _pid = string.Empty;
        private static volatile bool _shutdown;
        private static long _t0;

        public static bool IsRunning
        {
            get { lock (Gate) { return _thread != null; } }
        }

        public static bool Start(string pid)
        {
            try
            {
                lock (Gate)
                {
                    if (_thread != null) return true;
                    _pid = NormalizePid(pid);
                    if (_pid.Length == 0) return false;
                    _shutdown = false;
                    DeviceCache.Clear();
                    RawInputEvent drained;
                    while (Queue.TryDequeue(out drained)) { }
                    Ready.Reset();
                    var t = new Thread(ThreadMain);
                    t.IsBackground = true;
                    t.Name = "LaserSnaps.RawInput";
                    try { t.SetApartmentState(ApartmentState.STA); } catch { }
                    _thread = t;
                    t.Start();
                }
                try { Ready.Wait(1500); } catch { }
                lock (Gate) { return _thread != null && _hwnd != IntPtr.Zero; }
            }
            catch { return false; }
        }

        public static void Stop()
        {
            try
            {
                Thread t;
                uint tid;
                lock (Gate)
                {
                    t = _thread;
                    tid = _threadId;
                    _shutdown = true;
                }
                if (t != null && tid != 0)
                {
                    try { PostThreadMessage(tid, WM_QUIT, IntPtr.Zero, IntPtr.Zero); } catch { }
                }
                if (t != null) { try { t.Join(1500); } catch { } }
            }
            catch { }
        }

        public static bool TryDequeue(out RawInputEvent value)
        {
            return Queue.TryDequeue(out value);
        }

        private static string NormalizePid(string pid)
        {
            if (string.IsNullOrEmpty(pid)) return string.Empty;
            return pid.Trim().ToUpperInvariant();
        }

        private static void ThreadMain()
        {
            IntPtr instance = IntPtr.Zero;
            try
            {
                instance = GetModuleHandle(null);
                _proc = WindowProc;
                _hwnd = CreateWindowEx(0, "STATIC", "LaserSnapsRawInput", 0,
                    0, 0, 0, 0, HWND_MESSAGE, IntPtr.Zero, instance, IntPtr.Zero);
                if (_hwnd == IntPtr.Zero)
                {
                    try { Ready.Set(); } catch { }
                    return;
                }

                IntPtr newProc = Marshal.GetFunctionPointerForDelegate(_proc);
                if (IntPtr.Size == 8)
                    _oldProc = SetWindowLongPtr64(_hwnd, GWLP_WNDPROC, newProc);
                else
                    _oldProc = new IntPtr(SetWindowLong32(_hwnd, GWLP_WNDPROC, newProc.ToInt32()));

                Register(_hwnd);
                try { _threadId = GetCurrentThreadId(); } catch { }
                try { Ready.Set(); } catch { }

                MSG msg;
                while (!_shutdown)
                {
                    int r = GetMessage(out msg, IntPtr.Zero, 0, 0);
                    if (r <= 0) break;
                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg);
                }
            }
            catch { }
            finally
            {
                try { Unregister(); } catch { }
                if (_hwnd != IntPtr.Zero) { try { DestroyWindow(_hwnd); } catch { } }
                lock (Gate)
                {
                    _hwnd = IntPtr.Zero;
                    _oldProc = IntPtr.Zero;
                    _thread = null;
                    _threadId = 0;
                }
                try { Ready.Set(); } catch { }
            }
        }

        private static void Register(IntPtr hwnd)
        {
            try
            {
                var devices = new[]
                {
                    new RAWINPUTDEVICE { usUsagePage = 0x01, usUsage = 0x02, dwFlags = RIDEV_INPUTSINK, hwndTarget = hwnd }
                };
                RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
            }
            catch { }
        }

        private static void Unregister()
        {
            try
            {
                var devices = new[]
                {
                    new RAWINPUTDEVICE { usUsagePage = 0x01, usUsage = 0x02, dwFlags = RIDEV_REMOVE, hwndTarget = IntPtr.Zero }
                };
                RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
            }
            catch { }
        }

        private static IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (msg == WM_INPUT)
                {
                    HandleInput(lParam);
                    return IntPtr.Zero;
                }
            }
            catch { }
            try { return CallWindowProc(_oldProc, hWnd, msg, wParam, lParam); }
            catch { return IntPtr.Zero; }
        }

        private static void HandleInput(IntPtr rawHandle)
        {
            uint headerSize = (uint)(8 + IntPtr.Size * 2);
            uint size = 0;
            if (GetRawInputData(rawHandle, RID_INPUT, IntPtr.Zero, ref size, headerSize) != 0) return;
            if (size == 0 || size > 4096) return;
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (GetRawInputData(rawHandle, RID_INPUT, buf, ref size, headerSize) != size) return;
                int type = Marshal.ReadInt32(buf, 0);
                IntPtr hDevice = Marshal.ReadIntPtr(buf, 8);
                if (!IsTarget(hDevice)) return;

                byte[] raw = new byte[size];
                Marshal.Copy(buf, raw, 0, (int)size);

                if (type == RIM_TYPEMOUSE) DecodeMouse(buf, headerSize, raw);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        private static void DecodeMouse(IntPtr buf, uint headerSize, byte[] raw)
        {
            var m = (RAWMOUSE)Marshal.PtrToStructure(buf + (int)headerSize, typeof(RAWMOUSE));
            long t = Stamp();
            ushort f = m.usButtonFlags;
            bool any = false;

            any |= Emit(t, 1, (f & RI_MOUSE_LEFT_BUTTON_DOWN) != 0, (f & RI_MOUSE_LEFT_BUTTON_UP) != 0, raw);
            any |= Emit(t, 2, (f & RI_MOUSE_RIGHT_BUTTON_DOWN) != 0, (f & RI_MOUSE_RIGHT_BUTTON_UP) != 0, raw);
            any |= Emit(t, 3, (f & RI_MOUSE_MIDDLE_BUTTON_DOWN) != 0, (f & RI_MOUSE_MIDDLE_BUTTON_UP) != 0, raw);
            any |= Emit(t, 4, (f & RI_MOUSE_BUTTON_4_DOWN) != 0, (f & RI_MOUSE_BUTTON_4_UP) != 0, raw);
            any |= Emit(t, 5, (f & RI_MOUSE_BUTTON_5_DOWN) != 0, (f & RI_MOUSE_BUTTON_5_UP) != 0, raw);

            if ((f & RI_MOUSE_WHEEL) != 0)
            {
                short delta = unchecked((short)m.usButtonData);
                Enqueue(new RawInputEvent
                {
                    Ms = t,
                    Kind = 'm',
                    Raw = raw,
                    IsWheel = true,
                    WheelDelta = delta,
                    Detail = "wheel=" + delta
                });
                any = true;
            }
            else if ((f & RI_MOUSE_HWHEEL) != 0)
            {
                short delta = unchecked((short)m.usButtonData);
                Enqueue(new RawInputEvent
                {
                    Ms = t,
                    Kind = 'm',
                    Raw = raw,
                    IsWheel = true,
                    WheelDelta = delta,
                    Detail = "hwheel=" + delta
                });
                any = true;
            }

            if (!any)
            {
                return;
            }
        }

        private static bool Emit(long t, int button, bool down, bool up, byte[] raw)
        {
            if (!down && !up) return false;
            Enqueue(new RawInputEvent
            {
                Ms = t,
                Kind = 'm',
                Raw = raw,
                Button = button,
                Down = down,
                Detail = "btn=" + button + (down ? " down" : " up")
            });
            return true;
        }

        private static void Enqueue(RawInputEvent e)
        {
            try { if (e != null) Queue.Enqueue(e); } catch { }
        }

        private static long Stamp()
        {
            if (_t0 == 0) _t0 = DateTime.UtcNow.Ticks;
            return (DateTime.UtcNow.Ticks - _t0) / TimeSpan.TicksPerMillisecond;
        }

        private static bool IsTarget(IntPtr hDevice)
        {
            if (hDevice == IntPtr.Zero) return false;
            if (string.IsNullOrEmpty(_pid)) return false;
            bool cached;
            if (DeviceCache.TryGetValue(hDevice, out cached)) return cached;
            bool ok = false;
            try
            {
                string name = DeviceName(hDevice);
                if (!string.IsNullOrEmpty(name))
                {
                    string low = name.ToLowerInvariant();
                    ok = low.Contains("vid_" + UsbIds.Vendor)
                        && (_pid.Length == 0 || low.Contains("pid_" + _pid.ToLowerInvariant()));
                }
            }
            catch { }
            try { DeviceCache[hDevice] = ok; } catch { }
            return ok;
        }

        private static string DeviceName(IntPtr hDevice)
        {
            try
            {
                uint size = 0;
                uint r = GetRawInputDeviceInfoSize(hDevice, RIDI_DEVICENAME, IntPtr.Zero, ref size);
                if (r == unchecked((uint)-1) || size == 0 || size > 2048) return null;
                var sb = new StringBuilder((int)size + 1);
                uint chars = size;
                if (GetRawInputDeviceInfo(hDevice, RIDI_DEVICENAME, sb, ref chars) == unchecked((uint)-1)) return null;
                return sb.ToString();
            }
            catch { return null; }
        }
    }
}



