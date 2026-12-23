using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LaserSnaps.Models;
using LaserSnaps.Services;
using LaserSnaps.Shell;
using LaserSnaps.Services.Device;
using LaserSnaps.Services.Input;
using LaserSnaps.Services.Lighting;
using LaserSnaps.Services.Storage;
using WinForms = System.Windows.Forms;

namespace LaserSnaps
{
    public partial class MainWindow
    {

        private void InitLanguage()
        {
            _langLoading = true;
            try
            {
                string saved = LanguageService.LoadSaved();
                if (!LanguageService.Load(saved))
                {
                    try { DiagnosticLog.Warn("lang.unknown " + saved); } catch { }
                    LanguageService.Load(LanguageService.DetectSystem());
                }
                ApplyLanguage();
                try
                {
                    if (GeneralStore.Get("LANG", null) == null)
                        LanguageService.SaveSelected(LanguageService.UsesSystemDefault
                            ? LanguageService.SystemCode
                            : LanguageService.Current);
                }
                catch { }
            }
            catch { }
            finally { _langLoading = false; }
        }


        private void ApplyStaticTexts()
        {
            try
            {
                ViewHomeItem.Header = LanguageService.Get("menu.home");
                ViewButtonsItem.Header = LanguageService.Get("menu.buttons");
                ViewColorItem.Header = LanguageService.Get("menu.color");
                ViewSettingsItem.Header = LanguageService.Get("menu.mouse");
                if (_updateMenuItem != null)
                {
                    string update = LanguageService.Get("menu.update");
                    _updateMenuItem.Header = update;
                    System.Windows.Automation.AutomationProperties.SetName(_updateMenuItem, update);
                }
                System.Windows.Automation.AutomationProperties.SetName(
                    TitleMinimizeButton, LanguageService.Get("a11y.minimize"));
                System.Windows.Automation.AutomationProperties.SetName(
                    TitleCloseButton, LanguageService.Get("a11y.close"));
                UpdateBatteryUi();
                RefreshAboutPage();
                if (DevicePage != null)
                {
                    DevicePage.RefreshButton.Content = LanguageService.Get("btn.refresh");
                    DevicePage.DeviceGroupTitle.Text = LanguageService.Get("group.device");
                    DevicePage.DpiLabel.Text = LanguageService.Get("lbl.dpi");
                    DevicePage.HzGroupTitle.Text = LanguageService.Get("group.hz");
                    var hzTip = DevicePage.HzHelpIcon.ToolTip as ToolTip;
                    if (hzTip != null)
                        hzTip.Content = LanguageService.Get("hz.description");
                    DevicePage.DetailGroupTitle.Text = LanguageService.Get("group.detail");
                    DevicePage.LblName.Text = LanguageService.Get("lbl.name");
                    DevicePage.DetailRenameButton.Content = LanguageService.Get("device.rename");
                    if (DevicePage.ProfileRenameButton != null)
                        DevicePage.ProfileRenameButton.Content = LanguageService.Get("profile.rename");
                    DevicePage.DetailResetButton.Content = LanguageService.Get("device.reset");
                    DevicePage.LblVidPid.Text = LanguageService.Get("lbl.vidpid");
                    DevicePage.LblMfr.Text = LanguageService.Get("lbl.manufacturer");
                    DevicePage.LblStatus.Text = LanguageService.Get("lbl.state");
                    DevicePage.LblIface.Text = LanguageService.Get("lbl.iface");
                    DevicePage.LblFuncs.Text = LanguageService.Get("lbl.funcs");
                    DevicePage.LblDeviceId.Text = LanguageService.Get("lbl.deviceid");
                }
                RefreshButtonsLanguage();
                RefreshLightingLanguage();
                RefreshTrackingLanguage();
            }
            catch { }
        }


        internal void ApplyLanguage()
        {
            try
            {
                FlowDirection = LanguageService.IsRightToLeft
                    ? System.Windows.FlowDirection.RightToLeft
                    : System.Windows.FlowDirection.LeftToRight;
                ApplyStaticTexts();
                SetStatus(_connected, _connectedCount);
                BindDevices();
                ShowDetail(_active);
                SyncHwTexts();
                RefreshStageUi();
                RebuildProfileCombo();
                EnsureContrast();
            }
            catch { }
        }

    }
}


