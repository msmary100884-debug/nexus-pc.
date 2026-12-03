using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PCControlCenter.Core;
using PCControlCenter.Data;

namespace PCControlCenter.Services
{
    /// <summary>Background alerts (temperature, RAM, disk) + scheduled maintenance through Windows Task Scheduler.</summary>
    public static class MaintenanceService
    {
        const string TaskName = "PCControlCenter Maintenance";
        static DateTime _tempSince, _ramSince, _lastTempAlert = DateTime.MinValue, _lastRamAlert = DateTime.MinValue, _lastDiskCheck = DateTime.MinValue;
        static bool _hooked;

        public static void StartAlerts()
        {
            if (_hooked) return; _hooked = true;
            MonitorService.I.Updated += s =>
            {
                var cfg = AppSettings.I; if (!cfg.BackgroundMonitoring) return; var now = DateTime.Now;
                double t = Math.Max(Snapshot.Has(s.CpuTemp) ? s.CpuTemp : 0, Snapshot.Has(s.GpuTemp) ? s.GpuTemp : 0);
                if (t >= cfg.TempWarnC) { if (_tempSince == default) _tempSince = now; if ((now - _tempSince).TotalSeconds >= 20 && (now - _lastTempAlert).TotalMinutes >= 10) { _lastTempAlert = now; Alert("High temperature", $"CPU/GPU has been at {t:0}°C for over 20 seconds. Check cooling and airflow."); } } else _tempSince = default;
                if (s.RamPct >= cfg.RamWarnPct) { if (_ramSince == default) _ramSince = now; if ((now - _ramSince).TotalSeconds >= 60 && (now - _lastRamAlert).TotalMinutes >= 15) { _lastRamAlert = now; Alert("Memory almost full", $"RAM usage has stayed at {s.RamPct:0}%. Close heavy apps (see Memory page)."); } } else _ramSince = default;
                if ((now - _lastDiskCheck).TotalMinutes >= 30) { _lastDiskCheck = now; foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed)) { double pct = d.AvailableFreeSpace * 100.0 / d.TotalSize; if (pct < cfg.DiskFreeWarnPct) Alert("Low disk space", $"Drive {d.Name} has only {Fmt.Bytes(d.AvailableFreeSpace)} free ({pct:0}%)."); } }
            };
        }
        public static void Alert(string title, string msg)
        {
            Db.AddHistory("Alert", title + ": " + msg); if (AppSettings.I.NotificationsEnabled) Nav.Notify(title, msg);
        }

        public static async Task<(bool ok, string msg)> ApplyScheduleAsync()
        {
            var c = AppSettings.I;
            if (!c.MaintenanceEnabled) { await Cmd.RunAsync(Cmd.Sys("schtasks.exe"), new[] { "/Delete", "/TN", TaskName, "/F" }); return (true, "Scheduled maintenance is off."); }
            if (!TimeSpan.TryParse(c.MaintenanceTime, out var ts)) return (false, "Invalid time. Use HH:mm, e.g. 03:00.");
            var args = new List<string> { "/Create", "/TN", TaskName, "/TR", "\"" + Environment.ProcessPath + "\" --maintenance", "/SC", c.MaintenanceFrequency == "Daily" ? "DAILY" : "WEEKLY", "/ST", ts.ToString(@"hh\:mm"), "/F" };
            if (c.MaintenanceFrequency != "Daily") { args.Add("/D"); args.Add("SUN"); }
            var sb = new StringBuilder(); int code = await Cmd.RunAsync(Cmd.Sys("schtasks.exe"), args.ToArray(), l => sb.AppendLine(l));
            bool exists = await Cmd.RunAsync(Cmd.Sys("schtasks.exe"), new[] { "/Query", "/TN", TaskName }) == 0;
            return code == 0 && exists ? (true, $"Scheduled {c.MaintenanceFrequency.ToLower()} at {ts:hh\\:mm} (Windows Task Scheduler, runs while you are signed in).") : (false, "Task Scheduler refused: " + sb.ToString().Trim());
        }

        /// <summary>Unattended maintenance. Only safe, non-personal actions. Returns a truthful report.</summary>
        public static async Task<string> RunOnceAsync(IProgress<string> prog = null)
        {
            var c = AppSettings.I; var rep = new StringBuilder(); var started = DateTime.Now;
            if (c.MaintQuickScan)
            {
                prog?.Report("Updating Defender definitions..."); var u = await SecurityService.UpdateSignaturesAsync(); rep.AppendLine("Definitions: " + (u.ok ? "updated" : "not updated (" + u.msg + ")"));
                prog?.Report("Running Defender quick scan..."); var s = await SecurityService.ScanAsync("Quick", null, CancellationToken.None); rep.AppendLine("Quick scan: " + s.message);
            }
            if (c.MaintCleanup)
            {
                prog?.Report("Cleaning temporary files..."); long freed = 0;
                foreach (var cat in CleanerService.Categories().Where(x => x.Id == "usertemp" || x.Id == "wincache" || (x.Id == "wintemp" && Admin.IsAdmin)))
                { var (f, d, sk) = await CleanerService.CleanAsync(cat, CancellationToken.None); freed += f; }
                rep.AppendLine("Junk cleanup: freed " + Fmt.Bytes(freed));
            }
            foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed)) { double pct = d.AvailableFreeSpace * 100.0 / d.TotalSize; if (pct < c.DiskFreeWarnPct) rep.AppendLine($"WARNING: {d.Name} has only {pct:0}% free."); }
            string text = rep.ToString().Trim(); Db.AddHistory("Maintenance", "Maintenance finished in " + (DateTime.Now - started).TotalSeconds.ToString("0") + "s", text); return text;
        }
    }
}
