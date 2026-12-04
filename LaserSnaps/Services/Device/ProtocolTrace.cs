using System;
using System.Collections.Generic;
using System.Text;

namespace LaserSnaps.Services.Device
{
    public static class ProtocolTrace
    {
        private const int MaxRecords = 2000;

        private static readonly object Gate = new object();
        private static readonly List<TraceRecord> Buffer = new List<TraceRecord>(128);
        private static volatile bool _enabled;

        public static bool Enabled { get { return _enabled; } }

        private sealed class TraceRecord
        {
            public byte Cls;
            public byte Cmd;
            public int Tid;
            public int Size;
            public OpResult Result;
            public byte[] Args;
            public byte[] Resp;
        }

        public static void Start()
        {
            lock (Gate)
            {
                Buffer.Clear();
                _enabled = true;
            }
        }

        public static void Stop()
        {
            _enabled = false;
        }

        public static void Record(string pid, int tid, byte cls, byte cmd,
            byte[] args, int size, OpResult result, byte[] resp)
        {
            if (!_enabled) return;
            try
            {
                var rec = new TraceRecord
                {
                    Cls = cls,
                    Cmd = cmd,
                    Tid = tid,
                    Size = size,
                    Result = result,
                    Args = Slice(args, size),
                    Resp = resp
                };
                lock (Gate)
                {
                    if (Buffer.Count >= MaxRecords)
                        Buffer.RemoveRange(0, Buffer.Count - MaxRecords + 1);
                    Buffer.Add(rec);
                }
            }
            catch { }
        }

        private static byte[] Slice(byte[] data, int size)
        {
            if (data == null || size <= 0) return null;
            int n = Math.Min(size, data.Length);
            if (n <= 0) return null;
            var copy = new byte[n];
            System.Buffer.BlockCopy(data, 0, copy, 0, n);
            return copy;
        }

        public static int Count
        {
            get
            {
                try { lock (Gate) return Buffer.Count; }
                catch { return 0; }
            }
        }

        public static string Dump()
        {
            var sb = new StringBuilder(2048);
            try
            {
                lock (Gate)
                {
                    foreach (TraceRecord r in Buffer)
                    {
                        sb.Append("P ")
                          .Append(r.Result == OpResult.Ok ? "ok" : (r.Result == OpResult.NotSupported ? "ns" : "er"))
                          .Append(" c").Append(r.Cls.ToString("X2"))
                          .Append(" i").Append(r.Cmd.ToString("X2"))
                          .Append(" t").Append(r.Tid.ToString("X2"))
                          .Append(" n").Append(r.Size)
                          .Append(" a=").Append(Hex(r.Args))
                          .Append(" r=").Append(Hex(r.Resp))
                          .Append('\n');
                    }
                }
            }
            catch { }
            return sb.ToString();
        }

        private static string Hex(byte[] data)
        {
            if (data == null || data.Length == 0) return "-";
            int last = data.Length - 1;
            while (last >= 0 && data[last] == 0) last--;
            if (last < 0) return "-";
            var sb = new StringBuilder(last * 2 + 2);
            for (int i = 0; i <= last; i++)
                sb.Append(data[i].ToString("X2"));
            return sb.ToString();
        }
    }
}


