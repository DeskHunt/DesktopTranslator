using System;
using System.Collections.Generic;
using System.Globalization;

namespace DesktopTranslator
{
    // Отдельный диагностический журнал Logs\Hotkeys.log. Содержимое переводимого текста не пишется.
    public static class HotkeyLog
    {
        private static readonly object Sync = new object();
        private static string _path;

        public static bool Enabled { get; set; } = true;

        public static void Configure(string baseDir, bool enabled)
        {
            Enabled = enabled;
            try
            {
                string dir = System.IO.Path.Combine(baseDir, "Logs");
                System.IO.Directory.CreateDirectory(dir);
                _path = System.IO.Path.Combine(dir, "Hotkeys.log");
            }
            catch
            {
                _path = null;
            }
            Info("HotkeyLog configured: enabled=" + enabled + ", path=" + (_path ?? "<none>"));
        }

        public static void Info(string message) { Write("INFO", message); }
        public static void Warn(string message) { Write("WARN", message); }
        public static void Error(string message) { Write("ERROR", message); }

        public static void Write(string level, string message)
        {
            if (!Enabled || string.IsNullOrEmpty(_path)) return;
            try
            {
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) +
                              " [" + level + "] " + (message ?? "").Replace("\r", " ").Replace("\n", " ");
                lock (Sync)
                {
                    System.IO.File.AppendAllText(_path, line + "\r\n", new System.Text.UTF8Encoding(false));
                }
            }
            catch
            {
            }
        }
    }
}
