using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;
using Microsoft.Win32;
using PCControlCenter.Core;
using PCControlCenter.Data;

namespace PCControlCenter.Services
{
    public class GameInfo : ObservableObject
    {
        public string Name { get; set; } public string Launcher { get; set; } public string InstallDir { get; set; }
        bool _run; public bool Running { get => _run; set { Set(ref _run, value); Raise(nameof(State)); } }
        public string State => Running ? "Running" : "";
    }
    public class GameProfile
    {
        public bool BoostPriority { get; set; } = true;
        public bool HighPerformancePower { get; set; } = false;
        public bool ShowOverlay { get; set; } = true;
        public bool MonitorFps { get; set; } = true;
        public List<string> CloseApps { get; set; } = new List<string>();   // process names the user explicitly chose; closed gracefully only
    }

    public static class GameService
    {
        public static Task<List<GameInfo>> DetectAsync() => Task.Run(() =>
        {
            var games = new List<GameInfo>();
            try
            {
                string steam = (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string)?.Replace('/', '\\');
                if (steam != null && Directory.Exists(steam))
                {
                    var libs = new List<string> { steam }; string vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
                    if (File.Exists(vdf)) foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"")) libs.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
                    foreach (var lib in libs.Distinct().Where(Directory.Exists))
                    {
                        string apps = Path.Combine(lib, "steamapps"); if (!Directory.Exists(apps)) continue;
                        foreach (var f in Directory.GetFiles(apps, "appmanifest_*.acf"))
                        {
                            try
                            {
                                string t = File.ReadAllText(f); var n = Regex.Match(t, "\"name\"\\s+\"([^\"]+)\""); var d = Regex.Match(t, "\"installdir\"\\s+\"([^\"]+)\""); if (!n.Success || !d.Success) continue;
                                string name = n.Groups[1].Value; if (name.StartsWith("Steamworks") || name.StartsWith("Proton") || name.StartsWith("Steam Linux")) continue;
                                string dir = Path.Combine(apps, "common", d.Groups[1].Value); if (Directory.Exists(dir)) games.Add(new GameInfo { Name = name, Launcher = "Steam", InstallDir = dir });
                            }
                            catch { }
                        }
                    }
                }
            }
            catch (Exception ex) { Logger.Warn("steam: " + ex.Message); }
            try
            {
                string man = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
                if (Directory.Exists(man)) foreach (var f in Directory.GetFiles(man, "*.item")) { try { using var d = JsonDocument.Parse(File.ReadAllText(f)); var r = d.RootElement; string n = r.GetProperty("DisplayName").GetString(), loc = r.GetProperty("InstallLocation").GetString(); if (Directory.Exists(loc)) games.Add(new GameInfo { Name = n, Launcher = "Epic Games", InstallDir = loc }); } catch { } }
            }
            catch { }
            try
            {
                using var g = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
                if (g != null) foreach (var s in g.GetSubKeyNames()) { using var k = g.OpenSubKey(s); string n = k?.GetValue("gameName") as string, p = k?.GetValue("path") as string; if (n != null && p != null && Directory.Exists(p)) games.Add(new GameInfo { Name = n, Launcher = "GOG", InstallDir = p }); }
            }
            catch { }
            try
            {
                foreach (var dr in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed)) { string xb = Path.Combine(dr.Name, "XboxGames"); if (Directory.Exists(xb)) foreach (var d in Directory.GetDirectories(xb)) games.Add(new GameInfo { Name = Path.GetFileName(d), Launcher = "Xbox app", InstallDir = d }); }
            }
            catch { }
            return games.GroupBy(g => g.InstallDir.ToLowerInvariant()).Select(g => g.First()).OrderBy(g => g.Name).ToList();
        });

        public static GameProfile Profile(string game) { try { var j = Db.GetGameProfile(game); return j == null ? new GameProfile() : JsonSerializer.Deserialize<GameProfile>(j) ?? new GameProfile(); } catch { return new GameProfile(); } }
        public static void SaveProfile(string game, GameProfile p) => Db.SetGameProfile(game, JsonSerializer.Serialize(p));

        /// <summary>Returns the running game processes (matched by install folder), if any.</summary>
        public static Dictionary<GameInfo, Process> FindRunning(IEnumerable<GameInfo> games)
        {
            var res = new Dictionary<GameInfo, Process>(); var list = games.ToList(); if (list.Count == 0) return res;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    string path = Native.ProcessPath(p.Id); if (path == null) { p.Dispose(); continue; }
                    var g = list.FirstOrDefault(x => path.StartsWith(x.InstallDir + "\\", StringComparison.OrdinalIgnoreCase));
                    if (g != null && !res.ContainsKey(g)) res[g] = p; else p.Dispose();
                }
                catch { p.Dispose(); }
            }
            return res;
        }

        public static string SetPriority(Process p, ProcessPriorityClass pc)
        {
            try { p.PriorityClass = pc; p.Refresh(); return p.PriorityClass == pc ? "Process priority set to " + pc : "Priority change was not accepted by Windows."; }
            catch (Exception ex) { return "Could not change priority: " + ex.Message; }
        }
        public static string Bottleneck(Snapshot s)
        {
            if (Snapshot.Has(s.GpuLoad) && s.GpuLoad >= 95) return "GPU-bound (GPU ~" + s.GpuLoad.ToString("0") + "%) - lowering graphics settings/resolution raises FPS.";
            double cpu = Snapshot.Has(s.CpuMaxCore) ? Math.Max(s.CpuMaxCore, s.CpuLoad) : s.CpuLoad;
            if (Snapshot.Has(cpu) && cpu >= 90 && (!Snapshot.Has(s.GpuLoad) || s.GpuLoad < 85)) return "CPU-bound (a CPU core is ~" + cpu.ToString("0") + "% while GPU is " + (Snapshot.Has(s.GpuLoad) ? s.GpuLoad.ToString("0") + "%" : "n/a") + ") - lowering CPU-heavy settings (view distance, crowds, physics) helps.";
            if (Snapshot.Has(s.GpuLoad) && s.GpuLoad < 60 && Snapshot.Has(cpu) && cpu < 70) return "No hardware bottleneck detected - the game may be using a frame cap/VSync, or is limited by the engine or storage.";
            return "Balanced load - no clear bottleneck.";
        }
    }

    public class FpsSample { public int Pid; public double Fps, FrameMs, Low1Fps; }

    /// <summary>Real FPS/frame-time from Windows ETW Present events (same source PresentMon uses). Needs administrator rights.
    /// Covers DirectX 9/10/11/12 titles; Vulkan/OpenGL-only games are not reported.</summary>
    public class FpsMonitor : IDisposable
    {
        TraceEventSession _s; readonly ConcurrentDictionary<int, ConcurrentQueue<double>> _frames = new ConcurrentDictionary<int, ConcurrentQueue<double>>();
        public string Error { get; private set; }
        public bool Running => _s != null;

        public bool Start()
        {
            if (_s != null) return true;
            if (!Admin.IsAdmin) { Error = "FPS monitoring needs administrator rights (Windows restricts the graphics ETW trace)."; return false; }
            try
            {
                _s = new TraceEventSession("PCControlCenter-Fps") { StopOnDispose = true };
                _s.EnableProvider("Microsoft-Windows-DXGI"); _s.EnableProvider("Microsoft-Windows-D3D9");
                _s.Source.Dynamic.All += e =>
                {
                    try
                    {
                        int id = (int)e.ID; bool present = (e.ProviderName == "Microsoft-Windows-DXGI" && (id == 42 || id == 45)) || (e.ProviderName == "Microsoft-Windows-D3D9" && id == 1);
                        if (!present) return;
                        var q = _frames.GetOrAdd(e.ProcessID, _ => new ConcurrentQueue<double>()); q.Enqueue(e.TimeStampRelativeMSec);
                        while (q.Count > 4000) q.TryDequeue(out _);
                    }
                    catch { }
                };
                Task.Run(() => { try { _s.Source.Process(); } catch (Exception ex) { Logger.Warn("ETW: " + ex.Message); } });
                return true;
            }
            catch (Exception ex) { Error = "Could not start the frame trace: " + ex.Message; Logger.Warn(Error); Dispose(); return false; }
        }

        public FpsSample Sample(int pid)
        {
            if (!_frames.TryGetValue(pid, out var q)) return null;
            var arr = q.ToArray(); if (arr.Length < 3) return null; double end = arr[arr.Length - 1];
            var recent = arr.Where(t => end - t <= 1000).ToArray(); if (recent.Length < 2) return new FpsSample { Pid = pid };
            var last5 = arr.Where(t => end - t <= 5000).ToArray(); var ft = new List<double>(); for (int i = 1; i < last5.Length; i++) ft.Add(last5[i] - last5[i - 1]);
            ft.Sort(); double p99 = ft.Count > 0 ? ft[(int)Math.Min(ft.Count - 1, ft.Count * 0.99)] : 0;
            return new FpsSample { Pid = pid, Fps = (recent.Length - 1) * 1000.0 / (recent[recent.Length - 1] - recent[0]), FrameMs = ft.Count > 0 ? ft.Skip(Math.Max(0, ft.Count - 30)).Average() : 0, Low1Fps = p99 > 0 ? 1000.0 / p99 : 0 };
        }
        public void Dispose() { try { _s?.Dispose(); } catch { } _s = null; _frames.Clear(); }
    }
}
