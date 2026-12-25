using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace DesktopTranslator
{
    // Portable-хранилище: настройки, журналы и извлечённые ресурсы лежат в профиле пользователя,
    // а не рядом с EXE. Сам EXE можно перемещать и заменять без потери настроек.
    public static class AppPaths
    {
        public const string AppVersion = "2.2.1";
        private static readonly object ExtractLock = new object();
        private static string _runtimeDir;
        private static string _tessdataDir;
        private static string _x64Dir;

        public static string ExeDir { get { return AppContext.BaseDirectory; } }
        public static string DataDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskHunt", "DesktopTranslator"); } }
        public static string LogsDir { get { return Path.Combine(DataDir, "Logs"); } }
        public static string ConfigPath { get { return Path.Combine(DataDir, "Config.ini"); } }
        public static string RuntimeDir { get { return _runtimeDir ?? (_runtimeDir = Path.Combine(DataDir, "Runtime", AppVersion)); } }
        public static string TessdataDir { get { return _tessdataDir ?? (_tessdataDir = Path.Combine(RuntimeDir, "tessdata")); } }
        public static string X64Dir { get { return _x64Dir ?? (_x64Dir = Path.Combine(RuntimeDir, "x64")); } }
        public static string UpdatesDir { get { return Path.Combine(DataDir, "Updates"); } }

        public static void Initialize()
        {
            Directory.CreateDirectory(DataDir);
            Directory.CreateDirectory(LogsDir);
            if (!File.Exists(ConfigPath))
                MigrateLegacyConfig();
        }

        // Однократный перенос настроек предыдущих версий (2.0/1.0) в постоянное хранилище.
        private static void MigrateLegacyConfig()
        {
            try
            {
                var candidates = new List<string>();
                candidates.Add(Path.Combine(ExeDir, "Config.ini"));
                candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Programs", "DesktopTranslator", "Config.ini"));
                foreach (string candidate in candidates)
                {
                    try
                    {
                        if (!File.Exists(candidate)) continue;
                        string full = Path.GetFullPath(candidate);
                        if (string.Equals(full, Path.GetFullPath(ConfigPath), StringComparison.OrdinalIgnoreCase)) continue;
                        File.Copy(full, ConfigPath, false);
                        return;
                    }
                    catch { }
                }
            }
            catch { }
        }

        // Извлекает встроенные tessdata и native-библиотеки Tesseract в %LOCALAPPDATA%.
        // Повторный запуск не перезаписывает уже извлечённые файлы того же размера.
        public static string EnsureRuntimeExtracted()
        {
            lock (ExtractLock)
            {
                Directory.CreateDirectory(TessdataDir);
                Directory.CreateDirectory(X64Dir);
                Assembly asm = typeof(AppPaths).Assembly;
                foreach (string resource in asm.GetManifestResourceNames())
                {
                    if (resource.StartsWith("DT.Tessdata.", StringComparison.Ordinal))
                    {
                        string name = resource.Substring("DT.Tessdata.".Length);
                        ExtractIfNeeded(asm, resource, Path.Combine(TessdataDir, name));
                    }
                    else if (resource.StartsWith("DT.Native.", StringComparison.Ordinal))
                    {
                        string name = resource.Substring("DT.Native.".Length);
                        ExtractIfNeeded(asm, resource, Path.Combine(X64Dir, name));
                    }
                }
            }
            return RuntimeDir;
        }

        private static void ExtractIfNeeded(Assembly asm, string resource, string destination)
        {
            using (Stream input = asm.GetManifestResourceStream(resource))
            {
                if (input == null) return;
                try
                {
                    if (File.Exists(destination) && new FileInfo(destination).Length == input.Length) return;
                    string tmp = destination + ".tmp-" + Guid.NewGuid().ToString("N");
                    try
                    {
                        using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            input.CopyTo(output);
                            output.Flush(true);
                        }
                        File.Move(tmp, destination, true);
                    }
                    finally
                    {
                        try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                    }
                }
                catch
                {
                    // Если файл занят другим экземпляром/OCR-процессом, используем уже извлечённый.
                    if (!File.Exists(destination)) throw;
                }
            }
        }
    }
}
