using System;
using System.Collections.Generic;
using System.Linq;

namespace DesktopTranslator
{
    public sealed class LanguageOption
    {
        public string Code { get; private set; }
        public string Name { get; private set; }
        public LanguageOption(string code, string name) { Code = code; Name = name; }
        public override string ToString() { return Name; }
    }

    public sealed class OcrLanguageOption
    {
        public string Code { get; private set; }
        public string Name { get; private set; }
        public string Script { get; private set; }
        public OcrLanguageOption(string code, string name, string script) { Code = code; Name = name; Script = script; }
        public override string ToString() { return Name + " (" + Code + ")"; }
    }

    public static class LanguageCatalog
    {
        public static readonly LanguageOption[] TargetLanguages =
        {
            new LanguageOption("ru", "Русский"),
            new LanguageOption("en", "Английский"),
            new LanguageOption("de", "Немецкий"),
            new LanguageOption("fr", "Французский"),
            new LanguageOption("es", "Испанский"),
            new LanguageOption("it", "Итальянский"),
            new LanguageOption("pt", "Португальский"),
            new LanguageOption("pl", "Польский"),
            new LanguageOption("uk", "Украинский"),
            new LanguageOption("tr", "Турецкий"),
            new LanguageOption("zh-CN", "Китайский"),
            new LanguageOption("ja", "Японский"),
            new LanguageOption("ko", "Корейский"),
            new LanguageOption("ar", "Арабский")
        };

        public static readonly OcrLanguageOption[] OcrLanguages =
        {
            new OcrLanguageOption("rus", "Русский", "Cyrillic"),
            new OcrLanguageOption("eng", "Английский", "Latin"),
            new OcrLanguageOption("deu", "Немецкий", "Latin"),
            new OcrLanguageOption("fra", "Французский", "Latin"),
            new OcrLanguageOption("spa", "Испанский", "Latin"),
            new OcrLanguageOption("ita", "Итальянский", "Latin"),
            new OcrLanguageOption("por", "Португальский", "Latin"),
            new OcrLanguageOption("pol", "Польский", "Latin"),
            new OcrLanguageOption("ukr", "Украинский", "Cyrillic"),
            new OcrLanguageOption("tur", "Турецкий", "Latin"),
            new OcrLanguageOption("chi_sim", "Китайский (упрощённый)", "Han"),
            new OcrLanguageOption("jpn", "Японский", "Japanese"),
            new OcrLanguageOption("kor", "Корейский", "Korean"),
            new OcrLanguageOption("ara", "Арабский", "Arabic")
        };

        public static string GetLanguageName(string code)
        {
            if (string.IsNullOrEmpty(code)) return "";
            string c = code.Trim();
            if (c.Equals("auto", StringComparison.OrdinalIgnoreCase)) return "Авто";
            foreach (var l in TargetLanguages)
                if (l.Code.Equals(c, StringComparison.OrdinalIgnoreCase)) return l.Name;
            switch (c.ToLowerInvariant())
            {
                case "nl": return "Нидерландский";
                case "cs": return "Чешский";
                case "sv": return "Шведский";
                case "he": case "iw": return "Иврит";
                case "ro": return "Румынский";
                case "hu": return "Венгерский";
                case "fi": return "Финский";
                case "da": return "Датский";
                case "no": case "nb": return "Норвежский";
                case "el": return "Греческий";
                case "bg": return "Болгарский";
                case "sr": return "Сербский";
                case "hr": return "Хорватский";
                case "sk": return "Словацкий";
                case "lt": return "Литовский";
                case "lv": return "Латышский";
                case "et": return "Эстонский";
                case "hi": return "Хинди";
                case "th": return "Тайский";
                case "vi": return "Вьетнамский";
                case "id": return "Индонезийский";
                case "ms": return "Малайский";
                case "fa": return "Персидский";
                case "ka": return "Грузинский";
                case "hy": return "Армянский";
                case "az": return "Азербайджанский";
                case "kk": return "Казахский";
                case "uz": return "Узбекский";
                case "be": return "Белорусский";
                case "zh": case "zh-cn": case "zh-tw": return "Китайский";
                default: return c.ToUpperInvariant();
            }
        }

        public static OcrLanguageOption FindOcr(string code)
        {
            return OcrLanguages.FirstOrDefault(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
        }

        public static List<string> ParseOcrList(string value)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(value)) return result;
            foreach (string raw in value.Split(new[] { '+', ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var opt = FindOcr(raw.Trim());
                if (opt != null && !result.Contains(opt.Code, StringComparer.OrdinalIgnoreCase))
                    result.Add(opt.Code);
            }
            return result;
        }

        public static bool IsTargetLanguage(string code)
        {
            return TargetLanguages.Any(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
        }
    }
}
