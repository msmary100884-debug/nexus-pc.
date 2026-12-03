using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace PCControlCenter.Controls
{
    /// <summary>Lightweight live line chart (no third-party chart library). Bind Values to a double[] that is replaced every tick.</summary>
    public class LiveChart : FrameworkElement
    {
        public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(nameof(Values), typeof(System.Collections.Generic.IReadOnlyList<double>), typeof(LiveChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(nameof(MaxValue), typeof(double), typeof(LiveChart), new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty AutoScaleProperty = DependencyProperty.Register(nameof(AutoScale), typeof(bool), typeof(LiveChart), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(LiveChart), new FrameworkPropertyMetadata(Brushes.DeepSkyBlue, FrameworkPropertyMetadataOptions.AffectsRender));
        public System.Collections.Generic.IReadOnlyList<double> Values { get => (System.Collections.Generic.IReadOnlyList<double>)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
        public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
        public bool AutoScale { get => (bool)GetValue(AutoScaleProperty); set => SetValue(AutoScaleProperty, value); }
        public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight; if (w < 4 || h < 4) return;
            var grid = TryFindResource("GridLineBrush") as Brush ?? Brushes.Gray; var pen = new Pen(grid, 1);
            for (int i = 1; i < 4; i++) dc.DrawLine(pen, new Point(0, h * i / 4), new Point(w, h * i / 4));
            var v = Values; if (v == null || v.Count < 2) return;
            double max = MaxValue; if (AutoScale) { max = 1; foreach (var x in v) if (x > max) max = x; max *= 1.15; }
            if (max <= 0) max = 1;
            var pts = new Point[v.Count];
            for (int i = 0; i < v.Count; i++) pts[i] = new Point(w * i / (v.Count - 1), h - Math.Min(1, Math.Max(0, v[i] / max)) * (h - 2) - 1);
            var line = new StreamGeometry(); var area = new StreamGeometry();
            using (var c = line.Open()) { c.BeginFigure(pts[0], false, false); for (int i = 1; i < pts.Length; i++) c.LineTo(pts[i], true, true); }
            using (var c = area.Open()) { c.BeginFigure(new Point(0, h), true, true); for (int i = 0; i < pts.Length; i++) c.LineTo(pts[i], true, false); c.LineTo(new Point(w, h), true, false); }
            line.Freeze(); area.Freeze();
            Color col = (Stroke as SolidColorBrush)?.Color ?? Colors.DeepSkyBlue;
            var fill = new LinearGradientBrush(Color.FromArgb(90, col.R, col.G, col.B), Color.FromArgb(0, col.R, col.G, col.B), 90); fill.Freeze();
            dc.DrawGeometry(fill, null, area);
            dc.DrawGeometry(null, new Pen(Stroke, 2) { LineJoin = PenLineJoin.Round }, line);
        }
    }

    /// <summary>Circular gauge 0..100 with centre text.</summary>
    public class RingGauge : FrameworkElement
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(RingGauge), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(RingGauge), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(RingGauge), new FrameworkPropertyMetadata(Brushes.DeepSkyBlue, FrameworkPropertyMetadataOptions.AffectsRender));
        public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
        public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
        public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

        protected override void OnRender(DrawingContext dc)
        {
            double s = Math.Min(ActualWidth, ActualHeight); if (s < 20) return;
            double th = Math.Max(6, s * 0.1), r = (s - th) / 2; var c = new Point(ActualWidth / 2, ActualHeight / 2);
            var track = TryFindResource("GridLineBrush") as Brush ?? Brushes.Gray;
            dc.DrawEllipse(null, new Pen(track, th), c, r, r);
            double v = Math.Max(0, Math.Min(100, Value)); if (v > 0.2)
            {
                double a = v / 100 * 359.9 - 90; double rad = a * Math.PI / 180;
                var start = new Point(c.X, c.Y - r); var end = new Point(c.X + r * Math.Cos(rad), c.Y + r * Math.Sin(rad));
                var g = new StreamGeometry(); using (var ctx = g.Open()) { ctx.BeginFigure(start, false, false); ctx.ArcTo(end, new Size(r, r), 0, v > 50, SweepDirection.Clockwise, true, false); }
                g.Freeze(); dc.DrawGeometry(null, new Pen(Stroke, th) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
            }
            var tb = TryFindResource("TextBrush") as Brush ?? Brushes.White; double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var ft = new FormattedText(string.IsNullOrEmpty(Text) ? v.ToString("0") + "%" : Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Variable Display, Segoe UI"), s * 0.22, tb, dpi);
            dc.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - ft.Height / 2));
        }
    }
}
