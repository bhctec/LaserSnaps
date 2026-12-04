using System;
using System.Collections.Generic;
using System.ComponentModel;
using LaserSnaps.Services;
using LaserSnaps.Services.Device;

namespace LaserSnaps.Models
{
    public sealed class UsbDevice : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private void Raise(string name)
        {
            try
            {
                var h = PropertyChanged;
                if (h != null) h(this, new PropertyChangedEventArgs(name));
            }
            catch { }
        }
        public string Name { get; set; } = "Unknown USB device";
        public string DeviceId { get; set; } = string.Empty;
        public string Manufacturer { get; set; } = "Unknown";
        public string Status { get; set; } = string.Empty;
        public string Vid { get; set; } = UsbIds.Vendor;
        public string Pid { get; set; } = string.Empty;
        public string Interface { get; set; } = string.Empty;
        public string GuessModel { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public bool IsMouse { get; set; }
        public int FunctionCount { get; set; } = 1;
        public string Functions { get; set; } = string.Empty;
        public string Firmware { get; set; } = string.Empty;

        private volatile bool _hardwareOk;
        private volatile int _hwDpi = -1;
        private volatile int _hwHz = -1;
        public bool HardwareOk { get { return _hardwareOk; } set { _hardwareOk = value; } }
        public int HwDpi { get { return _hwDpi; } set { _hwDpi = value; } }
        public int HwHz { get { return _hwHz; } set { _hwHz = value; } }

        public List<int> HwStages { get; set; }
        public int HwActive { get; set; }

        public string VidPid => "VID_" + Vid + (string.IsNullOrEmpty(Pid) ? string.Empty : ("&PID_" + Pid));
        public string Kind => LanguageService.Get(IsMouse ? "kind.mouse" : "kind.device");

        public string AddressLabel
        {
            get
            {
                try
                {
                    string a = Address ?? string.Empty;
                    if (a.Length == 0) return string.Empty;
                    var sb = new System.Text.StringBuilder(8);
                    foreach (char c in a)
                    {
                        if (sb.Length >= 8) break;
                        if ((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))
                            sb.Append(char.ToUpperInvariant(c));
                    }
                    return sb.ToString();
                }
                catch { return string.Empty; }
            }
        }

        public string CustomName
        {
            get { return _customName; }
            set
            {
                string v = value ?? string.Empty;
                if (string.Equals(v, _customName, StringComparison.Ordinal)) return;
                _customName = v;
                Raise("CustomName");
                Raise("DisplayName");
            }
        }

        private string _customName = string.Empty;

        public string DetailNamePart
        {
            get
            {
                try
                {
                    string pid = string.IsNullOrEmpty(Pid) ? string.Empty : ("PID " + Pid);
                    string addr = AddressLabel;
                    var sb = new System.Text.StringBuilder(24);
                    if (!string.IsNullOrEmpty(pid)) sb.Append(pid);
                    if (!string.IsNullOrEmpty(addr))
                    {
                        if (sb.Length > 0) sb.Append(" \u2022 ");
                        sb.Append(addr);
                    }
                    return sb.ToString();
                }
                catch { return string.Empty; }
            }
        }

        public string DisplayName
        {
            get
            {
                try
                {
                    string kind = Kind;
                    string custom = CustomName;
                    if (!string.IsNullOrEmpty(custom))
                        return string.IsNullOrEmpty(kind) ? custom : (kind + " - " + custom);

                    string rest = DetailNamePart;
                    if (string.IsNullOrEmpty(kind)) return rest;
                    if (string.IsNullOrEmpty(rest)) return kind;
                    return kind + " \u2022 " + rest;
                }
                catch { }
                return "USB device (" + VidPid + ")";
            }
        }

        public override string ToString() => DisplayName;
    }
}


