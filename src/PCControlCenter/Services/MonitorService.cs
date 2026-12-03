using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using LibreHardwareMonitor.Hardware;
using PCControlCenter.Core;
using PCControlCenter.Data;

namespace PCControlCenter.Services
{
    public class FanReading { public string Name { get; set; } public double Value { get; set; } public string Unit { get; set; } }

    public class Snapshot
    {
        public double CpuMaxCore = double.NaN;
        public double CpuLoad = double.NaN, CpuTemp = double.NaN, CpuClock = double.NaN, CpuClockMax = double.NaN, CpuPower = double.NaN;
        public double GpuLoad = double.NaN, GpuTemp = double.NaN, GpuClock = double.NaN, GpuMemUsedMB = double.NaN, GpuMemTotalMB = double.NaN, GpuPower = double.NaN, GpuFan = double.NaN;
        public string CpuName = "CPU", GpuName = "GPU";
        public int PhysicalCores, LogicalCores;
        public double RamTotal, RamAvail, RamUsed, RamPct;
        public double DiskRead = double.NaN, DiskWrite = double.NaN, DiskActive = double.NaN;
        public double NetUp, NetDown;
        public List<FanReading> Fans = new List<FanReading>();
        public bool LhmOk;
        public static bool Has(double d) => !double.IsNaN(d);
    }

    /// <summary>Background hardware monitoring: LibreHardwareMonitor (sensors) + Windows performance counters/APIs. Never touches the UI thread.</summary>
    public class MonitorService
    {
        public static MonitorService I { get; } = new MonitorService();
        public event Action<Snapshot> Updated;
        public Snapshot Latest { get; private set; } = new Snapshot();
        public string SensorNote { get; private set; } = "";

        Computer _pc; PerformanceCounter _dr, _dw, _da;
        long _lastRx, _lastTx; DateTime _lastNet; CancellationTokenSource _cts;
        bool _wmiTempTried, _wmiTempOk; int _tick;
        string _cpuName; int _phys, _logical; double _maxClock;

        public void Start()
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();
            Task.Run(() => Loop(_cts.Token));
        }
        public void Stop() { _cts?.Cancel(); _cts = null; try { _pc?.Close(); } catch { } }

        void Init()
        {
            _logical = Environment.ProcessorCount;
            try
            {
                using var s = new ManagementObjectSearcher("SELECT Name,NumberOfCores,MaxClockSpeed FROM Win32_Processor");
                foreach (ManagementObject o in s.Get()) { _cpuName = (o["Name"] ?? "CPU").ToString().Trim(); _phys += Convert.ToInt32(o["NumberOfCores"] ?? 0); _maxClock = Math.Max(_maxClock, Convert.ToDouble(o["MaxClockSpeed"] ?? 0)); }
            }
            catch (Exception ex) { Logger.Warn("WMI cpu: " + ex.Message); }
            if (_phys == 0) _phys = _logical;
            try
            {
                _pc = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true, IsControllerEnabled = true, IsMemoryEnabled = false, IsStorageEnabled = false, IsNetworkEnabled = false };
                _pc.Open();
            }
            catch (Exception ex) { Logger.Warn("LibreHardwareMonitor open failed: " + ex.Message); _pc = null; }
            try
            {
                _dr = new PerformanceCounter("PhysicalDisk", "Disk Read Bytes/sec", "_Total");
                _dw = new PerformanceCounter("PhysicalDisk", "Disk Write Bytes/sec", "_Total");
                _da = new PerformanceCounter("PhysicalDisk", "% Disk Time", "_Total");
            }
            catch (Exception ex) { Logger.Warn("Disk counters unavailable: " + ex.Message); _dr = _dw = _da = null; }
            SensorNote = Admin.IsAdmin ? "" : "Run as administrator to unlock CPU temperature, power and fan sensors.";
        }

        async Task Loop(CancellationToken ct)
        {
            try { Init(); } catch (Exception ex) { Logger.Error("Monitor init", ex); }
            CpuTimes.Load();
            while (!ct.IsCancellationRequested)
            {
                try { var s = Read(); Latest = s; Updated?.Invoke(s); }
                catch (Exception ex) { Logger.Error("Monitor tick", ex); }
                try { await Task.Delay(Math.Max(500, AppSettings.I.MonitorIntervalMs), ct); } catch { break; }
            }
        }

        static IEnumerable<ISensor> All(IHardware h)
        {
            foreach (var s in h.Sensors) yield return s;
            foreach (var sh in h.SubHardware) foreach (var s in All(sh)) yield return s;
        }
        static double? Val(IEnumerable<ISensor> ss, SensorType t, params string[] nameParts)
        {
            foreach (var part in nameParts)
            {
                var m = ss.FirstOrDefault(x => x.SensorType == t && x.Value.HasValue && x.Name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0);
                if (m != null) return m.Value;
            }
            return null;
        }

        Snapshot Read()
        {
            var s = new Snapshot { CpuName = _cpuName ?? "CPU", PhysicalCores = _phys, LogicalCores = _logical, CpuClockMax = _maxClock };
            var (tot, avail, load) = Native.Memory(); s.RamTotal = tot; s.RamAvail = avail; s.RamUsed = tot - avail; s.RamPct = load;
            s.CpuLoad = CpuTimes.Load();

            if (_pc != null)
            {
                try
                {
                    foreach (var hw in _pc.Hardware) { hw.Update(); foreach (var sh in hw.SubHardware) sh.Update(); }
                    s.LhmOk = true;
                    var cpu = _pc.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
                    if (cpu != null)
                    {
                        var ss = All(cpu).ToList(); s.CpuName = cpu.Name;
                        double? l = Val(ss, SensorType.Load, "CPU Total"); if (l.HasValue && double.IsNaN(s.CpuLoad)) s.CpuLoad = l.Value;
                        double? t = Val(ss, SensorType.Temperature, "Package", "Tctl", "Tdie", "Core Max", "CPU");
                        if (!t.HasValue) { var temps = ss.Where(x => x.SensorType == SensorType.Temperature && x.Value.HasValue).Select(x => (double)x.Value.Value).ToList(); if (temps.Count > 0) t = temps.Max(); }
                        if (t.HasValue && t.Value > 0) s.CpuTemp = t.Value;
                        var clocks = ss.Where(x => x.SensorType == SensorType.Clock && x.Value.HasValue && x.Name.StartsWith("Core", StringComparison.OrdinalIgnoreCase) && x.Name.IndexOf("Bus", StringComparison.OrdinalIgnoreCase) < 0).Select(x => (double)x.Value.Value).ToList();
                        if (clocks.Count > 0) s.CpuClock = clocks.Average();
                        double? p = Val(ss, SensorType.Power, "Package"); if (p.HasValue) s.CpuPower = p.Value;
                        var cl = ss.Where(x => x.SensorType == SensorType.Load && x.Value.HasValue && x.Name.StartsWith("CPU Core #", StringComparison.OrdinalIgnoreCase)).Select(x => (double)x.Value.Value).ToList();
                        if (cl.Count > 0) s.CpuMaxCore = cl.Max();
                    }
                    var gpu = _pc.Hardware.Where(h => h.HardwareType == HardwareType.GpuNvidia || h.HardwareType == HardwareType.GpuAmd).FirstOrDefault()
                              ?? _pc.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.GpuIntel);
                    if (gpu != null)
                    {
                        var ss = All(gpu).ToList(); s.GpuName = gpu.Name;
                        s.GpuLoad = Val(ss, SensorType.Load, "GPU Core", "D3D 3D") ?? (ss.Any(x => x.SensorType == SensorType.Load && x.Value.HasValue) ? ss.Where(x => x.SensorType == SensorType.Load && x.Value.HasValue).Max(x => x.Value.Value) : double.NaN);
                        s.GpuTemp = Val(ss, SensorType.Temperature, "GPU Core", "GPU") ?? double.NaN;
                        s.GpuClock = Val(ss, SensorType.Clock, "GPU Core", "Core") ?? double.NaN;
                        s.GpuMemUsedMB = Val(ss, SensorType.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used") ?? double.NaN;
                        s.GpuMemTotalMB = Val(ss, SensorType.SmallData, "GPU Memory Total") ?? double.NaN;
                        s.GpuPower = Val(ss, SensorType.Power, "GPU Package", "GPU Power", "Package", "") ?? double.NaN;
                        s.GpuFan = Val(ss, SensorType.Fan, "GPU Fan", "Fan") ?? Val(ss, SensorType.Control, "GPU Fan") ?? double.NaN;
                    }
                    foreach (var hw in _pc.Hardware.Where(h => h.HardwareType == HardwareType.Motherboard || h.HardwareType == HardwareType.SuperIO || h.HardwareType == HardwareType.Cooler || h.HardwareType == HardwareType.EmbeddedController))
                        foreach (var f in All(hw).Where(x => x.SensorType == SensorType.Fan && x.Value.HasValue && x.Value.Value > 0))
                            s.Fans.Add(new FanReading { Name = f.Name, Value = f.Value.Value, Unit = "RPM" });
                    if (gpu != null && Snapshot.Has(s.GpuFan)) s.Fans.Add(new FanReading { Name = "GPU Fan", Value = s.GpuFan, Unit = s.GpuFan > 150 ? "RPM" : "%" });
                }
                catch (Exception ex) { Logger.Warn("Sensor read: " + ex.Message); }
            }

            // Fallback temperature through ACPI thermal zone (needs admin on most PCs; clearly an approximation)
            if (!Snapshot.Has(s.CpuTemp) && Admin.IsAdmin && (!_wmiTempTried || _wmiTempOk) && _tick % 3 == 0)
            {
                _wmiTempTried = true;
                try
                {
                    using var q = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
                    var temps = new List<double>(); foreach (ManagementObject o in q.Get()) temps.Add(Convert.ToDouble(o["CurrentTemperature"]) / 10.0 - 273.15);
                    if (temps.Count > 0) { s.CpuTemp = temps.Max(); _wmiTempOk = true; } else _wmiTempOk = false;
                }
                catch { _wmiTempOk = false; }
            }
            else if (!Snapshot.Has(s.CpuTemp) && _wmiTempOk && Snapshot.Has(Latest.CpuTemp)) s.CpuTemp = Latest.CpuTemp;
            _tick++;

            try { if (_dr != null) { s.DiskRead = _dr.NextValue(); s.DiskWrite = _dw.NextValue(); s.DiskActive = Math.Min(100, _da.NextValue()); } } catch { }

            try
            {
                long rx = 0, tx = 0;
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    var st = ni.GetIPv4Statistics(); rx += st.BytesReceived; tx += st.BytesSent;
                }
                var now = DateTime.UtcNow;
                if (_lastNet != default) { double dt = (now - _lastNet).TotalSeconds; if (dt > 0 && rx >= _lastRx && tx >= _lastTx) { s.NetDown = (rx - _lastRx) / dt; s.NetUp = (tx - _lastTx) / dt; } }
                _lastRx = rx; _lastTx = tx; _lastNet = now;
            }
            catch { }
            return s;
        }
    }
}
