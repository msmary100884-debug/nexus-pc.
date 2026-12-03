using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PCControlCenter.Core;
using PCControlCenter.Data;

namespace PCControlCenter.Services
{
    public class BenchResult { public double CpuSingle, CpuMulti, MemGBs, DiskWriteMBs; }
    public class StressResult { public bool Completed; public string Summary; public double PeakTemp = double.NaN, AvgClockStart = double.NaN, AvgClockEnd = double.NaN, PeakPower = double.NaN; public bool Throttled, Aborted; }

    public static class BenchmarkService
    {
        static double _sink;
        static double Work(double seconds, CancellationToken ct)
        {
            var sw = Stopwatch.StartNew(); long iters = 0; double acc = 1.0; uint x = 2463534242;
            while (sw.Elapsed.TotalSeconds < seconds && !ct.IsCancellationRequested)
            {
                for (int i = 0; i < 20000; i++) { x ^= x << 13; x ^= x >> 17; x ^= x << 5; acc += Math.Sqrt(x & 0xFFFF) * Math.Sin(i) + (x % 7); }
                iters += 20000;
            }
            _sink += acc; return iters / 1e6 / Math.Max(0.001, sw.Elapsed.TotalSeconds);
        }

        public static async Task<BenchResult> RunAsync(IProgress<string> prog, CancellationToken ct)
        {
            var r = new BenchResult();
            prog?.Report("CPU single-thread (4 s)..."); r.CpuSingle = await Task.Run(() => Work(4, ct), ct);
            prog?.Report("CPU multi-thread (4 s)..."); int n = Environment.ProcessorCount; var res = new double[n];
            await Task.Run(() => Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = n, CancellationToken = ct }, i => res[i] = Work(4, ct)), ct); r.CpuMulti = res.Sum();
            prog?.Report("Memory bandwidth..."); r.MemGBs = await Task.Run(() =>
            {
                int size = 128 * 1024 * 1024; var a = new byte[size]; var b = new byte[size]; new Random(3).NextBytes(a); var sw = Stopwatch.StartNew(); int loops = 0;
                while (sw.Elapsed.TotalSeconds < 3 && !ct.IsCancellationRequested) { Buffer.BlockCopy(a, 0, b, 0, size); Buffer.BlockCopy(b, 0, a, 0, size); loops += 2; }
                return (double)loops * size / 1073741824.0 / sw.Elapsed.TotalSeconds;
            }, ct);
            prog?.Report("Disk sequential write (512 MB, write-through)..."); r.DiskWriteMBs = await Task.Run(() =>
            {
                string f = Path.Combine(Path.GetTempPath(), "pccc_bench_" + Guid.NewGuid().ToString("N") + ".tmp"); var buf = new byte[4 * 1024 * 1024]; new Random(5).NextBytes(buf);
                try { var sw = Stopwatch.StartNew(); using (var fs = new FileStream(f, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.WriteThrough)) { for (int i = 0; i < 128; i++) { ct.ThrowIfCancellationRequested(); fs.Write(buf, 0, buf.Length); } fs.Flush(true); } sw.Stop(); return 512.0 / sw.Elapsed.TotalSeconds; }
                finally { try { File.Delete(f); } catch { } }
            }, ct);
            return r;
        }

        /// <summary>Loads every logical core. Stops early at 95 C (or on cancel). Reports peak temperature and clock drop (thermal throttling indicator).</summary>
        public static async Task<StressResult> CpuStressAsync(int seconds, IProgress<string> prog, CancellationToken ct)
        {
            var r = new StressResult(); var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); int n = Environment.ProcessorCount;
            var clocks = new List<double>(); bool hasTemp = Snapshot.Has(MonitorService.I.Latest.CpuTemp);
            var workers = Enumerable.Range(0, n).Select(_ => Task.Run(() => { while (!cts.IsCancellationRequested) Work(0.5, cts.Token); })).ToArray();
            var sw = Stopwatch.StartNew();
            try
            {
                while (sw.Elapsed.TotalSeconds < seconds && !ct.IsCancellationRequested)
                {
                    await Task.Delay(1000, CancellationToken.None); var s = MonitorService.I.Latest;
                    if (Snapshot.Has(s.CpuTemp)) { r.PeakTemp = double.IsNaN(r.PeakTemp) ? s.CpuTemp : Math.Max(r.PeakTemp, s.CpuTemp); if (s.CpuTemp >= 95) { r.Aborted = true; break; } }
                    if (Snapshot.Has(s.CpuPower)) r.PeakPower = double.IsNaN(r.PeakPower) ? s.CpuPower : Math.Max(r.PeakPower, s.CpuPower);
                    if (Snapshot.Has(s.CpuClock)) clocks.Add(s.CpuClock);
                    prog?.Report($"Stress test {sw.Elapsed.TotalSeconds:0}/{seconds}s  load {s.CpuLoad:0}%  temp {(Snapshot.Has(s.CpuTemp) ? s.CpuTemp.ToString("0") + "°C" : "n/a")}  clock {(Snapshot.Has(s.CpuClock) ? s.CpuClock.ToString("0") + " MHz" : "n/a")}");
                }
            }
            finally { cts.Cancel(); try { await Task.WhenAll(workers); } catch { } }
            if (clocks.Count >= 10) { r.AvgClockStart = clocks.Take(5).Average(); r.AvgClockEnd = clocks.Skip(clocks.Count - 5).Average(); r.Throttled = r.AvgClockEnd < r.AvgClockStart * 0.88 && (double.IsNaN(r.PeakTemp) || r.PeakTemp >= 80); }
            r.Completed = !ct.IsCancellationRequested && !r.Aborted;
            r.Summary = (r.Aborted ? "STOPPED EARLY: CPU reached 95°C (safety limit). Your cooling may be inadequate.\n" : ct.IsCancellationRequested ? "Cancelled.\n" : "Completed.\n")
                + (double.IsNaN(r.PeakTemp) ? "Temperature: not available (run as administrator and install PawnIO for CPU sensors).\n" : $"Peak temperature: {r.PeakTemp:0.#}°C\n")
                + (double.IsNaN(r.PeakPower) ? "" : $"Peak package power: {r.PeakPower:0.#} W\n")
                + (double.IsNaN(r.AvgClockStart) ? "Clock speed: not available.\n" : $"Clock: {r.AvgClockStart:0} MHz at start -> {r.AvgClockEnd:0} MHz at end\n")
                + (r.Throttled ? "Possible THERMAL THROTTLING: clocks dropped under sustained load while hot (heuristic).\n" : "No throttling indicated by the available sensors.\n");
            Db.AddHistory("Stress test", r.Summary.Replace("\n", " | ")); return r;
        }
    }
}
