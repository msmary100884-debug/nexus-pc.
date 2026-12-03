using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using PCControlCenter.Core;
using PCControlCenter.Data;

namespace PCControlCenter.Services
{
    public class DiskHealthRow { public string Name { get; set; } public string Media { get; set; } public string Bus { get; set; } public string Size { get; set; } public string Health { get; set; } public string Operational { get; set; } public string Temp { get; set; } public string Wear { get; set; } public string PowerOn { get; set; } public string Errors { get; set; } public string Predict { get; set; } public string Severity { get; set; } }
    public class EventRow { public DateTime Time { get; set; } public string TimeText => Time.ToString("MM-dd HH:mm:ss"); public string Level { get; set; } public string Source { get; set; } public int Id { get; set; } public string Message { get; set; } public string Log { get; set; } }
    public class CrashRow { public string Time { get; set; } public string Kind { get; set; } public string Code { get; set; } public string Meaning { get; set; } public string Detail { get; set; } }
    public class BatteryInfo { public int Charge; public string Status; public double DesignMWh, FullMWh, HealthPct; public int Cycles; }
    public class AppRow { public string Name { get; set; } public string Version { get; set; } public string Publisher { get; set; } public double SizeMB { get; set; } public string Installed { get; set; } public string Uninstall { get; set; } public string Key { get; set; } public string SizeText => SizeMB > 0 ? Fmt.Bytes(SizeMB * 1048576) : ""; }

    public static class ToolsService
    {
        public static async Task<List<DiskHealthRow>> DiskHealthAsync()
        {
            using var d = await PS.JsonAsync(@"$r=Get-PhysicalDisk -ErrorAction SilentlyContinue | ForEach-Object { $x=$_; $rc=$null; try{$rc=$x|Get-StorageReliabilityCounter -ErrorAction Stop}catch{}
 [pscustomobject]@{n=$x.FriendlyName;m=[string]$x.MediaType;b=[string]$x.BusType;sz=[double]$x.Size;h=[string]$x.HealthStatus;o=((@($x.OperationalStatus)|%{[string]$_}) -join ',');t=if($rc){$rc.Temperature}else{$null};w=if($rc){$rc.Wear}else{$null};p=if($rc){$rc.PowerOnHours}else{$null};re=if($rc){$rc.ReadErrorsTotal}else{$null};we=if($rc){$rc.WriteErrorsTotal}else{$null}} }
$pf=$null; try{$pf=@(Get-CimInstance -Namespace root\wmi -ClassName MSStorageDriver_FailurePredictStatus -ErrorAction Stop)|Where-Object{$_.PredictFailure}|Measure-Object|Select-Object -ExpandProperty Count}catch{}
[pscustomobject]@{disks=@($r);predictFailures=$pf}|ConvertTo-Json -Depth 4 -Compress", 90000);
            var list = new List<DiskHealthRow>(); var root = PS.Items(d).FirstOrDefault(); if (root.ValueKind != System.Text.Json.JsonValueKind.Object) return list;
            string pred = root.TryGetProperty("predictFailures", out var pf) && pf.ValueKind == System.Text.Json.JsonValueKind.Number ? (pf.GetInt32() > 0 ? "SMART PREDICTS FAILURE" : "SMART OK") : "n/a (needs admin)";
            if (root.TryGetProperty("disks", out var arr))
            {
                IEnumerable<System.Text.Json.JsonElement> items = arr.ValueKind == System.Text.Json.JsonValueKind.Array ? arr.EnumerateArray() : new[] { arr };
                foreach (var e in items.Where(x => x.ValueKind == System.Text.Json.JsonValueKind.Object))
                {
                    string h = e.Str("h"); bool hasT = e.TryGetProperty("t", out var tv) && tv.ValueKind == System.Text.Json.JsonValueKind.Number; bool hasW = e.TryGetProperty("w", out var wv) && wv.ValueKind == System.Text.Json.JsonValueKind.Number;
                    double errs = e.Num("re") + e.Num("we");
                    list.Add(new DiskHealthRow { Name = e.Str("n"), Media = e.Str("m"), Bus = e.Str("b"), Size = Fmt.Bytes(e.Num("sz")), Health = h, Operational = e.Str("o"), Temp = hasT ? tv.GetDouble() + " °C" : "n/a", Wear = hasW ? wv.GetDouble() + " % used" : "n/a", PowerOn = e.Str("p") != "" ? e.Str("p") + " h" : "n/a", Errors = errs > 0 ? errs.ToString("0") : (e.Str("re") == "" ? "n/a" : "0"), Predict = pred, Severity = h == "Healthy" && !pred.StartsWith("SMART PRED") ? "Good" : h == "Warning" ? "Warning" : "Critical" });
                }
            }
            return list;
        }

        static readonly Dictionary<string, string> Bugchecks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["0x0000000A"] = "IRQL_NOT_LESS_OR_EQUAL - a driver touched invalid memory. Update/rollback recently changed drivers; test RAM.",
            ["0x0000001E"] = "KMODE_EXCEPTION_NOT_HANDLED - kernel-mode driver or hardware fault.",
            ["0x00000050"] = "PAGE_FAULT_IN_NONPAGED_AREA - bad RAM, failing disk or faulty driver/antivirus filter.",
            ["0x0000007A"] = "KERNEL_DATA_INPAGE_ERROR - disk/cable/controller problem. Check disk health (SMART).",
            ["0x0000007B"] = "INACCESSIBLE_BOOT_DEVICE - storage driver/boot configuration problem.",
            ["0x0000007E"] = "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED - driver crashed; the faulting driver is often named in the dump.",
            ["0x0000009F"] = "DRIVER_POWER_STATE_FAILURE - driver failed during sleep/wake; check power settings and device drivers.",
            ["0x000000BE"] = "ATTEMPTED_WRITE_TO_READONLY_MEMORY - faulty driver.",
            ["0x000000D1"] = "DRIVER_IRQL_NOT_LESS_OR_EQUAL - faulty driver (often network, GPU or antivirus). Update drivers.",
            ["0x000000EA"] = "THREAD_STUCK_IN_DEVICE_DRIVER - GPU driver/hardware hang. Update GPU driver, check temperatures and PSU.",
            ["0x000000F4"] = "CRITICAL_OBJECT_TERMINATION - a critical process died; often failing disk or corrupted system files (run SFC/DISM).",
            ["0x00000101"] = "CLOCK_WATCHDOG_TIMEOUT - CPU core not responding; unstable overclock/undervolt, BIOS or CPU issue.",
            ["0x00000109"] = "CRITICAL_STRUCTURE_CORRUPTION - bad RAM, faulty driver or hardware instability.",
            ["0x00000116"] = "VIDEO_TDR_FAILURE - GPU stopped responding. Clean-install GPU driver, check GPU temps/overclock.",
            ["0x00000117"] = "VIDEO_TDR_TIMEOUT_DETECTED - GPU timeout, same causes as 0x116.",
            ["0x00000124"] = "WHEA_UNCORRECTABLE_ERROR - hardware error (CPU, RAM, PSU, overclock). Remove overclocks, test RAM, check cooling.",
            ["0x00000133"] = "DPC_WATCHDOG_VIOLATION - driver took too long (SSD firmware/storage driver often). Update storage/chipset drivers.",
            ["0x0000013A"] = "KERNEL_MODE_HEAP_CORRUPTION - faulty driver or RAM.",
            ["0x00000139"] = "KERNEL_SECURITY_CHECK_FAILURE - corrupted memory/driver. Update drivers, test RAM.",
            ["0x0000003B"] = "SYSTEM_SERVICE_EXCEPTION - driver or system file fault; often graphics or antivirus drivers.",
            ["0x0000001A"] = "MEMORY_MANAGEMENT - bad RAM or faulty driver. Run Windows Memory Diagnostic.",
            ["0x00000019"] = "BAD_POOL_HEADER - memory pool corruption by a driver.",
            ["0x000000C2"] = "BAD_POOL_CALLER - driver misused memory.",
            ["0x000000FC"] = "ATTEMPTED_EXECUTE_OF_NOEXECUTE_MEMORY - driver/RAM fault.",
            ["0x0000004E"] = "PFN_LIST_CORRUPT - faulty driver or RAM.",
            ["0x000000C5"] = "DRIVER_CORRUPTED_EXPOOL - driver memory corruption."
        };

        public static Task<List<CrashRow>> CrashesAsync(int days) => Task.Run(() =>
        {
            var res = new List<CrashRow>();
            try
            {
                string q = $"*[System[(EventID=1001) and Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and TimeCreated[timediffinseconds(@SystemTime) <= {days * 86400}]]]";
                using var rd = new EventLogReader(new EventLogQuery("System", PathType.LogName, q) { ReverseDirection = true });
                for (EventRecord ev = rd.ReadEvent(); ev != null; ev = rd.ReadEvent())
                {
                    string msg = SafeMsg(ev); var m = Regex.Match(msg, @"0x[0-9a-fA-F]{8}"); string code = m.Success ? "0x" + m.Value.Substring(2).ToUpperInvariant() : "unknown";
                    res.Add(new CrashRow { Time = ev.TimeCreated?.ToString("yyyy-MM-dd HH:mm"), Kind = "BSOD (bugcheck)", Code = code, Meaning = Bugchecks.TryGetValue(code, out var t) ? t : "See https://learn.microsoft.com/windows-hardware/drivers/debugger/bug-check-code-reference2 for this code.", Detail = msg.Length > 300 ? msg.Substring(0, 300) : msg });
                    ev.Dispose();
                }
            }
            catch (Exception ex) { Logger.Warn("crash query: " + ex.Message); }
            try
            {
                string q = $"*[System[(EventID=41) and Provider[@Name='Microsoft-Windows-Kernel-Power'] and TimeCreated[timediffinseconds(@SystemTime) <= {days * 86400}]]]";
                using var rd = new EventLogReader(new EventLogQuery("System", PathType.LogName, q) { ReverseDirection = true });
                for (EventRecord ev = rd.ReadEvent(); ev != null; ev = rd.ReadEvent()) { res.Add(new CrashRow { Time = ev.TimeCreated?.ToString("yyyy-MM-dd HH:mm"), Kind = "Unexpected shutdown", Code = "Kernel-Power 41", Meaning = "Windows restarted without a clean shutdown (crash, power loss, overheating or holding the power button).", Detail = "" }); ev.Dispose(); }
            }
            catch { }
            try
            {
                string q = $"*[System[(EventID=1000) and Provider[@Name='Application Error'] and TimeCreated[timediffinseconds(@SystemTime) <= {days * 86400}]]]";
                using var rd = new EventLogReader(new EventLogQuery("Application", PathType.LogName, q) { ReverseDirection = true });
                int n = 0; for (EventRecord ev = rd.ReadEvent(); ev != null && n < 100; ev = rd.ReadEvent(), n++)
                { string app = "", mod = "", exc = ""; try { app = ev.Properties[0].Value?.ToString(); mod = ev.Properties[3].Value?.ToString(); exc = ev.Properties[6].Value?.ToString(); } catch { } res.Add(new CrashRow { Time = ev.TimeCreated?.ToString("yyyy-MM-dd HH:mm"), Kind = "Application crash", Code = exc, Meaning = $"{app} crashed in module {mod}.", Detail = "" }); ev.Dispose(); }
            }
            catch { }
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Minidump");
                if (Directory.Exists(dir)) foreach (var f in new DirectoryInfo(dir).GetFiles("*.dmp").OrderByDescending(f => f.LastWriteTime).Take(10)) res.Add(new CrashRow { Time = f.LastWriteTime.ToString("yyyy-MM-dd HH:mm"), Kind = "Minidump file", Code = f.Name, Meaning = "Crash dump (" + Fmt.Bytes(f.Length) + "). Open with the free WinDbg from Microsoft Store to see the faulting driver.", Detail = f.FullName });
            }
            catch { }
            return res.OrderByDescending(r => r.Time).ToList();
        });

        static string SafeMsg(EventRecord e) { try { return e.FormatDescription() ?? ""; } catch { return ""; } }

        public static Task<List<EventRow>> EventsAsync(string log, bool errors, bool warnings, int days, int max) => Task.Run(() =>
        {
            var res = new List<EventRow>(); var lv = new List<string>(); if (errors) { lv.Add("Level=1"); lv.Add("Level=2"); } if (warnings) lv.Add("Level=3"); if (lv.Count == 0) return res;
            string q = $"*[System[({string.Join(" or ", lv)}) and TimeCreated[timediffinseconds(@SystemTime) <= {days * 86400}]]]";
            try
            {
                using var rd = new EventLogReader(new EventLogQuery(log, PathType.LogName, q) { ReverseDirection = true }); int n = 0;
                for (EventRecord ev = rd.ReadEvent(); ev != null && n < max; ev = rd.ReadEvent(), n++)
                {
                    string msg = SafeMsg(ev); msg = msg.Replace("\r", " ").Replace("\n", " ");
                    res.Add(new EventRow { Time = ev.TimeCreated ?? DateTime.MinValue, Level = ev.Level == 1 ? "Critical" : ev.Level == 2 ? "Error" : "Warning", Source = ev.ProviderName, Id = ev.Id, Message = msg.Length > 400 ? msg.Substring(0, 400) : msg, Log = log });
                    ev.Dispose();
                }
            }
            catch (Exception ex) { Logger.Warn("event query " + log + ": " + ex.Message); throw new InvalidOperationException(log == "Security" ? "The Security log needs administrator rights." : ex.Message); }
            return res;
        });

        public static Task<BatteryInfo> BatteryAsync() => Task.Run(() =>
        {
            try
            {
                var b = new BatteryInfo(); bool any = false;
                using (var s = new ManagementObjectSearcher("SELECT EstimatedChargeRemaining,BatteryStatus FROM Win32_Battery")) foreach (ManagementObject o in s.Get()) { any = true; b.Charge = Convert.ToInt32(o["EstimatedChargeRemaining"] ?? 0); int st = Convert.ToInt32(o["BatteryStatus"] ?? 0); b.Status = st == 2 ? "Charging / on AC" : st == 1 ? "Discharging" : st == 3 ? "Fully charged" : "Status " + st; }
                if (!any) return null;
                try { using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT DesignedCapacity FROM BatteryStaticData"); foreach (ManagementObject o in s.Get()) b.DesignMWh = Convert.ToDouble(o["DesignedCapacity"]); } catch { }
                try { using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity"); foreach (ManagementObject o in s.Get()) b.FullMWh = Convert.ToDouble(o["FullChargedCapacity"]); } catch { }
                try { using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT CycleCount FROM BatteryCycleCount"); foreach (ManagementObject o in s.Get()) b.Cycles = Convert.ToInt32(o["CycleCount"]); } catch { }
                if (b.DesignMWh > 0 && b.FullMWh > 0) b.HealthPct = b.FullMWh / b.DesignMWh * 100; return b;
            }
            catch (Exception ex) { Logger.Warn("battery: " + ex.Message); return null; }
        });

        public static Task<List<AppRow>> AppsAsync() => Task.Run(() =>
        {
            var list = new List<AppRow>();
            void Scan(RegistryKey root, string path)
            {
                try
                {
                    using var k = root.OpenSubKey(path); if (k == null) return;
                    foreach (var sub in k.GetSubKeyNames())
                    {
                        try
                        {
                            using var a = k.OpenSubKey(sub); string name = a.GetValue("DisplayName") as string; string un = (a.GetValue("QuietUninstallString") as string) ?? (a.GetValue("UninstallString") as string);
                            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(un)) continue; if (Convert.ToInt32(a.GetValue("SystemComponent") ?? 0) == 1) continue; if (a.GetValue("ParentKeyName") != null) continue;
                            string normal = a.GetValue("UninstallString") as string;
                            list.Add(new AppRow { Name = name, Version = a.GetValue("DisplayVersion") as string, Publisher = a.GetValue("Publisher") as string, SizeMB = Convert.ToDouble(a.GetValue("EstimatedSize") ?? 0) / 1024.0, Installed = a.GetValue("InstallDate") as string, Uninstall = normal ?? un, Key = root.Name + "\\" + path + "\\" + sub });
                        }
                        catch { }
                    }
                }
                catch { }
            }
            Scan(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"); Scan(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"); Scan(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            return list.GroupBy(a => a.Name + a.Version).Select(g => g.First()).OrderBy(a => a.Name).ToList();
        });

        public static async Task<string> UninstallAsync(AppRow app)
        {
            string cmd = app.Uninstall; var m = Regex.Match(cmd, @"^(?i:msiexec(\.exe)?)\s+/[iI]\s*(\{[0-9A-Fa-f-]+\})"); if (m.Success) cmd = "msiexec.exe /x " + m.Groups[2].Value;
            Logger.Info("Uninstall: " + app.Name + " :: " + cmd);
            var psi = new ProcessStartInfo(Cmd.Sys("cmd.exe"), "/c \"" + cmd + "\"") { UseShellExecute = true };
            using var p = Process.Start(psi); await p.WaitForExitAsync();
            await Task.Delay(1500);
            string rk = app.Key; bool still = false; try { var parts = rk.Split(new[] { '\\' }, 2); var root = parts[0] == "HKEY_LOCAL_MACHINE" ? Registry.LocalMachine : Registry.CurrentUser; using var k = root.OpenSubKey(parts[1]); still = k != null; } catch { }
            Db.AddHistory("Uninstall", app.Name + (still ? " - uninstaller finished but entry still present" : " - removed"), cmd);
            return still ? app.Name + ": the uninstaller closed (exit " + p.ExitCode + ") but the program is still listed - it may have been cancelled." : app.Name + " was uninstalled.";
        }

        public static string AnalyzeSummary(List<EventRow> ev)
            => string.Join(Environment.NewLine, ev.GroupBy(e => e.Source + " (ID " + e.Id + ")").OrderByDescending(g => g.Count()).Take(8).Select(g => g.Count().ToString().PadLeft(4) + " x  " + g.Key));
    }
}
