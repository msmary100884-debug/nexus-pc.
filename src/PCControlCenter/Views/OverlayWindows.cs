using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using PCControlCenter.Core;

namespace PCControlCenter.Views
{
    /// <summary>Click-through always-on-top performance overlay. Works over borderless/windowed games; exclusive-fullscreen games may hide it.</summary>
    public class OverlayWindow : Window
    {
        readonly TextBlock _t = new TextBlock { Foreground = Brushes.White, FontFamily = new FontFamily("Consolas"), FontSize = 14, Margin = new Thickness(10, 6, 10, 6) };
        public OverlayWindow()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight;
            Left = 20; Top = 20; Content = new Border { Background = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)), CornerRadius = new CornerRadius(8), Child = _t };
            SourceInitialized += (s, e) => Native.MakeClickThrough(new WindowInteropHelper(this).Handle);
        }
        public void SetText(string text) => _t.Text = text;
    }

    /// <summary>Moderate GPU load using WPF's hardware-accelerated blur pipeline (DirectX). Not a replacement for dedicated stress tools.</summary>
    public class GpuLoadWindow : Window
    {
        readonly Canvas _c = new Canvas { Background = Brushes.Black }; readonly List<Ellipse> _items = new List<Ellipse>(); readonly Stopwatch _sw = Stopwatch.StartNew(); readonly double _seconds; readonly TextBlock _lbl;
        public GpuLoadWindow(int seconds)
        {
            _seconds = seconds; Title = "GPU load test - close to stop"; Width = 1100; Height = 700; Content = _c; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var rnd = new Random(7);
            for (int i = 0; i < 70; i++)
            {
                var e = new Ellipse { Width = 300, Height = 300, Fill = new RadialGradientBrush(Color.FromArgb(200, (byte)rnd.Next(60, 255), (byte)rnd.Next(60, 255), (byte)rnd.Next(60, 255)), Colors.Transparent), Effect = new BlurEffect { Radius = 40 } };
                _items.Add(e); _c.Children.Add(e);
            }
            _lbl = new TextBlock { Foreground = Brushes.White, FontSize = 18, Margin = new Thickness(12) }; _c.Children.Add(_lbl);
            CompositionTarget.Rendering += Tick; Closed += (s, e) => CompositionTarget.Rendering -= Tick;
        }
        void Tick(object s, EventArgs e)
        {
            double t = _sw.Elapsed.TotalSeconds; if (t >= _seconds) { Close(); return; }
            for (int i = 0; i < _items.Count; i++) { Canvas.SetLeft(_items[i], ActualWidth / 2 + Math.Sin(t * (0.5 + i * 0.02) + i) * ActualWidth / 2.4 - 150); Canvas.SetTop(_items[i], ActualHeight / 2 + Math.Cos(t * (0.4 + i * 0.015) + i * 2) * ActualHeight / 2.4 - 150); _items[i].Opacity = 0.5 + 0.5 * Math.Sin(t + i); }
            _lbl.Text = $"GPU load test  {t:0}/{_seconds:0}s";
        }
    }
}
