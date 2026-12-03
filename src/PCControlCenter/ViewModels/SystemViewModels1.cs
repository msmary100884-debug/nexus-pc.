using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using PCControlCenter.Core;
using PCControlCenter.Data;
using PCControlCenter.Services;
using PCControlCenter.Views;

namespace PCControlCenter.ViewModels
{
    public class GamingViewModel : PageViewModel
    {
        public ObservableCollection<GameInfo> Games { get; } = new ObservableCollection<GameInfo>();
        public ObservableCollection<ProcInfo> Background { get; } = new ObservableCollection<ProcInfo>();
        public ObservableCollection<string> Log { get; } = new ObservableCollection<string>();
        public ObservableCollection<string> GpuTips { get; } = new ObservableCollection<string>();
        public ObservableCollection<BenchRow> Bench { get; } = new ObservableCollection<BenchRow>();
        GameInfo _sel; public GameInfo Selected { get => _sel; set { if (Set(ref _sel, value)) LoadProfile(); } }
        bool _b = true, _p, _o = true, _f = true; string _close = "";
        public bool PBoost { get => _b; set => Set(ref _b, value); } public bool PPower { get => _p; set => Set(ref _p, value); } public bool POverlay { get => _o; set => Set(ref _o, value); } public bool PFps { get => _f; set => Set(ref _f, value); } public string PClose { get => _close; set => Set(ref _close, value); }
        public double[] FpsHist { get; private set; } = new double[90]; readonly RingBuffer _fh = new RingBuffer();
        string _fps = "—", _ft = "—", _low = "—", _bn = "Start a game to see live data.", _act = "No game running"; public string FpsText { get => _fps; set => Set(ref _fps, value); } public string FrameText { get => _ft; set => Set(ref _ft, value); } public string LowText { get => _low; set => Set(ref _low, value); } public string BottleneckText { get => _bn; set => Set(ref _bn, value); } public string ActiveGame { get => _act; set => Set(ref _act, value); }
        string _gm = ""; public string GameModeText { get => _gm; set => Set(ref _gm, value); }
        string _cmp = "Run a benchmark labelled 'Before', change settings, then run 'After'."; public string Comparison { get => _cmp; set => Set(ref _cmp, value); }
        string _benchMsg = ""; public string BenchMessage { get => _benchMsg; set => Set(ref _benchMsg, value); }
        public bool OverlayManual { get => _overlay != null; }
        public ICommand DetectCommand { get; } public ICommand SaveCommand { get; } public ICommand RefreshBgCommand { get; } public ICommand CloseAppCommand { get; } public ICommand GameModeCommand { get; } public ICommand OpenGamingSettingsCommand { get; } public ICommand BenchBeforeCommand { get; } public ICommand BenchAfterCommand { get; } public ICommand OverlayCommand { get; } public ICommand AddToCloseCommand { get; }

        readonly DispatcherTimer _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; readonly DispatcherTimer _fpsT = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        GameInfo _active; Process _activeProc; FpsMonitor _fpsMon; OverlayWindow _overlay; string _prevPower; GameProfile _activeProfile; bool _scanning;

        public GamingViewModel()
        {
            Title = "Gaming Booster"; Subtitle = "Per-game profiles, FPS, frame time and bottleneck monitoring";
            DetectCommand = new AsyncCommand(DetectAsync); SaveCommand = new RelayCommand(SaveProfile);
            RefreshBgCommand = new AsyncCommand(RefreshBackground);
            CloseAppCommand = new AsyncCommand(async o => { if (o is ProcInfo p && Dialogs.Confirm("Close " + p.Name + "?", "The app will be asked to close normally. Unsaved work in it may be lost.", null, "Close app")) { var (ok, m) = await ProcessService.EndAsync(p.Pid, false); Status = (ok ? "✔ " : "✖ ") + m; await RefreshBackground(); } });
            AddToCloseCommand = new RelayCommand(o => { if (o is ProcInfo p) { var l = PClose.Split(',').Select(x => x.Trim()).Where(x => x != "").ToList(); if (!l.Contains(p.Name, StringComparer.OrdinalIgnoreCase)) l.Add(p.Name); PClose = string.Join(", ", l); } });
            GameModeCommand = new RelayCommand(ToggleGameMode); OpenGamingSettingsCommand = new RelayCommand(() => DriverService.Open("ms-settings:gaming-gamemode"));
            BenchBeforeCommand = new AsyncCommand(() => RunBench("Before")); BenchAfterCommand = new AsyncCommand(() => RunBench("After"));
            OverlayCommand = new RelayCommand(() => { if (_overlay == null) { _overlay = new OverlayWindow(); _overlay.SetText("PC Control Center overlay"); _overlay.Show(); _fpsT.Start(); } else { _overlay.Close(); _overlay = null; } Raise(nameof(OverlayManual)); });
            _watch.Tick += async (s, e) => await WatchTick(); _fpsT.Tick += (s, e) => FpsTick();
            ReadGameMode(); BuildGpuTips(); Application.Current.Dispatcher.BeginInvoke(new Action(async () => { await DetectAsync(); _watch.Start(); }));
        }

        public override async void OnShown() { LoadBench(); await RefreshBackground(); }
        void LoadBench() { Bench.Clear(); foreach (var b in Db.Bench().Take(20)) Bench.Add(b); var bef = Db.Bench().FirstOrDefault(b => b.Label == "Before"); var aft = Db.Bench().FirstOrDefault(b => b.Label == "After"); if (bef != null && aft != null) Comparison = $"Before {bef.Time}  vs  After {aft.Time}\nCPU single: {D(bef.CpuSingle, aft.CpuSingle)}   CPU multi: {D(bef.CpuMulti, aft.CpuMulti)}   Memory: {D(bef.Mem, aft.Mem)}   Disk write: {D(bef.DiskW, aft.DiskW)}\nDifferences under ~3% are normal run-to-run noise - do not treat them as real gains."; }
        static string D(double a, double b) => a <= 0 ? "n/a" : ((b - a) / a * 100).ToString("+0.0;-0.0") + "%";

        async Task DetectAsync() { IsBusy = true; Status = "Looking for Steam, Epic, GOG and Xbox games..."; var g = await GameService.DetectAsync(); Games.Clear(); foreach (var x in g) Games.Add(x); Status = g.Count + " game(s) found."; IsBusy = false; if (Selected == null && Games.Count > 0) Selected = Games[0]; }
        void LoadProfile() { if (Selected == null) return; var p = GameService.Profile(Selected.Name); PBoost = p.BoostPriority; PPower = p.HighPerformancePower; POverlay = p.ShowOverlay; PFps = p.MonitorFps; PClose = string.Join(", ", p.CloseApps); }
        void SaveProfile() { if (Selected == null) return; GameService.SaveProfile(Selected.Name, new GameProfile { BoostPriority = PBoost, HighPerformancePower = PPower, ShowOverlay = POverlay, MonitorFps = PFps, CloseApps = PClose.Split(',').Select(x => x.Trim()).Where(x => x != "").ToList() }); Status = "Profile saved for " + Selected.Name; }
        async Task RefreshBackground() { var l = await Task.Run(ProcessService.Snapshot); Background.Clear(); foreach (var p in l.Where(p => !p.Protected && p.MemMB > 80).OrderByDescending(p => p.MemMB + p.CpuPct * 40).Take(15)) Background.Add(p); }
        void ReadGameMode() { var v = ChangeService.ReadReg("HKCU", @"Software\Microsoft\GameBar", "AutoGameModeEnabled"); GameModeText = v == null || Convert.ToInt32(v) == 1 ? "Windows Game Mode: ON" : "Windows Game Mode: OFF"; }
        void ToggleGameMode() { var v = ChangeService.ReadReg("HKCU", @"Software\Microsoft\GameBar", "AutoGameModeEnabled"); bool on = v == null || Convert.ToInt32(v) == 1; var (ok, m) = ChangeService.SetDword("HKCU", @"Software\Microsoft\GameBar", "AutoGameModeEnabled", on ? 0 : 1, "Game Mode " + (on ? "off" : "on")); Status = (ok ? "✔ " : "✖ ") + m; ReadGameMode(); }
        void BuildGpuTips()
        {
            GpuTips.Add("Windows: Settings > System > Display > Graphics: set each game to 'High performance' so it uses your dedicated GPU.");
            GpuTips.Add("Keep GPU drivers current from the official vendor (see Drivers & Updates). Do a clean install if you see stutter after upgrading.");
            GpuTips.Add("NVIDIA Control Panel: Power management mode 'Prefer maximum performance' for the game profile; enable Low Latency Mode if the game is GPU-bound.");
            GpuTips.Add("AMD Software: use Radeon Anti-Lag / Boost only per game; avoid global overclocks. Intel Arc: enable Resizable BAR in BIOS.");
            GpuTips.Add("If the game is CPU-bound (see bottleneck panel) lower view distance/crowd/physics instead of resolution.");
            GpuTips.Add("Cap FPS slightly below your monitor refresh rate with VSync/VRR for smoother frame times and lower temperatures.");
        }

        async Task WatchTick()
        {
            if (_scanning || Games.Count == 0) return; _scanning = true;
            try
            {
                var run = await Task.Run(() => GameService.FindRunning(Games.ToList())); foreach (var g in Games) g.Running = run.ContainsKey(g);
                if (_active == null && run.Count > 0) { var kv = run.First(); await OnGameStarted(kv.Key, kv.Value); foreach (var o in run.Skip(1)) o.Value.Dispose(); }
                else if (_active != null && !run.ContainsKey(_active)) await OnGameStopped();
                else foreach (var kv in run) if (kv.Key != _active || kv.Value != _activeProc) kv.Value.Dispose();
            }
            catch (Exception ex) { Logger.Warn("watch: " + ex.Message); } finally { _scanning = false; }
        }
        void L(string m) { Log.Insert(0, DateTime.Now.ToString("HH:mm:ss") + "  " + m); if (Log.Count > 60) Log.RemoveAt(Log.Count - 1); }
        async Task OnGameStarted(GameInfo g, Process p)
        {
            _active = g; _activeProc = p; ActiveGame = g.Name + " (PID " + p.Id + ")"; _activeProfile = GameService.Profile(g.Name); L("Detected running game: " + g.Name);
            if (_activeProfile.BoostPriority) L(GameService.SetPriority(p, ProcessPriorityClass.High));
            if (_activeProfile.HighPerformancePower) { var (_, cur, _) = await PS.RunAsync("powercfg /getactivescheme"); _prevPower = System.Text.RegularExpressions.Regex.Match(cur ?? "", "[0-9a-fA-F-]{36}").Value; var (ok, m) = await ChangeService.SetPowerPlanAsync("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", "Gaming profile: High performance"); L((ok ? "✔ " : "✖ ") + m); if (!ok) _prevPower = null; }
            foreach (var name in _activeProfile.CloseApps) foreach (var proc in Process.GetProcessesByName(name)) { try { if (!ProcessService.IsProtected(proc.ProcessName, Native.ProcessPath(proc.Id)) && proc.MainWindowHandle != IntPtr.Zero) { proc.CloseMainWindow(); L("Asked " + name + " to close (graceful)."); } } catch { } finally { proc.Dispose(); } }
            if (_activeProfile.MonitorFps) { _fpsMon = new FpsMonitor(); if (!_fpsMon.Start()) { L(_fpsMon.Error); _fpsMon.Dispose(); _fpsMon = null; } else L("FPS monitor started (DirectX titles)."); }
            if (_activeProfile.ShowOverlay && _overlay == null) { _overlay = new OverlayWindow(); _overlay.Show(); Raise(nameof(OverlayManual)); }
            _fpsT.Start();
        }
        async Task OnGameStopped()
        {
            L((_active?.Name ?? "Game") + " closed. Restoring settings."); _fpsT.Stop(); _fpsMon?.Dispose(); _fpsMon = null; if (_overlay != null && _activeProfile != null && _activeProfile.ShowOverlay) { _overlay.Close(); _overlay = null; Raise(nameof(OverlayManual)); }
            if (!string.IsNullOrEmpty(_prevPower)) { var (c, _, _) = await PS.RunAsync("powercfg /setactive " + _prevPower); L(c == 0 ? "✔ Power plan restored." : "✖ Could not restore power plan."); _prevPower = null; }
            _activeProc?.Dispose(); _activeProc = null; _active = null; ActiveGame = "No game running"; FpsText = FrameText = LowText = "—"; BottleneckText = "Start a game to see live data.";
        }
        void FpsTick()
        {
            var s = MonitorService.I.Latest; string line = $"CPU {(Snapshot.Has(s.CpuLoad) ? s.CpuLoad.ToString("0") : "-")}%  GPU {(Snapshot.Has(s.GpuLoad) ? s.GpuLoad.ToString("0") : "-")}%  {(Snapshot.Has(s.GpuTemp) ? s.GpuTemp.ToString("0") + "°C" : "")}";
            if (_active != null)
            {
                var f = _fpsMon?.Sample(_activeProc.Id);
                if (f != null && f.Fps > 0) { FpsText = f.Fps.ToString("0"); FrameText = f.FrameMs.ToString("0.0") + " ms"; LowText = f.Low1Fps.ToString("0") + " fps"; FpsHist = _fh.Add(f.Fps); Raise(nameof(FpsHist)); line = $"FPS {f.Fps:0}  {f.FrameMs:0.0} ms  1%low {f.Low1Fps:0}\n" + line; }
                else if (_fpsMon == null) FpsText = "needs admin";
                BottleneckText = GameService.Bottleneck(s);
            }
            _overlay?.SetText(line);
        }
        async Task RunBench(string label)
        {
            if (!Dialogs.Confirm("Benchmark (" + label + ")", "This loads the CPU, RAM and disk for about 25 seconds. Close other programs first for repeatable results.", null, "Run")) return;
            IsBusy = true; try { var prog = new Progress<string>(m => BenchMessage = m); var r = await BenchmarkService.RunAsync(prog, CancellationToken.None); Db.AddBench(label, r.CpuSingle, r.CpuMulti, r.MemGBs, r.DiskWriteMBs, 0); BenchMessage = $"{label}: CPU 1T {r.CpuSingle:0.0}, CPU MT {r.CpuMulti:0.0}, RAM {r.MemGBs:0.0} GB/s, disk write {r.DiskWriteMBs:0} MB/s"; LoadBench(); } finally { IsBusy = false; }
        }
    }

    public class HardwareViewModel : PageViewModel
    {
        readonly RingBuffer _ct = new RingBuffer(), _gt = new RingBuffer(), _cl = new RingBuffer(), _gl = new RingBuffer(), _ck = new RingBuffer();
        public double[] CpuTempHist { get; private set; } public double[] GpuTempHist { get; private set; } public double[] CpuLoadHist { get; private set; } public double[] GpuLoadHist { get; private set; } public double[] ClockHist { get; private set; }
        Snapshot _s = new Snapshot(); static string P(double v, string f, string u) => double.IsNaN(v) ? "n/a" : v.ToString(f) + u;
        public string CpuName => _s.CpuName; public string GpuName => _s.GpuName; public string CpuLoad => P(_s.CpuLoad, "0", " %"); public string CpuTemp => P(_s.CpuTemp, "0", " °C"); public string CpuClock => P(_s.CpuClock, "0", " MHz") + (Snapshot.Has(_s.CpuClockMax) && _s.CpuClockMax > 0 ? "  (base " + _s.CpuClockMax.ToString("0") + ")" : ""); public string CpuPower => P(_s.CpuPower, "0.0", " W");
        public string GpuLoad => P(_s.GpuLoad, "0", " %"); public string GpuTemp => P(_s.GpuTemp, "0", " °C"); public string GpuClock => P(_s.GpuClock, "0", " MHz"); public string GpuPower => P(_s.GpuPower, "0.0", " W"); public string GpuVram => Snapshot.Has(_s.GpuMemUsedMB) ? (Snapshot.Has(_s.GpuMemTotalMB) ? $"{_s.GpuMemUsedMB:0} / {_s.GpuMemTotalMB:0} MB" : _s.GpuMemUsedMB.ToString("0") + " MB used") : "n/a";
        public ObservableCollection<FanReading> Fans { get; } = new ObservableCollection<FanReading>(); public ObservableCollection<string> Tips { get; } = new ObservableCollection<string>(); public ObservableCollection<GpuDriverInfo> Gpus { get; } = new ObservableCollection<GpuDriverInfo>(); public ObservableCollection<LinkItem> Links { get; } = new ObservableCollection<LinkItem>();
        string _therm = "Collecting data..."; public string ThermalText { get => _therm; set => Set(ref _therm, value); } string _thermSev = "Info"; public string ThermalSeverity { get => _thermSev; set => Set(ref _thermSev, value); }
        string _stress = ""; public string StressText { get => _stress; set => Set(ref _stress, value); } string _gpuT = ""; public string GpuTestText { get => _gpuT; set => Set(ref _gpuT, value); }
        public IList<int> Durations { get; } = new[] { 30, 60, 120, 300 }; int _dur = 60; public int Duration { get => _dur; set => Set(ref _dur, value); }
        public string SensorNote => MonitorService.I.SensorNote + (_s.LhmOk && !Snapshot.Has(_s.CpuTemp) ? "  If you are already admin: recent LibreHardwareMonitor versions need the free PawnIO driver for CPU sensors (winget install namazso.PawnIO)." : "");
        CancellationTokenSource _cts; readonly List<(double load, double clock, double temp)> _w = new List<(double, double, double)>(); double _gpuMaxClock;
        public ICommand StressCommand { get; } public ICommand CancelCommand { get; } public ICommand GpuTestCommand { get; } public ICommand OpenCommand { get; }

        public HardwareViewModel()
        {
            Title = "CPU & GPU"; Subtitle = "Temperatures, clocks, throttling, stress test";
            MonitorService.I.Updated += OnUpdate;
            StressCommand = new AsyncCommand(StressAsync); CancelCommand = new RelayCommand(() => _cts?.Cancel());
            GpuTestCommand = new AsyncCommand(GpuTestAsync); OpenCommand = new RelayCommand(o => DriverService.Open(o as string));
        }
        public override async void OnShown() { try { var g = await DriverService.GpusAsync(); Gpus.Clear(); foreach (var x in g) Gpus.Add(x); Links.Clear(); foreach (var l in DriverService.OfficialLinks(g).Where(l => !l.Url.StartsWith("ms-settings"))) Links.Add(l); } catch (Exception ex) { Logger.Warn("hw show: " + ex.Message); } }
        void OnUpdate(Snapshot s)
        {
            _s = s; CpuTempHist = _ct.Add(Snapshot.Has(s.CpuTemp) ? s.CpuTemp : 0); GpuTempHist = _gt.Add(Snapshot.Has(s.GpuTemp) ? s.GpuTemp : 0); CpuLoadHist = _cl.Add(Snapshot.Has(s.CpuLoad) ? s.CpuLoad : 0); GpuLoadHist = _gl.Add(Snapshot.Has(s.GpuLoad) ? s.GpuLoad : 0); ClockHist = _ck.Add(Snapshot.Has(s.CpuClock) ? s.CpuClock : 0);
            foreach (var n in new[] { nameof(CpuName), nameof(GpuName), nameof(CpuLoad), nameof(CpuTemp), nameof(CpuClock), nameof(CpuPower), nameof(GpuLoad), nameof(GpuTemp), nameof(GpuClock), nameof(GpuPower), nameof(GpuVram), nameof(CpuTempHist), nameof(GpuTempHist), nameof(CpuLoadHist), nameof(GpuLoadHist), nameof(ClockHist), nameof(SensorNote) }) Raise(n);
            Application.Current.Dispatcher.BeginInvoke(new Action(() => { Fans.Clear(); foreach (var f in s.Fans) Fans.Add(f); }));
            _w.Add((Snapshot.Has(s.CpuLoad) ? s.CpuLoad : 0, Snapshot.Has(s.CpuClock) ? s.CpuClock : 0, Snapshot.Has(s.CpuTemp) ? s.CpuTemp : 0)); if (_w.Count > 30) _w.RemoveAt(0);
            if (Snapshot.Has(s.GpuClock)) _gpuMaxClock = Math.Max(_gpuMaxClock, s.GpuClock);
            Assess(s);
        }
        void Assess(Snapshot s)
        {
            double t = Math.Max(Snapshot.Has(s.CpuTemp) ? s.CpuTemp : 0, Snapshot.Has(s.GpuTemp) ? s.GpuTemp : 0); var msgs = new List<string>(); string sev = "Good"; var tips = new List<string>();
            if (t >= 95) { msgs.Add($"OVERHEATING: {t:0}°C - reduce load or shut down and check cooling."); sev = "Critical"; } else if (t >= AppSettings.I.TempWarnC) { msgs.Add($"High temperature: {t:0}°C."); sev = "Warning"; }
            if (_w.Count >= 20) { double load = _w.Average(x => x.load), clk = _w.Average(x => x.clock), tmp = _w.Average(x => x.temp); if (load >= 80 && tmp >= 85 && clk > 0 && Snapshot.Has(s.CpuClockMax) && s.CpuClockMax > 0 && clk < s.CpuClockMax * 0.85) { msgs.Add("Possible CPU thermal throttling: clocks are below base speed while hot and busy (heuristic)."); sev = "Critical"; } }
            if (Snapshot.Has(s.GpuLoad) && Snapshot.Has(s.GpuTemp) && Snapshot.Has(s.GpuClock) && s.GpuLoad > 90 && s.GpuTemp > 82 && _gpuMaxClock > 0 && s.GpuClock < _gpuMaxClock * 0.85) { msgs.Add("Possible GPU thermal/power throttling: clock dropped well below its peak at high load (heuristic)."); if (sev != "Critical") sev = "Warning"; }
            ThermalText = msgs.Count == 0 ? (Snapshot.Has(s.CpuTemp) || Snapshot.Has(s.GpuTemp) ? "Temperatures normal. No throttling indicated." : "No temperature sensors available. " + MonitorService.I.SensorNote) : string.Join("\n", msgs); ThermalSeverity = sev;
            if (t >= AppSettings.I.TempWarnC) { tips.Add("Clean dust from fans/heatsinks and make sure intake and exhaust airflow are not blocked."); tips.Add("Use a fan curve in BIOS/vendor software that ramps earlier; do not disable thermal protection."); tips.Add("If temperatures stay high at idle, the cooler may be loose or the thermal paste dry (re-paste)."); }
            if (!Snapshot.Has(s.CpuTemp)) tips.Add("CPU sensors unavailable: run as administrator. Recent LibreHardwareMonitor builds also need the free PawnIO driver.");
            tips.Add("No automatic overclocking or voltage changes are ever made by this app. Prefer undervolting/power-limit tuning via BIOS or vendor tools if you want lower temperatures.");
            Application.Current.Dispatcher.BeginInvoke(new Action(() => { if (!Tips.SequenceEqual(tips)) { Tips.Clear(); foreach (var x in tips) Tips.Add(x); } }));
        }
        async Task StressAsync()
        {
            if (!Snapshot.Has(_s.CpuTemp) && !Dialogs.Confirm("No temperature sensor", "Without a CPU temperature reading the safety cut-off at 95°C cannot work. Only continue if you can watch temperatures with another tool.", null, "Continue anyway")) return;
            if (!Dialogs.Confirm("CPU stress test", $"All CPU threads will run at 100% for {Duration} seconds. The PC may get loud and hot. Save your work first. It stops automatically at 95°C.", null, "Start")) return;
            _cts = new CancellationTokenSource(); IsBusy = true; try { var prog = new Progress<string>(m => StressText = m); var r = await BenchmarkService.CpuStressAsync(Duration, prog, _cts.Token); StressText = r.Summary; } finally { IsBusy = false; }
        }
        async Task GpuTestAsync()
        {
            if (!Dialogs.Confirm("GPU load test", "Opens a window that renders blurred, animated layers for 30 seconds using your GPU. It is a moderate load test (not a FurMark replacement). Close the window to stop.", null, "Start")) return;
            var loads = new List<double>(); double maxT = 0; Action<Snapshot> h = s => { if (Snapshot.Has(s.GpuLoad)) loads.Add(s.GpuLoad); if (Snapshot.Has(s.GpuTemp)) maxT = Math.Max(maxT, s.GpuTemp); }; MonitorService.I.Updated += h;
            var w = new GpuLoadWindow(30); var tcs = new TaskCompletionSource<bool>(); w.Closed += (s, e) => tcs.TrySetResult(true); w.Show(); await tcs.Task; MonitorService.I.Updated -= h;
            GpuTestText = loads.Count == 0 ? "GPU sensors not available - cannot report load." : $"GPU load during test: avg {loads.Average():0}%, peak {loads.Max():0}%" + (maxT > 0 ? $", peak temperature {maxT:0}°C." : ".") + (loads.Average() < 40 ? " This test only exercises the GPU lightly; use a dedicated tool (e.g. free FurMark) for full stress." : "");
        }
    }

    public class MemoryViewModel : PageViewModel
    {
        public ObservableCollection<ProcInfo> Top { get; } = new ObservableCollection<ProcInfo>(); public ObservableCollection<string> Leaks { get; } = new ObservableCollection<string>(); public ObservableCollection<ProcInfo> StartupMem { get; } = new ObservableCollection<ProcInfo>(); public ObservableCollection<string> Tips { get; } = new ObservableCollection<string>();
        readonly RingBuffer _h = new RingBuffer(); public double[] RamHist { get; private set; } public double Pct { get; private set; } public string UsedText { get; private set; } = ""; public string FreeText { get; private set; } = ""; public string CommitText { get; private set; } = ""; public string CacheText { get; private set; } = ""; public string KernelText { get; private set; } = ""; public string CountsText { get; private set; } = ""; public string StartupSum { get; private set; } = "";
        readonly Dictionary<string, List<(DateTime t, double mb)>> _track = new Dictionary<string, List<(DateTime, double)>>(); readonly DispatcherTimer _t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) }; bool _vis;
        public ICommand DiagCommand { get; } public ICommand EndCommand { get; }
        public MemoryViewModel()
        {
            Title = "RAM Optimizer"; Subtitle = "Real memory data - no fake 'RAM cleaning'";
            MonitorService.I.Updated += s => { RamHist = _h.Add(s.RamPct); Pct = s.RamPct; UsedText = $"{Fmt.Bytes(s.RamUsed)} used of {Fmt.Bytes(s.RamTotal)}"; FreeText = Fmt.Bytes(s.RamAvail) + " available"; var p = Native.Perf(); if (p != null) { CommitText = $"Committed {Fmt.Bytes(p.CommitUsed)} of {Fmt.Bytes(p.CommitLimit)} ({p.CommitUsed / p.CommitLimit * 100:0}%)"; CacheText = "System cache " + Fmt.Bytes(p.Cache); KernelText = $"Kernel paged {Fmt.Bytes(p.KernelPaged)}, non-paged {Fmt.Bytes(p.KernelNonpaged)}"; CountsText = $"{p.Processes} processes, {p.Threads} threads, {p.Handles:N0} handles"; } foreach (var n in new[] { nameof(RamHist), nameof(Pct), nameof(UsedText), nameof(FreeText), nameof(CommitText), nameof(CacheText), nameof(KernelText), nameof(CountsText) }) Raise(n); };
            _t.Tick += async (s, e) => await Sample();
            DiagCommand = new RelayCommand(() => { if (Dialogs.Confirm("Windows Memory Diagnostic", "Windows will offer to restart and test your RAM for errors before booting (takes 10-30 minutes). Save your work first.", null, "Open")) try { Process.Start(new ProcessStartInfo(Cmd.Sys("MdSched.exe")) { UseShellExecute = true }); } catch (Exception ex) { Dialogs.Error("Could not start", ex.Message); } });
            EndCommand = new AsyncCommand(async o => { if (o is ProcInfo p) { if (p.Protected) { Dialogs.Info("Protected", p.Name + " is a protected Windows/system process and will not be closed."); return; } if (Dialogs.Confirm("Close " + p.Name + "?", "The app will be asked to close normally; unsaved work may be lost.", null, "Close app")) { var (ok, m) = await ProcessService.EndAsync(p.Pid, false); Status = (ok ? "✔ " : "✖ ") + m; await Sample(); } } });
            Task.Run(async () => { while (true) { await Task.Delay(5000); try { TrackLeaks(await Task.Run(ProcessService.Snapshot)); } catch { } } }); // background sampling for leak indicators even when page is hidden
        }
        void TrackLeaks(List<ProcInfo> l) { lock (_track) { foreach (var g in l.Where(p => p.PrivateMB > 50).GroupBy(p => p.Name)) { if (!_track.TryGetValue(g.Key, out var list)) _track[g.Key] = list = new List<(DateTime, double)>(); list.Add((DateTime.Now, g.Sum(x => x.PrivateMB))); if (list.Count > 60) list.RemoveAt(0); } } }
        public override async void OnShown() { _vis = true; _t.Start(); await Sample(); }
        public override void OnHidden() { _vis = false; _t.Stop(); }
        async Task Sample()
        {
            if (!_vis) return; var l = await Task.Run(ProcessService.Snapshot);
            var top = l.GroupBy(p => p.Name).Select(g => new ProcInfo { Name = g.Key + (g.Count() > 1 ? " ×" + g.Count() : ""), MemMB = g.Sum(x => x.MemMB), PrivateMB = g.Sum(x => x.PrivateMB), Protected = g.All(x => x.Protected), Pid = g.OrderByDescending(x => x.MemMB).First().Pid }).OrderByDescending(p => p.MemMB).Take(15).ToList(); Top.Clear(); foreach (var p in top) Top.Add(p);
            Leaks.Clear(); lock (_track) { foreach (var kv in _track) { var v = kv.Value; if (v.Count < 12) continue; double t0 = v[0].t.Ticks; var xs = v.Select(a => (a.t - v[0].t).TotalMinutes).ToArray(); var ys = v.Select(a => a.mb).ToArray(); double mx = xs.Average(), my = ys.Average(); double sxx = xs.Sum(x => (x - mx) * (x - mx)), sxy = xs.Zip(ys, (x, y) => (x - mx) * (y - my)).Sum(), syy = ys.Sum(y => (y - my) * (y - my)); if (sxx <= 0 || syy <= 0) continue; double slope = sxy / sxx, r2 = sxy * sxy / (sxx * syy), growth = ys.Last() - ys.First(); if (slope > 8 && r2 > 0.9 && growth > 80) Leaks.Add($"{kv.Key}: +{growth:0} MB over {(v.Last().t - v[0].t).TotalMinutes:0} min (~{slope:0.0} MB/min, steady). Possible memory leak - indicator only; restarting the app releases it."); } }
            if (Leaks.Count == 0) Leaks.Add("No steadily growing processes detected in this session (needs ~1 minute of samples).");
            var boot = DateTime.Now - SystemService.Uptime; var su = l.Where(p => !p.Protected && p.Started.HasValue && (p.Started.Value - boot).TotalMinutes < 10 && p.Started.Value >= boot).OrderByDescending(p => p.MemMB).Take(10).ToList(); StartupMem.Clear(); foreach (var p in su) StartupMem.Add(p); StartupSum = "Programs launched within 10 min of boot use " + Fmt.Bytes(su.Sum(p => p.MemMB) * 1048576); Raise(nameof(StartupSum));
            Tips.Clear(); if (Pct > 85) { Tips.Add("RAM is nearly full: close the biggest apps in the list above (browsers with many tabs are the usual cause)."); } if (Pct > 85 && Native.Perf() is Native.PerfInfo pi && pi.CommitUsed / pi.CommitLimit > 0.85) Tips.Add("Commit charge is close to the limit: keep the page file on 'System managed' and make sure the drive has free space."); Tips.Add("Windows uses free RAM as cache on purpose. High 'used' with no slowdown is normal; this app will never 'empty standby memory' just to show a lower number."); Tips.Add("If you regularly hit 85%+ with normal usage, adding RAM is the real fix. Dual-channel kits and enabling XMP/EXPO in BIOS improve performance.");
        }
    }
}
