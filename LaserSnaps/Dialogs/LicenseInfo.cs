using System;
using System.IO;
using System.Windows;

namespace LaserSnaps.Dialogs
{
    internal static class LicenseInfo
    {
        internal const string AcceptedKey = "license.accepted";
        internal const string Version = "PolyForm-Shield-1.0.0";
        internal const string FileName = "LICENSE.txt";
        internal const string NoticeFileName = "NOTICE.txt";

        internal static string ReadText()
        {
            string text = ReadResource(FileName);
            if (string.IsNullOrEmpty(text)) text = ReadFile(FileName);
            string notice = ReadResource(NoticeFileName);
            if (string.IsNullOrEmpty(notice)) return text;
            return notice.TrimEnd() + Environment.NewLine + Environment.NewLine + text;
        }

        private static string ReadResource(string name)
        {
            try
            {
                var resource = Application.GetResourceStream(new Uri(name, UriKind.Relative));
                if (resource == null || resource.Stream == null) return string.Empty;
                using (resource.Stream)
                using (var reader = new StreamReader(resource.Stream))
                    return reader.ReadToEnd();
            }
            catch { return string.Empty; }
        }

        private static string ReadFile(string name)
        {
            try
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name);
                return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
            }
            catch { return string.Empty; }
        }
    }
}
