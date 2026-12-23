using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LaserSnaps.Models;
using LaserSnaps.Services;
using LaserSnaps.Shell;
using LaserSnaps.Services.Device;
using LaserSnaps.Services.Input;
using LaserSnaps.Services.Lighting;
using LaserSnaps.Services.Storage;
using WinForms = System.Windows.Forms;

namespace LaserSnaps
{
    public partial class MainWindow
    {

        [StructLayout(LayoutKind.Sequential)]
        private struct LastInputInfo
        {
            public uint Size;
            public uint Time;
        }


        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LastInputInfo info);


        private static uint IdleMilliseconds()
        {
            try
            {
                var i = new LastInputInfo();
                i.Size = (uint)Marshal.SizeOf(typeof(LastInputInfo));
                if (!GetLastInputInfo(ref i)) return 0;
                return unchecked((uint)Environment.TickCount - i.Time);
            }
            catch { return 0; }
        }


        private void StartIdleTimer()
        {
            try
            {
                StopIdleTimer();
                var t = new DispatcherTimer();
                t.Interval = TimeSpan.FromSeconds(1);
                t.Tick += IdleTimer_Tick;
                _idleTimer = t;
                t.Start();
            }
            catch { }
        }


        private void StopIdleTimer()
        {
            try
            {
                var t = _idleTimer;
                _idleTimer = null;
                if (t != null)
                {
                    try { t.Stop(); } catch { }
                    try { t.Tick -= IdleTimer_Tick; } catch { }
                }
            }
            catch { }
        }


        private void RestoreLightsOnClose()
        {
            try
            {
                if (!_lightsDimmed) return;
                var dev = _active;
                if (dev == null || !dev.HardwareOk) return;
                string pid = dev.Pid ?? string.Empty;
                var spec = DeviceSpecs.Get(pid);
                var zones = new List<string>(_lightZones);
                if (zones.Count == 0) return;
                var hexByZone = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                try { foreach (var kv in _lightColors) hexByZone[kv.Key] = LightingColors.ToHex(kv.Value); } catch { }

                string fx = _lightEffect;
                string spd = _lightSpeed;
                int bright = _lightBright;
                int tid = spec.Tid;
                try
                {
                    var t = Task.Run(() =>
                    {
                        try { MouseLighting.ApplyProfile(pid, tid, zones, hexByZone, fx, spd, bright, null); } catch { }
                    });
                    var waiter = new Thread(() =>
                    {
                        try { t.Wait(3000); } catch { }
                    });
                    waiter.IsBackground = false;
                    waiter.Start();
                }
                catch { }
                _lightsDimmed = false;
            }
            catch { }
        }


        private void IdleTimer_Tick(object sender, EventArgs e)
        {
            try
            {
                if (_closed) return;

                try
                {
                    if (!ShellDpiWatcherActive)
                    {
                        MaybeFollowHardwareProfile();
                    }
                }
                catch { }
                var dev = _active;
                int idleMin = _lightIdle;

                if (dev == null || !dev.HardwareOk || idleMin <= 0
                    || _lightZones.Count == 0 || _lightBright <= 0)
                {
                    _lightsDimmed = false;
                    return;
                }
                uint idleMs = IdleMilliseconds();
                if (!_lightsDimmed && idleMs >= (uint)idleMin * 60000u)
                {
                    _lightsDimmed = true;
                    _lastIdleMs = idleMs;
                    string pid = dev.Pid ?? string.Empty;
                    var spec = DeviceSpecs.Get(pid);
                    int tid = spec.Tid;
                    var zones = new List<string>(_lightZones);
                    _ = Task.Run(() =>
                    {
                        try
                        {
                            foreach (string z in zones)
                            {
                                if (_closed) return;
                                try { MouseProtocol.TryLedOff(pid, tid, MouseLighting.LedIdFor(z)); } catch { }
                            }

                            try { MouseLighting.Invalidate(pid); } catch { }
                        }
                        catch { }
                    });
                }
                else if (_lightsDimmed && unchecked(idleMs + 1500u < _lastIdleMs))
                {
                    _lightsDimmed = false;
                    _lastIdleMs = idleMs;
                    string pid = dev.Pid ?? string.Empty;
                    var spec = DeviceSpecs.Get(pid);
                    int tid = spec.Tid;
                    var zones = new List<string>(_lightZones);
                    var hexByZone = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    try { foreach (var kv in _lightColors) hexByZone[kv.Key] = LightingColors.ToHex(kv.Value); } catch { }

                    string fx = _lightEffect;
                    string spd = _lightSpeed;
                    int bright = _lightBright;
                    _ = Task.Run(() =>
                    {
                        if (_closed) return;
                        try { MouseLighting.ApplyProfile(pid, tid, zones, hexByZone, fx, spd, bright, null); } catch { }
                    });
                }
            }
            catch { }
        }


        private void SyncAutoStartAtStartup()
        {
            try { StartupService.EnsureCurrent(); } catch { }
        }

    }
}


