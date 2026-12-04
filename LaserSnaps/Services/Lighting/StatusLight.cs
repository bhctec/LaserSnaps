using LaserSnaps.Models;
using LaserSnaps.Services.Device;

namespace LaserSnaps.Services.Lighting
{
    internal static class StatusLight
    {
        internal const int LowPercent = 10;
        internal const string ChargingColor = "00E676";
        internal const string LowColor = "FF3B30";
        internal const string IdleColor = "2979FF";
        internal const string UnknownColor = "FFFFFF";

        internal static string StateKey(BatteryStatus status)
        {
            try
            {
                if (status == null || !status.Supported) return null;
                if (status.Charging) return "charging";
                if (status.Percent <= LowPercent) return "low";
                return "idle";
            }
            catch { return null; }
        }

        internal static string ColorForStatus(BatteryStatus status)
        {
            if (status == null || !status.Supported) return UnknownColor;
            if (status.Charging) return ChargingColor;
            if (status.Percent <= LowPercent) return LowColor;
            return IdleColor;
        }

        internal static string ColorFor(UsbDevice device)
        {
            try { return ColorForStatus(BatteryMonitor.Read(device, false)); }
            catch { return UnknownColor; }
        }
    }
}
