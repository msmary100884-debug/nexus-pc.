using System;
using System.IO;
using System.Text;

namespace PCControlCenter.Core
{
    public static class Logger
    {
        private static readonly object _l = new object();
        public static string Dir { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCControlCenter", "logs");
        public static string FilePath => Path.Combine(Dir, $"app-{DateTime.Now:yyyyMMdd}.log");
        public static void Info(string m) => Write("INFO", m);
        public static void Warn(string m) => Write("WARN", m);
        public static void Error(string m, Exception ex = null) => Write("ERROR", ex == null ? m : m + " :: " + ex);
        private static void Write(string lvl, string m)
        {
            try
            {
                lock (_l)
                {
                    Directory.CreateDirectory(Dir);
                    File.AppendAllText(FilePath, $"{DateTime.Now:HH:mm:ss.fff} [{lvl}] {m}{Environment.NewLine}", Encoding.UTF8);
                    // keep only the last 14 log files
                    var files = Directory.GetFiles(Dir, "app-*.log"); Array.Sort(files);
                    for (int i = 0; i < files.Length - 14; i++) { try { File.Delete(files[i]); } catch { } }
                }
            }
            catch { }
        }
    }
}
