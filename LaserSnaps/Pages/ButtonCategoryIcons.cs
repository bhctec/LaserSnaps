using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using LaserSnaps.Services.Input;

namespace LaserSnaps.Pages
{
    internal static class ButtonCategoryIcons
    {
        private const double Scale = 0.75;
        private const double Stroke = 1.7;

        private static readonly Dictionary<string, Geometry> Icons = Build();

        internal static Geometry Get(string key)
        {
            Geometry icon;
            if (!string.IsNullOrEmpty(key) && Icons.TryGetValue(key, out icon)) return icon;
            return Icons[string.Empty];
        }

        private static Dictionary<string, Geometry> Build()
        {
            var icons = new Dictionary<string, Geometry>(StringComparer.OrdinalIgnoreCase);

            icons[MouseButtons.Categories.Mouse] = Fit(Merge(
                Wide(RoundedRect(7.6, 2.4, 8.8, 19.2, 4.4), Stroke),
                Wide(Poly(false, 12, 3.4, 12, 9.8), Stroke)));

            icons[MouseButtons.Categories.Sensitivity] = Fit(Merge(
                Wide(Arc(new Point(3.2, 15.6), new Point(20.8, 15.6), 8.8), Stroke),
                Wide(Poly(false, 12, 15.6, 17.2, 9.8), Stroke),
                Dot(12, 15.6, 2.1)));

            icons[MouseButtons.Categories.Profile] = Fit(Merge(
                Wide(RoundedRect(3.4, 3.4, 12.8, 7.8, 1.8), Stroke),
                Wide(RoundedRect(7.8, 12.8, 12.8, 7.8, 1.8), Stroke)));

            icons[MouseButtons.Categories.Multimedia] = Fit(Merge(
                Wide(Poly(true, 3.6, 9.4, 7.4, 9.4, 11.6, 5.2, 11.6, 18.8, 7.4, 14.6, 3.6, 14.6), Stroke),
                Wide(Arc(new Point(15.2, 7.6), new Point(15.2, 16.4), 5.2), Stroke),
                Wide(Arc(new Point(17.6, 5.2), new Point(17.6, 18.8), 8.2), 1.5)));

            icons[MouseButtons.Categories.Keyboard] = Fit(Merge(
                Wide(RoundedRect(2.6, 6.6, 18.8, 10.8, 2.1), Stroke),
                Dot(6.4, 9.9, 1.1), Dot(12, 9.9, 1.1), Dot(17.6, 9.9, 1.1),
                Dot(6.4, 12.5, 1.1), Dot(12, 12.5, 1.1), Dot(17.6, 12.5, 1.1),
                Wide(Poly(false, 8.6, 15.1, 15.4, 15.1), 1.4)));

            icons[MouseButtons.Categories.Windows] = Fit(Merge(
                Wide(RoundedRect(2.4, 4.2, 19.2, 12.2, 1.7), Stroke),
                Wide(Poly(false, 12, 16.4, 12, 19.4), Stroke),
                Wide(Poly(false, 8.2, 20.4, 15.8, 20.4), 1.8)));

            icons[MouseButtons.Categories.Other] = Fit(Merge(
                Dot(5.6, 12, 1.9),
                Dot(12, 12, 1.9),
                Dot(18.4, 12, 1.9)));

            icons[MouseButtons.Categories.Macro] = Fit(Merge(
                Wide(Poly(false, 4.2, 18.4, 9.4, 18.4, 9.4, 12.8, 14.6, 12.8, 14.6, 7.2, 18.2, 7.2), 1.9),
                Poly(true, 18.2, 4.6, 21.8, 7.2, 18.2, 9.8)));

            icons[string.Empty] = Fit(Merge(
                RoundedRect(3.4, 3.4, 7.6, 7.6, 1.8),
                RoundedRect(13, 3.4, 7.6, 7.6, 1.8),
                RoundedRect(3.4, 13, 7.6, 7.6, 1.8),
                RoundedRect(13, 13, 7.6, 7.6, 1.8)));

            return icons;
        }

        private static Geometry Fit(Geometry geometry)
        {
            if (geometry == null) return Geometry.Empty;
            Rect bounds = geometry.Bounds;
            var transform = new TransformGroup();
            transform.Children.Add(new ScaleTransform(Scale, Scale));
            transform.Children.Add(new TranslateTransform(-bounds.X * Scale, -bounds.Y * Scale));
            transform.Freeze();
            Geometry fitted = geometry.Clone();
            fitted.Transform = transform;
            fitted.Freeze();
            return fitted;
        }

        private static Geometry Merge(params Geometry[] parts)
        {
            Geometry merged = null;
            foreach (Geometry part in parts)
            {
                if (part == null) continue;
                merged = merged == null
                    ? part
                    : Geometry.Combine(merged, part, GeometryCombineMode.Union, null);
            }
            if (merged == null) return Geometry.Empty;
            merged.Freeze();
            return merged;
        }

        private static Geometry Wide(Geometry geometry, double thickness)
        {
            var pen = new Pen(Brushes.Black, thickness)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            Geometry widened = geometry.GetWidenedPathGeometry(pen);
            widened.Freeze();
            return widened;
        }

        private static Geometry RoundedRect(double x, double y, double w, double h, double r)
        {
            var geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                context.BeginFigure(new Point(x + r, y), true, true);
                context.LineTo(new Point(x + w - r, y), true, false);
                context.ArcTo(new Point(x + w, y + r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                context.LineTo(new Point(x + w, y + h - r), true, false);
                context.ArcTo(new Point(x + w - r, y + h), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                context.LineTo(new Point(x + r, y + h), true, false);
                context.ArcTo(new Point(x, y + h - r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                context.LineTo(new Point(x, y + r), true, false);
                context.ArcTo(new Point(x + r, y), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
            }
            geometry.Freeze();
            return geometry;
        }

        private static Geometry Poly(bool closed, params double[] points)
        {
            var geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                context.BeginFigure(new Point(points[0], points[1]), closed, closed);
                for (int i = 2; i + 1 < points.Length; i += 2)
                    context.LineTo(new Point(points[i], points[i + 1]), true, false);
            }
            geometry.Freeze();
            return geometry;
        }

        private static Geometry Arc(Point from, Point to, double radius)
        {
            var geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                context.BeginFigure(from, false, false);
                context.ArcTo(to, new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
            }
            geometry.Freeze();
            return geometry;
        }

        private static Geometry Dot(double x, double y, double radius)
        {
            var geometry = new EllipseGeometry(new Point(x, y), radius, radius);
            geometry.Freeze();
            return geometry;
        }
    }
}
