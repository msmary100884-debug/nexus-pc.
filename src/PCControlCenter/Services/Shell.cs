using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PCControlCenter.Core;

namespace PCControlCenter.Services
{
    /// <summary>Runs fixed, app-authored PowerShell scripts. User values are always passed through Q() (quoted literal) - never concatenated raw.</summary>
    public static class PS
    {
        static readonly string Exe = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        public static string Q(string s) => "'" + (s ?? "").Replace("'", "''") + "'";

        public static async Task<(int code, string output, string error)> RunAsync(string script, int timeoutMs = 120000, CancellationToken ct = default)
        {
            string full = "$ProgressPreference='SilentlyContinue';[Console]::OutputEncoding=[Text.Encoding]::UTF8;" + script;
            string enc = Convert.ToBase64String(Encoding.Unicode.GetBytes(full));
            var psi = new ProcessStartInfo(Exe, "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + enc)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
            using var p = new Process { StartInfo = psi };
            var so = new StringBuilder(); var se = new StringBuilder();
            p.OutputDataReceived += (s, e) => { if (e.Data != null) so.AppendLine(e.Data); };
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) se.AppendLine(e.Data); };
            p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(timeoutMs);
            try { await p.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException) { try { p.Kill(true); } catch { } return (-1, so.ToString(), "Timed out or cancelled"); }
            return (p.ExitCode, so.ToString().Trim(), se.ToString().Trim());
        }

        /// <summary>Runs a script that ends in ConvertTo-Json. Returns null on failure (error is logged).</summary>
        public static async Task<JsonDocument> JsonAsync(string script, int timeoutMs = 120000)
        {
            var (code, o, e) = await RunAsync(script, timeoutMs);
            if (string.IsNullOrWhiteSpace(o)) { if (code != 0 || e.Length > 0) Logger.Warn("PS json failed: " + e); return null; }
            try { return JsonDocument.Parse(o); } catch (Exception ex) { Logger.Warn("PS json parse: " + ex.Message + " | " + o.Substring(0, Math.Min(200, o.Length))); return null; }
        }
        public static IEnumerable<JsonElement> Items(JsonDocument d)
        {
            if (d == null) yield break;
            var r = d.RootElement;
            if (r.ValueKind == JsonValueKind.Array) { foreach (var x in r.EnumerateArray()) yield return x; }
            else if (r.ValueKind == JsonValueKind.Object) yield return r;
        }
        public static string Str(this JsonElement e, string name)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return "";
            return v.ValueKind == JsonValueKind.Null ? "" : v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString();
        }
        public static double Num(this JsonElement e, string name)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return 0;
            if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
            return double.TryParse(v.ToString(), out var d) ? d : 0;
        }
        public static bool Bool(this JsonElement e, string name)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return false;
            return v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.String && v.GetString().Equals("true", StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>Runs a console tool without a shell (argument list, no injection) and streams its output.</summary>
    public static class Cmd
    {
        public static async Task<int> RunAsync(string file, string[] args, Action<string> onLine = null, CancellationToken ct = default, Encoding enc = null, int timeoutMs = 3600000)
        {
            var psi = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = enc ?? Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage) };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = new Process { StartInfo = psi };
            p.OutputDataReceived += (s, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) onLine?.Invoke(e.Data.Replace("\0", "")); };
            p.ErrorDataReceived += (s, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) onLine?.Invoke(e.Data.Replace("\0", "")); };
            try { p.Start(); } catch (Exception ex) { onLine?.Invoke("Could not start " + file + ": " + ex.Message); return -1; }
            p.BeginOutputReadLine(); p.BeginErrorReadLine();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(timeoutMs);
            try { await p.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException) { try { p.Kill(true); } catch { } onLine?.Invoke("Cancelled."); return -2; }
            return p.ExitCode;
        }
        public static string Sys(string exe) => Path.Combine(Environment.SystemDirectory, exe);
        public static async Task<string> CaptureAsync(string file, params string[] args)
        {
            var sb = new StringBuilder(); await RunAsync(file, args, l => sb.AppendLine(l)); return sb.ToString();
        }
    }
}
