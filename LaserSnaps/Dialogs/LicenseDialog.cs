using System;
using System.Windows;
using LaserSnaps.Services;
using LaserSnaps.Services.Storage;

namespace LaserSnaps.Dialogs
{
    internal static class LicenseDialog
    {
        internal static bool EnsureAccepted()
        {
            try
            {
                string accepted = GeneralStore.Get(LicenseInfo.AcceptedKey, string.Empty);
                if (string.Equals(accepted, LicenseInfo.Version, StringComparison.Ordinal))
                    return true;

                try
                {
                    string code = LanguageService.LoadSaved();
                    if (!LanguageService.Load(code))
                        LanguageService.Load(LanguageService.DetectSystem());
                }
                catch { }

                Window window = Build(null, true);
                try
                {
                    window.ShowInTaskbar = true;
                    window.Activate();
                }
                catch { }

                if (window.ShowDialog() == true)
                {
                    GeneralStore.Set(LicenseInfo.AcceptedKey, LicenseInfo.Version);
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                try { DiagnosticLog.Error("License notice", ex); } catch { }
                return false;
            }
        }

        internal static void ShowNotice(Window owner)
        {
            try { Build(owner, false).ShowDialog(); } catch { }
        }

        internal static Window Build(Window owner, bool askAcceptance)
        {
            return new Pages.LicenseWindow(owner, askAcceptance);
        }
    }
}
