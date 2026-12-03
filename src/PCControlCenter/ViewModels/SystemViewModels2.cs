using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using PCControlCenter.Core;
using PCControlCenter.Data;
using PCControlCenter.Services;

namespace PCControlCenter.ViewModels
{
    public class NetworkViewModel : PageViewModel
    {
        public ObservableCollection<AdapterInfo> Adapters { get; } = new ObservableCollection<AdapterInfo>(); public ObservableCollection<DnsResult> DnsResults { get; } = new ObservableCollection<DnsResult>(); public ObservableCollection<string> Diag { get; } = new ObservableCollection<string>();
        public IList<string> DnsPresets { get; } = new[] { "Cloudflare (1.1.1.1, 1.0.0.1)", "Google (8.8.8.8, 8.8.4.4)", "Quad9 (9.9.9.9, 149.112.112.112)", "Automatic (DHCP) - reset" };
        string _preset; public string Preset { get => _preset; set => Set(ref _preset, value); } AdapterInfo _selA; public AdapterInfo SelectedAdapter { get => _selA; set => Set(ref _selA, value); }
        readonly RingBuffer _d = new RingBuffer(), _u = new RingBuffer(), _p = new RingBuffer(); public double[] DlHist { get; private set; } public double[] UlHist { get; private set; } public double[] PingHist { get; private set; }
        public string DownText { get; private set; } = "—"; public string UpText { get; private set; } = "—";
        string _target = "1.1.1.1"; public string Target { get => _target; set => Set(ref _target, value); }
        string _ping = ""; public string PingText { get => _ping; set => Set(ref _ping, value); } string _speed = ""; public string SpeedText { get => _speed; set => Set(ref _speed, value); } string _dnsRec = ""; public string DnsRecommendation { get => _dnsRec; set => Set(ref _dnsRec, value); } string _wifi = "Wi-Fi: not checked"; public string WifiText { get => _wifi; set => Set(ref _wifi, value); } string _live = ""; public string LiveSpeed { get => _live; set => Set(ref _live, value); } string _mon = ""; public string MonitorText { get => _mon; set => Set(ref _mon, value); } public string MonitorButton => _monCts == null ? "Start ping monitor" : "Stop ping monitor";
        CancellationTokenSource _cts, _monCts;
        public ICommand PingCommand { get; } public ICommand LossCommand { get; } public ICommand SpeedCommand { get; } public ICommand DnsBenchCommand { get; } public ICommand DnsApplyCommand { get; } public ICommand TroubleshootCommand { get; } public ICommand FlushCommand { get; } public ICommand ResetCommand { get; } public ICommand WifiCommand { get; } public ICommand MonitorCommand { get; } public ICommand CancelCommand { get; } public ICommand RefreshCommand { get; }

        public NetworkViewModel()
        {
            Title = "Network Optimizer"; Subtitle = "Speed, latency, DNS, Wi-Fi and troubleshooting"; Preset = DnsPresets[0];
            MonitorService.I.Updated += s => { DlHist = _d.Add(s.NetDown / 125000.0); UlHist = _u.Add(s.NetUp / 125000.0); DownText = Fmt.Mbps(s.NetDown); UpText = Fmt.Mbps(s.NetUp); Raise(nameof(DlHist)); Raise(nameof(UlHist)); Raise(nameof(DownText)); Raise(nameof(UpText)); };
            CancelCommand = new RelayCommand(() => _cts?.Cancel()); RefreshCommand = new RelayCommand(Load);
            PingCommand = new AsyncCommand(async () => { IsBusy = true; _cts = new CancellationTokenSource(); try { var r = await NetworkService.PingAsync(Target.Trim(), 10, 2000, _cts.Token); PingText = r.Received == 0 ? $"{Target}: no reply ({r.LossPct:0}% loss)" : $"{Target}: avg {r.Avg:0} ms, min {r.Min:0}, max {r.Max:0}, jitter {r.Jitter:0.0} ms, loss {r.LossPct:0}%"; } finally { IsBusy = false; } });
            LossCommand = new AsyncCommand(async () => { IsBusy = true; _cts = new CancellationTokenSource(); try { var prog = new Progress<double>(v => Progress = v); var r = await NetworkService.PingAsync(Target.Trim(), 100, 1500, _cts.Token, prog); PingText = $"Packet loss test to {Target}: {r.Received}/{r.Sent} replies, loss {r.LossPct:0.#}%, avg {r.Avg:0} ms, jitter {r.Jitter:0.0} ms. " + (r.LossPct == 0 ? "Connection is clean." : r.LossPct < 2 ? "Minor loss - usually fine." : "Significant loss - check Wi-Fi signal, cables or contact your ISP."); } finally { IsBusy = false; Progress = 0; } });
            SpeedCommand = new AsyncCommand(async () =>
            {
                _cts = new CancellationTokenSource(); IsBusy = true; SpeedText = "";
                try { var live = new Progress<double>(v => LiveSpeed = v.ToString("0.0") + " Mbps"); Status = "Testing download (Cloudflare public test server)..."; double dl = await NetworkService.DownloadMbpsAsync(live, _cts.Token); Status = "Testing upload..."; double ul = await NetworkService.UploadMbpsAsync(live, _cts.Token); var pg = await NetworkService.PingAsync("1.1.1.1", 8, 1500, _cts.Token); SpeedText = $"Download {dl:0.0} Mbps   Upload {ul:0.0} Mbps   Ping {pg.Avg:0} ms   Jitter {pg.Jitter:0.0} ms"; Db.AddHistory("Speed test", SpeedText); LiveSpeed = ""; Status = "Done. Test servers are free public endpoints; no account or key used."; }
                catch (OperationCanceledException) { Status = "Cancelled."; } catch (HttpRequestException) { SpeedText = "Could not reach the test server. Check that you are online."; } finally { IsBusy = false; }
            });
            DnsBenchCommand = new AsyncCommand(async () => { IsBusy = true; Status = "Timing DNS servers (about 30 s)..."; try { var r = await NetworkService.DnsBenchmarkAsync(); DnsResults.Clear(); foreach (var x in r) DnsResults.Add(x); var best = r.Where(x => x.Ms >= 0).OrderBy(x => x.Ms).FirstOrDefault(); var cur = r.FirstOrDefault(x => x.Server == ""); DnsRecommendation = best == null ? "DNS test failed (offline?)." : best.Server == "" ? "Your current DNS is already the fastest. No change recommended." : $"{best.Name} ({best.Server}) answered in {best.Ms:0} ms" + (cur != null && cur.Ms > 0 ? $" vs {cur.Ms:0} ms for your current DNS." : ".") + (cur != null && cur.Ms > 0 && best.Ms > cur.Ms * 0.7 ? " The difference is small - changing DNS is optional." : " Switching may make page loads start slightly faster."); } finally { IsBusy = false; } });
            DnsApplyCommand = new AsyncCommand(async () =>
            {
                if (SelectedAdapter == null) { Dialogs.Info("Choose an adapter", "Select the active adapter in the list first."); return; } if (!Dialogs.RequireAdmin("Changing DNS")) return;
                string[] servers = Preset.StartsWith("Cloudflare") ? new[] { "1.1.1.1", "1.0.0.1" } : Preset.StartsWith("Google") ? new[] { "8.8.8.8", "8.8.4.4" } : Preset.StartsWith("Quad9") ? new[] { "9.9.9.9", "149.112.112.112" } : null;
                if (!Dialogs.Confirm("Change DNS?", $"Set DNS on '{SelectedAdapter.Name}' to {Preset}. Your previous setting ({(string.IsNullOrEmpty(SelectedAdapter.Dns) ? "automatic" : SelectedAdapter.Dns)}) is saved and can be restored from Maintenance > Change history.", null, "Change DNS")) return;
                if (servers == null) { var (c, _, e) = await PS.RunAsync($"Set-DnsClientServerAddress -InterfaceAlias {PS.Q(SelectedAdapter.Name)} -ResetServerAddresses -ErrorAction Stop"); Status = c == 0 ? "✔ DNS set to automatic." : "✖ " + e; }
                else { var (ok, m) = await NetworkService.SetDnsAsync(SelectedAdapter.Name, servers); Status = (ok ? "✔ " : "✖ ") + m; } Load();
            });
            TroubleshootCommand = new AsyncCommand(async () => { IsBusy = true; Diag.Clear(); try { var r = await NetworkService.TroubleshootAsync(); foreach (var (step, ok, detail) in r) Diag.Add((ok ? "✔  " : "✖  ") + step + " - " + detail); var bad = r.FirstOrDefault(x => !x.ok); Diag.Add(bad.step == null ? "Everything checked is working. If a site is slow, the problem is likely on its side or your Wi-Fi signal." : "First failing step: " + bad.step); } finally { IsBusy = false; } });
            FlushCommand = new AsyncCommand(async () => { Status = await NetworkService.FlushDnsAsync(); });
            ResetCommand = new AsyncCommand(async () => { if (!Dialogs.RequireAdmin("Resetting the network")) return; if (!Dialogs.Confirm("Reset network adapters?", "This flushes DNS, resets Winsock and the IP stack, and restarts your network adapter. You will briefly lose connection, and Windows needs a restart to finish. Saved Wi-Fi networks are kept.", null, "Reset network")) return; IsBusy = true; try { var log = new StringBuilder(); Status = await NetworkService.ResetAsync(l => log.AppendLine(l)); } finally { IsBusy = false; } });
            WifiCommand = new AsyncCommand(async () => { var w = await NetworkService.WifiInfoAsync(); WifiText = w == null ? "Wi-Fi: no wireless connection (or no Wi-Fi adapter)." : $"Wi-Fi: {w.Value.ssid}  signal {w.Value.signal}%  {w.Value.radio}  {w.Value.rate} Mbps  -  " + (w.Value.signal >= 70 ? "strong" : w.Value.signal >= 40 ? "fair - move closer to the router" : "weak - expect drops and low speed"); });
            MonitorCommand = new RelayCommand(() => { if (_monCts != null) { _monCts.Cancel(); _monCts = null; } else { _monCts = new CancellationTokenSource(); var ct = _monCts.Token; string tgt = Target.Trim(); Task.Run(async () => { int sent = 0, lost = 0; double sum = 0; using var p = new System.Net.NetworkInformation.Ping(); while (!ct.IsCancellationRequested) { sent++; try { var r = await p.SendPingAsync(tgt, 1500); if (r.Status == System.Net.NetworkInformation.IPStatus.Success) { sum += r.RoundtripTime; PingHist = _p.Add(r.RoundtripTime); } else { lost++; PingHist = _p.Add(0); } } catch { lost++; PingHist = _p.Add(0); } MonitorText = $"{tgt}: avg {(sent - lost > 0 ? sum / (sent - lost) : 0):0} ms, loss {lost * 100.0 / sent:0.#}% ({sent} pings)"; Raise(nameof(PingHist)); try { await Task.Delay(1000, ct); } catch { break; } } }); } Raise(nameof(MonitorButton)); });
            Load();
        }
        void Load() { Adapters.Clear(); foreach (var a in NetworkService.Adapters()) Adapters.Add(a); SelectedAdapter = Adapters.FirstOrDefault(a => a.Status == "Up" && a.Ip != ""); }
        public override void OnShown() { Load(); }
    }

    public class StartupViewModel : PageViewModel
    {
        public ObservableCollection<StartupEntry> Entries { get; } = new ObservableCollection<StartupEntry>(); public ObservableCollection<ServiceItem> Services { get; } = new ObservableCollection<ServiceItem>(); public ObservableCollection<ProcInfo> BackgroundApps { get; } = new ObservableCollection<ProcInfo>();
        List<ServiceItem> _allSvc = new List<ServiceItem>(); string _filter = ""; public string ServiceFilter { get => _filter; set { if (Set(ref _filter, value)) ApplyFilter(); } } ServiceItem _selS; public ServiceItem SelectedService { get => _selS; set => Set(ref _selS, value); }
        string _sum = ""; public string Summary { get => _sum; set => Set(ref _sum, value); }
        public ICommand RefreshCommand { get; } public ICommand ToggleCommand { get; } public ICommand ModeCommand { get; } public ICommand StartStopCommand { get; } public ICommand OpenLocationCommand { get; } public ICommand DisableLaunchersCommand { get; }
        public StartupViewModel()
        {
            Title = "Startup & Services"; Subtitle = "Control what runs when Windows starts - fully reversible";
            RefreshCommand = new AsyncCommand(LoadAsync);
            ToggleCommand = new RelayCommand(o => { if (o is StartupEntry e) { bool want = !e.Enabled; if (!Dialogs.Confirm((want ? "Enable " : "Disable ") + e.Name + "?", want ? "It will start with Windows again." : "It will no longer start with Windows. Nothing is deleted and you can re-enable it here at any time.", e.Command, want ? "Enable" : "Disable")) return; if (e.MachineWide && !Admin.IsAdmin) { Dialogs.RequireAdmin("Changing a machine-wide startup entry"); return; } var (ok, m) = StartupService.SetEnabled(e, want); Status = (ok ? "✔ " : "✖ ") + m; Raise(nameof(Entries)); } });
            DisableLaunchersCommand = new AsyncCommand(async () => { var l = Entries.Where(e => e.Enabled && e.Flag.StartsWith("Launcher") && (!e.MachineWide || Admin.IsAdmin)).ToList(); if (l.Count == 0) { Dialogs.Info("Nothing to do", "No enabled launcher/updater startup entries were found (machine-wide ones need administrator rights)."); return; } if (!Dialogs.Confirm("Disable unnecessary launchers?", "These launchers will stop starting with Windows. You can still open them manually and re-enable any item here.", string.Join("\n", l.Select(x => "• " + x.Name)), "Disable")) return; int ok = 0; foreach (var e in l) if (StartupService.SetEnabled(e, false).ok) ok++; Status = $"✔ {ok} of {l.Count} launcher(s) disabled at startup."; await Task.CompletedTask; });
            ModeCommand = new AsyncCommand(async o => { if (SelectedService == null) return; string mode = o as string; if (SelectedService.Locked) { Dialogs.Info("Protected", SelectedService.LockReason); return; } if (!Dialogs.RequireAdmin("Changing a service")) return; if (!Dialogs.Confirm("Change service start type?", $"'{SelectedService.DisplayName}' will be set to {mode}. The previous setting is saved and can be undone from Maintenance > Change history.", SelectedService.Description, "Change")) return; var (ok, m) = await ServicesService.SetStartModeAsync(SelectedService, mode); Status = (ok ? "✔ " : "✖ ") + m; Services.Clear(); ApplyFilter(); });
            StartStopCommand = new AsyncCommand(async o => { if (SelectedService == null) return; bool start = (o as string) == "start"; if (SelectedService.Locked) { Dialogs.Info("Protected", SelectedService.LockReason); return; } if (!Dialogs.RequireAdmin("Starting/stopping a service")) return; var (ok, m) = await ServicesService.StartStopAsync(SelectedService, start); Status = (ok ? "✔ " : "✖ ") + m; });
            OpenLocationCommand = new RelayCommand(o => { if (o is StartupEntry e && e.TargetPath != null && File.Exists(e.TargetPath)) try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "/select,\"" + e.TargetPath + "\"") { UseShellExecute = false }); } catch { } });
        }
        public override async void OnShown() { try { await LoadAsync(); } catch (Exception ex) { Logger.Error("startup load", ex); } }
        async Task LoadAsync()
        {
            IsBusy = true; Status = "Reading startup entries, services and background apps...";
            try
            {
                var e = await StartupService.ListAsync(); Entries.Clear(); foreach (var x in e) Entries.Add(x);
                _allSvc = await ServicesService.ListAsync(); ApplyFilter();
                var p = await Task.Run(ProcessService.Snapshot); BackgroundApps.Clear(); foreach (var x in p.Where(x => !x.Protected && !x.HasWindow).GroupBy(x => x.Name).Select(g => new ProcInfo { Name = g.Key, MemMB = g.Sum(y => y.MemMB), CpuPct = g.Sum(y => y.CpuPct), Pid = g.First().Pid, Path = g.First().Path }).OrderByDescending(x => x.MemMB).Take(25)) BackgroundApps.Add(x);
                Summary = $"{e.Count(x => x.Enabled)} of {e.Count} startup items enabled; {e.Count(x => x.Flag.StartsWith("Launcher"))} launcher(s); {_allSvc.Count} services ({_allSvc.Count(s => s.Locked)} protected)."; Status = "Updated " + DateTime.Now.ToString("HH:mm:ss");
            }
            finally { IsBusy = false; }
        }
        void ApplyFilter() { Services.Clear(); foreach (var s in _allSvc.Where(s => string.IsNullOrWhiteSpace(_filter) || s.DisplayName.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0 || s.Name.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0 || s.Description.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0).Take(400)) Services.Add(s); }
    }

    public class DriversViewModel : PageViewModel
    {
        public ObservableCollection<DriverRow> Drivers { get; } = new ObservableCollection<DriverRow>(); public ObservableCollection<DriverRow> Missing { get; } = new ObservableCollection<DriverRow>(); public ObservableCollection<GpuDriverInfo> Gpus { get; } = new ObservableCollection<GpuDriverInfo>(); public ObservableCollection<LinkItem> Links { get; } = new ObservableCollection<LinkItem>(); public ObservableCollection<string> Pending { get; } = new ObservableCollection<string>();
        string _wu = "Not checked yet."; public string UpdateSummary { get => _wu; set => Set(ref _wu, value); } string _info = ""; public string Info { get => _info; set => Set(ref _info, value); }
        public ICommand ScanCommand { get; } public ICommand CheckUpdatesCommand { get; } public ICommand OpenCommand { get; } public ICommand RestoreCommand { get; }
        public DriversViewModel()
        {
            Title = "Drivers & Updates"; Subtitle = "Official sources only - this app never installs third-party drivers";
            ScanCommand = new AsyncCommand(ScanAsync); OpenCommand = new RelayCommand(o => DriverService.Open(o as string));
            CheckUpdatesCommand = new AsyncCommand(async () => { IsBusy = true; Status = "Asking Windows Update (needs internet)..."; try { var u = await DriverService.WindowsUpdateAsync(); Pending.Clear(); foreach (var p in u.Pending) Pending.Add(p); UpdateSummary = (u.Ok ? $"{u.Pending.Count} update(s) available." : "Could not query Windows Update: " + u.Error) + $"  Last installed: {u.LastInstalled}.  Update service: {u.ServiceState}." + (u.RebootPending ? "  A RESTART IS PENDING." : ""); Status = "Done"; } finally { IsBusy = false; } });
            RestoreCommand = new AsyncCommand(async () => { var (ok, m) = await RestoreService.CreateAsync("PC Control Center manual restore point"); Status = (ok ? "✔ " : "✖ ") + m; if (!ok && !Admin.IsAdmin) Dialogs.RequireAdmin("Creating a restore point"); });
        }
        async Task ScanAsync()
        {
            IsBusy = true; Status = "Reading installed drivers...";
            try
            {
                var g = await DriverService.GpusAsync(); Gpus.Clear(); foreach (var x in g) Gpus.Add(x); Links.Clear(); foreach (var l in DriverService.OfficialLinks(g)) Links.Add(l);
                var d = await DriverService.DriversAsync(); Drivers.Clear(); foreach (var x in d) Drivers.Add(x);
                var m = await DriverService.MissingAsync(); Missing.Clear(); foreach (var x in m) Missing.Add(x);
                Info = $"{d.Count} drivers read. {d.Count(x => x.Severity == "Warning")} unsigned, {d.Count(x => x.Note != null && x.Note.StartsWith("Older"))} older than 3 years (age is a hint only - the app cannot know if a newer version exists). {m.Count} device(s) with problems."; Status = "Done";
            }
            finally { IsBusy = false; }
        }
        public override async void OnShown() { if (Drivers.Count == 0) try { await ScanAsync(); } catch (Exception ex) { Logger.Error("drivers", ex); } }
    }

    public class ToolsViewModel : PageViewModel
    {
        // processes
        public ObservableCollection<ProcInfo> Procs { get; } = new ObservableCollection<ProcInfo>(); string _pf = ""; public string ProcFilter { get => _pf; set => Set(ref _pf, value); } List<ProcInfo> _allP = new List<ProcInfo>();
        readonly DispatcherTimer _pt = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        // disk / crash / events / battery / apps
        public ObservableCollection<DiskHealthRow> Disks { get; } = new ObservableCollection<DiskHealthRow>(); public ObservableCollection<CrashRow> Crashes { get; } = new ObservableCollection<CrashRow>(); public ObservableCollection<EventRow> Events { get; } = new ObservableCollection<EventRow>(); public ObservableCollection<AppRow> Apps { get; } = new ObservableCollection<AppRow>(); public ObservableCollection<RestorePoint> Restore { get; } = new ObservableCollection<RestorePoint>(); public ObservableCollection<InfoItem> Inventory { get; } = new ObservableCollection<InfoItem>();
        public IList<string> Logs { get; } = new[] { "System", "Application", "Security" }; public IList<int> DaysList { get; } = new[] { 1, 7, 30, 90 }; string _log = "System"; public string LogName { get => _log; set => Set(ref _log, value); } int _days = 7; public int Days { get => _days; set => Set(ref _days, value); } bool _err = true, _warn; public bool IncErrors { get => _err; set => Set(ref _err, value); } public bool IncWarnings { get => _warn; set => Set(ref _warn, value); }
        string _evSum = ""; public string EventSummary { get => _evSum; set => Set(ref _evSum, value); } string _crSum = ""; public string CrashSummary { get => _crSum; set => Set(ref _crSum, value); } string _bat = ""; public string BatteryText { get => _bat; set => Set(ref _bat, value); } double _batH; public double BatteryHealth { get => _batH; set => Set(ref _batH, value); } string _appF = ""; public string AppFilter { get => _appF; set { Set(ref _appF, value); FilterApps(); } } List<AppRow> _allA = new List<AppRow>(); string _rpDesc = "PC Control Center restore point"; public string RestoreDesc { get => _rpDesc; set => Set(ref _rpDesc, value); }
        string _repLog = ""; public string RepairLog { get => _repLog; set => Set(ref _repLog, value); } readonly StringBuilder _sb = new StringBuilder(); CancellationTokenSource _cts;
        public ICommand EndProcCommand { get; } public ICommand DiskCommand { get; } public ICommand CrashCommand { get; } public ICommand EventCommand { get; } public ICommand BatteryCommand { get; } public ICommand AppsCommand { get; } public ICommand UninstallCommand { get; } public ICommand RepairCommand { get; } public ICommand CancelCommand { get; } public ICommand RestoreListCommand { get; } public ICommand RestoreCreateCommand { get; } public ICommand RestoreOpenCommand { get; } public ICommand InventoryCommand { get; } public ICommand ExportCommand { get; } public ICommand NavCommand { get; } public ICommand FlushCommand { get; }

        public ToolsViewModel()
        {
            Title = "Advanced Tools"; Subtitle = "Process manager, disk health, crash & event analysis, repair and more";
            _pt.Tick += async (s, e) => await LoadProcs();
            EndProcCommand = new AsyncCommand(async o => { if (o is ProcInfo p) { if (p.Protected) { Dialogs.Info("Protected process", p.Name + " is a protected Windows/system process (or its path cannot be inspected) and will not be ended."); return; } if (!Dialogs.Confirm("End " + p.Name + "?", "The process will be asked to close; if it does not respond it will be ended. Unsaved work in it may be lost.", p.Path, "End process")) return; var (ok, m) = await ProcessService.EndAsync(p.Pid, false); Status = (ok ? "✔ " : "✖ ") + m; await LoadProcs(); } });
            DiskCommand = new AsyncCommand(async () => { IsBusy = true; try { var d = await ToolsService.DiskHealthAsync(); Disks.Clear(); foreach (var x in d) Disks.Add(x); Status = d.Count == 0 ? "No physical disks reported." : "Disk health read via Windows storage + SMART where supported. Temperature, wear and SMART need administrator rights on most systems."; } finally { IsBusy = false; } });
            CrashCommand = new AsyncCommand(async () => { IsBusy = true; try { var d = await ToolsService.CrashesAsync(Days <= 7 ? 90 : Days * 3); Crashes.Clear(); foreach (var x in d) Crashes.Add(x); int bs = d.Count(x => x.Kind.StartsWith("BSOD")); CrashSummary = d.Count == 0 ? "No crashes found. Great!" : $"{bs} blue screen(s), {d.Count(x => x.Kind.StartsWith("Unexpected"))} unexpected shutdown(s), {d.Count(x => x.Kind == "Application crash")} app crash(es)."; } finally { IsBusy = false; } });
            EventCommand = new AsyncCommand(async () => { IsBusy = true; try { var d = await ToolsService.EventsAsync(LogName, IncErrors, IncWarnings, Days, 400); Events.Clear(); foreach (var x in d) Events.Add(x); EventSummary = d.Count == 0 ? "No matching events." : "Most frequent sources:\n" + ToolsService.AnalyzeSummary(d); } catch (Exception ex) { EventSummary = ex.Message; } finally { IsBusy = false; } });
            BatteryCommand = new AsyncCommand(async () => { var b = await ToolsService.BatteryAsync(); if (b == null) { BatteryText = "No battery detected (desktop PC) or Windows does not expose it."; BatteryHealth = 0; return; } BatteryHealth = b.HealthPct; BatteryText = $"Charge {b.Charge}%  ({b.Status})\n" + (b.HealthPct > 0 ? $"Health {b.HealthPct:0}%  -  full-charge capacity {b.FullMWh:N0} mWh vs design {b.DesignMWh:N0} mWh\n" : "Capacity data not provided by this battery/driver.\n") + (b.Cycles > 0 ? $"Charge cycles: {b.Cycles}\n" : "") + (b.HealthPct > 0 ? (b.HealthPct < 60 ? "Battery is worn - consider replacement." : b.HealthPct < 80 ? "Normal wear." : "Battery is in good condition.") : ""); });
            AppsCommand = new AsyncCommand(async () => { IsBusy = true; try { _allA = await ToolsService.AppsAsync(); FilterApps(); } finally { IsBusy = false; } });
            UninstallCommand = new AsyncCommand(async o => { if (o is AppRow a) { if (!Dialogs.Confirm("Uninstall " + a.Name + "?", "The program's own uninstaller will open. Follow its prompts.", a.Uninstall, "Uninstall")) return; Status = await ToolsService.UninstallAsync(a); _allA = await ToolsService.AppsAsync(); FilterApps(); } });
            RepairCommand = new AsyncCommand(RepairAsync); CancelCommand = new RelayCommand(() => _cts?.Cancel());
            RestoreListCommand = new AsyncCommand(async () => { IsBusy = true; try { var l = await RestoreService.ListAsync(); Restore.Clear(); foreach (var x in l) Restore.Add(x); Status = l.Count == 0 ? "No restore points found (System Protection may be off, or admin rights are needed to list them)." : l.Count + " restore point(s)."; } finally { IsBusy = false; } });
            RestoreCreateCommand = new AsyncCommand(async () => { if (!Dialogs.RequireAdmin("Creating a restore point")) return; IsBusy = true; try { var (ok, m) = await RestoreService.CreateAsync(RestoreDesc); Status = (ok ? "✔ " : "✖ ") + m; if (ok) { var l = await RestoreService.ListAsync(); Restore.Clear(); foreach (var x in l) Restore.Add(x); } } finally { IsBusy = false; } });
            RestoreOpenCommand = new RelayCommand(o => { if (o as string == "settings") RestoreService.OpenProtectionSettings(); else RestoreService.OpenRestoreUi(); });
            InventoryCommand = new AsyncCommand(async () => { IsBusy = true; try { var l = await SystemService.InventoryAsync(); Inventory.Clear(); foreach (var x in l) Inventory.Add(x); Status = l.Count + " items."; } finally { IsBusy = false; } });
            ExportCommand = new RelayCommand(() => { var d = new SaveFileDialog { Filter = "Text file|*.txt", FileName = "PC-inventory-" + DateTime.Now.ToString("yyyyMMdd") + ".txt" }; if (d.ShowDialog() == true) { File.WriteAllLines(d.FileName, Inventory.GroupBy(i => i.Group).SelectMany(g => new[] { "", "== " + g.Key + " ==" }.Concat(g.Select(i => i.Name + ": " + i.Value)))); Status = "Saved " + d.FileName; } });
            NavCommand = new RelayCommand(o => Nav.GoTo(o as string)); FlushCommand = new AsyncCommand(async () => { Status = await NetworkService.FlushDnsAsync(); Append(Status); });
        }
        public override async void OnShown() { _pt.Start(); try { await LoadProcs(); } catch { } }
        public override void OnHidden() { _pt.Stop(); }
        async Task LoadProcs() { _allP = await Task.Run(ProcessService.Snapshot); string f = ProcFilter ?? ""; var l = _allP.Where(p => f == "" || p.Name.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0).OrderByDescending(p => p.CpuPct * 5 + p.MemMB / 50).Take(150).ToList(); Procs.Clear(); foreach (var p in l) Procs.Add(p); Status = _allP.Count + " processes running."; }
        void FilterApps() { Apps.Clear(); foreach (var a in _allA.Where(a => string.IsNullOrWhiteSpace(AppFilter) || a.Name.IndexOf(AppFilter, StringComparison.OrdinalIgnoreCase) >= 0 || (a.Publisher ?? "").IndexOf(AppFilter, StringComparison.OrdinalIgnoreCase) >= 0)) Apps.Add(a); }
        void Append(string l) { lock (_sb) { _sb.AppendLine(l); if (_sb.Length > 60000) _sb.Remove(0, 20000); RepairLog = _sb.ToString(); } }
        async Task RepairAsync(object o)
        {
            string which = (string)o; if (which == "memdiag") { if (Dialogs.Confirm("Windows Memory Diagnostic", "Windows will offer to restart and test RAM.", null, "Open")) Process.Start(new ProcessStartInfo(Cmd.Sys("MdSched.exe")) { UseShellExecute = true }); return; }
            if (!Dialogs.RequireAdmin("This repair tool")) return;
            string[] args; string exe; Encoding enc = null;
            switch (which) { case "sfc": exe = Cmd.Sys("sfc.exe"); args = new[] { "/scannow" }; enc = Encoding.Unicode; break; case "dismcheck": exe = Cmd.Sys("dism.exe"); args = new[] { "/Online", "/Cleanup-Image", "/CheckHealth" }; break; case "dismscan": exe = Cmd.Sys("dism.exe"); args = new[] { "/Online", "/Cleanup-Image", "/ScanHealth" }; break; case "dismrestore": exe = Cmd.Sys("dism.exe"); args = new[] { "/Online", "/Cleanup-Image", "/RestoreHealth" }; break; case "analyze": exe = Cmd.Sys("dism.exe"); args = new[] { "/Online", "/Cleanup-Image", "/AnalyzeComponentStore" }; break; default: exe = Cmd.Sys("chkdsk.exe"); args = new[] { Path.GetPathRoot(Environment.SystemDirectory).TrimEnd('\\') }; break; }
            if ((which == "sfc" || which == "dismrestore") && !Dialogs.Confirm("Run " + Path.GetFileName(exe) + " " + string.Join(" ", args) + "?", "This repairs Windows system files using Microsoft's own tool. It can take 10-30 minutes. Creating a restore point first is recommended (Drivers & Updates > Restore point).", null, "Run")) return;
            _cts = new CancellationTokenSource(); IsBusy = true; Append("--- " + Path.GetFileName(exe) + " " + string.Join(" ", args) + "  (" + DateTime.Now.ToString("HH:mm:ss") + ") ---");
            try { int code = await Cmd.RunAsync(exe, args, l => { if (!l.Contains("%") || l.Length < 4) Append(l); else Status = l.Trim(); }, _cts.Token, enc); Append("--- finished, exit code " + code + (code == 0 ? " (success)" : " (see messages above)") + " ---"); Db.AddHistory("Repair", Path.GetFileName(exe) + " " + string.Join(" ", args) + " -> exit " + code); } finally { IsBusy = false; }
        }
    }

    public class MaintenanceViewModel : PageViewModel
    {
        public AppSettings Cfg => AppSettings.I; public IList<string> Freqs { get; } = new[] { "Daily", "Weekly" };
        public ObservableCollection<HistoryRow> History { get; } = new ObservableCollection<HistoryRow>(); public ObservableCollection<ChangeRow> Changes { get; } = new ObservableCollection<ChangeRow>();
        string _log = ""; public string RunLog { get => _log; set => Set(ref _log, value); }
        public ICommand ApplyCommand { get; } public ICommand RunNowCommand { get; } public ICommand UndoCommand { get; } public ICommand RefreshCommand { get; }
        public MaintenanceViewModel()
        {
            Title = "Maintenance"; Subtitle = "Scheduled scans & cleanup, alerts, history and undo";
            ApplyCommand = new AsyncCommand(async () => { var (ok, m) = await MaintenanceService.ApplyScheduleAsync(); Status = (ok ? "✔ " : "✖ ") + m; });
            RunNowCommand = new AsyncCommand(async () => { if (!Dialogs.Confirm("Run maintenance now?", "Runs the enabled tasks (Defender definitions + quick scan, junk cleanup of temp/cache files). Personal files are never touched.", null, "Run now")) return; IsBusy = true; try { var prog = new Progress<string>(m => Status = m); RunLog = await MaintenanceService.RunOnceAsync(prog); Status = "Maintenance finished."; } finally { IsBusy = false; Load(); } });
            UndoCommand = new AsyncCommand(async o => { if (o is ChangeRow c) { if (!Dialogs.Confirm("Undo this change?", $"{c.Name}: {c.NewValue} -> {c.OldValue ?? "(not set)"}", null, "Undo")) return; var (ok, m) = await ChangeService.UndoAsync(c); Status = (ok ? "✔ " : "✖ ") + m; Load(); } });
            RefreshCommand = new RelayCommand(Load);
        }
        void Load() { History.Clear(); foreach (var h in Db.History(150)) History.Add(h); Changes.Clear(); foreach (var c in Db.Changes(100)) Changes.Add(c); }
        public override void OnShown() { Load(); }
    }

    public class AccentPreset { public string Name { get; set; } public string Hex { get; set; } public Brush Brush => new SolidColorBrush(ThemeManager.Parse(Hex, Colors.DeepSkyBlue)); }
    public class SettingsViewModel : PageViewModel
    {
        public AppSettings Cfg => AppSettings.I; public IList<string> Themes { get; } = new[] { "Dark", "Light" }; public IList<string> Profiles { get; } = new[] { "Balanced", "Gaming", "Power saver" }; public IList<int> Intervals { get; } = new[] { 500, 1000, 2000, 5000 };
        public IList<AccentPreset> Accents { get; } = new[] { new AccentPreset { Name = "Cyan", Hex = "#00C8FF" }, new AccentPreset { Name = "Violet", Hex = "#8B5CF6" }, new AccentPreset { Name = "Green", Hex = "#22C55E" }, new AccentPreset { Name = "Orange", Hex = "#FB923C" }, new AccentPreset { Name = "Pink", Hex = "#F472B6" }, new AccentPreset { Name = "Red", Hex = "#EF4444" }, new AccentPreset { Name = "Gold", Hex = "#FACC15" } };
        public string Theme { get => Cfg.Theme; set { Cfg.Theme = value; ThemeManager.Apply(Cfg.Theme, Cfg.AccentHex); Raise(); } }
        string _hex = AppSettings.I.AccentHex; public string AccentHex { get => _hex; set { if (Set(ref _hex, value) && value.StartsWith("#") && (value.Length == 7 || value.Length == 9)) { Cfg.AccentHex = value; ThemeManager.Apply(Cfg.Theme, value); } } }
        public string Profile { get => Cfg.PerformanceProfile; set { if (value == Cfg.PerformanceProfile) return; Cfg.PerformanceProfile = value; Raise(); ApplyProfile(value); } }
        public string Version => "NEXUS PC 1.0.0"; public string DataFolder => Db.Dir; string _lic = ""; public string Licenses { get => _lic; set => Set(ref _lic, value); }
        public ICommand AccentCommand { get; } public ICommand OpenCommand { get; } public ICommand ResetCommand { get; }
        public SettingsViewModel()
        {
            Title = "Settings"; Subtitle = "Personalisation, behaviour and licences";
            AccentCommand = new RelayCommand(o => { if (o is AccentPreset a) AccentHex = a.Hex; });
            OpenCommand = new RelayCommand(o => { try { Process.Start(new ProcessStartInfo(o as string) { UseShellExecute = true }); } catch { } });
            ResetCommand = new RelayCommand(() => { if (Dialogs.Confirm("Reset appearance?", "Theme and accent colour return to defaults.", null, "Reset")) { Theme = "Dark"; AccentHex = "#00C8FF"; Raise(nameof(AccentHex)); } });
            try { string p = Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.md"); Licenses = File.Exists(p) ? File.ReadAllText(p) : "THIRD-PARTY-NOTICES.md not found next to the application."; } catch { }
        }
        async void ApplyProfile(string p)
        {
            string guid = p == "Gaming" ? "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c" : p == "Power saver" ? "a1841308-3541-4fab-bc81-f71556f20b4a" : "381b4222-f694-41f0-9685-ff5bb260df2e";
            if (!Dialogs.Confirm("Apply performance profile '" + p + "'?", "Switches the Windows power plan (" + (p == "Gaming" ? "High performance" : p) + "). This is reversible from Maintenance > Change history. Unsupported plans (some laptops) will be reported as failed.", null, "Apply")) return;
            var (ok, m) = await ChangeService.SetPowerPlanAsync(guid, "Performance profile: " + p); Status = (ok ? "✔ " : "✖ ") + m;
        }
    }
}
