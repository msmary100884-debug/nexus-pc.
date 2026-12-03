using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using PCControlCenter.Core;

namespace PCControlCenter.Services
{
    public class DriverRow { public string Device { get; set; } public string Class { get; set; } public string Manufacturer { get; set; } public string Version { get; set; } public string Date { get; set; } public double AgeYears { get; set; } public string Signed { get; set; } public string Note { get; set; } public string Severity { get; set; } = "Info"; }
    public class LinkItem { public string Title { get; set; } public string Url { get; set; } public string Detail { get; set; } }
    public class GpuDriverInfo { public string Name, Vendor, RawVersion, FriendlyVersion, Date; }
    public class UpdateStatus { public bool Ok; public string Error; public List<string> Pending = new List<string>(); public string LastInstalled; public bool RebootPending; public string ServiceState; }

    public static class DriverService
    {
        public static async Task<List<DriverRow>> DriversAsync()
        {
            using var d = await PS.JsonAsync("$r=Get-CimInstance Win32_PnPSignedDriver | Where-Object { $_.DeviceName } | ForEach-Object { [pscustomobject]@{n=$_.DeviceName;c=$_.DeviceClass;m=$_.Manufacturer;v=$_.DriverVersion;d=if($_.DriverDate){([datetime]$_.DriverDate).ToString('yyyy-MM-dd')}else{''};s=[string]$_.IsSigned} }; ConvertTo-Json -InputObject @($r) -Compress", 120000);
            var now = DateTime.Now; var list = new List<DriverRow>();
            foreach (var e in PS.Items(d))
            {
                var row = new DriverRow { Device = e.Str("n"), Class = e.Str("c"), Manufacturer = e.Str("m"), Version = e.Str("v"), Date = e.Str("d"), Signed = e.Str("s") == "True" ? "Yes" : "No" };
                if (DateTime.TryParse(row.Date, out var dt)) row.AgeYears = Math.Round((now - dt).TotalDays / 365.25, 1);
                if (row.Signed == "No") { row.Note = "Unsigned driver"; row.Severity = "Warning"; }
                else if (row.AgeYears >= 3 && (row.Class == "DISPLAY" || row.Class == "NET" || row.Class == "MEDIA" || row.Class == "BLUETOOTH" || row.Class == "HIDCLASS" || row.Class == "SYSTEM")) { row.Note = $"Older driver ({row.AgeYears:0.#} years) - a newer version may exist"; row.Severity = "Info"; }
                list.Add(row);
            }
            return list.OrderByDescending(r => r.Severity == "Warning").ThenByDescending(r => r.AgeYears).ToList();
        }

        public static async Task<List<DriverRow>> MissingAsync()
        {
            using var d = await PS.JsonAsync("$r=Get-CimInstance Win32_PnPEntity | Where-Object { $_.ConfigManagerErrorCode -ne 0 } | ForEach-Object { [pscustomobject]@{n=$_.Name;c=$_.PNPClass;code=[int]$_.ConfigManagerErrorCode;id=$_.DeviceID} }; ConvertTo-Json -InputObject @($r) -Compress", 90000);
            var map = new Dictionary<int, string> { [1] = "Not configured correctly", [10] = "Device cannot start", [14] = "Needs a restart", [18] = "Drivers need reinstalling", [22] = "Disabled in Device Manager", [24] = "Device not present", [28] = "No driver installed", [31] = "Windows cannot load the driver", [37] = "Driver failed to initialise", [39] = "Driver corrupted or missing", [43] = "Windows stopped the device (it reported problems)", [52] = "Driver signature cannot be verified" };
            return PS.Items(d).Select(e => { int c = (int)e.Num("code"); return new DriverRow { Device = string.IsNullOrEmpty(e.Str("n")) ? e.Str("id") : e.Str("n"), Class = e.Str("c"), Note = "Error " + c + ": " + (map.TryGetValue(c, out var m) ? m : "Problem reported"), Severity = c == 22 ? "Info" : c == 28 ? "Critical" : "Warning" }; }).ToList();
        }

        public static async Task<List<GpuDriverInfo>> GpusAsync()
        {
            using var d = await PS.JsonAsync("$r=Get-CimInstance Win32_VideoController | ForEach-Object { [pscustomobject]@{n=$_.Name;v=$_.DriverVersion;m=$_.AdapterCompatibility;d=if($_.DriverDate){([datetime]$_.DriverDate).ToString('yyyy-MM-dd')}else{''}} }; ConvertTo-Json -InputObject @($r) -Compress");
            return PS.Items(d).Select(e =>
            {
                var g = new GpuDriverInfo { Name = e.Str("n"), RawVersion = e.Str("v"), Date = e.Str("d") }; string m = (e.Str("m") + " " + g.Name).ToUpperInvariant();
                g.Vendor = m.Contains("NVIDIA") ? "NVIDIA" : (m.Contains("AMD") || m.Contains("RADEON") || m.Contains("ADVANCED MICRO")) ? "AMD" : m.Contains("INTEL") ? "Intel" : "Other";
                g.FriendlyVersion = g.RawVersion;
                if (g.Vendor == "NVIDIA") { var p = g.RawVersion.Split('.'); if (p.Length == 4 && int.TryParse(p[2], out int a)) { string tail = (a % 10) + p[3]; if (tail.Length >= 3) g.FriendlyVersion = tail.Substring(0, tail.Length - 2) + "." + tail.Substring(tail.Length - 2) + "  (Windows " + g.RawVersion + ")"; } }
                return g;
            }).ToList();
        }

        public static List<LinkItem> OfficialLinks(IEnumerable<GpuDriverInfo> gpus)
        {
            var l = new List<LinkItem>();
            foreach (var v in gpus.Select(g => g.Vendor).Distinct())
            {
                if (v == "NVIDIA") l.Add(new LinkItem { Title = "NVIDIA drivers", Url = "https://www.nvidia.com/Download/index.aspx", Detail = "Official NVIDIA driver download (or use the free NVIDIA App)" });
                if (v == "AMD") l.Add(new LinkItem { Title = "AMD drivers (Radeon / Ryzen chipset)", Url = "https://www.amd.com/en/support/download/drivers.html", Detail = "Official AMD driver & support page" });
                if (v == "Intel") l.Add(new LinkItem { Title = "Intel Driver & Support Assistant", Url = "https://www.intel.com/content/www/us/en/support/detect.html", Detail = "Official Intel driver detection and downloads" });
            }
            string board = (SystemService.BoardVendor() + " " + SystemService.SystemVendor()).ToUpperInvariant();
            void B(string key, string title, string url) { if (board.Contains(key)) l.Add(new LinkItem { Title = title, Url = url, Detail = "Official manufacturer support (BIOS, chipset, LAN/Wi-Fi, audio drivers)" }); }
            B("ASUS", "ASUS support", "https://www.asus.com/support/download-center/"); B("MICRO-STAR", "MSI support", "https://www.msi.com/support/download"); B("MSI", "MSI support", "https://www.msi.com/support/download");
            B("GIGABYTE", "GIGABYTE support", "https://www.gigabyte.com/Support"); B("ASROCK", "ASRock support", "https://www.asrock.com/support/index.asp");
            B("DELL", "Dell support", "https://www.dell.com/support/home"); B("HP", "HP support", "https://support.hp.com/drivers"); B("HEWLETT", "HP support", "https://support.hp.com/drivers");
            B("LENOVO", "Lenovo support", "https://support.lenovo.com/"); B("ACER", "Acer support", "https://www.acer.com/support"); B("SAMSUNG", "Samsung support", "https://www.samsung.com/support/");
            l.Add(new LinkItem { Title = "Windows Update - optional driver updates", Url = "ms-settings:windowsupdate-optionalupdates", Detail = "Drivers distributed and validated by Microsoft" });
            return l.GroupBy(x => x.Url).Select(g => g.First()).ToList();
        }
        public static void Open(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception ex) { Logger.Warn("open " + url + ": " + ex.Message); } }

        public static async Task<UpdateStatus> WindowsUpdateAsync()
        {
            var u = new UpdateStatus();
            using var d = await PS.JsonAsync(@"$o=[ordered]@{};
try{$s=New-Object -ComObject Microsoft.Update.Session; $r=$s.CreateUpdateSearcher().Search('IsInstalled=0 and IsHidden=0'); $o.pending=@($r.Updates|ForEach-Object{$_.Title}); $o.ok=$true}catch{$o.ok=$false;$o.err=$_.Exception.Message}
try{$h=Get-HotFix|Sort-Object InstalledOn -Descending|Select-Object -First 1; $o.last=if($h){$h.HotFixID+' ('+$h.InstalledOn.ToString('yyyy-MM-dd')+')'}else{''}}catch{}
$o.reboot=((Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired') -or (Test-Path 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\PendingFileRenameOperations'))
$o.svc=[string](Get-Service wuauserv).StartType+' / '+[string](Get-Service wuauserv).Status
$o|ConvertTo-Json -Compress", 240000);
            var e = PS.Items(d).FirstOrDefault(); if (e.ValueKind != System.Text.Json.JsonValueKind.Object) { u.Error = "Could not read Windows Update status."; return u; }
            u.Ok = e.Bool("ok"); u.Error = e.Str("err"); u.LastInstalled = e.Str("last"); u.RebootPending = e.Bool("reboot"); u.ServiceState = e.Str("svc");
            if (e.TryGetProperty("pending", out var p)) { if (p.ValueKind == System.Text.Json.JsonValueKind.Array) u.Pending = p.EnumerateArray().Select(x => x.GetString()).ToList(); else if (p.ValueKind == System.Text.Json.JsonValueKind.String) u.Pending.Add(p.GetString()); }
            return u;
        }
    }
}
