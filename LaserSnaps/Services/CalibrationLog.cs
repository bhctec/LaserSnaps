using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LaserSnaps.Services
{
    public sealed class CalibrationLog
    {
        public const string FileName = "calibration.log";

        private const int MaxRaw = 6000;

        private readonly StringBuilder _head = new StringBuilder(8192);
        private readonly List<string> _raw = new List<string>(1024);

        public string Text
        {
            get
            {
                try
                {
                    var sb = new StringBuilder(_head.Length + _raw.Count * 40 + 32);
                    sb.Append(_head);
                    sb.Append("RAW count=").Append(_raw.Count).Append('\n');
                    foreach (string line in _raw) sb.Append(line).Append('\n');
                    return sb.ToString();
                }
                catch { return _head.ToString(); }
            }
        }

        public void Head(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            _head.Append(line).Append('\n');
        }

        public void Raw(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            if (_raw.Count >= MaxRaw) return;
            _raw.Add(line);
        }

        public string Save(string tail)
        {
            string path = Path;
            try
            {
                var sb = new StringBuilder(_head.Length + _raw.Count * 40 + 64);
                sb.Append(_head);
                sb.Append("RAW count=").Append(_raw.Count).Append('\n');
                foreach (string line in _raw) sb.Append(line).Append('\n');
                if (!string.IsNullOrEmpty(tail))
                {
                    sb.Append('\n').Append(tail.TrimEnd()).Append('\n');
                }
                string dir = System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
            return path;
        }

        public static string Path
        {
            get
            {
                try { return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName); }
                catch { return FileName; }
            }
        }

        public static string Hex(byte[] data)
        {
            if (data == null || data.Length == 0) return "-";
            int last = data.Length - 1;
            while (last >= 0 && data[last] == 0) last--;
            if (last < 0) return "-";
            var sb = new StringBuilder(last * 2 + 2);
            for (int i = 0; i <= last; i++) sb.Append(data[i].ToString("X2"));
            return sb.ToString();
        }

        public static string Hex(byte[] data, int max)
        {
            if (data == null || data.Length == 0) return "-";
            int last = data.Length - 1;
            while (last >= 0 && data[last] == 0) last--;
            if (last < 0) return "-";
            int n = Math.Min(last, max - 1);
            var sb = new StringBuilder(n * 2 + 2);
            for (int i = 0; i <= n; i++) sb.Append(data[i].ToString("X2"));
            if (last > n) sb.Append("..");
            return sb.ToString();
        }
    }
}

