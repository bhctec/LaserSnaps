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

        private void PopulateDesignTimeSamples()
        {
            try
            {
                if (!InDesigner) return;
                var sampleMouse = new UsbDevice
                {
                    Name = "Sample Mouse",
                    Pid = "0084",
                    Manufacturer = "Generic",
                    Status = "OK",
                    Interface = "USB (3 functions)",
                    IsMouse = true,
                    FunctionCount = 3,
                    Functions = "00, 01, 02",
                    Firmware = "1.0"
                };
                try
                {
                    sampleMouse.HardwareOk = true;
                    sampleMouse.HwDpi = MouseSettingsService.DefaultDpi;
                    sampleMouse.HwHz = 1000;
                    sampleMouse.HwStages = new List<int> { 400, 800, 1600, 2400, 3200 };
                    sampleMouse.HwActive = 2;
                }
                catch { }
                _devices = new List<UsbDevice>
                {
                    sampleMouse,
                    new UsbDevice { Name = "Sample Device", Pid = "0000" },
                };
                _active = sampleMouse;
                try
                {
                    DeviceSpecs.Load();
                    if (!DeviceSpecs.Has("0084"))
                    {
                        DeviceSpecs.RegisterDesignSample("0084", new DeviceSpec
                        {
                            Model = sampleMouse.Name,
                            MaxDpi = 20000,
                            Hz = MouseSettingsService.AllowedHz,
                            Tid = 0xFF,
                            ButtonIds = new List<string>
                            {
                                MouseButtons.Middle,
                                MouseButtons.X1,
                                MouseButtons.X2,
                                MouseButtons.DpiPlus,
                                MouseButtons.DpiMinus
                            },
                            Lighting = new LightingInfo
                            {
                                Zones = new List<string>(LaserSnaps.Services.Lighting.LightZones.Generic),
                                Effects = LightingFx.EffectiveEffects(null)
                            },
                            Calibration = new CalibrationSpec { Smart = true, Asymmetric = true }
                        });
                    }
                }
                catch { }
                ResetRanges();
                SetStatus(true, 2);

                try
                {
                    _lightZones = new List<string>(LaserSnaps.Services.Lighting.LightZones.Generic);
                    _activeZone = LaserSnaps.Services.Lighting.LightZones.All;
                    _lightColors.Clear();
                    Color sc;
                    if (!LightingColors.TryParseHex("00FF00", out sc)) sc = Colors.White;
                    foreach (string z in _lightZones) _lightColors[z] = sc;
                    _lightEffect = LightingFx.Spectrum;
                    _lightSpeed = LightingFx.DefaultSpeed.ToString();
                    _lightBright = 15;
                    _lightIdle = 0;
                }
                catch { }
                try { EnsurePickerBitmaps(); } catch { }
                try { BuildSwatches(); } catch { }
                try { ApplyStaticTexts(); } catch { }

                RunSuppressed(() =>
                {
                    DevicePage.DeviceCombo.ItemsSource = null;
                    DevicePage.DeviceCombo.ItemsSource = _devices;
                    DevicePage.DeviceCombo.SelectedItem = sampleMouse;
                });
                try { ShowDetail(sampleMouse); } catch { }
                try { SyncHwTexts(); } catch { }
                try { RebuildProfileCombo(); } catch { }
                try
                {
                    _customColors = new List<string> { "FF0000", "00FF00" };
                    RebuildCustomPanel();
                }
                catch { }
            }
            catch { }
        }

    }
}


