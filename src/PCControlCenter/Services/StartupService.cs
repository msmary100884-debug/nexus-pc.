using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.ServiceProcess;
using System.Threading.Tasks;
using Microsoft.Win32;
using PCControlCenter.Core;
using PCControlCenter.Data;

namespace PCControlCenter.Services
{
    public class StartupEntry : ObservableObject
    {
        public string Name { get; set; } public string Command { get; set; } public string Location { get; set; } public string Kind { get; set; }
        public bool MachineWide { get; set; } public string ApprovedPath { get; set; } public string ValueName { get; set; } public string TargetPath { get; set; }
        public string Impact { get; set; } = "Unknown"; public string Flag { get; set; } = ""; public string FlagSeverity { get; set; } = "Info";
        bool _en; public bool Enabled { get => _en; set => Set(ref _en, value); }
        public string FlagText => Flag;
    }
    public class ServiceItem : ObservableObject
    {
        public string Name { get; set; } public string DisplayName { get; set; } public string Description { get; set; } public string State { get; set; } public string StartMode { get; set; }
        public string Path { get; set; } public string Account { get; set; } public bool Locked { get; set; } public string LockReason { get; set; }
    }

    public static class StartupService
    {
        const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ApprovedBase = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
        static readonly string[] Launchers = { "steam", "epicgames", "epic games", "discord", "spotify", "ubisoft", "uplay", "eadesktop", "ea app", "origin", "battle.net", "blizzard", "riotclient", "riot", "goggalaxy", "galaxyclient", "creative cloud", "ccxprocess", "adobe", "acrotray", "teams", "skype", "zoom", "dropbox", "jusched", "itunes", "ipod", "lghub", "razer", "corsair", "msiafterburner" };

        public static string ExeFromCommand(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return null; cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            if (cmd.StartsWith("\"")) { int e = cmd.IndexOf('"', 1); return e > 1 ? cmd.Substring(1, e - 1) : cmd.Trim('"'); }
            int i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); return i > 0 ? cmd.Substring(0, i + 4) : cmd.Split(' ')[0];
        }

        public static Task<List<StartupEntry>> ListAsync() => Task.Run(() =>
        {
            var list = new List<StartupEntry>();
            void AddRun(RegistryKey root, string path, string loc, string approved, bool machine)
            {
                try
                {
                    using var k = root.OpenSubKey(path); if (k == null) return;
                    foreach (var n in k.GetValueNames()) list.Add(new StartupEntry { Name = n, ValueName = n, Command = Convert.ToString(k.GetValue(n)), Location = loc, Kind = "Registry", MachineWide = machine, ApprovedPath = approved });
                }
                catch (Exception ex) { Logger.Warn("startup " + loc + ": " + ex.Message); }
            }
            AddRun(Registry.CurrentUser, Run, "User Run (HKCU)", ApprovedBase + "Run", false);
            AddRun(Registry.LocalMachine, Run, "Machine Run (HKLM)", ApprovedBase + "Run", true);
            AddRun(Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Machine Run 32-bit", ApprovedBase + "Run32", true);
            void AddFolder(string dir, string loc, bool machine)
            {
                try { if (!Directory.Exists(dir)) return; foreach (var f in Directory.GetFiles(dir).Where(f => !f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase))) list.Add(new StartupEntry { Name = System.IO.Path.GetFileNameWithoutExtension(f), ValueName = System.IO.Path.GetFileName(f), Command = f, Location = loc, Kind = "Startup folder", MachineWide = machine, ApprovedPath = ApprovedBase + "StartupFolder" }); } catch { }
            }
            AddFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "User Startup folder", false);
            AddFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "All-users Startup folder", true);

            var procs = ProcessService.Snapshot(); var cpuByPath = new Dictionary<string, (double cpuSec, double mem)>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try { var path = Native.ProcessPath(p.Id); if (path == null) continue; double cpu = 0; try { cpu = p.TotalProcessorTime.TotalSeconds; } catch { } var mem = p.WorkingSet64 / 1048576.0; cpuByPath.TryGetValue(path, out var o); cpuByPath[path] = (o.cpuSec + cpu, o.mem + mem); } catch { } finally { p.Dispose(); }
            }
            foreach (var e in list)
            {
                e.TargetPath = ExeFromCommand(e.Command);
                e.Enabled = ReadEnabled(e);
                var low = ((e.Command ?? "") + " " + e.Name).ToLowerInvariant();
                if (e.TargetPath != null && cpuByPath.TryGetValue(e.TargetPath, out var u)) e.Impact = (u.cpuSec > 20 || u.mem > 300) ? "High" : (u.cpuSec > 5 || u.mem > 100) ? "Medium" : "Low";
                else e.Impact = e.Enabled ? "Not running" : "Disabled";
                // flags
                if (Launchers.Any(l => low.Contains(l))) { e.Flag = "Launcher / updater - usually safe to disable"; e.FlagSeverity = "Info"; }
                string[] bad = { "-enc ", "-encodedcommand", "frombase64string", "mshta", "wscript", "cscript", "regsvr32 /s /u /i:http", "bitsadmin", "certutil -urlcache", "invoke-expression", "downloadstring" };
                string tmp = Path.GetTempPath().ToLowerInvariant();
                if (bad.Any(b => low.Contains(b))) { e.Flag = "Heuristic warning: uses a script/obfuscation pattern often seen in malware"; e.FlagSeverity = "High"; }
                else if (e.TargetPath != null && (e.TargetPath.ToLowerInvariant().StartsWith(tmp) || e.TargetPath.IndexOf(@"\Downloads\", StringComparison.OrdinalIgnoreCase) >= 0 || e.TargetPath.StartsWith(@"C:\Users\Public", StringComparison.OrdinalIgnoreCase))) { e.Flag = "Heuristic warning: starts from a temporary/download folder"; e.FlagSeverity = "High"; }
                else if (e.TargetPath != null && e.Kind == "Registry" && !File.Exists(e.TargetPath) && !e.TargetPath.Contains("%")) { e.Flag = "Target file is missing (leftover entry)"; e.FlagSeverity = "Medium"; }
            }
            return list.OrderBy(e => e.Name).ToList();
        });

        static RegistryKey Hive(StartupEntry e) => e.MachineWide ? Registry.LocalMachine : Registry.CurrentUser;
        public static bool ReadEnabled(StartupEntry e)
        {
            try
            {
                using var k = Hive(e).OpenSubKey(e.ApprovedPath); var v = k?.GetValue(e.ValueName) as byte[];
                return v == null || v.Length == 0 || (v[0] & 1) == 0;
            }
            catch { return true; }
        }
        /// <summary>Uses the same StartupApproved mechanism as Task Manager. Nothing is deleted, so it is fully reversible.</summary>
        public static (bool ok, string msg) SetEnabled(StartupEntry e, bool enable)
        {
            try
            {
                if (e.MachineWide && !Admin.IsAdmin) return (false, "Administrator rights are required for machine-wide startup entries.");
                byte[] data = new byte[12]; data[0] = enable ? (byte)2 : (byte)3;
                if (!enable) BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(data, 4);
                using (var k = Hive(e).CreateSubKey(e.ApprovedPath, true)) k.SetValue(e.ValueName, data, RegistryValueKind.Binary);
                bool now = ReadEnabled(e);
                if (now != enable) return (false, "Windows did not keep the change.");
                e.Enabled = now; Db.AddHistory("Startup", (enable ? "Enabled " : "Disabled ") + e.Name, e.Location + " | " + e.Command); Logger.Info("Startup " + e.Name + " -> " + enable);
                return (true, enable ? "Enabled at startup." : "Disabled at startup (not deleted - you can re-enable it any time).");
            }
            catch (Exception ex) { return (false, ex.Message); }
        }
    }

    public static class ServicesService
    {
        // Windows services that are optional and safe to change. Everything else under the Windows directory is locked.
        static readonly HashSet<string> OptionalMs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Fax", "MapsBroker", "RetailDemo", "WMPNetworkSvc", "XblAuthManager", "XblGameSave", "XboxGipSvc", "XboxNetApiSvc", "lfsvc", "DiagTrack", "WerSvc", "PhoneSvc", "TabletInputService" };
        static readonly HashSet<string> NeverTouch = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "WinDefend", "Sense", "WdNisSvc", "MDCoreSvc", "wuauserv", "UsoSvc", "BITS", "mpssvc", "BFE", "EventLog", "RpcSs", "DcomLaunch", "Dhcp", "Dnscache", "Winmgmt", "SamSs", "LanmanWorkstation", "CryptSvc", "TrustedInstaller", "WaaSMedicSvc", "SecurityHealthService", "wscsvc" };

        public static Task<List<ServiceItem>> ListAsync() => Task.Run(() =>
        {
            var list = new List<ServiceItem>(); string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            try
            {
                using var s = new ManagementObjectSearcher("SELECT Name,DisplayName,Description,State,StartMode,PathName,StartName FROM Win32_Service");
                foreach (ManagementObject o in s.Get())
                {
                    string n = Convert.ToString(o["Name"]), path = Convert.ToString(o["PathName"]) ?? "";
                    var it = new ServiceItem { Name = n, DisplayName = Convert.ToString(o["DisplayName"]), Description = Convert.ToString(o["Description"]) ?? "", State = Convert.ToString(o["State"]), StartMode = Convert.ToString(o["StartMode"]), Path = path, Account = Convert.ToString(o["StartName"]) };
                    bool windowsOwned = path.IndexOf(win, StringComparison.OrdinalIgnoreCase) >= 0 || path.IndexOf("\\Windows Defender\\", StringComparison.OrdinalIgnoreCase) >= 0 || path.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) >= 0 && it.Account == "LocalSystem";
                    if (NeverTouch.Contains(n)) { it.Locked = true; it.LockReason = "Protected: security / update / core component"; }
                    else if (windowsOwned && !OptionalMs.Contains(n)) { it.Locked = true; it.LockReason = "Windows service - not changed by this app"; }
                    list.Add(it);
                }
            }
            catch (Exception ex) { Logger.Warn("services: " + ex.Message); }
            return list.OrderBy(i => i.DisplayName).ToList();
        });

        public static async Task<(bool ok, string msg)> SetStartModeAsync(ServiceItem s, string mode)
        {
            if (s.Locked) return (false, s.LockReason);
            if (!Admin.IsAdmin) return (false, "Administrator rights are required to change services.");
            string ps = mode == "Disabled" ? "Disabled" : mode == "Manual" ? "Manual" : "Automatic";
            var (code, _, err) = await PS.RunAsync($"Set-Service -Name {PS.Q(s.Name)} -StartupType {ps} -ErrorAction Stop");
            if (code != 0) return (false, err);
            using var q = new ManagementObjectSearcher($"SELECT StartMode FROM Win32_Service WHERE Name='{s.Name.Replace("'", "''")}'");
            string now = ""; foreach (ManagementObject o in q.Get()) now = Convert.ToString(o["StartMode"]);
            if (!string.Equals(now, mode, StringComparison.OrdinalIgnoreCase) && !(mode == "Automatic" && now == "Auto")) return (false, "Service start mode is now '" + now + "'.");
            Db.AddChange("service", "svc", s.Name, s.StartMode == "Auto" ? "Automatic" : s.StartMode, mode); Db.AddHistory("Service", s.DisplayName + " -> " + mode);
            s.StartMode = now; return (true, "Start mode set to " + mode + ".");
        }
        public static async Task<(bool ok, string msg)> StartStopAsync(ServiceItem s, bool start)
        {
            if (s.Locked) return (false, s.LockReason);
            if (!Admin.IsAdmin) return (false, "Administrator rights are required to start/stop services.");
            return await Task.Run<(bool, string)>(() =>
            {
                try
                {
                    using var sc = new ServiceController(s.Name);
                    if (start) { sc.Start(); sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15)); } else { sc.Stop(); sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15)); }
                    sc.Refresh(); s.State = sc.Status.ToString(); return (true, "Service is now " + sc.Status + ".");
                }
                catch (Exception ex) { return (false, ex.Message); }
            });
        }
    }
}
