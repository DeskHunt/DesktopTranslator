using System;
using System.IO;
using Microsoft.Win32;

namespace DesktopTranslator
{
    public static class AutostartManager
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string ValueName = "DesktopTranslator";

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    object value = key.GetValue(ValueName);
                    return value != null && value.ToString().Trim().Length > 0;
                }
            }
            catch { return false; }
        }

        public static string GetRegisteredCommand()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return "";
                    object value = key.GetValue(ValueName);
                    return value == null ? "" : value.ToString();
                }
            }
            catch { return ""; }
        }

        // Автозапуск включён для текущего portable-EXE только если запись Run указывает
        // именно на этот файл. Старая запись от установленной версии или от EXE по прежнему пути не считается.
        public static bool IsEnabledFor(string exePath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(exePath)) return false;
                string command = GetRegisteredCommand();
                if (string.IsNullOrWhiteSpace(command)) return false;
                string registered = ExtractExecutablePath(command);
                if (registered.Length == 0) return false;
                return string.Equals(Path.GetFullPath(registered), Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static string ExtractExecutablePath(string command)
        {
            string s = (command ?? "").Trim();
            if (s.Length == 0) return "";
            if (s[0] == '"')
            {
                int end = s.IndexOf('"', 1);
                return end > 1 ? s.Substring(1, end - 1) : "";
            }
            int space = s.IndexOf(' ');
            return space > 0 ? s.Substring(0, space) : s;
        }

        public static void Enable(string exePath)
        {
            if (string.IsNullOrEmpty(exePath)) throw new ArgumentException("Не указан путь к программе.");
            string full = Path.GetFullPath(exePath);
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
            {
                if (key == null) throw new InvalidOperationException("Не удалось открыть раздел реестра автозапуска.");
                key.SetValue(ValueName, "\"" + full + "\" --autostart", RegistryValueKind.String);
            }
        }

        // Старые версии записывали путь без аргумента --autostart. Если запись уже указывает
        // на текущий EXE, добавляем аргумент, чтобы отличать автозапуск от ручного запуска.
        public static void NormalizeAutostartArgument(string exePath)
        {
            try
            {
                if (!IsEnabledFor(exePath)) return;
                string command = GetRegisteredCommand();
                if (command.IndexOf("--autostart", StringComparison.OrdinalIgnoreCase) >= 0) return;
                Enable(exePath);
            }
            catch { }
        }

        public static void Disable()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
            {
                if (key != null) key.DeleteValue(ValueName, false);
            }
        }

        public static void Apply(bool enabled, string exePath)
        {
            if (enabled) Enable(exePath); else Disable();
        }
    }
}
