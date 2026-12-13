using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using PCControlCenter.Core;
using PCControlCenter.Data;
using PCControlCenter.Services;

namespace PCControlCenter
{
    public partial class App : System.Windows.Application
    {
        System.Windows.Forms.NotifyIcon _tray;
        MainWindow _win;
        public static bool Quitting;
        static System.Threading.Mutex _single;

        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            // Let the mouse wheel scroll the page when the pointer is over a table or list.
            EventManager.RegisterClassHandler(typeof(System.Windows.Controls.DataGrid), UIElement.PreviewMouseWheelEvent, new System.Windows.Input.MouseWheelEventHandler((sd, ev) =>
            {
                if (ev.Handled || !(sd is System.Windows.Controls.DataGrid dg)) return;
                var sv = dg.Parent as UIElement; DependencyObject o = dg; System.Windows.Controls.ScrollViewer outer = null;
                while ((o = System.Windows.Media.VisualTreeHelper.GetParent(o)) != null) if (o is System.Windows.Controls.ScrollViewer x && !ReferenceEquals(x, dg)) { outer = x; break; }
                if (outer == null) return;
                ev.Handled = true; outer.ScrollToVerticalOffset(outer.VerticalOffset - ev.Delta);
            }));
            DispatcherUnhandledException += (s, a) => { Logger.Error("UI exception", a.Exception); Dialogs.Error("Unexpected error", a.Exception.Message + "\n\nDetails were written to the log folder."); a.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += (s, a) => Logger.Error("Fatal", a.ExceptionObject as Exception);
            TaskScheduler.UnobservedTaskException += (s, a) => { Logger.Error("Task exception", a.Exception); a.SetObserved(); };

            try { Db.Init(); } catch (Exception ex) { Logger.Error("DB init", ex); MessageBox.Show("Could not open the local database:\n" + ex.Message, "NEXUS PC"); Shutdown(1); return; }

            bool headless = Array.IndexOf(e.Args, "--maintenance") >= 0;
            if (headless)
            {
                try { await MaintenanceService.RunOnceAsync(); } catch (Exception ex) { Logger.Error("Maintenance", ex); }
                Shutdown(0); return;
            }

            _single = new System.Threading.Mutex(true, "PCControlCenter.SingleInstance", out bool first);
            if (!first) { MessageBox.Show("NEXUS PC is already running (check the system tray).", "NEXUS PC"); Shutdown(0); return; }

            ThemeManager.Apply(AppSettings.I.Theme, AppSettings.I.AccentHex);
            MonitorService.I.Start();
            MaintenanceService.StartAlerts();
            SecurityService.DownloadScanned += r => Dispatcher.Invoke(() => { if (!r.Clean) MaintenanceService.Alert("Download scan", System.IO.Path.GetFileName(r.File) + ": " + r.Message); else if (AppSettings.I.NotificationsEnabled) Notify("Download scanned", System.IO.Path.GetFileName(r.File) + " - " + r.Message); });
            SecurityService.SetDownloadWatcher(AppSettings.I.ScanDownloads);
            AppSettings.I.PropertyChanged += (s, a) => { if (a.PropertyName == nameof(AppSettings.ScanDownloads)) SecurityService.SetDownloadWatcher(AppSettings.I.ScanDownloads); };

            BuildTray();
            Nav.Notify = (t, m) => Dispatcher.Invoke(() => Notify(t, m));

            _win = new MainWindow();
            MainWindow = _win;
            bool toTray = Array.IndexOf(e.Args, "--tray") >= 0 || AppSettings.I.StartMinimized;
            if (!toTray) _win.Show();

            if (AppSettings.I.MaintenanceEnabled) { var r = await MaintenanceService.ApplyScheduleAsync(); if (!r.ok) Logger.Warn("Schedule: " + r.msg); }
        }

        void Notify(string title, string msg)
        {
            try { if (_tray != null) { _tray.BalloonTipTitle = title; _tray.BalloonTipText = msg.Length > 250 ? msg.Substring(0, 250) : msg; _tray.BalloonTipIcon = System.Windows.Forms.ToolTipIcon.Info; _tray.ShowBalloonTip(5000); } } catch { }
        }

        void BuildTray()
        {
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Open NEXUS PC", null, (s, a) => ShowMain());
            menu.Items.Add("Quick Defender scan", null, (s, a) => { ShowMain(); Nav.GoTo("security"); });
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("Exit", null, (s, a) => Exit_());
            _tray = new System.Windows.Forms.NotifyIcon { Icon = MakeIcon(), Text = "NEXUS PC", Visible = true, ContextMenuStrip = menu };
            _tray.DoubleClick += (s, a) => ShowMain();
        }

        public void ShowMain()
        {
            if (_win == null) return;
            _win.Show(); if (_win.WindowState == WindowState.Minimized) _win.WindowState = WindowState.Normal; _win.Activate();
        }

        public void Exit_()
        {
            Quitting = true;
            try { MonitorService.I.Stop(); } catch { }
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
            try { _win?.Close(); } catch { }
            Shutdown();
        }

        static Icon MakeIcon()
        {
            using var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var br = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 32, 32), Color.FromArgb(0, 200, 255), Color.FromArgb(139, 92, 246), 45f);
                g.FillEllipse(br, 1, 1, 30, 30);
                using var pen = new Pen(Color.White, 3f); g.DrawArc(pen, 8, 8, 16, 16, 140, 260);
            }
            var h = bmp.GetHicon(); var ic = Icon.FromHandle(h); return (Icon)ic.Clone();
        }

        protected override void OnExit(ExitEventArgs e) { try { _tray?.Dispose(); } catch { } base.OnExit(e); }
    }
}
