using System;
using System.IO;
using System.Text;
using System.Threading;

namespace DesktopTranslator
{
    internal static class AppLog
    {
        private static readonly object Sync = new object();
        private static string _logPath;

        public static bool Enabled { get; set; } = true;

        public static void Configure(string baseDir, bool enabled)
        {
            Enabled = enabled;
            try
            {
                string dir = Path.Combine(baseDir, "Logs");
                Directory.CreateDirectory(dir);
                _logPath = Path.Combine(dir, "translator.log");
            }
            catch
            {
                _logPath = null;
            }
        }

        public static void Info(string message) { Write("INFO", message); }
        public static void Warn(string message) { Write("WARN", message); }
        public static void Error(string message) { Write("ERROR", message); }
        public static void Debug(string message) { Write("DEBUG", message); }

        public static void Write(string level, string message)
        {
            if (!Enabled || string.IsNullOrEmpty(_logPath)) return;
            try
            {
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + level + "] " +
                              (message ?? "").Replace("\r", " ").Replace("\n", " ");
                lock (Sync)
                {
                    File.AppendAllText(_logPath, line + "\r\n", new UTF8Encoding(false));
                }
            }
            catch
            {
            }
        }
    }
}
