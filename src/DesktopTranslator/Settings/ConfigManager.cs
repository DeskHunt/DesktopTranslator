using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DesktopTranslator
{
    public sealed class ConfigManager
    {
        private readonly string _path;

        public string Path { get { return _path; } }

        public ConfigManager(string baseDir)
        {
            _path = System.IO.Path.Combine(baseDir, "Config.ini");
        }

        public AppSettings Load()
        {
            var s = new AppSettings();
            if (!File.Exists(_path)) return s;
            try
            {
                string section = "";
                foreach (string raw in File.ReadAllLines(_path, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        section = line.Substring(1, line.Length - 2).Trim();
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    Apply(s, section, key, val);
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("Config load failed, defaults used: " + ex.Message);
            }
            s.Normalize();
            return s;
        }

        private static void Apply(AppSettings s, string section, string key, string val)
        {
            // Новый формат
            if (section.Equals("General", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            if (section.Equals("Hotkeys", StringComparison.OrdinalIgnoreCase))
            {
                if (key.Equals("TranslateSelection", StringComparison.OrdinalIgnoreCase)) s.HotkeySelection = val;
                else if (key.Equals("TranslateRegion", StringComparison.OrdinalIgnoreCase)) s.HotkeyRegion = val;
                else if (key.Equals("TranslateFullScreen", StringComparison.OrdinalIgnoreCase)) s.HotkeyFullScreen = val;
                return;
            }
            if (section.Equals("OCR", StringComparison.OrdinalIgnoreCase))
            {
                if (key.Equals("RegionEnabled", StringComparison.OrdinalIgnoreCase)) s.RegionTranslationEnabled = !IsFalse(val);
                else if (key.Equals("FullScreenEnabled", StringComparison.OrdinalIgnoreCase)) s.FullScreenTranslationEnabled = !IsFalse(val);
                // Совместимость с форматом 2.0 до разделения на два режима: один Enabled управлял обоими.
                else if (key.Equals("Enabled", StringComparison.OrdinalIgnoreCase))
                {
                    bool enabled = !IsFalse(val);
                    s.RegionTranslationEnabled = enabled;
                    s.FullScreenTranslationEnabled = enabled;
                }
                else if (key.Equals("Languages", StringComparison.OrdinalIgnoreCase)) s.OcrLanguages = val;
                else if (key.Equals("AutoLanguage", StringComparison.OrdinalIgnoreCase)) s.OcrAutoLanguage = IsTrue(val);
                else if (key.Equals("Preprocess", StringComparison.OrdinalIgnoreCase)) s.OcrPreprocess = NormalizePreprocess(val);
                else if (key.Equals("CpuSaving", StringComparison.OrdinalIgnoreCase)) s.OcrCpuSaving = OcrCpuLimiter.NormalizeMode(val);
                else if (key.Equals("FullScreenTarget", StringComparison.OrdinalIgnoreCase)) s.FullScreenTarget = val;
                else if (key.Equals("FullScreenScope", StringComparison.OrdinalIgnoreCase))
                    s.FullScreenTarget = val.Equals("all", StringComparison.OrdinalIgnoreCase) ? "all" : "current";
                return;
            }
            if (section.Equals("Startup", StringComparison.OrdinalIgnoreCase))
            {
                if (key.Equals("ShowNotification", StringComparison.OrdinalIgnoreCase)) s.ShowStartupNotification = !IsFalse(val);
                else if (key.Equals("ShowOnAutostart", StringComparison.OrdinalIgnoreCase)) s.ShowStartupNotificationOnAutostart = IsTrue(val);
                return;
            }
            if (section.Equals("Popup", StringComparison.OrdinalIgnoreCase))
            {
                int v;
                if (key.Equals("Opacity", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out v)) s.PopupOpacity = v;
                else if (key.Equals("Width", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out v)) s.PopupWidth = v;
                else if (key.Equals("MaxHeight", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out v)) s.PopupMaxHeight = v;
                else if (key.Equals("Position", StringComparison.OrdinalIgnoreCase)) s.PopupPosition = val.ToLowerInvariant();
                else if (key.Equals("Repeat", StringComparison.OrdinalIgnoreCase)) s.RepeatInvocation = val.ToLowerInvariant();
                return;
            }

            // Формат 1.0 и общие секции
            if (section.Equals("Hotkey", StringComparison.OrdinalIgnoreCase))
            {
                if (key.Equals("Hotkey", StringComparison.OrdinalIgnoreCase) && val.Length > 0) s.HotkeySelection = val;
            }
            else if (section.Equals("Translation", StringComparison.OrdinalIgnoreCase))
            {
                int v;
                if (key.Equals("Source", StringComparison.OrdinalIgnoreCase) && val.Length > 0) s.SourceLanguage = val;
                else if (key.Equals("Target", StringComparison.OrdinalIgnoreCase) && val.Length > 0) s.TargetLanguage = val;
                else if (key.Equals("TimeoutSec", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out v)) s.TimeoutSec = v;
                else if (key.Equals("ChunkSize", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out v)) s.ChunkSize = v;
            }
            else if (section.Equals("Selection", StringComparison.OrdinalIgnoreCase) || section.Equals("Behavior", StringComparison.OrdinalIgnoreCase))
            {
                int v;
                if (key.Equals("ClipboardWaitMs", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out v)) s.ClipboardWaitMs = v;
                else if (key.Equals("UiaTimeoutMs", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out v)) s.UiaTimeoutMs = v;
            }
            else if (section.Equals("UI", StringComparison.OrdinalIgnoreCase) && key.Equals("Opacity", StringComparison.OrdinalIgnoreCase))
            {
                int v;
                if (int.TryParse(val, out v)) s.PopupOpacity = v;
            }
            else if (section.Equals("Logging", StringComparison.OrdinalIgnoreCase) && key.Equals("Enabled", StringComparison.OrdinalIgnoreCase))
            {
                s.LoggingEnabled = !IsFalse(val);
            }
        }

        private static bool IsFalse(string val)
        {
            return val == "0" || val.Equals("false", StringComparison.OrdinalIgnoreCase) || val.Equals("off", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTrue(string val)
        {
            return val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase) || val.Equals("on", StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizePreprocess(string val)
        {
            if (val.Equals("always", StringComparison.OrdinalIgnoreCase) || val == "1") return "always";
            if (val.Equals("off", StringComparison.OrdinalIgnoreCase) || val.Equals("none", StringComparison.OrdinalIgnoreCase) || val == "0") return "off";
            return "auto";
        }

        public void Save(AppSettings s)
        {
            s.Normalize();
            var sb = new StringBuilder();
            sb.AppendLine("; Desktop Translator 2.2.1 Portable — настройки.");
            sb.AppendLine("; Файл лежит в %LOCALAPPDATA%\\DeskHunt\\DesktopTranslator\\Config.ini и не зависит от папки EXE.");
            sb.AppendLine();
            sb.AppendLine("[General]");
            sb.AppendLine("SchemaVersion=2");
            sb.AppendLine();
            sb.AppendLine("[Hotkeys]");
            sb.AppendLine("; Сочетания с обязательным модификатором: Ctrl, Alt или Shift + буква, цифра или F1..F24");
            sb.AppendLine("TranslateSelection=" + s.HotkeySelection);
            sb.AppendLine("TranslateRegion=" + s.HotkeyRegion);
            sb.AppendLine("TranslateFullScreen=" + s.HotkeyFullScreen);
            sb.AppendLine();
            sb.AppendLine("[Translation]");
            sb.AppendLine("; auto = определять исходный язык автоматически");
            sb.AppendLine("Source=" + s.SourceLanguage);
            sb.AppendLine("Target=" + s.TargetLanguage);
            sb.AppendLine("TimeoutSec=" + s.TimeoutSec);
            sb.AppendLine("ChunkSize=" + s.ChunkSize);
            sb.AppendLine();
            sb.AppendLine("[Selection]");
            sb.AppendLine("ClipboardWaitMs=" + s.ClipboardWaitMs);
            sb.AppendLine("UiaTimeoutMs=" + s.UiaTimeoutMs);
            sb.AppendLine();
            sb.AppendLine("[OCR]");
            sb.AppendLine("; Перевод области экрана (OCR); перевод выделенного текста работает всегда");
            sb.AppendLine("RegionEnabled=" + (s.RegionTranslationEnabled ? "1" : "0"));
            sb.AppendLine("; Перевод всего экрана (OCR)");
            sb.AppendLine("FullScreenEnabled=" + (s.FullScreenTranslationEnabled ? "1" : "0"));
            sb.AppendLine("; Языковые модели Tesseract через +, например rus+eng");
            sb.AppendLine("Languages=" + s.OcrLanguages);
            sb.AppendLine("AutoLanguage=" + (s.OcrAutoLanguage ? "1" : "0"));
            sb.AppendLine("; auto | always | off");
            sb.AppendLine("Preprocess=" + s.OcrPreprocess);
            sb.AppendLine("; Экономия CPU при OCR (только OCR-worker): fast = без ограничения, balanced = 50% одного ядра, eco = 25% одного ядра");
            sb.AppendLine("CpuSaving=" + s.OcrCpuSaving);
            sb.AppendLine("; current = монитор под курсором, all = все мониторы, monitor:<DeviceName> = выбранный монитор");
            sb.AppendLine("FullScreenTarget=" + s.FullScreenTarget);
            sb.AppendLine();
            sb.AppendLine("[Popup]");
            sb.AppendLine("Opacity=" + s.PopupOpacity);
            sb.AppendLine("Width=" + s.PopupWidth);
            sb.AppendLine("MaxHeight=" + s.PopupMaxHeight);
            sb.AppendLine("; auto = рядом с источником, cursor = рядом с курсором, topright = справа вверху");
            sb.AppendLine("Position=" + s.PopupPosition);
            sb.AppendLine("; cancel = отменять текущую операцию, ignore = игнорировать повторный вызов");
            sb.AppendLine("Repeat=" + s.RepeatInvocation);
            sb.AppendLine();
            sb.AppendLine("[Startup]");
            sb.AppendLine("; Показывать уведомление в трее после ручного запуска");
            sb.AppendLine("ShowNotification=" + (s.ShowStartupNotification ? "1" : "0"));
            sb.AppendLine("; Показывать уведомление также при автозапуске Windows");
            sb.AppendLine("ShowOnAutostart=" + (s.ShowStartupNotificationOnAutostart ? "1" : "0"));
            sb.AppendLine();
            sb.AppendLine("[Logging]");
            sb.AppendLine("Enabled=" + (s.LoggingEnabled ? "1" : "0"));

            string tmp = _path + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            if (File.Exists(_path))
            {
                try
                {
                    File.Replace(tmp, _path, null);
                }
                catch
                {
                    File.Copy(tmp, _path, true);
                    File.Delete(tmp);
                }
            }
            else
            {
                File.Move(tmp, _path);
            }
        }
    }
}
