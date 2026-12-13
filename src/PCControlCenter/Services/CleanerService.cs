using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualBasic.FileIO;
using PCControlCenter.Core;
using PCControlCenter.Data;

namespace PCControlCenter.Services
{
    public class CleanCategory : ObservableObject
    {
        public string Id { get; set; } public string Name { get; set; } public string Description { get; set; } public string Note { get; set; }
        public bool NeedsAdmin { get; set; } public List<string> Dirs { get; set; } = new List<string>(); public string FilePattern { get; set; } = "*"; public bool SkipRecent { get; set; }
        bool _sel = true; public bool Selected { get => _sel; set => Set(ref _sel, value); }
        long _b; public long Bytes { get => _b; set { Set(ref _b, value); Raise(nameof(SizeText)); } }
        int _f; public int Files { get => _f; set { Set(ref _f, value); Raise(nameof(SizeText)); } }
        public string SizeText => Fmt.Bytes(Bytes) + (Files > 0 ? "  (" + Files.ToString("N0") + " files)" : "");
        string _r; public string Result { get => _r; set => Set(ref _r, value); }
    }
    public class FileEntry : ObservableObject
    {
        public string Path { get; set; } public long Size { get; set; } public DateTime Modified { get; set; } public int Group { get; set; }
        bool _s; public bool Selected { get => _s; set => Set(ref _s, value); }
        public string Name => System.IO.Path.GetFileName(Path); public string Folder => System.IO.Path.GetDirectoryName(Path);
        public string SizeText => Fmt.Bytes(Size); public string ModifiedText => Modified.ToString("yyyy-MM-dd");
    }
    public class FolderSize { public string Name { get; set; } public string Path { get; set; } public long Bytes { get; set; } public double Percent { get; set; } public bool IsDir { get; set; } public string SizeText => Fmt.Bytes(Bytes); }

    public static class CleanerService
    {
        static string L => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        static string Win => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        static string PD => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        static string UP => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        static EnumerationOptions Opt(bool recurse = true) => new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = recurse, AttributesToSkip = FileAttributes.ReparsePoint, ReturnSpecialDirectories = false };

        static IEnumerable<string> BrowserCacheDirs()
        {
            var roots = new[] { Path.Combine(L, @"Google\Chrome\User Data"), Path.Combine(L, @"Microsoft\Edge\User Data"), Path.Combine(L, @"BraveSoftware\Brave-Browser\User Data"), Path.Combine(L, @"Vivaldi\User Data"), Path.Combine(L, @"Opera Software\Opera Stable") };
            string[] subs = { "Cache", "Code Cache", "GPUCache", @"Service Worker\CacheStorage" };
            foreach (var r in roots.Where(Directory.Exists))
            {
                IEnumerable<string> profiles = Enumerable.Empty<string>();
                try { profiles = Directory.GetDirectories(r).Where(d => { var n = Path.GetFileName(d); return n == "Default" || n.StartsWith("Profile "); }); } catch { }
                foreach (var p in profiles) foreach (var s in subs) { var d = Path.Combine(p, s); if (Directory.Exists(d)) yield return d; }
                foreach (var s in new[] { "ShaderCache", "GrShaderCache" }) { var d = Path.Combine(r, s); if (Directory.Exists(d)) yield return d; }
            }
            var ff = Path.Combine(L, @"Mozilla\Firefox\Profiles");
            if (Directory.Exists(ff)) foreach (var p in Directory.GetDirectories(ff)) { var d = Path.Combine(p, "cache2"); if (Directory.Exists(d)) yield return d; }
        }

        public static List<CleanCategory> Categories()
        {
            var c = new List<CleanCategory>
            {
                new CleanCategory { Id = "usertemp", Name = "User temporary files", Description = "Temp files left by apps and installers (files changed in the last hour are skipped).", Dirs = { Path.GetTempPath().TrimEnd('\\') }, SkipRecent = true },
                new CleanCategory { Id = "wintemp", Name = "Windows temporary files", Description = "C:\\Windows\\Temp - needs administrator rights.", Dirs = { Path.Combine(Win, "Temp") }, NeedsAdmin = true, SkipRecent = true },
                new CleanCategory { Id = "wincache", Name = "Windows caches & error reports", Description = "Internet cache, crash dumps and Windows Error Reporting files.", Dirs = { Path.Combine(L, @"Microsoft\Windows\INetCache"), Path.Combine(L, @"Microsoft\Windows\WER"), Path.Combine(L, "CrashDumps"), Path.Combine(PD, @"Microsoft\Windows\WER\ReportArchive"), Path.Combine(PD, @"Microsoft\Windows\WER\ReportQueue") }, SkipRecent = true },
                new CleanCategory { Id = "browser", Name = "Browser caches", Description = "Chrome, Edge, Brave, Vivaldi, Opera and Firefox caches. Passwords, history and logins are NOT touched. Close browsers first.", Dirs = BrowserCacheDirs().ToList() },
                new CleanCategory { Id = "thumbs", Name = "Thumbnail cache", Description = "Explorer thumbnail databases. Windows rebuilds them automatically (files in use are skipped).", Dirs = { Path.Combine(L, @"Microsoft\Windows\Explorer") }, FilePattern = "thumbcache_*.db" },
                new CleanCategory { Id = "shader", Name = "Shader caches (DirectX / NVIDIA / AMD)", Description = "GPU shader caches. Games rebuild them, so the first launch afterwards may stutter briefly.", Note = "Optional", Dirs = { Path.Combine(L, "D3DSCache"), Path.Combine(L, @"NVIDIA\DXCache"), Path.Combine(L, @"NVIDIA\GLCache"), Path.Combine(L, @"AMD\DxCache"), Path.Combine(L, @"AMD\GLCache"), Path.Combine(UP, @"AppData\LocalLow\NVIDIA\PerDriverVersion\DXCache") } },
                new CleanCategory { Id = "wu", Name = "Windows Update download cache + component cleanup", Description = "Downloaded update files, then DISM component-store cleanup (Windows' own supported cleanup). Needs administrator rights. Windows Update itself stays enabled.", Dirs = { Path.Combine(Win, @"SoftwareDistribution\Download") }, NeedsAdmin = true },
                new CleanCategory { Id = "recycle", Name = "Recycle Bin", Description = "Permanently empties the Recycle Bin on all drives." }
            };
            return c;
        }

        public static Task ScanAsync(CleanCategory c, CancellationToken ct) => Task.Run(() =>
        {
            long bytes = 0; int files = 0;
            if (c.Id == "recycle") { var (b, n) = Native.RecycleBinInfo(); c.Bytes = b; c.Files = (int)n; return; }
            foreach (var d in c.Dirs.Where(Directory.Exists))
            {
                try
                {
                    foreach (var f in new DirectoryInfo(d).EnumerateFiles(c.FilePattern, Opt()))
                    {
                        ct.ThrowIfCancellationRequested();
                        try { if (c.SkipRecent && (DateTime.Now - f.LastWriteTime).TotalMinutes < 60) continue; bytes += f.Length; files++; } catch { }
                    }
                }
                catch (OperationCanceledException) { throw; } catch { }
            }
            c.Bytes = bytes; c.Files = files;
        }, ct);

        /// <summary>Deletes files only inside the category's known cache folders. Reports what was really freed.</summary>
        public static Task<(long freed, int deleted, int skipped)> CleanAsync(CleanCategory c, CancellationToken ct) => Task.Run<(long, int, int)>(async () =>
        {
            long freed = 0; int del = 0, skip = 0;
            if (c.Id == "recycle") { var before = Native.RecycleBinInfo(); bool ok = Native.EmptyRecycleBin(); var after = Native.RecycleBinInfo(); return (Math.Max(0, before.bytes - after.bytes), ok ? (int)before.items : 0, ok ? 0 : 1); }
            foreach (var d in c.Dirs.Where(Directory.Exists))
            {
                try
                {
                    var root = new DirectoryInfo(d);
                    foreach (var f in root.EnumerateFiles(c.FilePattern, Opt()))
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            if (c.SkipRecent && (DateTime.Now - f.LastWriteTime).TotalMinutes < 60) { skip++; continue; }
                            if (!f.FullName.StartsWith(root.FullName, StringComparison.OrdinalIgnoreCase)) { skip++; continue; }
                            long len = f.Length; f.Delete(); freed += len; del++;
                        }
                        catch { skip++; }
                    }
                    if (c.FilePattern == "*") foreach (var sub in root.EnumerateDirectories("*", Opt()).OrderByDescending(x => x.FullName.Length)) { try { sub.Delete(false); } catch { } }
                }
                catch (OperationCanceledException) { throw; } catch { }
            }
            if (c.Id == "wu")
            {
                int code = await Cmd.RunAsync(Cmd.Sys("dism.exe"), new[] { "/Online", "/Cleanup-Image", "/StartComponentCleanup" }, l => Logger.Info("DISM: " + l), ct);
                Db.AddHistory("Cleaner", "DISM StartComponentCleanup exit code " + code);
                if (code != 0) skip++;
            }
            return (freed, del, skip);
        }, ct);

        // ---------- Large files / duplicates / storage ----------
        static bool Skippable(string path) =>
            path.StartsWith(Win, StringComparison.OrdinalIgnoreCase) || path.IndexOf(@"\$Recycle.Bin", StringComparison.OrdinalIgnoreCase) >= 0 || path.IndexOf(@"\System Volume Information", StringComparison.OrdinalIgnoreCase) >= 0 || path.IndexOf(@"\WindowsApps", StringComparison.OrdinalIgnoreCase) >= 0;

        public static Task<List<FileEntry>> LargeFilesAsync(string root, long minBytes, int top, IProgress<string> prog, CancellationToken ct) => Task.Run(() =>
        {
            var res = new List<FileEntry>(); int n = 0;
            foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", Opt()))
            {
                ct.ThrowIfCancellationRequested(); if (++n % 2000 == 0) prog?.Report("Scanned " + n.ToString("N0") + " files...");
                try { if (f.Length >= minBytes && !Skippable(f.FullName)) res.Add(new FileEntry { Path = f.FullName, Size = f.Length, Modified = f.LastWriteTime }); } catch { }
            }
            return res.OrderByDescending(r => r.Size).Take(top).ToList();
        }, ct);

        public static Task<List<FileEntry>> DuplicatesAsync(string root, long minBytes, IProgress<string> prog, CancellationToken ct) => Task.Run(() =>
        {
            var bySize = new Dictionary<long, List<FileInfo>>(); int n = 0;
            foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", Opt()))
            {
                ct.ThrowIfCancellationRequested(); if (++n % 2000 == 0) prog?.Report("Indexed " + n.ToString("N0") + " files...");
                try { if (f.Length >= minBytes && !Skippable(f.FullName)) { if (!bySize.TryGetValue(f.Length, out var l)) bySize[f.Length] = l = new List<FileInfo>(); l.Add(f); } } catch { }
            }
            var result = new List<FileEntry>(); int group = 0, checkedGroups = 0; var cands = bySize.Where(k => k.Value.Count > 1).ToList();
            foreach (var kv in cands)
            {
                ct.ThrowIfCancellationRequested(); prog?.Report($"Comparing candidates {++checkedGroups}/{cands.Count}...");
                var byHash = new Dictionary<string, List<FileInfo>>();
                foreach (var f in kv.Value)
                {
                    try { string h = HashFile(f.FullName); if (!byHash.TryGetValue(h, out var l)) byHash[h] = l = new List<FileInfo>(); l.Add(f); } catch { }
                }
                foreach (var g in byHash.Values.Where(v => v.Count > 1))
                {
                    group++; var ordered = g.OrderBy(x => x.LastWriteTime).ToList();
                    for (int i = 0; i < ordered.Count; i++) result.Add(new FileEntry { Path = ordered[i].FullName, Size = ordered[i].Length, Modified = ordered[i].LastWriteTime, Group = group, Selected = i > 0 });
                }
            }
            return result;
        }, ct);

        /// <summary>One-button duplicate finder: only personal folders, keeps one copy per group (prefers one outside Downloads, then the oldest).</summary>
        public static Task<List<FileEntry>> PersonalDuplicatesAsync(IProgress<string> prog, CancellationToken ct) => Task.Run(() =>
        {
            var roots = new[] { Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.DesktopDirectory }
                .Select(Environment.GetFolderPath).Append(Path.Combine(UP, "Downloads")).Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var bySize = new Dictionary<long, List<FileInfo>>(); int n = 0;
            foreach (var root in roots)
                foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", Opt()))
                {
                    ct.ThrowIfCancellationRequested(); if (++n % 2000 == 0) prog?.Report("Indexed " + n.ToString("N0") + " files...");
                    try
                    {
                        if (f.Length < 1048576 || Skippable(f.FullName) || f.FullName.IndexOf(@"\.git", StringComparison.OrdinalIgnoreCase) >= 0 || f.FullName.IndexOf(@"
ode_modules", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        if (!bySize.TryGetValue(f.Length, out var l)) bySize[f.Length] = l = new List<FileInfo>(); l.Add(f);
                    }
                    catch { }
                }
            var result = new List<FileEntry>(); int group = 0, k = 0; var cands = bySize.Where(x => x.Value.Count > 1).ToList(); string dl = Path.Combine(UP, "Downloads") + "\\";
            foreach (var kv in cands)
            {
                ct.ThrowIfCancellationRequested(); prog?.Report($"Comparing files {++k}/{cands.Count}...");
                var byHash = new Dictionary<string, List<FileInfo>>();
                foreach (var f in kv.Value) { try { string h = HashFile(f.FullName); if (!byHash.TryGetValue(h, out var l)) byHash[h] = l = new List<FileInfo>(); l.Add(f); } catch { } }
                foreach (var g in byHash.Values.Where(v => v.Count > 1))
                {
                    group++; var ordered = g.OrderBy(x => x.FullName.StartsWith(dl, StringComparison.OrdinalIgnoreCase) ? 1 : 0).ThenBy(x => x.LastWriteTime).ToList();
                    for (int i = 0; i < ordered.Count; i++) result.Add(new FileEntry { Path = ordered[i].FullName, Size = ordered[i].Length, Modified = ordered[i].LastWriteTime, Group = group, Selected = i > 0 });
                }
            }
            return result;
        }, ct);

        static string HashFile(string path)
        {
            using var sha = SHA256.Create(); using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
            return Convert.ToHexString(sha.ComputeHash(fs));
        }

        /// <summary>Sends to the Recycle Bin (recoverable) - never permanent delete for personal files.</summary>
        public static (int ok, int failed) Recycle(IEnumerable<string> paths)
        {
            int ok = 0, bad = 0;
            foreach (var p in paths)
            {
                try { FileSystem.DeleteFile(p, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin); if (!File.Exists(p)) ok++; else bad++; } catch (Exception ex) { Logger.Warn("recycle " + p + ": " + ex.Message); bad++; }
            }
            Db.AddHistory("Cleaner", $"Moved {ok} file(s) to Recycle Bin ({bad} failed)");
            return (ok, bad);
        }

        public static Task<List<FolderSize>> FolderSizesAsync(string path, CancellationToken ct) => Task.Run(() =>
        {
            var res = new List<FolderSize>(); var di = new DirectoryInfo(path);
            long Dir(DirectoryInfo d) { long t = 0; try { foreach (var f in d.EnumerateFiles("*", Opt())) { ct.ThrowIfCancellationRequested(); try { t += f.Length; } catch { } } } catch (OperationCanceledException) { throw; } catch { } return t; }
            var dirs = new List<DirectoryInfo>(); try { dirs = di.EnumerateDirectories("*", Opt(false)).ToList(); } catch { }
            var sizes = new long[dirs.Count];
            Parallel.For(0, dirs.Count, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, i => sizes[i] = Dir(dirs[i]));
            for (int i = 0; i < dirs.Count; i++) res.Add(new FolderSize { Name = dirs[i].Name, Path = dirs[i].FullName, Bytes = sizes[i], IsDir = true });
            try { foreach (var f in di.EnumerateFiles("*", Opt(false))) { try { res.Add(new FolderSize { Name = f.Name, Path = f.FullName, Bytes = f.Length }); } catch { } } } catch { }
            long total = res.Sum(r => r.Bytes); foreach (var r in res) r.Percent = total == 0 ? 0 : r.Bytes * 100.0 / total;
            return res.OrderByDescending(r => r.Bytes).ToList();
        }, ct);
    }
}
