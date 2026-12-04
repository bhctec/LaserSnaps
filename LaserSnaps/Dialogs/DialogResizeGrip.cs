using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LaserSnaps.Dialogs
{
    internal static class DialogResizeGrip
    {
        internal static FrameworkElement Attach(Window window)
        {
            double minWidth = window.MinWidth > 0 ? window.MinWidth : 360;
            double minHeight = window.MinHeight > 0 ? window.MinHeight : 320;

            var thumb = new Thumb
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Focusable = false,
                IsTabStop = false,
                Cursor = System.Windows.Input.Cursors.SizeNWSE,
                Template = TransparentThumb()
            };
            thumb.DragDelta += (s, e) =>
            {
                try
                {
                    window.Width = Math.Max(minWidth, window.ActualWidth + e.HorizontalChange);
                    window.Height = Math.Max(minHeight, window.ActualHeight + e.VerticalChange);
                }
                catch { }
            };

            var lines = new Path
            {
                Data = Geometry.Parse("M 2,11 L 11,2 M 6,13 L 13,6"),
                Stroke = Theme("MutedFg", Color.FromRgb(0x80, 0x80, 0x80)),
                StrokeThickness = 1.2,
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var host = new Grid
            {
                Width = 16,
                Height = 16,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 4, 4),
                Background = Brushes.Transparent
            };
            host.Children.Add(lines);
            host.Children.Add(thumb);
            return host;
        }

        private static ControlTemplate TransparentThumb()
        {
            var template = new ControlTemplate(typeof(Thumb));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            template.VisualTree = border;
            return template;
        }

        private static Brush Theme(string key, Color fallback)
        {
            try
            {
                object found = Application.Current != null
                    ? Application.Current.TryFindResource(key)
                    : null;
                var brush = found as Brush;
                if (brush != null) return brush;
            }
            catch { }
            return new SolidColorBrush(fallback);
        }
    }
}
