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

        private static double Luminance(Color c)
        {
            try
            {
                double r = c.R / 255.0;
                double g = c.G / 255.0;
                double b = c.B / 255.0;
                r = r <= 0.03928 ? r / 12.92 : Math.Pow((r + 0.055) / 1.055, 2.4);
                g = g <= 0.03928 ? g / 12.92 : Math.Pow((g + 0.055) / 1.055, 2.4);
                b = b <= 0.03928 ? b / 12.92 : Math.Pow((b + 0.055) / 1.055, 2.4);
                return 0.2126 * r + 0.7152 * g + 0.0722 * b;
            }
            catch { return 1.0; }
        }


        private static bool IsDarkText(Color c)
        {
            try
            {
                if (c.A < 128) return false;
                return Luminance(c) < 0.30;
            }
            catch { return false; }
        }


        private static bool SkipContrast(DependencyObject o)
        {
            try
            {
                DependencyObject p = o;
                while (p != null)
                {
                    if (p is Button || p is ComboBox || p is ListViewItem || p is ListBoxItem || p is ComboBoxItem || p is MenuItem) return true;
                    p = VisualTreeHelper.GetParent(p);
                }
            }
            catch { }
            return false;
        }


        private static Brush BackdropBrush(DependencyObject o)
        {
            if (o is System.Windows.Controls.Control c) return c.Background;
            if (o is System.Windows.Controls.Panel p) return p.Background;
            if (o is System.Windows.Controls.Border b) return b.Background;
            if (o is TextBlock t) return t.Background;
            return null;
        }


        private static bool BackdropIsDark(DependencyObject o)
        {
            try
            {
                DependencyObject p = o;
                while (p != null)
                {
                    var b = BackdropBrush(p) as SolidColorBrush;
                    if (b != null && b.Color.A > 0)
                    {
                        if (b.Color.A < 128) { p = VisualTreeHelper.GetParent(p); continue; }
                        return Luminance(b.Color) < 0.30;
                    }
                    p = VisualTreeHelper.GetParent(p);
                }
            }
            catch { }
            return true;
        }


        private void EnsureContrast()
        {
            try
            {
                WalkContrast(this);
            }
            catch { }
        }


        private static void WalkContrast(DependencyObject o)
        {
            if (o == null) return;
            try
            {
                if (!SkipContrast(o))
                {
                    var tb = o as TextBlock;
                    if (tb != null)
                    {
                        var fg = tb.Foreground as SolidColorBrush;
                        if (fg != null && IsDarkText(fg.Color) && BackdropIsDark(tb))
                        {
                            try { tb.SetResourceReference(TextBlock.ForegroundProperty, "AppFg"); } catch { }
                        }
                    }
                    else
                    {
                        var ctrl = o as Control;
                        if (ctrl != null)
                        {
                            var fg = ctrl.Foreground as SolidColorBrush;
                            if (fg != null && IsDarkText(fg.Color) && BackdropIsDark(ctrl))
                            {
                                try { ctrl.SetResourceReference(Control.ForegroundProperty, "AppFg"); } catch { }
                            }
                        }
                    }
                }
                int n = VisualTreeHelper.GetChildrenCount(o);
                for (int i = 0; i < n; i++) WalkContrast(VisualTreeHelper.GetChild(o, i));
            }
            catch { }
        }

    }
}
