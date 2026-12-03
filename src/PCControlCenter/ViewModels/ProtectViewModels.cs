using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using PCControlCenter.Core;
using PCControlCenter.Data;
using PCControlCenter.Services;

namespace PCControlCenter.ViewModels
{
    public class SecurityViewModel : PageViewModel
    {
        public ObservableCollection<SecurityCheck> Checks { get; } = new ObservableCollection<SecurityCheck>();
        public ObservableCollection<ThreatRow> Threats { get; } = new ObservableCollection<ThreatRow>();
        public ObservableCollection<Suspicion> Suspicious { get; } = new ObservableCollection<Suspicion>();
        public ObservableCollection<StartupEntry> SuspiciousStartup { get; } = new ObservableCollection<StartupEntry>();
        public ObservableCollection<string> DownloadLog { get; } = new ObservableCollection<string>();
        DefenderStatus _st; public DefenderStatus St { get => _st; private set { Set(ref _st, value); Raise(nameof(RtText)); Raise(nameof(RtSeverity)); Raise(nameof(SigText)); Raise(nameof(LastScanText)); } }
        public string RtText => _st == null ? "Checking..." : !_st.Available ? "Unavailable" : _st.RealTime ? "Protected" : "NOT PROTECTED";
        public string RtSeverity => _st == null ? "Info" : !_st.Available ? "Warning" : _st.RealTime ? "Good" : "Critical";
        public string SigText => _st == null || !_st.Available ? "" : $"Definitions {_st.SigVersion} - updated {_st.SigUpdated}";
        public string LastScanText => _st == null || !_st.Available ? "" : $"Last quick scan: {_st.LastQuick}   |   Last full scan: {_st.LastFull}";
        string _scanMsg = ""; public string ScanMessage { get => _scanMsg; set => Set(ref _scanMsg, value); }
        string _scanSev = "Info"; public string ScanSeverity { get => _scanSev; set => Set(ref _scanSev, value); }
        string _elapsed = ""; public string Elapsed { get => _elapsed; set => Set(ref _elapsed, value); }
        public bool ScanDownloads { get => AppSettings.I.ScanDownloads; set { AppSettings.I.ScanDownloads = value; SecurityService.SetDownloadWatcher(value); Raise(); } }
        CancellationTokenSource _cts;
        public ICommand RefreshCommand { get; } public ICommand QuickCommand { get; } public ICommand FullCommand { get; } public ICommand CustomCommand { get; } public ICommand FileScanCommand { get; } public ICommand CancelCommand { get; }
        public ICommand UpdateCommand { get; } public ICommand OpenSecurityCommand { get; } public ICommand RemoveThreatsCommand { get; } public ICommand HeuristicsCommand { get; } public ICommand FixCommand { get; } public ICommand HistoryCommand { get; }

        public SecurityViewModel()
        {
            Title = "Security Center"; Subtitle = "Powered by Microsoft Defender - no proprietary engine";
            RefreshCommand = new AsyncCommand(RefreshAsync); QuickCommand = new AsyncCommand(() => ScanAsync("Quick", null)); FullCommand = new AsyncCommand(() => { if (!Dialogs.Confirm("Full scan", "A full scan can take an hour or more. Windows Defender does the work; you can keep using the PC.", null, "Start full scan")) return Task.CompletedTask; return ScanAsync("Full", null); });
            CustomCommand = new AsyncCommand(async () => { var d = new OpenFolderDialog { Title = "Choose a folder for Microsoft Defender to scan" }; if (d.ShowDialog() == true) await ScanAsync("Custom", d.FolderName); });
            FileScanCommand = new AsyncCommand(async () => { var d = new OpenFileDialog { Title = "Choose a file to scan with Microsoft Defender" }; if (d.ShowDialog() == true) { IsBusy = true; Status = "Scanning file..."; var r = await SecurityService.ScanFileAsync(d.FileName); ScanMessage = Path.GetFileName(r.File) + ": " + r.Message; ScanSeverity = r.Clean ? "Good" : "Critical"; IsBusy = false; } });
            CancelCommand = new RelayCommand(() => _cts?.Cancel());
            UpdateCommand = new AsyncCommand(async () => { IsBusy = true; Status = "Updating definitions..."; var (ok, m) = await SecurityService.UpdateSignaturesAsync(); ScanMessage = m; ScanSeverity = ok ? "Good" : "Warning"; IsBusy = false; await RefreshAsync(); });
            OpenSecurityCommand = new RelayCommand(() => SecurityService.OpenWindowsSecurity());
            HistoryCommand = new RelayCommand(() => SecurityService.OpenWindowsSecurity("threat"));
            RemoveThreatsCommand = new AsyncCommand(async () => { if (!Dialogs.Confirm("Remove active threats", "Microsoft Defender will apply its recommended remediation (quarantine/remove) to currently active threats.", null, "Remove")) return; var (ok, m) = await SecurityService.RemoveActiveThreatsAsync(); ScanMessage = m; ScanSeverity = ok ? "Good" : "Warning"; await RefreshAsync(); });
            HeuristicsCommand = new AsyncCommand(HeuristicsAsync);
            FixCommand = new AsyncCommand(async o => { if (o is SecurityCheck c && c.Fix != null) { var (ok, m) = await c.Fix(); c.Result = (ok ? "✔ " : "✖ ") + m; if (ok) await RefreshAsync(); } });
            SecurityService.DownloadScanned += r => Application.Current.Dispatcher.BeginInvoke(new Action(() => { DownloadLog.Insert(0, $"{r.Time:HH:mm}  {Path.GetFileName(r.File)} - {r.Message}"); if (!r.Clean) MaintenanceService.Alert("Defender flagged a download", Path.GetFileName(r.File) + ": " + r.Message); }));
            if (AppSettings.I.ScanDownloads) SecurityService.SetDownloadWatcher(true);
        }
        public override async void OnShown() { if (Checks.Count == 0) { try { await RefreshAsync(); } catch (Exception ex) { Logger.Error("sec refresh", ex); } } }
        async Task RefreshAsync()
        {
            IsBusy = true; Status = "Reading Microsoft Defender status...";
            try { St = await SecurityService.StatusAsync(); var checks = await SecurityService.ChecksAsync(St); Checks.Clear(); foreach (var c in checks) Checks.Add(c); var th = await SecurityService.ThreatsAsync(); Threats.Clear(); foreach (var t in th.Take(100)) Threats.Add(t); Status = "Updated " + DateTime.Now.ToString("HH:mm:ss"); }
            finally { IsBusy = false; }
        }
        async Task ScanAsync(string type, string path)
        {
            _cts = new CancellationTokenSource(); IsBusy = true; ScanSeverity = "Info"; ScanMessage = type + " scan running in Microsoft Defender..."; var sw = Stopwatch.StartNew();
            var tick = Task.Run(async () => { while (!_cts.IsCancellationRequested && IsBusy) { Elapsed = "Elapsed " + sw.Elapsed.ToString(@"hh\:mm\:ss"); await Task.Delay(1000); } });
            try { var (ok, msg) = await SecurityService.ScanAsync(type, path, _cts.Token); ScanMessage = msg; ScanSeverity = !ok ? "Warning" : msg.Contains("No threats") ? "Good" : "Critical"; }
            finally { IsBusy = false; Elapsed = ""; await RefreshAsync(); }
        }
        async Task HeuristicsAsync()
        {
            IsBusy = true; Status = "Running heuristic checks (not an antivirus scan)...";
            try
            {
                var sp = await ProcessService.FindSuspiciousAsync(); Suspicious.Clear(); foreach (var s in sp) Suspicious.Add(s);
                var st = await StartupService.ListAsync(); SuspiciousStartup.Clear(); foreach (var e in st.Where(e => e.FlagSeverity == "High" || e.FlagSeverity == "Medium")) SuspiciousStartup.Add(e);
                Status = $"Heuristics: {sp.Count} process warning(s), {SuspiciousStartup.Count} startup warning(s). These are NOT confirmed malware - run a Defender scan to verify.";
            }
            finally { IsBusy = false; }
        }
    }

    public class CleanerViewModel : PageViewModel
    {
        public ObservableCollection<CleanCategory> Categories { get; } = new ObservableCollection<CleanCategory>();
        public ObservableCollection<FileEntry> LargeFiles { get; } = new ObservableCollection<FileEntry>();
        public ObservableCollection<FileEntry> Duplicates { get; } = new ObservableCollection<FileEntry>();
        public ObservableCollection<FolderSize> Storage { get; } = new ObservableCollection<FolderSize>();
        public ObservableCollection<string> DrivesList { get; } = new ObservableCollection<string>();
        string _total = "Press Scan to see how much space can be recovered."; public string TotalText { get => _total; set => Set(ref _total, value); }
        string _root = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); public string Root { get => _root; set => Set(ref _root, value); }
        string _min = "500"; public string MinMb { get => _min; set => Set(ref _min, value); }
        string _dupMin = "5"; public string DupMinMb { get => _dupMin; set => Set(ref _dupMin, value); }
        string _stPath = ""; public string StoragePath { get => _stPath; set => Set(ref _stPath, value); }
        string _lfStatus = ""; public string LargeStatus { get => _lfStatus; set => Set(ref _lfStatus, value); }
        string _dupStatus = ""; public string DupStatus { get => _dupStatus; set => Set(ref _dupStatus, value); }
        FolderSize _selFolder; public FolderSize SelectedFolder { get => _selFolder; set => Set(ref _selFolder, value); }
        CancellationTokenSource _cts;
        public ICommand ScanCommand { get; } public ICommand CleanCommand { get; } public ICommand CancelCommand { get; }
        public ICommand LargeScanCommand { get; } public ICommand LargeDeleteCommand { get; } public ICommand DupScanCommand { get; } public ICommand DupDeleteCommand { get; } public ICommand DupAutoSelectCommand { get; }
        public ICommand BrowseRootCommand { get; } public ICommand RevealCommand { get; }
        public ICommand StorageScanCommand { get; } public ICommand StorageUpCommand { get; } public ICommand StorageOpenCommand { get; } public ICommand StorageDriveCommand { get; }

        public CleanerViewModel()
        {
            Title = "PC Cleaner"; Subtitle = "See what can be recovered before anything is deleted";
            foreach (var c in CleanerService.Categories()) Categories.Add(c);
            ScanCommand = new AsyncCommand(ScanAsync); CancelCommand = new RelayCommand(() => _cts?.Cancel()); CleanCommand = new AsyncCommand(CleanAsync);
            BrowseRootCommand = new RelayCommand(() => { var d = new OpenFolderDialog(); if (d.ShowDialog() == true) Root = d.FolderName; });
            LargeScanCommand = new AsyncCommand(async () =>
            {
                _cts = new CancellationTokenSource(); IsBusy = true; LargeFiles.Clear(); long min = (long)(ParseD(MinMb, 500) * 1048576);
                try { var prog = new Progress<string>(m => LargeStatus = m); var r = await CleanerService.LargeFilesAsync(Root, min, 200, prog, _cts.Token); foreach (var f in r) LargeFiles.Add(f); LargeStatus = $"{r.Count} file(s) over {Fmt.Bytes(min)} found in {Root}. Total {Fmt.Bytes(r.Sum(x => x.Size))}."; }
                catch (OperationCanceledException) { LargeStatus = "Cancelled."; } finally { IsBusy = false; }
            });
            LargeDeleteCommand = new AsyncCommand(() => { DeleteSelected(LargeFiles, false); return Task.CompletedTask; });
            DupScanCommand = new AsyncCommand(async () =>
            {
                _cts = new CancellationTokenSource(); IsBusy = true; Duplicates.Clear(); long min = (long)(ParseD(DupMinMb, 5) * 1048576);
                try { var prog = new Progress<string>(m => DupStatus = m); var r = await CleanerService.DuplicatesAsync(Root, min, prog, _cts.Token); foreach (var f in r) Duplicates.Add(f); int groups = r.Select(x => x.Group).Distinct().Count(); DupStatus = $"{groups} duplicate group(s). Wasted space: {Fmt.Bytes(r.Where(x => x.Selected).Sum(x => x.Size))}. The oldest copy in each group is kept by default."; }
                catch (OperationCanceledException) { DupStatus = "Cancelled."; } finally { IsBusy = false; }
            });
            DupAutoSelectCommand = new RelayCommand(() => { foreach (var g in Duplicates.GroupBy(d => d.Group)) { var ordered = g.OrderBy(x => x.Modified).ToList(); for (int i = 0; i < ordered.Count; i++) ordered[i].Selected = i > 0; } });
            DupDeleteCommand = new AsyncCommand(() => { DeleteSelected(Duplicates, true); return Task.CompletedTask; });
            RevealCommand = new RelayCommand(o => { if (o is FileEntry f) try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "/select,\"" + f.Path + "\"") { UseShellExecute = false }); } catch { } });
            StorageScanCommand = new AsyncCommand(() => LoadStorage(string.IsNullOrEmpty(StoragePath) ? "C:\\" : StoragePath));
            StorageUpCommand = new AsyncCommand(async () => { var p = Directory.GetParent(StoragePath.TrimEnd('\\')); if (p != null) await LoadStorage(p.FullName); });
            StorageOpenCommand = new AsyncCommand(async () => { if (SelectedFolder != null && SelectedFolder.IsDir) await LoadStorage(SelectedFolder.Path); });
            StorageDriveCommand = new AsyncCommand(async o => { if (o is string d) await LoadStorage(d); });
            foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed)) DrivesList.Add(d.Name);
        }
        static double ParseD(string s, double def) => double.TryParse(s, out var d) && d > 0 ? d : def;
        async Task LoadStorage(string path)
        {
            _cts = new CancellationTokenSource(); IsBusy = true; Status = "Measuring " + path + " ...";
            try { var r = await CleanerService.FolderSizesAsync(path, _cts.Token); Storage.Clear(); foreach (var f in r) Storage.Add(f); StoragePath = path; Status = $"{path} - {Fmt.Bytes(r.Sum(x => x.Bytes))} in {r.Count} items. Double-click a folder to drill in."; }
            catch (OperationCanceledException) { Status = "Cancelled."; } finally { IsBusy = false; }
        }
        async Task ScanAsync()
        {
            _cts = new CancellationTokenSource(); IsBusy = true; Progress = 0; int i = 0;
            try { foreach (var c in Categories) { Status = "Scanning " + c.Name + "..."; c.Result = null; await CleanerService.ScanAsync(c, _cts.Token); Progress = ++i * 100.0 / Categories.Count; } UpdateTotal(); Status = "Scan complete. Nothing was deleted."; }
            catch (OperationCanceledException) { Status = "Cancelled."; } finally { IsBusy = false; }
        }
        void UpdateTotal() { long b = Categories.Where(c => c.Selected).Sum(c => c.Bytes); TotalText = "Recoverable now: " + Fmt.Bytes(b) + " in selected categories"; }
        async Task CleanAsync()
        {
            var sel = Categories.Where(c => c.Selected).ToList(); if (sel.Count == 0) return;
            if (sel.Any(c => c.NeedsAdmin) && !Admin.IsAdmin) { if (!Dialogs.Confirm("Some categories need administrator rights", "Windows Temp and Windows Update cleanup need admin rights. Continue with only the others (skipping those)?", null, "Continue without them")) return; sel = sel.Where(c => !c.NeedsAdmin).ToList(); }
            long est = sel.Sum(c => c.Bytes);
            if (!Dialogs.Confirm("Clean selected categories?", $"About {Fmt.Bytes(est)} will be permanently deleted from temporary and cache locations. Personal documents, photos and downloads are never touched. Browser passwords/history are kept.", string.Join("\n", sel.Select(c => "• " + c.Name + "  (" + c.SizeText + ")")), "Clean now")) return;
            _cts = new CancellationTokenSource(); IsBusy = true; Progress = 0; long freed = 0; int done = 0; int skipped = 0;
            try
            {
                foreach (var c in sel)
                {
                    Status = "Cleaning " + c.Name + "..."; var (f, d, sk) = await CleanerService.CleanAsync(c, _cts.Token); freed += f; skipped += sk; c.Result = $"freed {Fmt.Bytes(f)}" + (sk > 0 ? $", {sk} item(s) in use were skipped" : ""); Progress = ++done * 100.0 / sel.Count;
                }
                Db.AddHistory("Cleaner", "Freed " + Fmt.Bytes(freed), string.Join("; ", sel.Select(c => c.Name + ": " + c.Result)));
                Status = "Done. Actually freed " + Fmt.Bytes(freed) + " (measured from files really deleted)."; TotalText = Status; await ScanAsync();
            }
            catch (OperationCanceledException) { Status = "Cancelled after freeing " + Fmt.Bytes(freed); } finally { IsBusy = false; }
        }
        void DeleteSelected(ObservableCollection<FileEntry> list, bool dups)
        {
            var sel = list.Where(f => f.Selected).ToList(); if (sel.Count == 0) { Dialogs.Info("Nothing selected", "Tick the files you want to move to the Recycle Bin."); return; }
            if (dups) { foreach (var g in list.GroupBy(x => x.Group)) if (g.All(x => x.Selected)) { Dialogs.Error("Safety check", "Every copy in duplicate group " + g.Key + " is selected. At least one copy must be kept."); return; } }
            if (!Dialogs.Confirm("Move to Recycle Bin?", $"{sel.Count} file(s), {Fmt.Bytes(sel.Sum(x => x.Size))}. They go to the Recycle Bin so you can restore them.", string.Join("\n", sel.Take(12).Select(x => x.Path)) + (sel.Count > 12 ? "\n..." : ""), "Move to Recycle Bin")) return;
            var (ok, bad) = CleanerService.Recycle(sel.Select(x => x.Path)); foreach (var f in sel.Where(x => !File.Exists(x.Path)).ToList()) list.Remove(f);
            Status = $"{ok} moved to Recycle Bin" + (bad > 0 ? $", {bad} could not be moved (in use / no permission)." : ".");
        }
    }
}
