using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace PCControlCenter.Services
{
    public static class TuneUpService
    {
        /// <summary>Shortcuts on the Desktop / Start Menu whose target no longer exists. Targets on missing drives or network paths are ignored.</summary>
        public static Task<List<string>> BrokenShortcutsAsync() => Task.Run(() =>
        {
            var bad = new List<string>(); object sh;
            try { sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); } catch { return bad; }
            var roots = new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu }
                .Select(Environment.GetFolderPath).Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase);
            var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            foreach (var root in roots)
                foreach (var f in Directory.EnumerateFiles(root, "*.lnk", opt))
                {
                    try
                    {
                        dynamic link = ((dynamic)sh).CreateShortcut(f); string t = link.TargetPath;
                        if (string.IsNullOrWhiteSpace(t)) continue; t = Environment.ExpandEnvironmentVariables(t);
                        if (t.StartsWith(@"\\") || !Path.IsPathRooted(t)) continue;
                        var drive = Path.GetPathRoot(t); if (string.IsNullOrEmpty(drive) || !Directory.Exists(drive)) continue;
                        if (!File.Exists(t) && !Directory.Exists(t)) bad.Add(f);
                    }
                    catch { }
                }
            return bad;
        });
    }
}
