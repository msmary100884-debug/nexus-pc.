using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using PCControlCenter.Core;
using PCControlCenter.Data;

namespace PCControlCenter.Services
{
    public class AdapterInfo { public string Name { get; set; } public string Description { get; set; } public string Type { get; set; } public string Status { get; set; } public string Mac { get; set; } public string Ip { get; set; } public string Gateway { get; set; } public string Dns { get; set; } public string Speed { get; set; } }
    public class DnsResult { public string Name { get; set; } public string Server { get; set; } public double Ms { get; set; } public string Text => Ms < 0 ? "failed" : Ms.ToString("0") + " ms"; }
    public class PingStats { public double Avg, Min, Max, Jitter, LossPct; public int Sent, Received; }

    public static class NetworkService
    {
        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };

        public static List<AdapterInfo> Adapters() => NetworkInterface.GetAllNetworkInterfaces().Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel).Select(n =>
        {
            var ip = n.GetIPProperties();
            return new AdapterInfo { Name = n.Name, Description = n.Description, Type = n.NetworkInterfaceType.ToString(), Status = n.OperationalStatus.ToString(), Mac = string.Join("-", n.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2"))),
                Ip = string.Join(", ", ip.UnicastAddresses.Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Select(a => a.Address.ToString())), Gateway = string.Join(", ", ip.GatewayAddresses.Select(g => g.Address.ToString()).Where(a => a != "0.0.0.0")),
                Dns = string.Join(", ", ip.DnsAddresses.Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Select(a => a.ToString())), Speed = n.Speed > 0 ? (n.Speed / 1_000_000) + " Mbps" : "" };
        }).OrderByDescending(a => a.Status == "Up").ToList();

        public static string DefaultGateway() => NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up).SelectMany(n => n.GetIPProperties().GatewayAddresses).Select(g => g.Address.ToString()).FirstOrDefault(a => a != "0.0.0.0" && !a.Contains(":"));

        public static async Task<PingStats> PingAsync(string host, int count, int timeoutMs, CancellationToken ct, IProgress<double> prog = null)
        {
            var times = new List<double>(); int sent = 0;
            using var p = new Ping();
            for (int i = 0; i < count && !ct.IsCancellationRequested; i++)
            {
                sent++;
                try { var r = await p.SendPingAsync(host, timeoutMs); if (r.Status == IPStatus.Success) times.Add(r.RoundtripTime); } catch { }
                prog?.Report((i + 1) * 100.0 / count); await Task.Delay(150, CancellationToken.None);
            }
            double jit = 0; for (int i = 1; i < times.Count; i++) jit += Math.Abs(times[i] - times[i - 1]); if (times.Count > 1) jit /= times.Count - 1;
            return new PingStats { Sent = sent, Received = times.Count, LossPct = sent == 0 ? 0 : (sent - times.Count) * 100.0 / sent, Avg = times.Count > 0 ? times.Average() : -1, Min = times.Count > 0 ? times.Min() : -1, Max = times.Count > 0 ? times.Max() : -1, Jitter = jit };
        }

        // Speed test uses Cloudflare's public speed endpoints: free, no account, no API key. Requires internet by nature.
        public static async Task<double> DownloadMbpsAsync(IProgress<double> live, CancellationToken ct, int seconds = 8)
        {
            var sw = Stopwatch.StartNew(); long total = 0; var buf = new byte[81920];
            while (sw.Elapsed.TotalSeconds < seconds && !ct.IsCancellationRequested)
            {
                using var resp = await Http.GetAsync("https://speed.cloudflare.com/__down?bytes=25000000", HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode(); using var s = await resp.Content.ReadAsStreamAsync(ct); int n;
                while (sw.Elapsed.TotalSeconds < seconds && (n = await s.ReadAsync(buf, 0, buf.Length, ct)) > 0) { total += n; live?.Report(total * 8 / 1e6 / Math.Max(0.2, sw.Elapsed.TotalSeconds)); }
            }
            return total * 8 / 1e6 / Math.Max(0.2, sw.Elapsed.TotalSeconds);
        }
        public static async Task<double> UploadMbpsAsync(IProgress<double> live, CancellationToken ct, int seconds = 6)
        {
            var sw = Stopwatch.StartNew(); long total = 0; var data = new byte[4_000_000]; new Random(1).NextBytes(data);
            while (sw.Elapsed.TotalSeconds < seconds && !ct.IsCancellationRequested)
            {
                using var content = new ByteArrayContent(data); using var resp = await Http.PostAsync("https://speed.cloudflare.com/__up", content, ct);
                resp.EnsureSuccessStatusCode(); total += data.Length; live?.Report(total * 8 / 1e6 / Math.Max(0.2, sw.Elapsed.TotalSeconds));
            }
            return total * 8 / 1e6 / Math.Max(0.2, sw.Elapsed.TotalSeconds);
        }

        public static async Task<List<DnsResult>> DnsBenchmarkAsync()
        {
            string script = @"$t=@(@('Your current DNS',''),@('Cloudflare','1.1.1.1'),@('Google','8.8.8.8'),@('Quad9','9.9.9.9'),@('OpenDNS','208.67.222.222'))
$r=foreach($x in $t){ $ms=@(); 1..4|%{ $n='example'+(Get-Random)+'.com'; try{ $sw=[Diagnostics.Stopwatch]::StartNew(); if($x[1]){Resolve-DnsName -Name 'www.microsoft.com' -Server $x[1] -DnsOnly -NoHostsFile -QuickTimeout -ErrorAction Stop|Out-Null}else{Resolve-DnsName -Name 'www.microsoft.com' -DnsOnly -NoHostsFile -QuickTimeout -ErrorAction Stop|Out-Null}; $sw.Stop(); $ms+=$sw.Elapsed.TotalMilliseconds }catch{} }
 [pscustomobject]@{n=$x[0];s=$x[1];ms=if($ms.Count){($ms|Measure-Object -Average).Average}else{-1}} }
ConvertTo-Json -InputObject @($r) -Compress";
            using var d = await PS.JsonAsync(script, 120000);
            return PS.Items(d).Select(e => new DnsResult { Name = e.Str("n"), Server = e.Str("s"), Ms = e.Num("ms") }).ToList();
        }

        public static async Task<(bool ok, string msg)> SetDnsAsync(string alias, string[] servers)
        {
            if (!Admin.IsAdmin) return (false, "Administrator rights are required to change DNS.");
            var cur = Adapters().FirstOrDefault(a => a.Name == alias); string old = cur == null || string.IsNullOrEmpty(cur.Dns) ? "DHCP" : cur.Dns.Replace(" ", "");
            var (code, _, err) = await PS.RunAsync($"Set-DnsClientServerAddress -InterfaceAlias {PS.Q(alias)} -ServerAddresses ({string.Join(",", servers.Select(PS.Q))}) -ErrorAction Stop; Clear-DnsClientCache");
            if (code != 0) return (false, err);
            await Task.Delay(800); var now = Adapters().FirstOrDefault(a => a.Name == alias);
            if (now == null || !servers.All(s => now.Dns.Contains(s))) return (false, "DNS servers did not change as expected.");
            Db.AddChange("dns", "adapter", alias, old, string.Join(",", servers)); Db.AddHistory("Network", "DNS for " + alias + " set to " + string.Join(", ", servers), "was: " + old);
            return (true, "DNS changed and verified. Undo it from Change History.");
        }

        public static async Task<string> WifiAsync() => await Cmd.CaptureAsync(Cmd.Sys("netsh.exe"), "wlan", "show", "interfaces");
        public static async Task<(string ssid, int signal, string radio, string rate)?> WifiInfoAsync()
        {
            string o = await WifiAsync(); if (!o.Contains("SSID")) return null;
            string G(string key) { var m = Regex.Match(o, @"^\s*" + key + @"\s*:\s*(.+)$", RegexOptions.Multiline); return m.Success ? m.Groups[1].Value.Trim() : ""; }
            int.TryParse(G("Signal").TrimEnd('%'), out int sig); return (G("SSID"), sig, G("Radio type"), G("Receive rate \\(Mbps\\)"));
        }

        public static async Task<string> FlushDnsAsync() { var sb = new System.Text.StringBuilder(); int c = await Cmd.RunAsync(Cmd.Sys("ipconfig.exe"), new[] { "/flushdns" }, l => sb.AppendLine(l)); return c == 0 ? "DNS resolver cache flushed." : "ipconfig failed: " + sb; }

        /// <summary>Layered troubleshooting: adapter -> gateway -> internet IP -> DNS -> HTTPS.</summary>
        public static async Task<List<(string step, bool ok, string detail)>> TroubleshootAsync()
        {
            var r = new List<(string, bool, string)>(); var up = Adapters().Where(a => a.Status == "Up" && a.Ip != "").ToList();
            r.Add(("Network adapter connected", up.Count > 0, up.Count > 0 ? up[0].Name + " (" + up[0].Ip + ")" : "No active adapter with an IP address. Check cable / Wi-Fi."));
            if (up.Count == 0) return r;
            string gw = DefaultGateway();
            if (gw != null) { var g = await PingAsync(gw, 4, 1500, default); r.Add(("Router / gateway reachable", g.Received > 0, g.Received > 0 ? $"{gw}: {g.Avg:0} ms avg, {g.LossPct:0}% loss" : gw + " did not answer. Restart your router or check the cable/Wi-Fi.")); }
            var ip = await PingAsync("1.1.1.1", 4, 2000, default); r.Add(("Internet reachable (by IP)", ip.Received > 0, ip.Received > 0 ? $"1.1.1.1: {ip.Avg:0} ms, {ip.LossPct:0}% loss" : "Router works but the internet does not answer - likely an ISP/modem issue."));
            bool dns = false; string dd = ""; try { var sw = Stopwatch.StartNew(); var h = await System.Net.Dns.GetHostAddressesAsync("www.microsoft.com"); dns = h.Length > 0; dd = sw.ElapsedMilliseconds + " ms"; } catch (Exception ex) { dd = ex.Message; }
            r.Add(("DNS resolution works", dns, dns ? "Resolved in " + dd : "Cannot resolve names. Try 'Flush DNS' or switch to Cloudflare/Google DNS."));
            bool web = false; string wd = ""; try { using var rs = await Http.GetAsync("https://www.msftconnecttest.com/connecttest.txt"); web = rs.IsSuccessStatusCode; wd = "HTTP " + (int)rs.StatusCode; } catch (Exception ex) { wd = ex.Message; }
            r.Add(("Web traffic (HTTPS) works", web, wd)); return r;
        }

        /// <summary>Flush DNS, reset Winsock & IP stack (needs admin + restart), restart adapters. Caller must confirm first.</summary>
        public static async Task<string> ResetAsync(Action<string> log)
        {
            if (!Admin.IsAdmin) return "Administrator rights are required.";
            await Cmd.RunAsync(Cmd.Sys("ipconfig.exe"), new[] { "/flushdns" }, log);
            int a = await Cmd.RunAsync(Cmd.Sys("netsh.exe"), new[] { "winsock", "reset" }, log);
            int b = await Cmd.RunAsync(Cmd.Sys("netsh.exe"), new[] { "int", "ip", "reset" }, log);
            var (c, _, err) = await PS.RunAsync("Get-NetAdapter -Physical | Where-Object Status -eq 'Up' | Restart-NetAdapter -Confirm:$false -ErrorAction Stop", 60000);
            Db.AddHistory("Network", "Network reset", $"winsock={a} ip={b} adapter={c}");
            return (a == 0 && b == 0 && c == 0) ? "Network stack reset. Restart Windows to finish applying Winsock/IP changes." : "Reset finished with warnings (winsock " + a + ", ip " + b + ", adapters " + c + "). " + err;
        }
    }
}
