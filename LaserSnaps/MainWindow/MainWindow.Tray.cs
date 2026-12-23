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

        private void SetupTrayIcon()
        {
            _tray?.Initialize();
        }


        internal void SyncTrayTexts()
        {
            _tray?.UpdateTexts();
        }


        private void HideToTray()
        {
            try
            {

                try { RememberDpiSelection(); } catch { }
                try { if (_autoHardwarePending) SaveUiProfileToSlot(); } catch { }
                try { DiscardUnsavedUiChanges(); } catch { }
                try
                {
                    if (RestoreLastDpiSelection()) { RefreshStageUi(); SyncHwTexts(); }
                }
                catch { }
                try { ShowInTaskbar = false; } catch { }
                try { Hide(); } catch { }
                RefreshOnScreenFlag();
                _tray?.SetVisible(true);
                SyncTrayTexts();
                TrimWorkingSetWhenIdle();
            }
            catch { }
        }


        private void RestoreFromTray()
        {
            try
            {

                ShowHomeTab();
                try { Show(); } catch { }
                try { WindowState = WindowState.Normal; } catch { }
                try { ShowInTaskbar = true; } catch { }
                try { UpdateLayout(); } catch { }
                try { PositionBottomRight(); } catch { }
                try { Activate(); } catch { }
                RefreshOnScreenFlag();
                try { ButtonsView?.OnShellShown(); } catch { }
                SyncTrayTexts();
            }
            catch { }
        }


        private bool IsShownOnScreen()
        {
            try
            {
                return !_closed && IsVisible && WindowState != WindowState.Minimized;
            }
            catch { return false; }
        }


        private volatile bool _onScreen = true;


        internal bool ShownOnScreen
        {
            get { return _onScreen; }
        }


        private void RefreshOnScreenFlag()
        {
            try { _onScreen = IsShownOnScreen(); }
            catch { _onScreen = false; }
        }


        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);
            try
            {
                if (WindowState == WindowState.Maximized)
                {
                    WindowState = WindowState.Normal;
                    return;
                }
                RefreshOnScreenFlag();
                if (_onScreen) ButtonsView?.OnShellShown();
                else TrimWorkingSetWhenIdle();
            }
            catch { }
        }


        [DllImport("kernel32.dll")]
        private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);


        private void TrimWorkingSetWhenIdle()
        {
            try
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(1500);
                        if (_onScreen || _closed) return;
                        SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle,
                            new IntPtr(-1), new IntPtr(-1));
                    }
                    catch { }
                });
            }
            catch { }
        }


        private void ToggleTrayVisibility()
        {
            try
            {
                if (IsShownOnScreen()) HideToTray();
                else RestoreFromTray();
            }
            catch { }
        }


        private void PositionBottomRight()
        {
            try
            {
                double w = ActualWidth > 0 ? ActualWidth : Width;
                double h = ActualHeight > 0 ? ActualHeight : Height;
                if (double.IsNaN(w) || double.IsInfinity(w) || w <= 0) w = 500;
                if (double.IsNaN(h) || double.IsInfinity(h) || h <= 0) h = 600;

                Rect area = SystemParameters.WorkArea;
                const double margin = 8.0;
                double left = area.Right - w - margin;
                double top = area.Bottom - h - margin;
                if (left < area.Left) left = area.Left;
                if (top < area.Top) top = area.Top;

                Left = left;
                Top = top;
            }
            catch { }
        }


        internal void ShowFromSecondInstance()
        {
            try
            {
                if (_closed) return;
                RestoreFromTray();
                try
                {
                    var hwnd = new WindowInteropHelper(this).Handle;
                    if (hwnd != IntPtr.Zero) SetForegroundWindow(hwnd);
                }
                catch { }
            }
            catch { }
        }


        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

    }
}


