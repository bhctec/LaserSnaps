using System;
using System.Windows;
using LaserSnaps.Services;
using LaserSnaps.Services.Update;
using LaserSnaps.Shell;

namespace LaserSnaps.Pages
{
    public partial class UpdateWindow : Window
    {
        private bool _installing;
        private bool _finished;
        private int _logCount;

        internal UpdateWindow(Window owner)
        {
            InitializeComponent();
            if (owner != null)
            {
                try { Owner = owner; } catch { }
            }
            UpdateAuto.Changed += UpdateAuto_Changed;
            Closed += (s, e) =>
            {
                UpdateAuto.Changed -= UpdateAuto_Changed;
                ThemeService.Changed -= ThemeService_Changed;
            };
            RefreshTexts();
            ShowConfirm();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            WindowChromeController.ApplyImmersiveDarkMode(this);
            try { ThemeService.Changed += ThemeService_Changed; } catch { }
        }

        private void ThemeService_Changed(object sender, EventArgs e)
        {
            try
            {
                if (Dispatcher.CheckAccess()) WindowChromeController.ApplyImmersiveDarkMode(this);
                else Dispatcher.BeginInvoke(new Action(() => WindowChromeController.ApplyImmersiveDarkMode(this)));
            }
            catch { }
        }

        private void RefreshTexts()
        {
            try
            {
                if (UpdateTitleText != null) UpdateTitleText.Text = LanguageService.Get("update.title");
                if (UpdateButton != null) UpdateButton.Content = LanguageService.Get("update.install");
                if (LaterButton != null)
                    LaterButton.Content = LanguageService.Get(_finished ? "update.close" : "update.later");
                if (CancelButton != null) CancelButton.Content = LanguageService.Get("update.cancel");
            }
            catch { }
        }

        private void ShowConfirm()
        {
            UpdateRelease release = UpdateAuto.Latest;
            try
            {
                string latest = release == null ? string.Empty : release.Version;
                if (UpdateVersionText != null)
                {
                    UpdateVersionText.Text = LanguageService.Format("update.current", UpdateAuto.CurrentVersion)
                        + (string.IsNullOrEmpty(latest) ? string.Empty : "  \u2192  v" + latest);
                }
                if (UpdateStatusText != null && release != null)
                    UpdateStatusText.Text = LanguageService.Format("update.available", release.Version);
            }
            catch { }
            UpdateButton.Visibility = Visibility.Visible;
            LaterButton.Visibility = Visibility.Visible;
            CancelButton.Visibility = Visibility.Collapsed;
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            UpdatePercentText.Visibility = Visibility.Collapsed;
            UpdateLogList.Visibility = Visibility.Collapsed;
        }

        private void ShowProgress()
        {
            _installing = true;
            if (UpdateButton != null) UpdateButton.Visibility = Visibility.Collapsed;
            if (LaterButton != null) LaterButton.Visibility = Visibility.Collapsed;
            if (CancelButton != null) CancelButton.Visibility = Visibility.Visible;
            if (UpdateProgressBar != null) UpdateProgressBar.Visibility = Visibility.Visible;
            if (UpdatePercentText != null) UpdatePercentText.Visibility = Visibility.Visible;
            if (UpdateLogList != null) UpdateLogList.Visibility = Visibility.Visible;
            RefreshProgress();
        }

        private void ShowFailed()
        {
            _installing = false;
            _finished = true;
            if (UpdateButton != null)
            {
                UpdateButton.Visibility = Visibility.Visible;
                UpdateButton.Content = LanguageService.Get("update.install");
            }
            if (CancelButton != null) CancelButton.Visibility = Visibility.Collapsed;
            if (LaterButton != null)
            {
                LaterButton.Visibility = Visibility.Visible;
                LaterButton.Content = LanguageService.Get("update.close");
            }
        }

        private void UpdateAuto_Changed(object sender, EventArgs e)
        {
            try { RefreshProgress(); } catch { }
        }

        private void RefreshProgress()
        {
            if (!_installing) return;
            try
            {
                if (UpdateProgressBar != null) UpdateProgressBar.Value = UpdateAuto.Percent;
                if (UpdatePercentText != null) UpdatePercentText.Text = UpdateAuto.Percent.ToString() + "%";

                string phase = string.Empty;
                if (!string.IsNullOrEmpty(UpdateAuto.Phase) && UpdateAuto.Phase != "idle")
                {
                    string key = "update.phase_" + UpdateAuto.Phase;
                    phase = LanguageService.Get(key);
                    if (string.Equals(phase, key, StringComparison.Ordinal)) phase = string.Empty;
                }
                if (UpdateStatusText != null)
                {
                    if (!string.IsNullOrEmpty(UpdateAuto.LastError))
                        UpdateStatusText.Text = LanguageService.Get("update.failed") + " " + UpdateAuto.LastError;
                    else if (phase.Length > 0)
                        UpdateStatusText.Text = phase;
                }

                if (UpdateLogList != null)
                {
                    string[] lines = UpdateAuto.SnapshotLog();
                    if (lines.Length != _logCount)
                    {
                        _logCount = lines.Length;
                        UpdateLogList.ItemsSource = lines;
                        if (lines.Length > 0) UpdateLogList.ScrollIntoView(lines[lines.Length - 1]);
                    }
                }

                if (!UpdateAuto.IsBusy && !string.IsNullOrEmpty(UpdateAuto.LastError)) ShowFailed();
            }
            catch { }
        }

        private async void UpdateButton_Click(object sender, RoutedEventArgs e)
        {
            if (_installing) return;
            ShowProgress();
            try { await UpdateAuto.InstallAsync(); } catch (Exception ex) { DiagnosticLog.Error("update.install", ex); }
            if (!string.IsNullOrEmpty(UpdateAuto.LastError)) ShowFailed();
        }

        private void LaterButton_Click(object sender, RoutedEventArgs e)
        {
            try { Close(); } catch { }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            try { UpdateAuto.Cancel(); } catch { }
        }
    }
}