using System;
using System.ComponentModel;
using System.Windows;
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

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!App.Quitting && AppSettings.I.MinimizeToTray) { e.Cancel = true; Hide(); return; }
            base.OnClosing(e);
            if (!App.Quitting) { App.Quitting = true; Application.Current.Shutdown(); }
        }
    }
}
