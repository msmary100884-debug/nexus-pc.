using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Threading.Tasks;
using Microsoft.Win32;
using PCControlCenter.Core;

namespace PCControlCenter.Services
{
    public class InfoItem { public string Group { get; set; } public string Name { get; set; } public string Value { get; set; } }

    public static class SystemService
    {
        public static string Reg(string key, string name, string def = "")
        {
            try { return Registry.GetValue(key, name, def)?.ToString() ?? def; } catch { return def; }
        }
        public static string WindowsVersionText()
        {
            string k = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            string prod = Reg(k, "ProductName"), disp = Reg(k, "DisplayVersion"), build = Reg(k, "CurrentBuildNumber"), ubr = Reg(k, "UBR");
            if (int.TryParse(build, out int b) && b >= 22000) prod = prod.Replace("Windows 10", "Windows 11");
            return $"{prod} {disp} (build {build}.{ubr})";
        }
        public static TimeSpan Uptime => TimeSpan.FromMilliseconds(Environment.TickCount64);

        static List<Dictionary<string, object>> Wmi(string query, string scope = @"root\cimv2")
        {
            var list = new List<Dictionary<string, object>>();
            try
            {
                using var s = new ManagementObjectSearcher(scope, query);
                foreach (ManagementObject o in s.Get()) { var d = new Dictionary<string, object>(); foreach (var p in o.Properties) d[p.Name] = p.Value; list.Add(d); }
            }
            catch (Exception ex) { Logger.Warn("WMI " + query + ": " + ex.Message); }
            return list;
        }
        static string S(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v != null ? v.ToString().Trim() : "";

        /// <summary>Full hardware + software inventory from WMI (works offline, no admin needed).</summary>
        public static Task<List<InfoItem>> InventoryAsync() => Task.Run(() =>
        {
            var r = new List<InfoItem>(); void A(string g, string n, string v) { if (!string.IsNullOrWhiteSpace(v)) r.Add(new InfoItem { Group = g, Name = n, Value = v }); }
            foreach (var o in Wmi("SELECT Caption,Version,BuildNumber,OSArchitecture,InstallDate,LastBootUpTime,RegisteredUser FROM Win32_OperatingSystem"))
            { A("Windows", "Edition", WindowsVersionText()); A("Windows", "Architecture", S(o, "OSArchitecture")); try { A("Windows", "Installed", ManagementDateTimeConverter.ToDateTime(S(o, "InstallDate")).ToString("yyyy-MM-dd")); A("Windows", "Last boot", ManagementDateTimeConverter.ToDateTime(S(o, "LastBootUpTime")).ToString("yyyy-MM-dd HH:mm")); } catch { } }
            foreach (var o in Wmi("SELECT Manufacturer,Model,SystemType,TotalPhysicalMemory,PCSystemType FROM Win32_ComputerSystem"))
            { A("System", "Computer", Environment.MachineName); A("System", "Manufacturer", S(o, "Manufacturer")); A("System", "Model", S(o, "Model")); A("System", "Type", S(o, "PCSystemType") == "2" ? "Laptop / mobile" : "Desktop"); }
            foreach (var o in Wmi("SELECT Manufacturer,Product,Version,SerialNumber FROM Win32_BaseBoard")) { A("Motherboard", "Manufacturer", S(o, "Manufacturer")); A("Motherboard", "Model", S(o, "Product")); A("Motherboard", "Version", S(o, "Version")); }
            foreach (var o in Wmi("SELECT Manufacturer,SMBIOSBIOSVersion,ReleaseDate FROM Win32_BIOS")) { A("BIOS", "Vendor", S(o, "Manufacturer")); A("BIOS", "Version", S(o, "SMBIOSBIOSVersion")); try { A("BIOS", "Date", ManagementDateTimeConverter.ToDateTime(S(o, "ReleaseDate")).ToString("yyyy-MM-dd")); } catch { } }
            foreach (var o in Wmi("SELECT Name,NumberOfCores,NumberOfLogicalProcessors,MaxClockSpeed,L2CacheSize,L3CacheSize,SocketDesignation FROM Win32_Processor"))
            { A("Processor", "Name", S(o, "Name")); A("Processor", "Cores / threads", S(o, "NumberOfCores") + " / " + S(o, "NumberOfLogicalProcessors")); A("Processor", "Max clock", S(o, "MaxClockSpeed") + " MHz"); A("Processor", "L3 cache", S(o, "L3CacheSize") + " KB"); A("Processor", "Socket", S(o, "SocketDesignation")); }
            int slot = 0;
            foreach (var o in Wmi("SELECT Manufacturer,PartNumber,Capacity,Speed,ConfiguredClockSpeed,DeviceLocator,SMBIOSMemoryType FROM Win32_PhysicalMemory"))
            { slot++; long cap = long.TryParse(S(o, "Capacity"), out var c) ? c : 0; A("Memory", "Module " + slot + " (" + S(o, "DeviceLocator") + ")", $"{Fmt.Bytes(cap)}  {S(o, "ConfiguredClockSpeed")} MHz  {S(o, "Manufacturer")} {S(o, "PartNumber")}"); }
            foreach (var o in Wmi("SELECT Name,DriverVersion,DriverDate,AdapterRAM,VideoProcessor,CurrentHorizontalResolution,CurrentVerticalResolution,CurrentRefreshRate FROM Win32_VideoController"))
            { A("Graphics", S(o, "Name"), "Driver " + S(o, "DriverVersion") + (S(o, "CurrentHorizontalResolution") != "" ? $"  |  {S(o, "CurrentHorizontalResolution")}x{S(o, "CurrentVerticalResolution")} @ {S(o, "CurrentRefreshRate")} Hz" : "")); }
            foreach (var o in Wmi("SELECT Model,Size,InterfaceType,MediaType,SerialNumber FROM Win32_DiskDrive")) { long sz = long.TryParse(S(o, "Size"), out var c) ? c : 0; A("Storage", S(o, "Model"), Fmt.Bytes(sz) + "  " + S(o, "InterfaceType")); }
            foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed)) A("Volumes", d.Name, $"{d.DriveFormat}  {Fmt.Bytes(d.TotalSize - d.AvailableFreeSpace)} used of {Fmt.Bytes(d.TotalSize)}");
            foreach (var o in Wmi("SELECT Name,MACAddress,Speed FROM Win32_NetworkAdapter WHERE PhysicalAdapter=True AND NetEnabled=True")) A("Network", S(o, "Name"), S(o, "MACAddress"));
            foreach (var o in Wmi("SELECT Name,Description FROM Win32_SoundDevice")) A("Audio", S(o, "Name"), "");
            foreach (var o in Wmi("SELECT Name,ScreenHeight,ScreenWidth FROM Win32_DesktopMonitor")) A("Display", S(o, "Name"), S(o, "ScreenWidth") + "x" + S(o, "ScreenHeight"));
            foreach (var o in Wmi("SELECT Name FROM Win32_Battery")) A("Battery", "Present", S(o, "Name"));
            return r;
        });

        public static Task<List<(string drive, double totalGb, double freeGb)>> DrivesAsync() => Task.Run(() =>
            DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed).Select(d => (d.Name, d.TotalSize / 1073741824.0, d.AvailableFreeSpace / 1073741824.0)).ToList());

        public static string BoardVendor() => Wmi("SELECT Manufacturer FROM Win32_BaseBoard").Select(o => S(o, "Manufacturer")).FirstOrDefault() ?? "";
        public static string SystemVendor() => Wmi("SELECT Manufacturer FROM Win32_ComputerSystem").Select(o => S(o, "Manufacturer")).FirstOrDefault() ?? "";
    }
}
