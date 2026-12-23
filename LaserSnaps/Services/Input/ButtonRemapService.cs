using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace LaserSnaps.Services.Input
{

    public static class ButtonRemapService
    {
        private const int WH_MOUSE_LL = 14;
        private const int WM_QUIT = 0x0012;
        private const uint PM_NOREMOVE = 0x0000;
        private const int WM_MBUTTONDOWN = 0x0207;
        private const int WM_MBUTTONUP = 0x0208;
        private const int WM_XBUTTONDOWN = 0x020B;
        private const int WM_XBUTTONUP = 0x020C;
        private const int LLMHF_INJECTED = 0x00000001;

        private const int XBUTTON1 = 0x0001;
        private const int XBUTTON2 = 0x0002;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public POINT pt;
            public uint lPrivate;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetMessage(out MSG msg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG msg);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(ref MSG msg);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PeekMessage(out MSG msg, IntPtr hWnd,
            uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        private static readonly object Gate = new object();
        private static readonly HashSet<string> Blocked =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> MacroActions =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly ManualResetEventSlim HookReady = new ManualResetEventSlim(false);

        public static event Action<string> ButtonPressed;
        public static event Action<string> ButtonReleased;

        private static void RaisePressed(string button)
        {
            try
            {
                var h = ButtonPressed;
                if (h != null) h(button);
            }
            catch { }
        }

        private static void RaiseReleased(string button)
        {
            try
            {
                var h = ButtonReleased;
                if (h != null) h(button);
            }
            catch { }
        }

        private static IntPtr _hook;
        private static HookProc _proc;
        private static Thread _hookThread;
        private static uint _hookThreadId;
        private static volatile bool _shutdown;
        private static volatile bool _hookWanted;

        public static void SetBlockedButtons(IEnumerable<string> buttons)
        {
            bool changed;
            lock (Gate)
            {
                var next = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (buttons != null)
                {
                    foreach (string b in buttons)
                    {
                        string id = MouseButtons.NormalizeButton(b);
                        if (!string.IsNullOrEmpty(id)) next.Add(id);
                    }
                }
                changed = !Blocked.SetEquals(next);
                if (changed)
                {
                    Blocked.Clear();
                    Blocked.UnionWith(next);
                }
            }
            if (changed) RefreshHookLocked();
        }

        public static void SetMacroButtons(IDictionary<string, string> actions)
        {
            try
            {
                lock (Gate)
                {
                    MacroActions.Clear();
                    if (actions == null) return;
                    foreach (var kv in actions)
                    {
                        string id = MouseButtons.NormalizeButton(kv.Key);
                        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(kv.Value)) continue;
                        MacroActions[id] = kv.Value;
                    }
                }
            }
            catch { }
        }

        public static bool TryGetMacroAction(string button, out string action)
        {
            action = null;
            try
            {
                lock (Gate) { return MacroActions.TryGetValue(button, out action); }
            }
            catch { return false; }
        }

        public static bool HookInstalled
        {
            get
            {
                try { return Volatile.Read(ref _hook) != IntPtr.Zero; }
                catch { return false; }
            }
        }

        public static string BlockedList
        {
            get
            {
                try
                {
                    lock (Gate)
                    {
                        var list = new List<string>(Blocked);
                        list.Sort(StringComparer.Ordinal);
                        return string.Join(",", list.ToArray());
                    }
                }
                catch { return string.Empty; }
            }
        }

        public static void Shutdown()
        {
            try
            {
                lock (Gate)
                {
                    _shutdown = true;
                    _hookWanted = false;
                    Blocked.Clear();
                }
                StopHookThread();
            }
            catch { }
        }

        public static void Detach()
        {
            try
            {
                lock (Gate)
                {
                    _proc = null;
                }
            }
            catch { }
        }

        private static void RefreshHookLocked()
        {
            bool need;
            lock (Gate)
            {
                if (_shutdown) return;
                need = Blocked.Count > 0;
                _hookWanted = need;
            }

            if (need) EnsureHookThread();
            else StopHookThread();
        }

        private static void EnsureHookThread()
        {
            try
            {
                lock (Gate)
                {
                    if (_shutdown || _hookThread != null) return;
                    HookReady.Reset();
                    var t = new Thread(HookThreadMain);
                    t.IsBackground = true;
                    t.Name = "LaserSnaps.MouseHook";
                    try { t.SetApartmentState(ApartmentState.STA); } catch { }
                    _hookThread = t;
                    t.Start();
                }
            }
            catch { }
        }

        private static void HookThreadMain()
        {
            try
            {
                try { Thread.CurrentThread.Priority = ThreadPriority.Highest; } catch { }
                MSG msg;
                try { PeekMessage(out msg, IntPtr.Zero, 0, 0, PM_NOREMOVE); } catch { }

                lock (Gate) { _hookThreadId = GetCurrentThreadId(); }

                IntPtr hook = IntPtr.Zero;
                try
                {
                    _proc = MouseHookCallback;
                    IntPtr mod = GetModuleHandle(null);
                    hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, mod, 0);
                }
                catch { }
                Interlocked.Exchange(ref _hook, hook);
            }
            catch { }
            finally
            {
                try { HookReady.Set(); } catch { }
            }

            try
            {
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
                IntPtr h = Interlocked.Exchange(ref _hook, IntPtr.Zero);
                if (h != IntPtr.Zero) { try { UnhookWindowsHookEx(h); } catch { } }
            }
        }

        private static void StopHookThread()
        {
            try
            {
                bool started;
                lock (Gate) { started = _hookThread != null; }
                if (started) { try { HookReady.Wait(500); } catch { } }

                IntPtr h;
                Thread t;
                uint tid;
                lock (Gate)
                {
                    h = Interlocked.Exchange(ref _hook, IntPtr.Zero);
                    t = _hookThread;
                    tid = _hookThreadId;
                    _hookThread = null;
                    _hookThreadId = 0;
                }

                if (h != IntPtr.Zero) { try { UnhookWindowsHookEx(h); } catch { } }
                if (tid != 0) { try { PostThreadMessage(tid, WM_QUIT, IntPtr.Zero, IntPtr.Zero); } catch { } }
                if (t != null && t != Thread.CurrentThread)
                {
                    try { t.Join(500); } catch { }
                }
            }
            catch { }
        }

        private static bool BlockOn(string button)
        {
            try
            {
                lock (Gate) { return Blocked.Contains(button); }
            }
            catch { return false; }
        }

        private const int StuckReleaseMs = 1500;
        private const int MinPressGapMs = 25;
        private static readonly Dictionary<string, int> DownAt =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, int> LastAccepted =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> DownHeld =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static bool AcceptDown(string button)
        {
            try
            {
                int now = Environment.TickCount;
                lock (Gate)
                {
                    int lastAccepted;
                    if (LastAccepted.TryGetValue(button, out lastAccepted))
                    {
                        int gap = unchecked(now - lastAccepted);
                        if (gap >= 0 && gap < MinPressGapMs) return false;
                    }
                    int at;
                    if (DownHeld.Contains(button) && DownAt.TryGetValue(button, out at))
                    {
                        int held = unchecked(now - at);
                        if (held >= 0 && held < StuckReleaseMs) return false;
                    }
                    DownHeld.Add(button);
                    DownAt[button] = now;
                    LastAccepted[button] = now;
                    return true;
                }
            }
            catch { return true; }
        }

        private static bool ReleaseDown(string button)
        {
            try
            {
                lock (Gate)
                {
                    bool wasDown = DownHeld.Remove(button);
                    DownAt.Remove(button);
                    return wasDown;
                }
            }
            catch { return false; }
        }

        public static bool IsButtonDown(string button)
        {
            try
            {
                lock (Gate) { return DownHeld.Contains(button); }
            }
            catch { return false; }
        }

        private static IntPtr MouseHookCallback(int code, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (code >= 0 && _hookWanted && !_shutdown)
                {
                    int msg = wParam.ToInt32();

                    bool buttonEvent = msg == WM_MBUTTONDOWN || msg == WM_MBUTTONUP
                        || msg == WM_XBUTTONDOWN || msg == WM_XBUTTONUP;
                    if (buttonEvent && !IsInjected(lParam))
                    {
                        string button = string.Empty;
                        if (msg == WM_MBUTTONDOWN || msg == WM_MBUTTONUP)
                        {
                            button = MouseButtons.Middle;
                        }
                        else
                        {
                            try
                            {
                                var data = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                                int x = (int)((data.mouseData >> 16) & 0xFFFF);
                                if (x == XBUTTON1) button = MouseButtons.X1;
                                else if (x == XBUTTON2) button = MouseButtons.X2;
                            }
                            catch { }
                        }
                        if (!string.IsNullOrEmpty(button))
                        {
                            if (BlockOn(button))
                            {
                                if (msg == WM_MBUTTONDOWN || msg == WM_XBUTTONDOWN)
                                {
                                    string macroAction;
                                    if (TryGetMacroAction(button, out macroAction)
                                        && MacroTrigger.StopPlaying(macroAction))
                                        return (IntPtr)1;
                                    if (AcceptDown(button))
                                    {
                                        string pressed = button;
                                        ThreadPool.QueueUserWorkItem(delegate { RaisePressed(pressed); });
                                    }
                                }
                                else
                                {
                                    if (ReleaseDown(button))
                                    {
                                        string macroAction;
                                        if (TryGetMacroAction(button, out macroAction))
                                            MacroTrigger.Release(macroAction);
                                        string released = button;
                                        ThreadPool.QueueUserWorkItem(delegate { RaiseReleased(released); });
                                    }
                                }
                                return (IntPtr)1;
                            }
                        }
                    }
                }
            }
            catch { }
            try
            {
                return CallNextHookEx(Volatile.Read(ref _hook), code, wParam, lParam);
            }
            catch { return (IntPtr)0; }
        }

        private static bool IsInjected(IntPtr lParam)
        {
            try
            {
                var data = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                return (data.flags & LLMHF_INJECTED) != 0;
            }
            catch { return false; }
        }
    }
}

