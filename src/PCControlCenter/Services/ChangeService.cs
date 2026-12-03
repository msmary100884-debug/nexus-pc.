using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;
using PCControlCenter.Core;
using PCControlCenter.Data;

namespace PCControlCenter.Services
{
    /// <summary>Every registry/power/DNS tweak the app makes is journaled (old value) so it can be undone, and verified by reading it back.</summary>
    public static class ChangeService
    {
        static RegistryKey Root(string hive) => hive == "HKLM" ? Registry.LocalMachine : Registry.CurrentUser;

        public static object ReadReg(string hive, string path, string name)
        {
            try { using var k = Root(hive).OpenSubKey(path); return k?.GetValue(name); } catch { return null; }
        }

        /// <summary>Sets a DWORD, journals the old value, then re-reads to verify. Returns (success, message).</summary>
        public static (bool ok, string msg) SetDword(string hive, string path, string name, int value, string why)
        {
            try
            {
                if (hive == "HKLM" && !Admin.IsAdmin) return (false, "Administrator rights are required to change this setting.");
                var old = ReadReg(hive, path, name);
                using (var k = Root(hive).CreateSubKey(path, true)) k.SetValue(name, value, RegistryValueKind.DWord);
                var now = ReadReg(hive, path, name);
                if (now == null || Convert.ToInt32(now) != value) return (false, "Windows did not accept the change (value read back differently).");
                Db.AddChange("registry", hive + "|" + path, name, old == null ? null : Convert.ToString(old), value.ToString());
                Db.AddHistory("Change", why, hive + "\\" + path + "\\" + name + " : " + (old ?? "(not set)") + " -> " + value);
                Logger.Info($"Registry {hive}\\{path}\\{name} {old}->{value}");
                return (true, "Applied and verified.");
            }
            catch (Exception ex) { Logger.Error("SetDword", ex); return (false, ex.Message); }
        }

        public static async Task<(bool ok, string msg)> SetPowerPlanAsync(string guid, string why)
        {
            var (c0, cur, _) = await PS.RunAsync("(powercfg /getactivescheme)");
            string oldGuid = System.Text.RegularExpressions.Regex.Match(cur ?? "", "[0-9a-fA-F-]{36}").Value;
            var (code, _, err) = await PS.RunAsync("powercfg /setactive " + guid);
            if (code != 0) return (false, "powercfg failed: " + err);
            var (_, after, _) = await PS.RunAsync("(powercfg /getactivescheme)");
            if (!after.Contains(guid, StringComparison.OrdinalIgnoreCase)) return (false, "Power plan did not change.");
            Db.AddChange("powerplan", "powercfg", "active scheme", oldGuid, guid); Db.AddHistory("Change", why, oldGuid + " -> " + guid);
            return (true, "Power plan switched and verified.");
        }

        public static async Task<(bool ok, string msg)> UndoAsync(ChangeRow c)
        {
            try
            {
                if (c.Undone) return (false, "Already undone.");
                if (c.Kind == "registry")
                {
                    var parts = c.Target.Split('|'); string hive = parts[0], path = parts[1];
                    if (hive == "HKLM" && !Admin.IsAdmin) return (false, "Administrator rights are required to undo this change.");
                    using var k = Root(hive).CreateSubKey(path, true);
                    if (c.OldValue == null) k.DeleteValue(c.Name, false); else k.SetValue(c.Name, int.Parse(c.OldValue), RegistryValueKind.DWord);
                }
                else if (c.Kind == "powerplan") { var (code, _, err) = await PS.RunAsync("powercfg /setactive " + c.OldValue); if (code != 0) return (false, err); }
                else if (c.Kind == "dns") { var (code, _, err) = await PS.RunAsync(c.OldValue == "DHCP" ? $"Set-DnsClientServerAddress -InterfaceAlias {PS.Q(c.Name)} -ResetServerAddresses" : $"Set-DnsClientServerAddress -InterfaceAlias {PS.Q(c.Name)} -ServerAddresses ({string.Join(",", c.OldValue.Split(',').Select(PS.Q))})"); if (code != 0) return (false, err); }
                else if (c.Kind == "service") { var (code, _, err) = await PS.RunAsync($"Set-Service -Name {PS.Q(c.Name)} -StartupType {PS.Q(c.OldValue)}"); if (code != 0) return (false, err); }
                else return (false, "This change type cannot be undone automatically.");
                Db.MarkUndone(c.Id); Db.AddHistory("Undo", "Reverted: " + c.Name, c.Target); return (true, "Reverted.");
            }
            catch (Exception ex) { return (false, ex.Message); }
        }
    }

    public class RestorePoint { public int Seq { get; set; } public string Description { get; set; } public string Created { get; set; } public string Type { get; set; } }

    public static class RestoreService
    {
        public static async Task<List<RestorePoint>> ListAsync()
        {
            using var d = await PS.JsonAsync("$r=Get-ComputerRestorePoint -ErrorAction SilentlyContinue | ForEach-Object { [pscustomobject]@{Seq=$_.SequenceNumber;Description=$_.Description;Created=[Management.ManagementDateTimeConverter]::ToDateTime($_.CreationTime).ToString('yyyy-MM-dd HH:mm');Type=$_.RestorePointType} }; ConvertTo-Json -InputObject @($r) -Compress");
            return PS.Items(d).Where(e => e.Str("Description") != "").Select(e => new RestorePoint { Seq = (int)e.Num("Seq"), Description = e.Str("Description"), Created = e.Str("Created"), Type = e.Str("Type") }).OrderByDescending(r => r.Seq).ToList();
        }
        /// <summary>Creates a system restore point. Needs admin and System Protection enabled; Windows allows one per 24h by default.</summary>
        public static async Task<(bool ok, string msg)> CreateAsync(string desc)
        {
            if (!Admin.IsAdmin) return (false, "Creating a restore point needs administrator rights.");
            var (code, _, err) = await PS.RunAsync("Enable-ComputerRestore -Drive $env:SystemDrive -ErrorAction SilentlyContinue; Checkpoint-Computer -Description " + PS.Q(desc) + " -RestorePointType MODIFY_SETTINGS -ErrorAction Stop", 180000);
            if (code != 0) return (false, string.IsNullOrWhiteSpace(err) ? "Windows refused to create a restore point." : err.Split('\n')[0].Trim());
            var list = await ListAsync();
            bool found = list.Any(r => r.Description == desc);
            return found ? (true, "Restore point created.") : (false, "Windows reported no error but the restore point was not found (Windows limits automatic restore points to one per 24 hours).");
        }
        public static void OpenRestoreUi() { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Cmd.Sys("rstrui.exe")) { UseShellExecute = true }); } catch (Exception ex) { Logger.Warn(ex.Message); } }
        public static void OpenProtectionSettings() { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Cmd.Sys("SystemPropertiesProtection.exe")) { UseShellExecute = true }); } catch { } }
    }
}
