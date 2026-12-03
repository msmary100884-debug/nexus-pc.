using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PCControlCenter.Core;
using PCControlCenter.Data;

namespace PCControlCenter.Services
{
    public class DefenderStatus
    {
        public bool Available; public string Error; public bool RealTime, AntivirusEnabled, Tamper, Behavior; public string Mode, Engine, SigVersion, SigUpdated, LastQuick, LastFull; public double SigAgeDays;
    }
    public class SecurityCheck : ObservableObject
    {
        public string Title { get; set; } public string Severity { get; set; } public string Detail { get; set; } public string Recommendation { get; set; }
        public string FixText { get; set; } public Func<Task<(bool, string)>> Fix { get; set; }
        string _r; public string Result { get => _r; set => Set(ref _r, value); }
    }
    public class ThreatRow { public string Name { get; set; } public string Severity { get; set; } public string Active { get; set; } public string Resources { get; set; } public string Detected { get; set; } public string Action { get; set; } }
    public class DownloadScanResult { public string File; public bool Clean; public int ExitCode; public string Message; public DateTime Time = DateTime.Now; }

    /// <summary>All antivirus functionality is Microsoft Defender. This app has no detection engine of its own.</summary>
    public static class SecurityService
    {
        public static async Task<DefenderStatus> StatusAsync()
        {
            using var d = await PS.JsonAsync("$s=Get-MpComputerStatus -ErrorAction Stop; [pscustomobject]@{rt=$s.RealTimeProtectionEnabled;av=$s.AntivirusEnabled;tp=$s.IsTamperProtected;bm=$s.BehaviorMonitorEnabled;mode=[string]$s.AMRunningMode;eng=$s.AMEngineVersion;sv=$s.AntivirusSignatureVersion;su=$s.AntivirusSignatureLastUpdated.ToString('yyyy-MM-dd HH:mm');age=[double]$s.AntivirusSignatureAge;lq=$s.QuickScanEndTime.ToString('yyyy-MM-dd HH:mm');lf=$s.FullScanEndTime.ToString('yyyy-MM-dd HH:mm')} | ConvertTo-Json -Compress", 60000);
            var e = PS.Items(d).FirstOrDefault();
            if (e.ValueKind != JsonValueKind.Object) return new DefenderStatus { Available = false, Error = "Microsoft Defender status could not be read (another antivirus may be managing protection, or Defender is unavailable)." };
            return new DefenderStatus { Available = true, RealTime = e.Bool("rt"), AntivirusEnabled = e.Bool("av"), Tamper = e.Bool("tp"), Behavior = e.Bool("bm"), Mode = e.Str("mode"), Engine = e.Str("eng"), SigVersion = e.Str("sv"), SigUpdated = e.Str("su"), SigAgeDays = e.Num("age"), LastQuick = e.Str("lq"), LastFull = e.Str("lf") };
        }

        public static async Task<(bool ok, string message)> ScanAsync(string type, string path, CancellationToken ct)
        {
            string before = (await StatusAsync()).LastQuick + "|" + (await StatusAsync()).LastFull;
            string script = type == "Custom" ? "Start-MpScan -ScanType CustomScan -ScanPath " + PS.Q(path) + " -ErrorAction Stop" : "Start-MpScan -ScanType " + (type == "Full" ? "FullScan" : "QuickScan") + " -ErrorAction Stop";
            var started = DateTime.Now;
            var (code, _, err) = await PS.RunAsync(script, 4 * 3600 * 1000, ct);
            if (ct.IsCancellationRequested) return (false, "Stopped waiting for the scan. Windows Security may still be finishing it in the background.");
            if (code != 0) return (false, "Microsoft Defender could not run the scan: " + (string.IsNullOrWhiteSpace(err) ? "unknown error" : err.Split('\n')[0].Trim()) + (Admin.IsAdmin ? "" : "  (Try 'Restart as administrator', or use Windows Security directly.)"));
            var threats = await ThreatsAsync(started);
            string msg = threats.Count == 0 ? $"{type} scan completed by Microsoft Defender. No threats detected." : $"{type} scan completed. Microsoft Defender detected {threats.Count} threat(s): " + string.Join(", ", threats.Select(t => t.Name).Distinct().Take(6));
            Db.AddHistory("Defender scan", msg, path ?? "");
            return (true, msg);
        }

        public static async Task<List<ThreatRow>> ThreatsAsync(DateTime? since = null)
        {
            string f = since.HasValue ? "| Where-Object { $_.InitialDetectionTime -ge [datetime]'" + since.Value.AddMinutes(-1).ToString("yyyy-MM-dd HH:mm:ss") + "' }" : "";
            using var d = await PS.JsonAsync("$t=@{}; Get-MpThreat -ErrorAction SilentlyContinue | ForEach-Object { $t[[string]$_.ThreatID]=$_ }; $r=Get-MpThreatDetection -ErrorAction SilentlyContinue " + f + " | ForEach-Object { $x=$t[[string]$_.ThreatID]; [pscustomobject]@{n=if($x){$x.ThreatName}else{'ThreatID '+$_.ThreatID};sev=if($x){[string]$x.SeverityID}else{''};act=[string]$_.ThreatStatusID;res=(@($_.Resources) -join '; ');dt=$_.InitialDetectionTime.ToString('yyyy-MM-dd HH:mm');ok=[string]$_.ActionSuccess} }; ConvertTo-Json -InputObject @($r) -Compress", 90000);
            return PS.Items(d).Where(e => e.Str("n") != "").Select(e => new ThreatRow { Name = e.Str("n"), Severity = e.Str("sev"), Active = e.Str("act"), Resources = e.Str("res"), Detected = e.Str("dt"), Action = e.Bool("ok") ? "Action succeeded" : "See Windows Security" }).ToList();
        }

        public static async Task<(bool ok, string msg)> RemoveActiveThreatsAsync()
        {
            var (code, _, err) = await PS.RunAsync("Remove-MpThreat -ErrorAction Stop", 300000);
            return code == 0 ? (true, "Microsoft Defender applied its recommended action to active threats.") : (false, err);
        }
        public static async Task<(bool ok, string msg)> UpdateSignaturesAsync()
        {
            var (code, _, err) = await PS.RunAsync("Update-MpSignature -ErrorAction Stop", 600000);
            if (code != 0) return (false, "Signature update failed (requires internet): " + err.Split('\n')[0]);
            var st = await StatusAsync(); return (true, "Signatures updated. Latest: " + st.SigVersion + " (" + st.SigUpdated + ")");
        }
        public static void OpenWindowsSecurity(string page = "") { try { Process.Start(new ProcessStartInfo("windowsdefender://" + page) { UseShellExecute = true }); } catch { try { Process.Start(new ProcessStartInfo("ms-settings:windowsdefender") { UseShellExecute = true }); } catch { } } }

        public static string MpCmdRunPath()
        {
            try
            {
                string plat = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows Defender\Platform");
                if (Directory.Exists(plat)) { var best = Directory.GetDirectories(plat).OrderByDescending(x => x).Select(x => Path.Combine(x, "MpCmdRun.exe")).FirstOrDefault(File.Exists); if (best != null) return best; }
            }
            catch { }
            var pf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Windows Defender\MpCmdRun.exe"); return File.Exists(pf) ? pf : null;
        }

        /// <summary>Scans one file with Microsoft Defender's command-line scanner (detect only, no automatic action).</summary>
        public static async Task<DownloadScanResult> ScanFileAsync(string file)
        {
            string exe = MpCmdRunPath(); if (exe == null) return new DownloadScanResult { File = file, ExitCode = -1, Message = "Microsoft Defender command-line scanner not found." };
            var lines = new List<string>();
            int code = await Cmd.RunAsync(exe, new[] { "-Scan", "-ScanType", "3", "-File", file, "-DisableRemediation" }, l => lines.Add(l), default, null, 300000);
            bool threat = code == 2;
            string detail = string.Join(" ", lines.Where(l => l.IndexOf("Threat", StringComparison.OrdinalIgnoreCase) >= 0).Take(2));
            var r = new DownloadScanResult { File = file, ExitCode = code, Clean = code == 0, Message = code == 0 ? "No threats found by Microsoft Defender." : threat ? "THREAT DETECTED by Microsoft Defender. " + detail : "Scan could not complete (exit code " + code + ")." };
            Db.AddHistory("Download scan", Path.GetFileName(file) + ": " + r.Message, file); return r;
        }

        // ---- Downloads watcher ----
        static FileSystemWatcher _w; public static event Action<DownloadScanResult> DownloadScanned;
        public static void SetDownloadWatcher(bool on)
        {
            _w?.Dispose(); _w = null; if (!on) return;
            string dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); if (!Directory.Exists(dl)) return;
            _w = new FileSystemWatcher(dl) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size, EnableRaisingEvents = true };
            var busy = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            async void Handle(object s, FileSystemEventArgs e)
            {
                string f = e.FullPath; string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext == ".crdownload" || ext == ".part" || ext == ".tmp" || ext == ".download" || ext == ".opdownload") return;
                lock (busy) { if (!busy.Add(f)) return; }
                try
                {
                    long last = -1; for (int i = 0; i < 30; i++) { await Task.Delay(2000); try { long len = new FileInfo(f).Length; if (len == last && len > 0) break; last = len; } catch { } }
                    if (!File.Exists(f)) return; var r = await ScanFileAsync(f); DownloadScanned?.Invoke(r);
                }
                finally { lock (busy) busy.Remove(f); }
            }
            _w.Created += Handle; _w.Renamed += (s, e) => Handle(s, e);
        }

        public static async Task<List<SecurityCheck>> ChecksAsync(DefenderStatus st)
        {
            var list = new List<SecurityCheck>();
            if (!st.Available) list.Add(new SecurityCheck { Title = "Microsoft Defender", Severity = "Warning", Detail = st.Error, Recommendation = "Open Windows Security to check which antivirus is active." });
            else
            {
                list.Add(new SecurityCheck { Title = "Real-time protection", Severity = st.RealTime ? "Good" : "Critical", Detail = st.RealTime ? "Enabled (" + st.Mode + ")" : "Disabled", Recommendation = st.RealTime ? "" : "Turn real-time protection on in Windows Security. This app never disables Defender and cannot enable it silently." });
                list.Add(new SecurityCheck { Title = "Virus definitions", Severity = st.SigAgeDays <= 3 ? "Good" : st.SigAgeDays <= 7 ? "Warning" : "Critical", Detail = $"Version {st.SigVersion}, updated {st.SigUpdated} ({st.SigAgeDays:0} days old)", Recommendation = st.SigAgeDays <= 3 ? "" : "Update definitions now.", FixText = st.SigAgeDays <= 3 ? null : "Update now", Fix = async () => await UpdateSignaturesAsync() });
                list.Add(new SecurityCheck { Title = "Tamper protection", Severity = st.Tamper ? "Good" : "Warning", Detail = st.Tamper ? "On" : "Off", Recommendation = st.Tamper ? "" : "Enable Tamper Protection in Windows Security > Virus & threat protection settings." });
                string lastScan = st.LastQuick; list.Add(new SecurityCheck { Title = "Last scans", Severity = "Info", Detail = $"Quick: {st.LastQuick}   Full: {st.LastFull}", Recommendation = "" });
            }
            using var d = await PS.JsonAsync(@"$o=[ordered]@{};
try{$f=Get-NetFirewallProfile -ErrorAction Stop; $o.fwOff=(@($f|Where-Object{-not $_.Enabled}|ForEach-Object{$_.Name}) -join ', ')}catch{$o.fwOff='?'}
try{$o.smb1=[bool](Get-SmbServerConfiguration -ErrorAction Stop).EnableSMB1Protocol}catch{$o.smb1=$null}
try{$o.sb=[string](Confirm-SecureBootUEFI -ErrorAction Stop)}catch{$o.sb='?'}
try{$t=Get-Tpm -ErrorAction Stop; $o.tpm=[string]$t.TpmPresent+'/'+[string]$t.TpmReady}catch{$o.tpm='?'}
try{$o.bl=[string](Get-BitLockerVolume -MountPoint $env:SystemDrive -ErrorAction Stop).ProtectionStatus}catch{$o.bl='?'}
try{$o.guest=[bool](Get-LocalUser -Name Guest -ErrorAction Stop).Enabled}catch{$o.guest=$null}
$o|ConvertTo-Json -Compress", 90000);
            var e = PS.Items(d).FirstOrDefault();
            string fw = e.Str("fwOff");
            if (fw != "?") list.Add(new SecurityCheck { Title = "Windows Firewall", Severity = fw == "" ? "Good" : "Critical", Detail = fw == "" ? "Enabled on all profiles" : "Disabled for: " + fw, Recommendation = fw == "" ? "" : "Turn the firewall back on.", FixText = fw == "" ? null : "Enable firewall", Fix = async () => { if (!Admin.IsAdmin) return (false, "Needs administrator rights."); var (c, _, er) = await PS.RunAsync("Set-NetFirewallProfile -Profile Domain,Private,Public -Enabled True -ErrorAction Stop"); return c == 0 ? (true, "Firewall enabled.") : (false, er); } });
            else list.Add(new SecurityCheck { Title = "Windows Firewall", Severity = "Info", Detail = "Status could not be read.", Recommendation = "Check Windows Security > Firewall." });
            object uac = ChangeService.ReadReg("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA");
            list.Add(new SecurityCheck { Title = "User Account Control (UAC)", Severity = uac != null && Convert.ToInt32(uac) == 1 ? "Good" : "Critical", Detail = uac != null && Convert.ToInt32(uac) == 1 ? "Enabled" : "Disabled or unknown", Recommendation = uac != null && Convert.ToInt32(uac) == 1 ? "" : "Re-enable UAC in Control Panel > User Accounts." });
            object rdp = ChangeService.ReadReg("HKLM", @"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections");
            if (rdp != null && Convert.ToInt32(rdp) == 0) list.Add(new SecurityCheck { Title = "Remote Desktop", Severity = "Warning", Detail = "Remote Desktop connections are allowed", Recommendation = "Disable Remote Desktop unless you use it (Settings > System > Remote Desktop)." });
            if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("smb1", out var sm) && sm.ValueKind == JsonValueKind.True) list.Add(new SecurityCheck { Title = "SMBv1 protocol", Severity = "Critical", Detail = "Enabled (legacy, exploited by ransomware)", Recommendation = "Disable SMBv1 in Windows Features." });
            if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("guest", out var gu) && gu.ValueKind == JsonValueKind.True) list.Add(new SecurityCheck { Title = "Guest account", Severity = "Warning", Detail = "Enabled", Recommendation = "Disable the Guest account." });
            string sb = e.Str("sb"); if (sb != "?") list.Add(new SecurityCheck { Title = "Secure Boot", Severity = sb == "True" ? "Good" : "Warning", Detail = sb == "True" ? "On" : "Off / unsupported", Recommendation = sb == "True" ? "" : "Enable Secure Boot in UEFI settings if your PC supports it." });
            string tpm = e.Str("tpm"); if (tpm != "?") list.Add(new SecurityCheck { Title = "TPM", Severity = tpm == "True/True" ? "Good" : "Info", Detail = "Present/Ready: " + tpm, Recommendation = "" });
            string bl = e.Str("bl"); if (bl != "?") list.Add(new SecurityCheck { Title = "Drive encryption (BitLocker)", Severity = bl == "On" || bl == "1" ? "Good" : "Info", Detail = "System drive protection: " + bl, Recommendation = bl == "On" || bl == "1" ? "" : "Consider BitLocker / Device Encryption on laptops." });
            return list;
        }
    }
}
