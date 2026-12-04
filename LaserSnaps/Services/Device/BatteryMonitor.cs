using System;
using System.Threading;
using LaserSnaps.Models;

namespace LaserSnaps.Services.Device
{
    internal sealed class BatteryStatus
    {
        public bool Supported;
        public int Percent;
        public bool Charging;
        public bool ChargingKnown;
    }

    internal static class BatteryMonitor
    {
        private const int CacheMs = 60000;

        private static readonly object Gate = new object();
        private static string _key = string.Empty;
        private static BatteryStatus _cached;
        private static DateTime _at = DateTime.MinValue;
        private static int _busy;

        internal static void Forget()
        {
            try
            {
                lock (Gate)
                {
                    _key = string.Empty;
                    _cached = null;
                    _at = DateTime.MinValue;
                }
            }
            catch { }
        }

        internal static BatteryStatus Read(UsbDevice dev, bool force)
        {
            try
            {
                if (dev == null) return null;
                var spec = DeviceSpecs.Get(dev.Pid);
                if (spec == null || !spec.Battery) return null;

                string key = (dev.Pid ?? string.Empty) + "|" + (dev.Address ?? string.Empty);
                lock (Gate)
                {
                    if (!force && _cached != null && key == _key
                        && (DateTime.UtcNow - _at).TotalMilliseconds < CacheMs)
                        return _cached;
                }

                if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
                {
                    lock (Gate) return key == _key ? _cached : null;
                }
                try
                {
                    int percent;
                    bool charging;
                    bool chargingKnown;
                    if (!MouseProtocol.TryGetBattery(dev.Pid, spec.Tid, out percent, out charging, out chargingKnown))
                    {
                        lock (Gate) { _key = key; _cached = null; _at = DateTime.UtcNow; }
                        return null;
                    }
                    var status = new BatteryStatus
                    {
                        Supported = true,
                        Percent = percent,
                        Charging = charging,
                        ChargingKnown = chargingKnown
                    };
                    lock (Gate) { _key = key; _cached = status; _at = DateTime.UtcNow; }
                    return status;
                }
                finally { Interlocked.Exchange(ref _busy, 0); }
            }
            catch { return null; }
        }
    }
}

