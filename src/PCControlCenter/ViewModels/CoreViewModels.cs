using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using PCControlCenter.Core;
using PCControlCenter.Data;
using PCControlCenter.Services;

namespace PCControlCenter.ViewModels
{
    public class NavItem { public string Key { get; set; } public string Title { get; set; } public string Glyph { get; set; } public PageViewModel Page { get; set; } }

    public class MainViewModel : ObservableObject
    {
        public static MainViewModel I { get; private set; }
        public ObservableCollection<NavItem> Items { get; } = new ObservableCollection<NavItem>();
        NavItem _sel; PageViewModel _cur;
        public NavItem Selected { get => _sel; set { if (value == null || value == _sel) return; _sel?.Page.OnHidden(); if (Set(ref _sel, value)) { Current = value.Page; value.Page.OnShown(); } } }
        public PageViewModel Current { get => _cur; private set => Set(ref _cur, value); }
        public bool IsAdmin => Admin.IsAdmin; public bool NotAdmin => !Admin.IsAdmin; public string AdminLabel => Admin.IsAdmin ? "Running as administrator" : "Standard user mode (some tools need admin)";
        public ICommand RestartAdminCommand { get; }
        public ICommand OpenLogsCommand { get; }

        public MainViewModel()
        {
            I = this;
            void Add(string key, string glyph, PageViewModel p) => Items.Add(new NavItem { Key = key, Title = p.Title, Glyph = glyph, Page = p });
            Add("dashboard", "📊", new DashboardViewModel()); Add("optimizer", "⚡", new OptimizerViewModel()); Add("security", "🛡", new SecurityViewModel());
            Add("cleaner", "🧹", new CleanerViewModel()); Add("gaming", "🎮", new GamingViewModel()); Add("hardware", "🔥", new HardwareViewModel());
            Add("memory", "🧠", new MemoryViewModel()); Add("network", "🌐", new NetworkViewModel()); Add("startup", "🚀", new StartupViewModel());
            Add("drivers", "🔄", new DriversViewModel()); Add("tools", "🧰", new ToolsViewModel()); Add("maintenance", "⏰", new MaintenanceViewModel()); Add("settings", "⚙", new SettingsViewModel());
            RestartAdminCommand = new RelayCommand(() => { if (Dialogs.Confirm("Restart as administrator", "Some tools (CPU temperature sensors, services, restore points, Defender scans, FPS monitor) need administrator rights. The app will restart with a Windows UAC prompt.", null, "Restart as admin") && Admin.RestartElevated()) Application.Current.Shutdown(); });
            OpenLogsCommand = new RelayCommand(() => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Logger.Dir) { UseShellExecute = true }); } catch { } });
            Nav.GoTo = key => Application.Current.Dispatcher.Invoke(() => { var it = Items.FirstOrDefault(i => i.Key == key); if (it != null) Selected = it; });
            Selected = Items[0];
        }
    }

    public class DashboardViewModel : PageViewModel
    {
        readonly RingBuffer _cpu = new RingBuffer(), _gpu = new RingBuffer(), _ram = new RingBuffer(), _dl = new RingBuffer(), _ul = new RingBuffer(), _disk = new RingBuffer(), _cpuT = new RingBuffer();
        public double[] CpuHist { get; private set; } public double[] GpuHist { get; private set; } public double[] RamHist { get; private set; } public double[] DlHist { get; private set; } public double[] UlHist { get; private set; } public double[] DiskHist { get; private set; } public double[] CpuTempHist { get; private set; }
        Snapshot _s = new Snapshot(); public Snapshot S { get => _s; private set => Set(ref _s, value); }
        public double CpuLoad => Snapshot.Has(_s.CpuLoad) ? _s.CpuLoad : 0; public double GpuLoad => Snapshot.Has(_s.GpuLoad) ? _s.GpuLoad : 0; public double RamPct => _s.RamPct;
        static string P(double v, string f = "0", string unit = "") => double.IsNaN(v) ? "n/a" : v.ToString(f) + unit;
        public string CpuName => _s.CpuName; public string GpuName => _s.GpuName;
        public string CpuTemp => P(_s.CpuTemp, "0", " °C"); public string CpuClock => P(_s.CpuClock, "0", " MHz"); public string CpuCores => $"{_s.PhysicalCores} cores / {_s.LogicalCores} threads"; public string CpuPower => P(_s.CpuPower, "0.0", " W");
        public string GpuTemp => P(_s.GpuTemp, "0", " °C"); public string GpuClock => P(_s.GpuClock, "0", " MHz"); public string GpuVram => Snapshot.Has(_s.GpuMemUsedMB) ? (Snapshot.Has(_s.GpuMemTotalMB) ? $"{_s.GpuMemUsedMB:0} / {_s.GpuMemTotalMB:0} MB" : $"{_s.GpuMemUsedMB:0} MB used") : "n/a";
        public string RamText => $"{Fmt.Bytes(_s.RamUsed)} / {Fmt.Bytes(_s.RamTotal)}"; public string RamFree => Fmt.Bytes(_s.RamAvail) + " available";
        public string DiskRead => Snapshot.Has(_s.DiskRead) ? Fmt.Rate(_s.DiskRead) : "n/a"; public string DiskWrite => Snapshot.Has(_s.DiskWrite) ? Fmt.Rate(_s.DiskWrite) : "n/a"; public string DiskActive => P(_s.DiskActive, "0", "% active");
        public string NetDown => Fmt.Mbps(_s.NetDown) + "  (" + Fmt.Rate(_s.NetDown) + ")"; public string NetUp => Fmt.Mbps(_s.NetUp) + "  (" + Fmt.Rate(_s.NetUp) + ")";
        public string SensorNote => MonitorService.I.SensorNote;
        string _health = "Measuring..."; public string Health { get => _health; set => Set(ref _health, value); }
        string _healthSev = "Info"; public string HealthSeverity { get => _healthSev; set => Set(ref _healthSev, value); }
        string _healthWhy = ""; public string HealthWhy { get => _healthWhy; set => Set(ref _healthWhy, value); }
        public string WindowsVersion { get; } = SystemService.WindowsVersionText();
        public string Computer => Environment.MachineName;
        public string Uptime => $"{(int)SystemService.Uptime.TotalDays}d {SystemService.Uptime.Hours}h {SystemService.Uptime.Minutes}m";
        public string DrivesText { get; private set; } = "";
        public ObservableCollection<ProcInfo> TopProcesses { get; } = new ObservableCollection<ProcInfo>();
        public int ProcessCount { get; private set; }
        readonly DispatcherTimer _t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; bool _vis;


        // ---- Smart dashboard (AVG-style one-click actions) ----
        public OptimizerViewModel Opt => (OptimizerViewModel)MainViewModel.I.Items.First(i => i.Key == "optimizer").Page;
        int _score = 100; public int Score { get => _score; set => Set(ref _score, value); }
        string _scoreText = "Run a Smart Scan to check your PC"; public string ScoreText { get => _scoreText; set => Set(ref _scoreText, value); }
        public ICommand SmartScanCommand { get; } public ICommand FixAllCommand { get; } public ICommand CleanAllCommand { get; } public ICommand UpdateDriversCommand { get; } public ICommand ThreatScanCommand { get; } public ICommand GoCommand { get; }

        // Only caches/temp files that apps recreate. Never the Recycle Bin, update cache or personal folders.
        static IEnumerable<CleanCategory> SafeCats() { var ok = new[] { "usertemp", "wintemp", "wincache", "browser", "thumbs" }; return CleanerService.Categories().Where(c => ok.Contains(c.Id) && (!c.NeedsAdmin || Admin.IsAdmin)); }
        public ICommand DuplicatesCommand { get; }
        async Task DuplicatesAsync()
        {
            IsBusy = true;
            try
            {
                var r = await CleanerService.PersonalDuplicatesAsync(new Progress<string>(m => Status = m), CancellationToken.None); var del = r.Where(x => x.Selected).ToList();
                if (del.Count == 0) { Status = "No duplicate files found in Documents, Pictures, Videos, Music, Desktop or Downloads."; Dialogs.Info("Duplicates", Status); return; }
                long bytes = del.Sum(x => x.Size);
                if (!Dialogs.Confirm("Remove duplicate files", $"Found {del.Count} extra copies using {Fmt.Bytes(bytes)}. One copy of every file is kept. The extra copies go to the Recycle Bin, so you can restore them.", null, "Remove duplicates")) { Status = ""; return; }
                var (ok, bad) = CleanerService.Recycle(del.Select(x => x.Path)); Status = $"{ok} duplicate(s) moved to the Recycle Bin" + (bad > 0 ? $", {bad} could not be moved." : "."); Dialogs.Info("Done", Status);
            }
            finally { IsBusy = false; }
        }
        async Task<(bool ok, string msg)> CleanAllAsync()
        {
            long freed = 0; int n = 0;
            foreach (var c in SafeCats()) { var r = await CleanerService.CleanAsync(c, CancellationToken.None); freed += r.freed; n++; }
            Db.AddHistory("Cleaner", "Smart clean freed " + Fmt.Bytes(freed));
            return (true, "Freed " + Fmt.Bytes(freed) + " from " + n + " locations.");
        }
        public class TuneStep : ObservableObject
        {
            public string Name { get; set; }
            int _c; public int Count { get => _c; set { Set(ref _c, value); Raise(nameof(Status)); Raise(nameof(IsOk)); } }
            bool _sc; public bool Scanned { get => _sc; set { Set(ref _sc, value); Raise(nameof(Status)); Raise(nameof(IsOk)); } }
            bool _sel; public bool IsSelected { get => _sel; set => Set(ref _sel, value); }
            public bool IsOk => Scanned && Count == 0;
            public string Status => !Scanned ? "Not scanned" : Count == 0 ? "Looking good" : "Issues found";
        }
        const string GOs = "Operating system", GVir = "Viruses & other malware", GAdv = "Advanced issues", GPerf = "Performance issues";
        public ObservableCollection<TuneStep> Steps { get; } = new ObservableCollection<TuneStep> { new TuneStep { Name = GOs }, new TuneStep { Name = GVir }, new TuneStep { Name = GAdv }, new TuneStep { Name = GPerf } };
        public ObservableCollection<Finding> Shown { get; } = new ObservableCollection<Finding>();
        TuneStep _step; public TuneStep SelectedStep { get => _step; set { if (value == null) return; if (_step != null) _step.IsSelected = false; if (Set(ref _step, value)) { value.IsSelected = true; Refilter(); } } }
        string _headline = ""; public string Headline { get => _headline; set => Set(ref _headline, value); }
        string _headSub = ""; public string HeadSub { get => _headSub; set => Set(ref _headSub, value); }
        bool _scanned; public bool Scanned { get => _scanned; set => Set(ref _scanned, value); }
        public ICommand StepCommand { get; }
        void Refilter()
        {
            Shown.Clear(); if (_step == null) return; foreach (var f in Opt.Findings.Where(f => f.Group == _step.Name)) Shown.Add(f);
            Headline = _step.Count == 0 ? _step.Name + ": looking good" : _step.Count + (_step.Name == GPerf ? " performance" : _step.Name == GVir ? " security" : _step.Name == GOs ? " system" : " advanced") + (_step.Count == 1 ? " issue found" : " issues found");
            HeadSub = _step.Count == 0 ? "Nothing to fix here." : _step.Name == GPerf ? "These items take up disk space and slow your PC down. Fixing them is safe." : "Review each item below and press its button to fix it.";
        }
        static string GroupOf(string cat) { switch (cat) { case "System": case "Power plan": return GOs; case "Security": return GVir; case "Startup": case "Junk files": return GPerf; default: return GAdv; } }

        async Task SmartScanAsync()
        {
            IsBusy = true; Scanned = false; var list = Opt.Findings; list.Clear(); Shown.Clear(); foreach (var st in Steps) st.Scanned = false; ScoreText = "Scanning...";
            try
            {
                Status = "Checking system settings and startup...";
                foreach (var f in await OptimizerService.ScanAsync(new Progress<string>(m => Status = m))) { if (f.Category == "Junk files") continue; f.Group = GroupOf(f.Category); list.Add(f); }

                Status = "Checking Microsoft Defender...";
                try
                {
                    var st = await SecurityService.StatusAsync();
                    if (st.Available)
                    {
                        if (!st.RealTime) list.Add(new Finding { Group = GVir, Category = "Security", Title = "Real-time protection is off", Severity = "Critical", Explanation = "Microsoft Defender is not watching files as they open. Turn it on in Windows Security.", ActionText = "Open Windows Security", Apply = () => { SecurityService.OpenWindowsSecurity(); return Task.FromResult((true, "Opened Windows Security.")); } });
                        if (st.SigAgeDays > 7) list.Add(new Finding { Group = GVir, Category = "Security", Title = "Virus definitions are out of date", Value = Math.Round(st.SigAgeDays) + " days old", Severity = "Warning", Explanation = "Defender needs fresh definitions to catch new threats (needs internet).", ActionText = "Update now", Safe = true, Apply = SecurityService.UpdateSignaturesAsync });
                    }
                    var th = await SecurityService.ThreatsAsync(DateTime.Now.AddDays(-7));
                    if (th.Count > 0) list.Add(new Finding { Group = GVir, Category = "Security", Title = "Threats detected by Microsoft Defender", Value = th.Count.ToString(), Severity = "Critical", Explanation = "Defender found these in the last 7 days. Open the Security page to see what it did.", ActionText = "Review", Apply = () => { Nav.GoTo("security"); return Task.FromResult((true, "Opened the Security page.")); } });
                }
                catch (Exception ex) { Logger.Warn("Defender check: " + ex.Message); }

                Status = "Measuring junk files..."; long junk = 0, browser = 0;
                foreach (var c in SafeCats()) { await CleanerService.ScanAsync(c, CancellationToken.None); if (c.Id == "browser") browser += c.Bytes; else junk += c.Bytes; }
                if (junk > 50L * 1024 * 1024) list.Add(new Finding { Group = GPerf, Category = "Junk files", Title = "System junk", Value = Fmt.Bytes(junk), Severity = junk > 2L * 1024 * 1024 * 1024 ? "Warning" : "Info", Explanation = "Temporary files and caches that Windows and apps recreate. Removing them frees disk space.", ActionText = "Clean", ConfirmText = "Delete temporary files and caches (about " + Fmt.Bytes(junk) + ")? Documents and downloads are not touched.", Safe = true, Apply = () => CleanIdsAsync(false) });
                if (browser > 50L * 1024 * 1024) list.Add(new Finding { Group = GPerf, Category = "Junk files", Title = "Stored clutter in your browser", Value = Fmt.Bytes(browser), Severity = "Info", Explanation = "Browser caches only. Passwords, logins and history are not touched. Close your browsers first for best results.", ActionText = "Clean", ConfirmText = "Clear browser caches (about " + Fmt.Bytes(browser) + ")? Passwords, history and logins stay.", Safe = true, Apply = () => CleanIdsAsync(true) });

                Status = "Looking for broken shortcuts..."; var broken = await TuneUpService.BrokenShortcutsAsync();
                if (broken.Count > 0) list.Add(new Finding { Group = GPerf, Category = "Junk files", Title = "Broken shortcuts cluttering your system", Value = broken.Count.ToString(), Severity = "Info", Explanation = "Desktop and Start Menu shortcuts whose program was removed. They go to the Recycle Bin, so you can restore them.", ActionText = "Remove", ConfirmText = "Move " + broken.Count + " broken shortcut(s) to the Recycle Bin?", Safe = true, Apply = () => { var r = CleanerService.Recycle(broken); return Task.FromResult((r.ok > 0 || r.failed == 0, r.ok + " shortcut(s) moved to the Recycle Bin" + (r.failed > 0 ? ", " + r.failed + " failed." : "."))); } });

                Status = "Checking startup programs..."; var su = await StartupService.ListAsync(); int heavy = su.Count(x => x.Enabled && x.Impact == "High");
                if (heavy > 0) list.Add(new Finding { Group = GPerf, Category = "Startup", Title = "Programs slowing down your startup", Value = heavy.ToString(), Severity = "Warning", Explanation = "These launch with Windows and slow it down. You choose which to turn off; it is reversible.", ActionText = "Review", Apply = () => { Nav.GoTo("startup"); return Task.FromResult((true, "Opened Startup.")); } });

                Status = "Checking drivers..."; var bad = await DriverService.MissingAsync();
                if (bad.Count > 0) list.Add(new Finding { Group = GAdv, Category = "Drivers", Title = "Devices with driver problems", Value = bad.Count.ToString(), Severity = "Warning", Explanation = string.Join(", ", bad.Take(3).Select(b => b.Device)), ActionText = "Open Windows Update", Apply = () => { OpenUpdates(); return Task.FromResult((true, "Opened Windows Update. Install any driver updates listed there.")); } });

                int pen = 0; foreach (var f in list) pen += f.Severity == "Critical" ? 18 : f.Severity == "Warning" ? 9 : 3;
                Score = Math.Max(0, 100 - pen);
                foreach (var st in Steps) { st.Count = list.Count(f => f.Group == st.Name); st.Scanned = true; }
                Scanned = true; ScoreText = list.Count == 0 ? "Your PC looks great. Nothing to fix." : list.Count + " issue(s) found. Press Fix everything safe, or open a section below.";
                SelectedStep = Steps.FirstOrDefault(x => x.Count > 0 && x.Name == GPerf) ?? Steps.FirstOrDefault(x => x.Count > 0) ?? Steps[3]; Refilter();
                Db.AddHistory("Smart scan", ScoreText);
            }
            catch (Exception ex) { ScoreText = "Scan failed: " + ex.Message; Logger.Error("Smart scan", ex); }
            finally { IsBusy = false; Status = ""; }
        }
        async Task<(bool ok, string msg)> CleanIdsAsync(bool browserOnly)
        {
            long freed = 0; int n = 0;
            foreach (var c in SafeCats().Where(c => (c.Id == "browser") == browserOnly)) { var r = await CleanerService.CleanAsync(c, CancellationToken.None); freed += r.freed; n++; }
            Db.AddHistory("Cleaner", "Smart clean freed " + Fmt.Bytes(freed)); return (true, "Freed " + Fmt.Bytes(freed) + ".");
        }
        static void OpenUpdates() { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:windowsupdate-optionalupdates") { UseShellExecute = true }); } catch { } }

        public DashboardViewModel()
        {
            Title = "Home"; Subtitle = "Scan, fix and speed up your PC";
            SmartScanCommand = new AsyncCommand(SmartScanAsync);
            FixAllCommand = new RelayCommand(() => Opt.OneClickCommand.Execute(null));
            CleanAllCommand = new AsyncCommand(async () =>
            {
                if (!Dialogs.Confirm("Clean junk files", "Delete temporary files and caches that apps can recreate? Documents and downloads are not touched.", null, "Clean")) return;
                IsBusy = true; try { var r = await CleanAllAsync(); Status = r.msg; Dialogs.Info("Cleanup finished", r.msg); } finally { IsBusy = false; }
            });
            UpdateDriversCommand = new RelayCommand(OpenUpdates); DuplicatesCommand = new AsyncCommand(DuplicatesAsync);
            ThreatScanCommand = new AsyncCommand(async () => { IsBusy = true; Status = "Running Microsoft Defender quick scan..."; try { var r = await SecurityService.ScanAsync("Quick", null, CancellationToken.None); Status = r.message; Dialogs.Info(r.ok ? "Scan finished" : "Scan problem", r.message); } finally { IsBusy = false; } });
            GoCommand = new RelayCommand(o => Nav.GoTo(o as string)); StepCommand = new RelayCommand(o => { if (o is TuneStep t) SelectedStep = t; });
            MonitorService.I.Updated += OnUpdate; MonitorService.I.Start();
            _t.Tick += async (s, e) => await RefreshProcs();
        }
        void OnUpdate(Snapshot s)
        {
            CpuHist = _cpu.Add(Snapshot.Has(s.CpuLoad) ? s.CpuLoad : 0); GpuHist = _gpu.Add(Snapshot.Has(s.GpuLoad) ? s.GpuLoad : 0); RamHist = _ram.Add(s.RamPct);
            DlHist = _dl.Add(s.NetDown / 125000.0); UlHist = _ul.Add(s.NetUp / 125000.0); DiskHist = _disk.Add(Snapshot.Has(s.DiskActive) ? s.DiskActive : 0); CpuTempHist = _cpuT.Add(Snapshot.Has(s.CpuTemp) ? s.CpuTemp : 0);
            S = s; foreach (var n in new[] { nameof(CpuLoad), nameof(GpuLoad), nameof(RamPct), nameof(CpuName), nameof(GpuName), nameof(CpuTemp), nameof(CpuClock), nameof(CpuCores), nameof(CpuPower), nameof(GpuTemp), nameof(GpuClock), nameof(GpuVram), nameof(RamText), nameof(RamFree), nameof(DiskRead), nameof(DiskWrite), nameof(DiskActive), nameof(NetDown), nameof(NetUp), nameof(CpuHist), nameof(GpuHist), nameof(RamHist), nameof(DlHist), nameof(UlHist), nameof(DiskHist), nameof(CpuTempHist), nameof(Uptime), nameof(SensorNote) }) Raise(n);
            Evaluate(s);
        }
        void Evaluate(Snapshot s)
        {
            var issues = new List<string>(); string sev = "Good";
            void W(string m, string v) { issues.Add(m); if (v == "Critical" || sev == "Good") sev = v; }
            if (Snapshot.Has(s.CpuLoad) && s.CpuLoad > 90) W("CPU is under very heavy load", "Warning");
            if (s.RamPct > 90) W("RAM is almost full (" + s.RamPct + "%)", "Critical"); else if (s.RamPct > 80) W("RAM usage is high (" + s.RamPct + "%)", "Warning");
            double t = Math.Max(Snapshot.Has(s.CpuTemp) ? s.CpuTemp : 0, Snapshot.Has(s.GpuTemp) ? s.GpuTemp : 0); if (t >= AppSettings.I.TempWarnC) W($"Temperature is high ({t:0}°C)", "Critical");
            foreach (var d in System.IO.DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == System.IO.DriveType.Fixed)) { double p = d.AvailableFreeSpace * 100.0 / d.TotalSize; if (p < 8) W($"Drive {d.Name} is almost full ({p:0}% free)", "Critical"); else if (p < 15) W($"Drive {d.Name} is low on space ({p:0}% free)", "Warning"); }
            Health = sev == "Good" ? "Healthy" : sev == "Warning" ? "Needs attention" : "Action needed"; HealthSeverity = sev; HealthWhy = issues.Count == 0 ? "No problems detected right now." : string.Join("  •  ", issues);
        }
        async Task RefreshProcs()
        {
            if (!_vis) return;
            var list = await Task.Run(ProcessService.Snapshot);
            var drives = await SystemService.DrivesAsync();
            ProcessCount = list.Count; DrivesText = string.Join("   ", drives.Select(d => $"{d.drive.TrimEnd('\\')} {d.freeGb:0} GB free of {d.totalGb:0}")); Raise(nameof(ProcessCount)); Raise(nameof(DrivesText));
            var top = list.GroupBy(p => p.Name).Select(g => new ProcInfo { Name = g.Key + (g.Count() > 1 ? " (" + g.Count() + ")" : ""), CpuPct = g.Sum(x => x.CpuPct), MemMB = g.Sum(x => x.MemMB), Protected = g.First().Protected, Pid = g.First().Pid }).OrderByDescending(p => p.CpuPct * 4 + p.MemMB / 50).Take(9).ToList();
            TopProcesses.Clear(); foreach (var p in top) TopProcesses.Add(p);
        }
        public override async void OnShown() { _vis = true; _t.Start(); await RefreshProcs(); }
        public override void OnHidden() { _vis = false; _t.Stop(); }
    }

    public class OptimizerViewModel : PageViewModel
    {
        public ObservableCollection<Finding> Findings { get; } = new ObservableCollection<Finding>();
        public ICommand ScanCommand { get; } public ICommand ApplyCommand { get; } public ICommand OneClickCommand { get; } public ICommand OpenHistoryCommand { get; }
        string _summary = "Press 'Scan my PC' to analyse real system state."; public string Summary { get => _summary; set => Set(ref _summary, value); }
        public OptimizerViewModel()
        {
            Title = "AI PC Optimizer"; Subtitle = "Scan, understand, then apply safe fixes one by one";
            ScanCommand = new AsyncCommand(ScanAsync); ApplyCommand = new AsyncCommand(o => ApplyAsync(o as Finding)); OneClickCommand = new AsyncCommand(OneClickAsync);
            OpenHistoryCommand = new RelayCommand(() => Nav.GoTo("maintenance"));
        }
        async Task ScanAsync()
        {
            IsBusy = true; Findings.Clear(); Summary = "Scanning...";
            try { var prog = new Progress<string>(m => Status = m); var res = await OptimizerService.ScanAsync(prog); foreach (var f in res) Findings.Add(f); Summary = res.Count == 0 ? "No performance problems found. Your PC looks healthy." : $"{res.Count} finding(s). Nothing has been changed yet."; Status = "Scan finished " + DateTime.Now.ToString("HH:mm"); Db.AddHistory("Optimizer scan", Summary); }
            finally { IsBusy = false; }
        }
        async Task<bool> ApplyOne(Finding f, bool confirm)
        {
            if (f == null || f.Apply == null) return false;
            if (confirm && !string.IsNullOrEmpty(f.ConfirmText) && !Dialogs.Confirm("Apply this fix?", f.ConfirmText, f.Explanation, "Apply")) return false;
            if (f.NeedsAdmin && !Admin.IsAdmin) { Dialogs.RequireAdmin(f.Title); return false; }
            try { var (ok, msg) = await f.Apply(); f.Succeeded = ok; f.Result = (ok ? "✔ " : "✖ ") + msg; return ok; }
            catch (Exception ex) { f.Result = "✖ " + ex.Message; return false; }
        }
        async Task ApplyAsync(Finding f) => await ApplyOne(f, true);
        async Task OneClickAsync()
        {
            var safe = Findings.Where(f => f.Safe && f.CanApply && !f.NeedsAdmin).ToList();
            if (safe.Count == 0) { Dialogs.Info("One-click optimization", Findings.Count == 0 ? "Run a scan first. Only findings marked safe and reversible are applied automatically." : "There are no safe automatic fixes pending. Remaining items need your decision individually."); return; }
            if (!Dialogs.Confirm("One-click safe optimization", $"This will apply {safe.Count} safe, reversible change(s). Each is logged so you can undo it from Maintenance > Change history. No files are deleted and no services or Defender settings are touched.", string.Join("\n", safe.Select(s => "• " + s.Title)), "Optimize")) return;
            string rp = "Restore point skipped (needs administrator rights)."; if (Admin.IsAdmin) { var (ok, msg) = await RestoreService.CreateAsync("PC Control Center before optimization"); rp = ok ? "Restore point created." : "Restore point not created: " + msg; }
            int done = 0; foreach (var f in safe) if (await ApplyOne(f, false)) done++;
            Summary = $"{done} of {safe.Count} changes applied and verified. {rp}"; Dialogs.Info("Optimization finished", Summary);
        }
    }
}
