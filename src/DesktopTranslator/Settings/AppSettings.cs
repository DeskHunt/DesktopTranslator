using System;
using System.Collections.Generic;
using System.Linq;

namespace DesktopTranslator
{
    public sealed class AppSettings
    {
        public const string DefaultHotkeySelection = "Ctrl+F1";
        public const string DefaultHotkeyRegion = "Ctrl+F2";
        public const string DefaultHotkeyFullScreen = "Ctrl+F3";
        public const string DefaultOcrLanguages = "rus+eng";

        public string SourceLanguage = "auto";
        public string TargetLanguage = "ru";
        public int TimeoutSec = 15;
        public int ChunkSize = 1500;
        public int ClipboardWaitMs = 400;
        public int UiaTimeoutMs = 600;

        public string HotkeySelection = DefaultHotkeySelection;
        public string HotkeyRegion = DefaultHotkeyRegion;
        public string HotkeyFullScreen = DefaultHotkeyFullScreen;

        public bool RegionTranslationEnabled = true;
        public bool FullScreenTranslationEnabled = true;
        public string OcrLanguages = DefaultOcrLanguages;
        public bool OcrAutoLanguage = false;
        public string OcrPreprocess = "auto";      // auto | always | off
        public string OcrCpuSaving = OcrCpuLimiter.ModeFast; // fast | balanced | eco (Job Object CPU limit только для OCR-worker)
        public string FullScreenTarget = "current"; // current | all | monitor:<DeviceName>

        public bool ShowStartupNotification = true;
        public bool ShowStartupNotificationOnAutostart = false;

        public int PopupOpacity = 95;
        public int PopupWidth = 560;
        public int PopupMaxHeight = 620;
        public string PopupPosition = "auto";      // auto | cursor | topright
        public string RepeatInvocation = "cancel"; // cancel | ignore

        public bool LoggingEnabled = true;

        public bool RepeatCancelsCurrent
        {
            get { return !string.Equals(RepeatInvocation, "ignore", StringComparison.OrdinalIgnoreCase); }
        }

        public List<string> GetOcrLanguageList()
        {
            var list = LanguageCatalog.ParseOcrList(OcrLanguages);
            if (list.Count == 0) list.AddRange(LanguageCatalog.ParseOcrList(DefaultOcrLanguages));
            return list;
        }

        public void Normalize()
        {
            if (!LanguageCatalog.IsTargetLanguage(TargetLanguage)) TargetLanguage = "ru";
            if (string.IsNullOrWhiteSpace(SourceLanguage)) SourceLanguage = "auto";
            if (!SourceLanguage.Equals("auto", StringComparison.OrdinalIgnoreCase) && !LanguageCatalog.IsTargetLanguage(SourceLanguage))
                SourceLanguage = "auto";
            SourceLanguage = SourceLanguage.Equals("auto", StringComparison.OrdinalIgnoreCase) ? "auto" : SourceLanguage.ToLowerInvariant();

            TimeoutSec = Clamp(TimeoutSec, 3, 60);
            ChunkSize = Clamp(ChunkSize, 300, 4000);
            ClipboardWaitMs = Clamp(ClipboardWaitMs, 50, 2000);
            UiaTimeoutMs = Clamp(UiaTimeoutMs, 100, 5000);

            var languages = LanguageCatalog.ParseOcrList(OcrLanguages);
            OcrLanguages = languages.Count > 0 ? string.Join("+", languages) : DefaultOcrLanguages;
            if (OcrPreprocess != "always" && OcrPreprocess != "off") OcrPreprocess = "auto";
            OcrCpuSaving = OcrCpuLimiter.NormalizeMode(OcrCpuSaving);
            string target = (FullScreenTarget ?? "").Trim();
            if (target.Equals("all", StringComparison.OrdinalIgnoreCase)) FullScreenTarget = "all";
            else if (target.Equals("current", StringComparison.OrdinalIgnoreCase)) FullScreenTarget = "current";
            else if (target.StartsWith("monitor:", StringComparison.OrdinalIgnoreCase) &&
                     target.Substring("monitor:".Length).Trim().Length > 0)
                FullScreenTarget = "monitor:" + target.Substring("monitor:".Length).Trim();
            else FullScreenTarget = "current";
            if (PopupPosition != "cursor" && PopupPosition != "topright") PopupPosition = "auto";
            if (RepeatInvocation != "ignore") RepeatInvocation = "cancel";

            PopupOpacity = Clamp(PopupOpacity, 20, 100);
            PopupWidth = Clamp(PopupWidth, 360, 1000);
            PopupMaxHeight = Clamp(PopupMaxHeight, 220, 1200);
        }

        private static int Clamp(int value, int min, int max)
        {
            return value < min ? min : (value > max ? max : value);
        }

        public AppSettings Clone()
        {
            return (AppSettings)MemberwiseClone();
        }
    }
}
