using System;
using System.IO;
using System.Reflection;
using System.Security;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace LaserSnaps.Services.Storage
{

    public static class StartupService
    {
        public const string BackgroundArg = "/background";
        private const string LegacyValueName = "LaserSnaps";
        private const string LegacyRunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        private const string LegacyApprovedKeyPath =
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        public static string TaskName
        {
            get { return "LaserSnaps_" + UserSid(); }
        }

        private static string UserSid()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    if (identity.User != null) return identity.User.Value;
                }
            }
            catch { }
            try { return Environment.UserName; } catch { return "User"; }
        }

        private static string UserName()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    if (!string.IsNullOrEmpty(identity.Name)) return identity.Name;
                }
            }
            catch { }
            try { return Environment.UserDomainName + "\\" + Environment.UserName; }
            catch { return Environment.UserName; }
        }

        private static string ExePath()
        {
            try
            {
                string p = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(p)) return p;
            }
            catch { }
            try { return System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName; }
            catch { return string.Empty; }
        }

        public static bool StartHidden()
        {
            try
            {
                string[] args = null;
                try { args = Environment.GetCommandLineArgs(); } catch { args = null; }
                if (args == null) return false;
                foreach (string a in args)
                {
                    if (string.Equals((a ?? string.Empty).Trim(), BackgroundArg, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch { }
            return false;
        }

        public static bool IsEnabled()
        {
            return TaskExists() || LegacyValueExists();
        }

        public static bool SetEnabled(bool enabled)
        {
            try
            {
                if (enabled) return Register();
                DeleteTask();
                RemoveLegacyValue();
                return !IsEnabled();
            }
            catch { return false; }
        }

        public static void EnsureCurrent()
        {
            try
            {
                if (!TaskExists())
                {
                    if (LegacyValueExists()) Register();
                    return;
                }
                string path;
                string args;
                TaskAction(out path, out args);
                if (string.IsNullOrEmpty(path)) return;
                string exe = ExePath();
                bool current = !string.IsNullOrEmpty(exe) &&
                    string.Equals(path, exe, StringComparison.OrdinalIgnoreCase) &&
                    args.IndexOf(BackgroundArg, StringComparison.OrdinalIgnoreCase) >= 0;
                if (!current) Register();
            }
            catch { }
        }

        private static bool Register()
        {
            string exe = ExePath();
            if (string.IsNullOrEmpty(exe)) return false;
            string dir = Path.GetDirectoryName(exe);
            if (string.IsNullOrEmpty(dir)) return false;
            string file = Path.Combine(dir,
                "startup-task-" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                File.WriteAllText(file, BuildXml(exe), Encoding.Unicode);
                if (!RunSchtasks("/Create /TN " + Quote(TaskName) + " /XML " + Quote(file) + " /F"))
                    return false;
            }
            catch { return false; }
            finally
            {
                try { File.Delete(file); } catch { }
            }
            RemoveLegacyValue();
            return TaskExists();
        }

        private static void DeleteTask()
        {
            RunSchtasks("/Delete /TN " + Quote(TaskName) + " /F");
        }

        private static bool TaskExists()
        {
            return RunSchtasks("/Query /TN " + Quote(TaskName));
        }

        private static bool RunSchtasks(string arguments)
        {
            try
            {
                System.Diagnostics.ProcessStartInfo info =
                    new System.Diagnostics.ProcessStartInfo("schtasks.exe", arguments);
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                info.RedirectStandardOutput = true;
                info.RedirectStandardError = true;
                using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(info))
                {
                    if (p == null) return false;
                    p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    p.WaitForExit();
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        private static string Quote(string value)
        {
            return "\"" + (value ?? string.Empty) + "\"";
        }

        private static string BuildXml(string exe)
        {
            string user = SecurityElement.Escape(UserName());
            string command = SecurityElement.Escape(exe);
            StringBuilder sb = new StringBuilder();
            sb.Append("<Task version=\"1.3\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">");
            sb.Append("<RegistrationInfo><Description>LaserSnaps auto start</Description></RegistrationInfo>");
            sb.Append("<Triggers>");
            sb.Append("<LogonTrigger><Enabled>true</Enabled><UserId>").Append(user)
              .Append("</UserId><Delay>PT1S</Delay></LogonTrigger>");
            sb.Append("<SessionStateChangeTrigger><Enabled>true</Enabled><UserId>").Append(user)
              .Append("</UserId><StateChange>ConsoleConnect</StateChange><Delay>PT1S</Delay>")
              .Append("</SessionStateChangeTrigger>");
            sb.Append("</Triggers>");
            sb.Append("<Principals><Principal id=\"Author\"><UserId>").Append(user)
              .Append("</UserId><LogonType>InteractiveToken</LogonType>")
              .Append("<RunLevel>LeastPrivilege</RunLevel></Principal></Principals>");
            sb.Append("<Settings>");
            sb.Append("<MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>");
            sb.Append("<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>");
            sb.Append("<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>");
            sb.Append("<AllowHardTerminate>true</AllowHardTerminate>");
            sb.Append("<StartWhenAvailable>false</StartWhenAvailable>");
            sb.Append("<RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>");
            sb.Append("<IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd>")
              .Append("<RestartOnIdle>false</RestartOnIdle></IdleSettings>");
            sb.Append("<AllowStartOnDemand>true</AllowStartOnDemand>");
            sb.Append("<Enabled>true</Enabled>");
            sb.Append("<Hidden>false</Hidden>");
            sb.Append("<RunOnlyIfIdle>false</RunOnlyIfIdle>");
            sb.Append("<WakeToRun>false</WakeToRun>");
            sb.Append("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>");
            sb.Append("<Priority>7</Priority>");
            sb.Append("</Settings>");
            sb.Append("<Actions Context=\"Author\"><Exec><Command>").Append(command)
              .Append("</Command><Arguments>").Append(BackgroundArg)
              .Append("</Arguments></Exec></Actions>");
            sb.Append("</Task>");
            return sb.ToString();
        }

        private static object OpenService()
        {
            try
            {
                Type type = Type.GetTypeFromProgID("Schedule.Service");
                if (type == null) return null;
                object service = Activator.CreateInstance(type);
                type.InvokeMember("Connect", BindingFlags.InvokeMethod, null, service,
                    new object[] { null, null, null, null });
                return service;
            }
            catch { return null; }
        }

        private static void TaskAction(out string path, out string args)
        {
            path = string.Empty;
            args = string.Empty;
            try
            {
                object service = OpenService();
                if (service == null) return;
                object folder = service.GetType().InvokeMember("GetFolder",
                    BindingFlags.InvokeMethod, null, service, new object[] { "\\" });
                object task = folder.GetType().InvokeMember("GetTask",
                    BindingFlags.InvokeMethod, null, folder, new object[] { TaskName });
                object definition = task.GetType().InvokeMember("Definition",
                    BindingFlags.GetProperty, null, task, null);
                object actions = definition.GetType().InvokeMember("Actions",
                    BindingFlags.GetProperty, null, definition, null);
                int count = (int)actions.GetType().InvokeMember("Count",
                    BindingFlags.GetProperty, null, actions, null);
                if (count < 1) return;
                object action = actions.GetType().InvokeMember("Item",
                    BindingFlags.GetProperty, null, actions, new object[] { 1 });
                try
                {
                    path = (string)action.GetType().InvokeMember("Path",
                        BindingFlags.GetProperty, null, action, null) ?? string.Empty;
                }
                catch { }
                try
                {
                    args = (string)action.GetType().InvokeMember("Arguments",
                        BindingFlags.GetProperty, null, action, null) ?? string.Empty;
                }
                catch { }
            }
            catch { }
        }

        private static bool LegacyValueExists()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(LegacyRunKeyPath, false))
                {
                    return key != null && key.GetValue(LegacyValueName) != null;
                }
            }
            catch { return false; }
        }

        private static void RemoveLegacyValue()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(LegacyRunKeyPath, true))
                {
                    if (key != null) key.DeleteValue(LegacyValueName, false);
                }
            }
            catch { }
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(LegacyApprovedKeyPath, true))
                {
                    if (key != null) key.DeleteValue(LegacyValueName, false);
                }
            }
            catch { }
        }
    }
}
