using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Interop;
using System.Windows.Media;
using PCControlCenter.Core;
using PCControlCenter.Data;
using PCControlCenter.ViewModels;

namespace PCControlCenter
{
    public partial class MainWindow : Window
    {
        readonly MainViewModel _vm = new MainViewModel();
        public MainWindow()
        {
            InitializeComponent();
            DataContext = _vm;
            Loaded += (s, e) => MakeBubbles();
            SourceInitialized += (s, e) =>
            {
                if (!ThemeManager.MicaSupported) return;
                var h = new WindowInteropHelper(this).Handle;
                var src = HwndSource.FromHwnd(h); if (src?.CompositionTarget != null) src.CompositionTarget.BackgroundColor = Colors.Transparent;
                Native.ExtendFrame(h); Native.ApplyBackdrop(h, !string.Equals(AppSettings.I.Theme, "Light", StringComparison.OrdinalIgnoreCase));
                SetResourceReference(BackgroundProperty, "BgBrush");
            };
            _vm.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName != nameof(MainViewModel.Current)) return;
                var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)); BeginAnimation(OpacityProperty, null);
                if (Content is System.Windows.Controls.Grid g && g.Children.Count > 1) { g.Children[1].BeginAnimation(OpacityProperty, fade); }
            };
        }

        void MakeBubbles()
        {
            var rnd = new Random(7); double W = ActualWidth, H = ActualHeight;
            for (int i = 0; i < 9; i++)
            {
                double d = 50 + rnd.NextDouble() * 150;
                var fill = new RadialGradientBrush { GradientOrigin = new Point(0.3, 0.25), Center = new Point(0.45, 0.45), RadiusX = 0.65, RadiusY = 0.65 };
                fill.GradientStops.Add(new GradientStop(Color.FromArgb(120, 255, 255, 255), 0));
                fill.GradientStops.Add(new GradientStop(Color.FromArgb(26, 140, 230, 255), 0.55));
                fill.GradientStops.Add(new GradientStop(Color.FromArgb(70, 120, 220, 255), 1));
                var b = new System.Windows.Shapes.Ellipse { Width = d, Height = d, Fill = fill, Stroke = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), StrokeThickness = 1.5, Opacity = 0.75 };
                Canvas.SetLeft(b, rnd.NextDouble() * W); Canvas.SetTop(b, rnd.NextDouble() * H);
                var tt = new TranslateTransform(); b.RenderTransform = tt; Bubbles.Children.Add(b);
                if (!AppSettings.I.Animations) continue;
                var up = new DoubleAnimation(0, -(60 + rnd.NextDouble() * 120), TimeSpan.FromSeconds(7 + rnd.NextDouble() * 8)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
                var side = new DoubleAnimation(0, (rnd.NextDouble() - 0.5) * 120, TimeSpan.FromSeconds(9 + rnd.NextDouble() * 8)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
                tt.BeginAnimation(TranslateTransform.YProperty, up); tt.BeginAnimation(TranslateTransform.XProperty, side);
            }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!App.Quitting && AppSettings.I.MinimizeToTray) { e.Cancel = true; Hide(); return; }
            base.OnClosing(e);
            if (!App.Quitting) { App.Quitting = true; Application.Current.Shutdown(); }
        }
    }
}
