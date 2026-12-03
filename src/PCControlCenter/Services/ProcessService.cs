using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PCControlCenter.Core;

namespace PCControlCenter.Services
{
    public class ProcInfo : ObservableObject
    {
        public int Pid { get; set; }
        public string Name { get; set; }
        public string Path { get; set; }
        public double CpuPct { get; set; }
        public double MemMB { get; set; }
        public double PrivateMB { get; set; }
        public DateTime? Started { get; set; }
        public bool Protected { get; set; }
        public bool HasWindow { get; set; }
        public string Kind => Protected ? "Windows / protected" : "Application";
        public string MemText => MemMB.ToString("N0") + " MB";
        public string CpuText => CpuPct.ToString("0.0") + " %";
    }
    public class Suspicion { public string Name { get; set; } public int Pid { get; set; } public string Path { get; set; } public string Severity { get; set; } public string Reason { get; set; } public string Kind => "Heuristic warning"; }

    public static class ProcessService
    {
        static readonly HashSet<string> ProtectedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "system","idle","registry","memory compression","memcompression","smss","csrss","wininit","winlogon","services","lsass","lsaiso","lsm","svchost","dwm","fontdrvhost",
            "explorer","sihost","taskhostw","ctfmon","runtimebroker","searchhost","searchindexer","startmenuexperiencehost","shellexperiencehost","textinputhost","audiodg","spoolsv",
            "wudfhost","dllhost","conhost","msmpeng","nissrv","mpdefendercoreservice","securityhealthservice","securityhealthsystray","smartscreen","wlanext","sgrmbroker","applicationframehost",
            "backgroundtaskhost","usocoreworker","trustedinstaller","tiworker","wmiprvse","wermgr","werfault","dasHost","lockapp","logonui","userinit","msdtc","vmms","sppsvc","unsecapp","wmiapsrv"
        };
        static readonly string Win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        static readonly Dictionary<int, (TimeSpan cpu, DateTime t)> _prev = new Dictionary<int, (TimeSpan, DateTime)>();

        public static bool IsProtected(string name, string path)
        {
            if (string.IsNullOrEmpty(name)) return true;
            if (ProtectedNames.Contains(name)) return true;
            if (path == null) return true;                                   // cannot inspect -> treat as protected
            if (path.StartsWith(Path.Combine(Win, "System32"), StringComparison.OrdinalIgnoreCase) || path.StartsWith(Path.Combine(Win, "SysWOW64"), StringComparison.OrdinalIgnoreCase) || path.StartsWith(Path.Combine(Win, "WinSxS"), StringComparison.OrdinalIgnoreCase) || path.StartsWith(Path.Combine(Win, "SystemApps"), StringComparison.OrdinalIgnoreCase)) return true;
            if (path.IndexOf(@"\Windows Defender\", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (string.Equals(name, "PCControlCenter", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static List<ProcInfo> Snapshot()
        {
            var list = new List<ProcInfo>(); var now = DateTime.UtcNow; int cores = Environment.ProcessorCount; var seen = new HashSet<int>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    var pi = new ProcInfo { Pid = p.Id, Name = p.ProcessName };
                    try { pi.MemMB = p.WorkingSet64 / 1048576.0; pi.PrivateMB = p.PrivateMemorySize64 / 1048576.0; } catch { }
                    try { pi.Started = p.StartTime; } catch { }
                    try { pi.HasWindow = p.MainWindowHandle != IntPtr.Zero; } catch { }
                    pi.Path = Native.ProcessPath(p.Id);
                    pi.Protected = IsProtected(pi.Name, pi.Path);
                    try
                    {
                        var cpu = p.TotalProcessorTime; seen.Add(p.Id);
                        if (_prev.TryGetValue(p.Id, out var pr)) { double dt = (now - pr.t).TotalSeconds; if (dt > 0.2) pi.CpuPct = Math.Max(0, Math.Min(100, (cpu - pr.cpu).TotalSeconds / dt / cores * 100)); }
                        _prev[p.Id] = (cpu, now);
                    }
                    catch { }
                    list.Add(pi);
                }
                catch { }
                finally { p.Dispose(); }
            }
            foreach (var k in _prev.Keys.Where(k => !seen.Contains(k)).ToList()) _prev.Remove(k);
            return list;
        }

        /// <summary>Ends a user application. Refuses protected Windows processes. Returns a truthful result.</summary>
        public static async Task<(bool ok, string message)> EndAsync(int pid, bool force)
        {
            try
            {
                using var p = Process.GetProcessById(pid); string path = Native.ProcessPath(pid);
                if (IsProtected(p.ProcessName, path)) return (false, p.ProcessName + " is a protected Windows/system process and will not be ended.");
                if (!force && p.MainWindowHandle != IntPtr.Zero) { p.CloseMainWindow(); if (await Task.Run(() => p.WaitForExit(4000))) return (true, p.ProcessName + " closed normally."); }
                p.Kill(true); await Task.Run(() => p.WaitForExit(4000));
                return p.HasExited ? (true, p.ProcessName + " was ended.") : (false, p.ProcessName + " did not exit.");
            }
            catch (Exception ex) { return (false, "Could not end process: " + ex.Message); }
        }

        static readonly Dictionary<string, string[]> SystemBinaries = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["svchost"] = new[] { "System32" }, ["lsass"] = new[] { "System32" }, ["csrss"] = new[] { "System32" }, ["smss"] = new[] { "System32" }, ["services"] = new[] { "System32" },
            ["winlogon"] = new[] { "System32" }, ["wininit"] = new[] { "System32" }, ["taskhostw"] = new[] { "System32" }, ["conhost"] = new[] { "System32" }, ["spoolsv"] = new[] { "System32" },
            ["dwm"] = new[] { "System32" }, ["explorer"] = new[] { "" }, ["runtimebroker"] = new[] { "System32" }, ["sihost"] = new[] { "System32" }
        };

        /// <summary>Heuristic checks. These are WARNINGS, not antivirus detections - use Microsoft Defender scans for real malware detection.</summary>
        public static async Task<List<Suspicion>> FindSuspiciousAsync()
        {
            var procs = await Task.Run(Snapshot); var res = new List<Suspicion>();
            string temp = Path.GetTempPath(), dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            string[] risky = { temp, dl, @"C:\Users\Public", @"C:\$Recycle.Bin", Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData) };
            var toSign = new List<ProcInfo>();
            foreach (var p in procs.Where(p => p.Path != null))
            {
                if (SystemBinaries.TryGetValue(p.Name, out var dirs))
                {
                    string expected = dirs[0] == "" ? Win : Path.Combine(Win, dirs[0]);
                    string dir = Path.GetDirectoryName(p.Path) ?? "";
                    if (!dir.Equals(expected, StringComparison.OrdinalIgnoreCase) && !(p.Name.Equals("svchost", StringComparison.OrdinalIgnoreCase) && dir.StartsWith(Path.Combine(Win, "SysWOW64"), StringComparison.OrdinalIgnoreCase)))
                        res.Add(new Suspicion { Name = p.Name, Pid = p.Pid, Path = p.Path, Severity = "High", Reason = "Uses the name of a Windows system process but is not running from " + expected + " (possible masquerading)." });
                    continue;
                }
                if (risky.Any(r => !string.IsNullOrEmpty(r) && p.Path.StartsWith(r, StringComparison.OrdinalIgnoreCase)) && !p.Name.Equals("PCControlCenter", StringComparison.OrdinalIgnoreCase)) toSign.Add(p);
            }
            if (toSign.Count > 0)
            {
                string paths = string.Join(",", toSign.Select(p => PS.Q(p.Path)).Distinct());
                using var doc = await PS.JsonAsync("$r=@(" + paths + ") | ForEach-Object { $s=Get-AuthenticodeSignature -LiteralPath $_; [pscustomobject]@{Path=$_;Status=$s.Status.ToString();Signer=if($s.SignerCertificate){$s.SignerCertificate.Subject}else{''}} }; ConvertTo-Json -InputObject @($r) -Compress", 90000);
                var sig = PS.Items(doc).ToDictionary(e => e.Str("Path"), e => (e.Str("Status"), e.Str("Signer")), StringComparer.OrdinalIgnoreCase);
                foreach (var p in toSign)
                {
                    sig.TryGetValue(p.Path, out var s);
                    bool ok = s.Item1 == "Valid";
                    bool bad = s.Item1 == "HashMismatch" || s.Item1 == "NotTrusted";
                    if (ok && !p.Path.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)) continue; // signed, normal app data
                    res.Add(new Suspicion { Name = p.Name, Pid = p.Pid, Path = p.Path, Severity = bad ? "High" : (ok ? "Low" : "Medium"),
                        Reason = ok ? "Signed program running from a temporary folder." : bad ? "Digital signature is invalid or untrusted (" + s.Item1 + ")." : "Unsigned program running from a user-writable folder (" + Path.GetDirectoryName(p.Path) + ")." });
                }
            }
            return res.OrderByDescending(r => r.Severity == "High" ? 3 : r.Severity == "Medium" ? 2 : 1).ToList();
        }
    }
}
