using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using LaserSnaps.Services.Input;

namespace LaserSnaps.Services
{
    public static class DiagnosticLog
    {
        private const int MaxEntries = 600;

        private static readonly object Gate = new object();
        private static readonly List<Entry> Session = new List<Entry>();

        private sealed class Entry
        {
            public string Level;
            public string Message;
            public string Exception;
        }

        private static void Append(string level, string message, Exception ex)
        {
            lock (Gate)
            {
                Session.Add(new Entry
                {
                    Level = level,
                    Message = Redact(message ?? string.Empty),
                    Exception = ex == null ? null : Redact(ex.ToString())
                });
                if (Session.Count > MaxEntries)
                    Session.RemoveRange(0, Session.Count - MaxEntries);
            }
        }

        public static string ProgramName
        {
            get
            {
                try
                {
                    string name = Assembly.GetEntryAssembly() != null
                        ? Assembly.GetEntryAssembly().GetName().Name
                        : "LaserSnaps";
                    return string.IsNullOrEmpty(name) ? "LaserSnaps" : name;
                }
                catch { return "LaserSnaps"; }
            }
        }

        public static string FileName
        {
            get { return "general.log"; }
        }

        public static string FilePath
        {
            get
            {
                try
                {
                    string dir = AppDomain.CurrentDomain.BaseDirectory;
                    return Path.Combine(dir, FileName);
                }
                catch { return FileName; }
            }
        }

        public static void Info(string message)
        {
            if (!string.IsNullOrWhiteSpace(message)) Append("INFO", message, null);
        }

        public static void Warn(string message, Exception ex = null)
        {
            if (string.IsNullOrWhiteSpace(message) && ex == null) return;
            Append("WARN", message, ex);
        }

        public static void Error(string message, Exception ex = null)
        {
            if (string.IsNullOrWhiteSpace(message) && ex == null) return;
            Append("ERROR", message, ex);
        }

        private static string Redact(string value)
        {
            try
            {
                if (string.IsNullOrEmpty(value)) return value ?? string.Empty;
                string s = value;

                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                if (!string.IsNullOrEmpty(baseDir))
                {
                    s = ReplaceIgnoreCase(s, baseDir, string.Empty);
                    string trimmed = baseDir.TrimEnd('\\');
                    if (!string.IsNullOrEmpty(trimmed)) s = ReplaceIgnoreCase(s, trimmed, string.Empty);
                }

                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(profile))
                    s = ReplaceIgnoreCase(s, profile, "<profile>");

                s = Regex.Replace(s, @"[A-Za-z]:[\\/]Users[\\/][^\\/\s""']+", "<profile>",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

                string user = Environment.UserName;
                if (!string.IsNullOrEmpty(user) && user.Length >= 2)
                    s = ReplaceToken(s, user, "<user>");

                string domain;
                try { domain = Environment.UserDomainName; } catch { domain = string.Empty; }
                if (!string.IsNullOrEmpty(domain) && domain.Length >= 2)
                    s = ReplaceToken(s, domain, "<domain>");

                string machine = Environment.MachineName;
                if (!string.IsNullOrEmpty(machine) && machine.Length >= 2)
                    s = ReplaceToken(s, machine, "<host>");

                var sb = new StringBuilder(s.Length);
                foreach (char c in s)
                {
                    if (c == '\r' || c == '\n' || c == '\t' || !char.IsControl(c))
                        sb.Append(c);
                }
                return sb.ToString();
            }
            catch { return "(redacted)"; }
        }

        private static string ReplaceIgnoreCase(string value, string token, string replacement)
        {
            if (string.IsNullOrEmpty(value) || string.IsNullOrEmpty(token)) return value;
            return Regex.Replace(value, Regex.Escape(token), replacement,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static string ReplaceToken(string value, string token, string replacement)
        {
            if (string.IsNullOrEmpty(value) || string.IsNullOrEmpty(token)) return value;
            string pattern = @"(?<![A-Za-z0-9])" + Regex.Escape(token) + @"(?![A-Za-z0-9])";
            return Regex.Replace(value, pattern, replacement,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        public static string WriteReport(IList<KeyValuePair<string, string>> runtime)
        {
            string path = FilePath;
            try
            {
                var sb = new StringBuilder(4096);
                sb.AppendLine("LaserSnaps diagnostic log");
                sb.AppendLine();

                sb.AppendLine("[Application]");
                AppendApp(sb);
                sb.AppendLine();

                sb.AppendLine("[Operating system]");
                AppendOs(sb);
                sb.AppendLine();

                sb.AppendLine("[Runtime]");
                AppendRuntime(sb);
                sb.AppendLine();

                if (runtime != null && runtime.Count > 0)
                {
                    sb.AppendLine("[Project state]");
                    foreach (var kv in runtime)
                    {
                        if (string.IsNullOrEmpty(kv.Key)) continue;
                        sb.Append(kv.Key).Append(" = ")
                          .AppendLine(Redact(kv.Value ?? string.Empty));
                    }
                    sb.AppendLine();
                }

                sb.AppendLine("[Buttons]");
                sb.Append(ButtonDiagnostics.Snapshot());
                sb.AppendLine();

                sb.Append(ButtonReport.Build());
                sb.AppendLine();

                sb.AppendLine("[Log]");
                lock (Gate)
                {
                    if (Session.Count == 0)
                        sb.AppendLine("(empty)");
                    else
                        foreach (Entry e in Session)
                            AppendEntry(sb, e);
                }
                sb.AppendLine();

                lock (Gate)
                {
                    string dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);
                    File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
                }
                return path;
            }
            catch { return path; }
        }

        private static void AppendEntry(StringBuilder sb, Entry e)
        {
            var text = new StringBuilder(160);
            text.Append(e.Message);
            if (!string.IsNullOrEmpty(e.Exception))
            {
                if (text.Length > 0) text.Append(" | ");
                text.Append(e.Exception);
            }
            string[] lines = text.ToString().Split('\n');
            sb.Append((e.Level ?? "INFO").PadRight(5)).Append(' ')
              .AppendLine(lines.Length > 0 ? lines[0].TrimEnd('\r') : string.Empty);
            for (int i = 1; i < lines.Length; i++)
                sb.Append("                               ").AppendLine(lines[i].TrimEnd('\r'));
        }

        private static void AppendApp(StringBuilder sb)
        {
            try
            {
                Assembly asm = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
                sb.AppendLine("Name = " + ProgramName);
                sb.AppendLine("Version = " + Safe(() => AssemblyVersion(asm)));
            }
            catch { }
        }

        private static string AssemblyVersion(Assembly asm)
        {
            try
            {
                var attrs = asm.GetCustomAttributes(typeof(AssemblyFileVersionAttribute), false);
                if (attrs != null && attrs.Length > 0)
                {
                    string ver = ((AssemblyFileVersionAttribute)attrs[0]).Version;
                    if (!string.IsNullOrEmpty(ver)) return ver;
                }
            }
            catch { }
            try { return asm.GetName().Version.ToString(3); }
            catch { return asm.GetName().Version.ToString(); }
        }

        private static void AppendOs(StringBuilder sb)
        {
            try
            {
                sb.AppendLine("Product = " + Safe(WindowsProductName));
                sb.AppendLine("Version = " + Safe(WindowsVersionName));
                sb.AppendLine("Build = " + Safe(WindowsBuild));
                sb.AppendLine("Edition = " + Safe(WindowsEdition));
                sb.AppendLine("64-bit OS = " + Environment.Is64BitOperatingSystem);
            }
            catch { }
        }

        private static void AppendRuntime(StringBuilder sb)
        {
            try
            {
                sb.AppendLine(".NET = " + Safe(() => Environment.Version.ToString()));
                sb.AppendLine("CLR = " + Safe(() => RuntimeEnvironment()));
                sb.AppendLine("Process = " + (Environment.Is64BitProcess ? "64-bit" : "32-bit"));
            }
            catch { }
        }

        private static string Safe(Func<string> get)
        {
            try { return get() ?? string.Empty; } catch { return "(unavailable)"; }
        }

        private static string Safe(string value)
        {
            return string.IsNullOrEmpty(value) ? "(unknown)" : value;
        }

        private static string RuntimeEnvironment()
        {
            try { return typeof(object).Assembly.ImageRuntimeVersion; }
            catch { return ".NET Framework"; }
        }

        private static string Reg(string subKey, string name)
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(subKey))
                {
                    if (key == null) return string.Empty;
                    return Convert.ToString(key.GetValue(name, string.Empty), CultureInfo.InvariantCulture);
                }
            }
            catch { return string.Empty; }
        }

        private const string NtKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

        private static string WindowsProductName
        {
            get
            {
                try
                {
                    string name = Reg(NtKey, "ProductName");
                    int build;
                    if (int.TryParse(Reg(NtKey, "CurrentBuildNumber"), NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out build) && build >= 22000)
                    {
                        name = string.IsNullOrEmpty(name) ? "Windows 11" : name.Replace("Windows 10", "Windows 11");
                    }
                    return string.IsNullOrEmpty(name) ? "Windows" : name;
                }
                catch { return string.Empty; }
            }
        }
        private static string WindowsVersionName
        {
            get
            {
                string display = Reg(NtKey, "DisplayVersion");
                string release = Reg(NtKey, "ReleaseId");
                return !string.IsNullOrEmpty(display) ? display : release;
            }
        }
        private static string WindowsBuild
        {
            get
            {
                string build = Reg(NtKey, "CurrentBuildNumber");
                string ubr = Reg(NtKey, "UBR");
                return string.IsNullOrEmpty(ubr) ? build : build + "." + ubr;
            }
        }
        private static string WindowsEdition { get { return Reg(NtKey, "EditionID"); } }
    }
}


