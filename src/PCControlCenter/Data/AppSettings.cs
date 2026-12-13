using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Win32;
using PCControlCenter.Core;

namespace PCControlCenter.Data
{
    /// <summary>Typed, persisted user settings.</summary>
    public class AppSettings : ObservableObject
    {
        public static AppSettings I { get; } = new AppSettings();
        string S(string def, [CallerMemberName] string k = null) => Db.GetSetting(k, def);
        bool B(bool def, [CallerMemberName] string k = null) => Db.GetSetting(k, def ? "1" : "0") == "1";
        int N(int def, [CallerMemberName] string k = null) => int.TryParse(Db.GetSetting(k, def.ToString()), out var v) ? v : def;
        void Put(string v, [CallerMemberName] string k = null) { Db.SetSetting(k, v); Raise(k); }

        public string Theme { get => S("Dark"); set => Put(value); }
        public string AccentHex { get => S("#2BE4FF"); set => Put(value); }
        public bool MinimizeToTray { get => B(true); set => Put(value ? "1" : "0"); }
        public bool Animations { get => B(true); set => Put(value ? "1" : "0"); }
        public bool StartMinimized { get => B(false); set => Put(value ? "1" : "0"); }
        public bool NotificationsEnabled { get => B(true); set => Put(value ? "1" : "0"); }
        public int MonitorIntervalMs { get => N(1000); set => Put(value.ToString()); }
        public int TempWarnC { get => N(88); set => Put(value.ToString()); }
        public int RamWarnPct { get => N(90); set => Put(value.ToString()); }
        public int DiskFreeWarnPct { get => N(10); set => Put(value.ToString()); }
        public bool ScanDownloads { get => B(false); set => Put(value ? "1" : "0"); }
        public bool BackgroundMonitoring { get => B(true); set => Put(value ? "1" : "0"); }
        public bool MaintenanceEnabled { get => B(false); set => Put(value ? "1" : "0"); }
        public string MaintenanceFrequency { get => S("Weekly"); set => Put(value); }   // Daily | Weekly
        public string MaintenanceTime { get => S("03:00"); set => Put(value); }
        public bool MaintQuickScan { get => B(true); set => Put(value ? "1" : "0"); }
        public bool MaintCleanup { get => B(true); set => Put(value ? "1" : "0"); }
        public string PerformanceProfile { get => S("Balanced"); set => Put(value); }  // Balanced | Gaming | Power saver

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public bool StartWithWindows
        {
            get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("PCControlCenter") != null; }
            set
            {
                using var k = Registry.CurrentUser.OpenSubKey(RunKey, true);
                if (value) k.SetValue("PCControlCenter", "\"" + Environment.ProcessPath + "\" --tray"); else k.DeleteValue("PCControlCenter", false);
                Raise();
            }
        }
    }
}
