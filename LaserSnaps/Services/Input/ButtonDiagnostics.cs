using System;
using System.Collections.Generic;
using System.Text;

namespace LaserSnaps.Services.Input
{
    internal static class ButtonDiagnostics
    {
        private static readonly object Gate = new object();
        private static readonly List<string> Order = new List<string>();
        private static readonly Dictionary<string, string> Values =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, int> Counts =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> Issues = new List<string>();

        public static void Set(string key, string value)
        {
            try
            {
                if (string.IsNullOrEmpty(key)) return;
                string text = value ?? string.Empty;
                if (text.Length > 400) text = text.Substring(0, 400) + "...";
                lock (Gate)
                {
                    if (!Values.ContainsKey(key)) Order.Add(key);
                    Values[key] = text;
                }
            }
            catch { }
        }

        public static void Count(string key)
        {
            try
            {
                if (string.IsNullOrEmpty(key)) return;
                lock (Gate)
                {
                    int n;
                    Counts.TryGetValue(key, out n);
                    Counts[key] = n + 1;
                }
            }
            catch { }
        }

        public static void Issue(string issue)
        {
            try
            {
                if (string.IsNullOrEmpty(issue)) return;
                lock (Gate)
                {
                    foreach (string existing in Issues)
                        if (string.Equals(existing, issue, StringComparison.OrdinalIgnoreCase)) return;
                    Issues.Add(issue);
                }
            }
            catch { }
        }

        public static void ClearIssue(string issue)
        {
            try
            {
                lock (Gate)
                {
                    for (int i = Issues.Count - 1; i >= 0; i--)
                        if (string.Equals(Issues[i], issue, StringComparison.OrdinalIgnoreCase))
                            Issues.RemoveAt(i);
                }
            }
            catch { }
        }

        private static string ActivePid = string.Empty;

        public static void Begin(string pid)
        {
            try
            {
                if (string.IsNullOrEmpty(pid)) return;
                lock (Gate)
                {
                    if (!string.Equals(ActivePid, pid, StringComparison.OrdinalIgnoreCase))
                    {
                        ActivePid = pid;
                        Order.Clear();
                        Values.Clear();
                        Counts.Clear();
                        Issues.Clear();
                    }
                }
                Set("Device.Pid", pid);
            }
            catch { }
        }

        public static string Snapshot()
        {
            var sb = new StringBuilder(1024);
            try
            {
                lock (Gate)
                {
                    foreach (string key in Order)
                    {
                        string value;
                        if (!Values.TryGetValue(key, out value)) continue;
                        sb.Append(key).Append(" = ").AppendLine(value ?? string.Empty);
                    }
                    foreach (var kv in Counts)
                        sb.Append(kv.Key).Append(" = ").Append(kv.Value).AppendLine();
                    if (Issues.Count == 0)
                    {
                        sb.AppendLine("Issue.None = 1");
                    }
                    else
                    {
                        foreach (string issue in Issues)
                            sb.Append("Issue.").AppendLine(issue);
                    }
                }
            }
            catch { }
            return sb.ToString();
        }
    }
}

