using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DesktopTranslator
{
    public sealed class OcrWorkerRequest
    {
        // Изображение передаётся отдельным бинарным блоком сырых пикселей BGRA после UTF-8 JSON метаданных.
        public string TessdataPath = "";
        public string Languages = "rus+eng";
        public bool AutoLanguage;
        public string Preprocess = "auto";
    }

    public sealed class OcrWorkerResponse
    {
        public bool Ok;
        public string Text = "";
        public string Error = "";
        public double Confidence;
        public int WordCount;
        public string LanguagesUsed = "";
        public string AutoScript = "";
        public string Variants = "";
        // Заполняется только при включённом профилировании (DT_PROFILE=1).
        public string Profile = "";
    }

    public static class OcrLanguageManager
    {
        private static readonly Dictionary<string, string> ScriptMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Latin", "Latin" }, { "Cyrillic", "Cyrillic" }, { "Arabic", "Arabic" },
            { "Han", "Han" }, { "HanS", "Han" }, { "HanT", "Han" },
            { "Japanese", "Japanese" }, { "Korean", "Korean" }, { "Hangul", "Korean" }
        };

        public static List<string> GetConfigured(string languages)
        {
            var list = LanguageCatalog.ParseOcrList(languages);
            if (list.Count == 0) list.AddRange(LanguageCatalog.ParseOcrList(AppSettings.DefaultOcrLanguages));
            return list;
        }

        public static List<string> GetInstalled(string tessdataPath, IEnumerable<string> requested)
        {
            var result = new List<string>();
            foreach (string code in requested)
            {
                string file = Path.Combine(tessdataPath, code + ".traineddata");
                if (File.Exists(file) && !result.Contains(code, StringComparer.OrdinalIgnoreCase)) result.Add(code);
            }
            return result;
        }

        public static string MapScriptName(string scriptName)
        {
            if (string.IsNullOrWhiteSpace(scriptName)) return "";
            string s = scriptName.Trim();
            foreach (var kv in ScriptMap)
                if (s.IndexOf(kv.Key, StringComparison.OrdinalIgnoreCase) >= 0) return kv.Value;
            return "";
        }

        // Автоматический режим — вспомогательный: по определённой OSD письменности
        // оставляем модели этой письменности плюс латиницу (смешанный интерфейс).
        public static List<string> FilterByScript(List<string> configured, string script)
        {
            string mapped = MapScriptName(script);
            if (mapped.Length == 0) return new List<string>(configured);
            var filtered = new List<string>();
            foreach (string code in configured)
            {
                var opt = LanguageCatalog.FindOcr(code);
                if (opt == null) continue;
                if (opt.Script.Equals(mapped, StringComparison.OrdinalIgnoreCase) ||
                    opt.Script.Equals("Latin", StringComparison.OrdinalIgnoreCase))
                {
                    if (!filtered.Contains(opt.Code, StringComparer.OrdinalIgnoreCase)) filtered.Add(opt.Code);
                }
            }
            return filtered.Count > 0 ? filtered : new List<string>(configured);
        }
    }
}
