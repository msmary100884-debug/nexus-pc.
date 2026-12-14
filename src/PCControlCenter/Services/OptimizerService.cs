using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PCControlCenter.Core;
using PCControlCenter.Data;

namespace PCControlCenter.Services
{
    public class Finding : ObservableObject
    {
        public string Title { get; set; } public string Value { get; set; } public string Group { get; set; } public string Category { get; set; } public string Severity { get; set; } = "Info"; public string Explanation { get; set; }
        public string ActionText { get; set; } public string ConfirmText { get; set; } public bool Safe { get; set; } public bool NeedsAdmin { get; set; }
        public Func<Task<(bool ok, string msg)>> Apply { get; set; }
        string _res; public string Result { get => _res; set { Set(ref _res, value); Raise(nameof(CanApply)); } }
        bool _ok; public bool Succeeded { get => _ok; set { Set(ref _ok, value); Raise(nameof(CanApply)); } }
        public bool CanApply => Apply != null && !Succeeded;
        public System.Windows.Input.ICommand Command { get; set; }
    }

    public static class OptimizerService
    {
        const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e", HighPerf = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", PowerSaver = "a1841308-3541-4fab-bc81-f71556f20b4a";

        /// <summary>Scans real system state. Every finding is based on a measurement/read from this PC.</summary>
        public static async Task<List<Finding>> ScanAsync(IProgress<string> prog)
        {
            var f = new List<Finding>();
            prog?.Report("Measuring running processes...");
            var s1 = await Task.Run(ProcessService.Snapshot); await Task.Delay(2500); var s2 = await Task.Run(ProcessService.Snapshot);
            foreach (var p in s2.Where(p => !p.Protected && (p.CpuPct > 15 || p.MemMB > 1500)).OrderByDescending(p => p.CpuPct + p.MemMB / 100).Take(4))
            {
                var pid = p.Pid; var name = p.Name;
                f.Add(new Finding { Category = "Resource-heavy app", Title = $"{p.Name} is using {p.CpuPct:0}% CPU and {p.MemMB:N0} MB RAM", Severity = p.CpuPct > 40 || p.MemMB > 3000 ? "Warning" : "Info",
                    Explanation = "This application is consuming a large share of resources right now. If you are not using it, closing it frees CPU/RAM. Unsaved work in it may be lost, so it is never closed automatically.",
                    ActionText = "Close app", ConfirmText = "Close " + p.Name + "? Unsaved work in that app may be lost.", Apply = async () => await ProcessService.EndAsync(pid, false) });
            }
            prog?.Report("Checking startup programs...");
            var st = await StartupService.ListAsync(); var enabled = st.Where(e => e.Enabled).ToList();
            var heavy = enabled.Count(e => e.Impact == "High" || e.Impact == "Medium");
            if (enabled.Count > 12 || heavy > 3) f.Add(new Finding { Category = "Startup", Title = $"{enabled.Count} programs start with Windows ({heavy} using noticeable resources)", Severity = "Warning", Explanation = "Many startup programs slow down boot and use RAM all day. Review them and disable what you do not need (nothing is deleted; you can re-enable any item).", ActionText = "Open Startup Manager", Apply = () => { Nav.GoTo("startup"); return Task.FromResult((true, "Opened Startup Manager.")); } });
            foreach (var e in enabled.Where(e => e.Flag.StartsWith("Launcher")).Take(5))
            {
                var entry = e; f.Add(new Finding { Category = "Startup", Title = "Launcher starts automatically: " + e.Name, Severity = "Info", Explanation = "Game launchers and updaters rarely need to run from the moment you sign in. Disabling auto-start does not uninstall the program; you can still open it manually.", ActionText = "Disable at startup", ConfirmText = "Disable '" + e.Name + "' from starting with Windows?", NeedsAdmin = e.MachineWide, Apply = () => Task.FromResult(StartupService.SetEnabled(entry, false)) });
            }
            prog?.Report("Checking disk space...");
            foreach (var d in await SystemService.DrivesAsync())
            {
                double pct = d.freeGb / d.totalGb * 100;
                if (pct < 15) f.Add(new Finding { Category = "Disk space", Title = $"Drive {d.drive} has only {d.freeGb:0.#} GB free ({pct:0}%)", Severity = pct < 7 ? "Critical" : "Warning", Explanation = "Windows needs free space for updates, the page file and temp files. Low space slows the PC down. Clean junk files or move large files.", ActionText = "Open PC Cleaner", Apply = () => { Nav.GoTo("cleaner"); return Task.FromResult((true, "Opened PC Cleaner.")); } });
            }
            prog?.Report("Measuring junk files...");
            long junk = 0; foreach (var c in CleanerService.Categories().Where(c => c.Id == "usertemp" || c.Id == "wincache" || c.Id == "browser")) { await CleanerService.ScanAsync(c, default); junk += c.Bytes; }
            if (junk > 500L * 1024 * 1024) f.Add(new Finding { Category = "Junk files", Title = $"{Fmt.Bytes(junk)} of temporary and cache files can be removed", Severity = "Info", Explanation = "Temporary files, Windows caches and browser caches are safe to remove and are rebuilt when needed. Personal files are never included.", ActionText = "Open PC Cleaner", Apply = () => { Nav.GoTo("cleaner"); return Task.FromResult((true, "Opened PC Cleaner.")); } });
            var (tot, avail, load) = Native.Memory();
            if (load > 85) f.Add(new Finding { Category = "Memory", Title = $"RAM usage is {load}% ({Fmt.Bytes(avail)} free)", Severity = load > 92 ? "Critical" : "Warning", Explanation = "When RAM is nearly full Windows swaps to disk and everything slows down. Close heavy apps (see the Memory page) or add RAM. This app does not use fake 'RAM cleaners'.", ActionText = "Open Memory", Apply = () => { Nav.GoTo("memory"); return Task.FromResult((true, "Opened Memory.")); } });
            if (SystemService.Uptime.TotalDays > 14) f.Add(new Finding { Category = "System", Title = $"PC has not been restarted for {SystemService.Uptime.TotalDays:0} days", Severity = "Info", Explanation = "Restarting clears memory leaks and finishes pending updates. Windows 'Fast startup' means shutting down is not the same as restarting." });

            prog?.Report("Checking Windows settings...");
            var (_, scheme, _) = await PS.RunAsync("powercfg /getactivescheme");
            if (scheme.Contains(PowerSaver, StringComparison.OrdinalIgnoreCase)) f.Add(new Finding { Category = "Power plan", Title = "Power plan is 'Power saver'", Severity = "Warning", Safe = true, Explanation = "Power saver limits CPU speed to save energy. On a desktop or when plugged in, Balanced gives noticeably better performance. This change is reversible from Change History.", ActionText = "Switch to Balanced", ConfirmText = "Switch the active power plan to Balanced?", Apply = async () => await ChangeService.SetPowerPlanAsync(Balanced, "Power plan: Power saver -> Balanced") });
            var gm = ChangeService.ReadReg("HKCU", @"Software\Microsoft\GameBar", "AutoGameModeEnabled");
            if (gm != null && Convert.ToInt32(gm) == 0) f.Add(new Finding { Category = "Gaming", Title = "Windows Game Mode is turned off", Severity = "Info", Safe = true, Explanation = "Game Mode asks Windows to prioritise a running game and hold back background tasks such as driver/update installs. Gains are modest and vary by game.", ActionText = "Turn Game Mode on", ConfirmText = "Enable Windows Game Mode?", Apply = () => Task.FromResult(ChangeService.SetDword("HKCU", @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, "Enable Game Mode")) });
            var cap = ChangeService.ReadReg("HKCU", @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled");
            if (cap != null && Convert.ToInt32(cap) == 1) f.Add(new Finding { Category = "Gaming", Title = "Xbox Game Bar background capture is enabled", Severity = "Info", Safe = true, Explanation = "Background recording of gameplay can cost a little performance. If you do not use Game Bar captures, turning it off removes that overhead. Benefit is small.", ActionText = "Turn capture off", ConfirmText = "Disable Game Bar background capture for your account?", Apply = () => Task.FromResult(ChangeService.SetDword("HKCU", @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, "Disable Game Bar capture")) });
            var hw = ChangeService.ReadReg("HKLM", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode");
            if (hw != null && Convert.ToInt32(hw) == 1) f.Add(new Finding { Category = "Gaming", Title = "Hardware-accelerated GPU scheduling is off", Severity = "Info", NeedsAdmin = true, Explanation = "On modern GPUs and drivers this can slightly reduce latency, but results vary and some systems see no change or minor issues. Needs a restart. Reversible from Change History.", ActionText = "Turn on", ConfirmText = "Enable hardware-accelerated GPU scheduling (HKLM\\...\\GraphicsDrivers\\HwSchMode = 2)? A restart is required.", Apply = () => Task.FromResult(ChangeService.SetDword("HKLM", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2, "Enable HW GPU scheduling")) });

            var snap = MonitorService.I.Latest;
            if (Snapshot.Has(snap.CpuTemp) && snap.CpuTemp > AppSettings.I.TempWarnC) f.Add(new Finding { Category = "Temperature", Title = $"CPU temperature is {snap.CpuTemp:0}°C", Severity = "Warning", Explanation = "Sustained high temperature causes throttling. Check dust, fan curves and case airflow; consider re-pasting the CPU cooler." });
            var def = await SecurityService.StatusAsync();
            if (def.Available && !def.RealTime) f.Add(new Finding { Category = "Security", Title = "Microsoft Defender real-time protection is off", Severity = "Critical", Explanation = "Your PC is not being protected in real time. This app will never disable Defender and cannot silently enable it; open Windows Security to turn it on.", ActionText = "Open Windows Security", Apply = () => { SecurityService.OpenWindowsSecurity(); return Task.FromResult((true, "Opened Windows Security.")); } });
            return f.OrderByDescending(x => x.Severity == "Critical" ? 3 : x.Severity == "Warning" ? 2 : 1).ToList();
        }
    }
}
