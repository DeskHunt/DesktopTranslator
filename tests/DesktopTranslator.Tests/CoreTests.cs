using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DesktopTranslator;
using Xunit;

namespace DesktopTranslator.Tests
{
    public class TextChunkerTests
    {
        [Fact]
        public void ShortText_IsSingleChunk()
        {
            var chunks = TextChunker.Split("Hello world", 500);
            Assert.Single(chunks);
            Assert.Equal("Hello world", chunks[0]);
        }

        [Fact]
        public void LongText_IsSplitAndRoundTrips()
        {
            string text = string.Join(" ", Enumerable.Repeat("The quick brown fox jumps over the lazy dog.", 120));
            var chunks = TextChunker.Split(text, 300);
            Assert.True(chunks.Count > 1);
            Assert.All(chunks, c => Assert.True(c.Length <= 301, "chunk too long: " + c.Length));
            Assert.Equal(text, string.Concat(chunks));
        }

        [Fact]
        public void Newlines_ArePreserved()
        {
            string text = "First line\nSecond line\n\nЧетвёртая строка";
            var chunks = TextChunker.Split(text, 500);
            Assert.Equal(text, string.Concat(chunks));
        }

        [Fact]
        public void LongWordWithoutSpaces_IsSplitWithinLimit()
        {
            string text = new string('Ж', 1000);
            var chunks = TextChunker.Split(text, 300);
            Assert.True(chunks.Count >= 4);
            Assert.All(chunks, c => Assert.True(c.Length <= 300));
            Assert.Equal(text, string.Concat(chunks));
        }
    }

    public class HotkeyTests
    {
        [Theory]
        [InlineData("Ctrl+Alt+T", true)]
        [InlineData("Ctrl+Shift+F9", true)]
        [InlineData("Alt+1", true)]
        [InlineData("T", false)]
        [InlineData("Ctrl+Alt", false)]
        [InlineData("Ctrl+Alt+Shift+F25", false)]
        public void Parse_ValidatesHotkeys(string text, bool expected)
        {
            uint mods, vk;
            Assert.Equal(expected, HotkeyGesture.TryParse(text, out mods, out vk));
        }

        [Fact]
        public void Normalize_UsesCanonicalOrder()
        {
            Assert.Equal("Ctrl+Alt+S", HotkeyGesture.Normalize("alt + ctrl + s"));
            Assert.Equal("Ctrl+Shift+F9", HotkeyGesture.Normalize("shift+ctrl+F9"));
        }

        [Fact]
        public void Capture_RequiresModifier()
        {
            Assert.Null(HotkeyGesture.Capture(System.Windows.Forms.Keys.T, System.Windows.Forms.Keys.None));
            Assert.Equal("Ctrl+Alt+T", HotkeyGesture.Capture(System.Windows.Forms.Keys.T, System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Alt));
        }
    }

    public class ConfigManagerTests
    {
        [Fact]
        public void LegacyConfig_IsMigrated()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dt-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "Config.ini"), @"
[Hotkey]
Hotkey=Ctrl+Shift+F8
[Translation]
Source=auto
Target=en
TimeoutSec=25
ChunkSize=2000
[Behavior]
ClipboardWaitMs=700
[UI]
Opacity=80
[Logging]
Enabled=0
", Encoding.UTF8);
                var s = new ConfigManager(dir).Load();
                Assert.Equal("Ctrl+Shift+F8", s.HotkeySelection);
                Assert.Equal("en", s.TargetLanguage);
                Assert.Equal(25, s.TimeoutSec);
                Assert.Equal(2000, s.ChunkSize);
                Assert.Equal(700, s.ClipboardWaitMs);
                Assert.Equal(80, s.PopupOpacity);
                Assert.False(s.LoggingEnabled);
                Assert.Equal("Ctrl+F2", s.HotkeyRegion);
                Assert.Equal("Ctrl+F3", s.HotkeyFullScreen);
                Assert.Equal("rus+eng", s.OcrLanguages);
                Assert.True(s.RegionTranslationEnabled);
                Assert.True(s.FullScreenTranslationEnabled);
                Assert.True(s.ShowStartupNotification);
                Assert.False(s.ShowStartupNotificationOnAutostart);
                Assert.Equal("current", s.FullScreenTarget);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void LegacyOcrEnabled_ControlsBothModes_AndNewKeysOverride()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dt-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "Config.ini"), "[OCR]\nEnabled=0\nLanguages=rus+eng\n", Encoding.UTF8);
                var s = new ConfigManager(dir).Load();
                Assert.False(s.RegionTranslationEnabled);
                Assert.False(s.FullScreenTranslationEnabled);

                File.WriteAllText(Path.Combine(dir, "Config.ini"), "[OCR]\nEnabled=0\nRegionEnabled=1\nFullScreenEnabled=0\n", Encoding.UTF8);
                s = new ConfigManager(dir).Load();
                Assert.True(s.RegionTranslationEnabled);
                Assert.False(s.FullScreenTranslationEnabled);

                File.WriteAllText(Path.Combine(dir, "Config.ini"), "[OCR]\nEnabled=0\nRegionEnabled=1\nFullScreenEnabled=1\n", Encoding.UTF8);
                s = new ConfigManager(dir).Load();
                Assert.True(s.RegionTranslationEnabled);
                Assert.True(s.FullScreenTranslationEnabled);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void EmptyHotkeys_PersistAsDisabled()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dt-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var cm = new ConfigManager(dir);
                var s = new AppSettings { HotkeySelection = "", HotkeyRegion = "Ctrl+Alt+Q", HotkeyFullScreen = "" };
                cm.Save(s);
                var loaded = cm.Load();
                Assert.Equal("", loaded.HotkeySelection);
                Assert.Equal("Ctrl+Alt+Q", loaded.HotkeyRegion);
                Assert.Equal("", loaded.HotkeyFullScreen);
                string raw = File.ReadAllText(Path.Combine(dir, "Config.ini"));
                Assert.Contains("TranslateSelection=\r\n", raw.Replace("\n", "\r\n").Replace("\r\r\n", "\r\n"));
                Assert.Contains("TranslateFullScreen=\r\n", raw.Replace("\n", "\r\n").Replace("\r\r\n", "\r\n"));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void DefaultHotkeys_ForNewConfig_AreCtrlF1F2F3()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dt-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var s = new ConfigManager(dir).Load();
                Assert.Equal("Ctrl+F1", s.HotkeySelection);
                Assert.Equal("Ctrl+F2", s.HotkeyRegion);
                Assert.Equal("Ctrl+F3", s.HotkeyFullScreen);
                Assert.True(s.RegionTranslationEnabled);
                Assert.True(s.FullScreenTranslationEnabled);
                Assert.True(s.ShowStartupNotification);
                Assert.False(s.ShowStartupNotificationOnAutostart);
                Assert.Equal("current", s.FullScreenTarget);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void Existing210Config_IsPreservedOnLoad_OldHotkeysAndAllLanguagesRemain()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dt-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "Config.ini");
                const string original =
                    "[Hotkeys]\nTranslateSelection=Ctrl+Alt+T\nTranslateRegion=Ctrl+Alt+S\nTranslateFullScreen=Ctrl+Alt+A\n" +
                    "[OCR]\nRegionEnabled=1\nFullScreenEnabled=1\n" +
                    "Languages=rus+eng+deu+fra+spa+ita+por+pol+ukr+tur+chi_sim+jpn+kor+ara\n" +
                    "AutoLanguage=0\nPreprocess=auto\nFullScreenScope=all\n[Popup]\nOpacity=95\n";
                File.WriteAllText(path, original, new UTF8Encoding(false));
                byte[] before = File.ReadAllBytes(path);

                var s = new ConfigManager(dir).Load();

                Assert.Equal("Ctrl+Alt+T", s.HotkeySelection);
                Assert.Equal("Ctrl+Alt+S", s.HotkeyRegion);
                Assert.Equal("Ctrl+Alt+A", s.HotkeyFullScreen);
                Assert.Equal("rus+eng+deu+fra+spa+ita+por+pol+ukr+tur+chi_sim+jpn+kor+ara", s.OcrLanguages);
                Assert.Equal("all", s.FullScreenTarget);
                Assert.Equal("fast", s.OcrCpuSaving); // старый Config.ini без CpuSaving -> «Быстро» по умолчанию
                Assert.True(s.ShowStartupNotification);
                Assert.False(s.ShowStartupNotificationOnAutostart);
                Assert.Equal(before, File.ReadAllBytes(path)); // Load не перезаписывает существующий Config.ini
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void FullScreenTarget_MigratesFromLegacyScope_AndNewKeyOverrides()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dt-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "Config.ini"), "[OCR]\nFullScreenScope=all\n", Encoding.UTF8);
                var s = new ConfigManager(dir).Load();
                Assert.Equal("all", s.FullScreenTarget);
                File.WriteAllText(Path.Combine(dir, "Config.ini"), "[OCR]\nFullScreenScope=all\nFullScreenTarget=current\n", Encoding.UTF8);
                s = new ConfigManager(dir).Load();
                Assert.Equal("current", s.FullScreenTarget);
                File.WriteAllText(Path.Combine(dir, "Config.ini"), "[OCR]\nFullScreenTarget=monitor:\\\\.\\DISPLAY2\n", Encoding.UTF8);
                s = new ConfigManager(dir).Load();
                Assert.Equal("monitor:\\\\.\\DISPLAY2", s.FullScreenTarget);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void SaveAndLoad_RoundTripsAllSections()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dt-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var cm = new ConfigManager(dir);
                var s = new AppSettings
                {
                    TargetLanguage = "de", SourceLanguage = "en", HotkeySelection = "Ctrl+Alt+1",
                    HotkeyRegion = "Ctrl+Shift+2", HotkeyFullScreen = "Alt+F12",
                    RegionTranslationEnabled = true, FullScreenTranslationEnabled = false, OcrLanguages = "deu+eng", OcrAutoLanguage = true, OcrPreprocess = "always",
                    OcrCpuSaving = "eco",
                    FullScreenTarget = "monitor:\\\\.\\DISPLAY2", ShowStartupNotification = true, ShowStartupNotificationOnAutostart = true,
                    PopupOpacity = 70, PopupWidth = 720, PopupMaxHeight = 800,
                    PopupPosition = "topright", RepeatInvocation = "ignore", LoggingEnabled = false
                };
                cm.Save(s);
                var loaded = cm.Load();
                Assert.Equal("de", loaded.TargetLanguage);
                Assert.Equal("en", loaded.SourceLanguage);
                Assert.Equal("Ctrl+Alt+1", loaded.HotkeySelection);
                Assert.Equal("Ctrl+Shift+2", loaded.HotkeyRegion);
                Assert.Equal("Alt+F12", loaded.HotkeyFullScreen);
                Assert.True(loaded.RegionTranslationEnabled);
                Assert.False(loaded.FullScreenTranslationEnabled);
                Assert.Equal("deu+eng", loaded.OcrLanguages);
                Assert.True(loaded.OcrAutoLanguage);
                Assert.Equal("always", loaded.OcrPreprocess);
                Assert.Equal("eco", loaded.OcrCpuSaving);
                Assert.Equal("monitor:\\\\.\\DISPLAY2", loaded.FullScreenTarget);
                Assert.True(loaded.ShowStartupNotification);
                Assert.True(loaded.ShowStartupNotificationOnAutostart);
                Assert.Equal(70, loaded.PopupOpacity);
                Assert.Equal(720, loaded.PopupWidth);
                Assert.Equal(800, loaded.PopupMaxHeight);
                Assert.Equal("topright", loaded.PopupPosition);
                Assert.Equal("ignore", loaded.RepeatInvocation);
                Assert.False(loaded.LoggingEnabled);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void InvalidValues_AreClampedOrReset()
        {
            var s = new AppSettings
            {
                TargetLanguage = "xx", SourceLanguage = "yy", TimeoutSec = 1, ChunkSize = 99999,
                ClipboardWaitMs = 1, UiaTimeoutMs = 0, OcrLanguages = "invalid", OcrPreprocess = "weird", OcrCpuSaving = "turbo", FullScreenTarget = "bad-monitor",
                PopupOpacity = 5, PopupWidth = 10, PopupMaxHeight = 99999, PopupPosition = "x", RepeatInvocation = "x"
            };
            s.Normalize();
            Assert.Equal("ru", s.TargetLanguage);
            Assert.Equal("auto", s.SourceLanguage);
            Assert.Equal(3, s.TimeoutSec);
            Assert.Equal(4000, s.ChunkSize);
            Assert.Equal(50, s.ClipboardWaitMs);
            Assert.Equal(100, s.UiaTimeoutMs);
            Assert.Equal("rus+eng", s.OcrLanguages);
            Assert.Equal("auto", s.OcrPreprocess);
            Assert.Equal("fast", s.OcrCpuSaving);
            Assert.Equal("current", s.FullScreenTarget);
            s.FullScreenTarget = "monitor:   ";
            s.Normalize();
            Assert.Equal("current", s.FullScreenTarget);
            s.FullScreenTarget = " monitor:\\\\.\\DISPLAY2 ";
            s.Normalize();
            Assert.Equal("monitor:\\\\.\\DISPLAY2", s.FullScreenTarget);
            Assert.Equal(20, s.PopupOpacity);
            Assert.Equal(360, s.PopupWidth);
            Assert.Equal(1200, s.PopupMaxHeight);
            Assert.Equal("auto", s.PopupPosition);
            Assert.Equal("cancel", s.RepeatInvocation);
        }
    }

    public class StartupNotificationTests
    {
        [Theory]
        [InlineData(true, false, true, false)]
        [InlineData(true, true, true, true)]
        [InlineData(false, false, false, false)]
        [InlineData(false, true, false, false)]
        public void Policy_ManualAndAutostart(bool show, bool onAutostart, bool expectedManual, bool expectedAutostart)
        {
            var s = new AppSettings { ShowStartupNotification = show, ShowStartupNotificationOnAutostart = onAutostart };
            Assert.Equal(expectedManual, DesktopTranslatorApplicationContext.ShouldShowStartupNotification(s, false));
            Assert.Equal(expectedAutostart, DesktopTranslatorApplicationContext.ShouldShowStartupNotification(s, true));
        }

        [Fact]
        public void Defaults_ShowOnManualStart_ButNotOnAutostart()
        {
            var s = new AppSettings();
            Assert.True(DesktopTranslatorApplicationContext.ShouldShowStartupNotification(s, false));
            Assert.False(DesktopTranslatorApplicationContext.ShouldShowStartupNotification(s, true));
        }
    }

    public class MonitorManagerTests
    {
        [Fact]
        public void GetChoices_ListsOnlyRealScreensInOrder_WithMonitorLabels()
        {
            var screens = System.Windows.Forms.Screen.AllScreens
                .OrderBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top).ToList();
            var choices = MonitorManager.GetChoices();

            Assert.Equal(screens.Count, choices.Count);
            for (int i = 0; i < screens.Count; i++)
            {
                Assert.Equal("monitor:" + screens[i].DeviceName, choices[i].Target);
                Assert.StartsWith("Монитор " + (i + 1) + " — ", choices[i].DisplayName);
                Assert.Equal(screens[i].Bounds, choices[i].Bounds);
                Assert.Equal(screens[i].Primary, choices[i].IsPrimary);
                var resolved = MonitorManager.ResolveTarget(choices[i].Target);
                Assert.NotNull(resolved);
                Assert.Equal(screens[i].DeviceName, resolved.DeviceName);
            }
            Assert.Null(MonitorManager.ResolveTarget("all"));
            Assert.NotNull(MonitorManager.ResolveTarget("current"));
            Assert.NotNull(MonitorManager.ResolveTarget("monitor:\\\\.\\DT_NOT_CONNECTED"));
        }
    }

    public class CoordinatorTests
    {
        [Fact]
        public void IgnoreMode_DoesNotReplaceCurrentOperation()
        {
            var c = new OperationCoordinator();
            var first = c.Begin(true);
            Assert.NotNull(first);
            Assert.Null(c.Begin(false));
            Assert.True(c.IsCurrent(first));
            c.CancelCurrent();
            Assert.False(c.IsCurrent(first));
            Assert.True(first.Token.IsCancellationRequested);
        }

        [Fact]
        public void CancelMode_CancelsPreviousAndStartsNew()
        {
            var c = new OperationCoordinator();
            var first = c.Begin(true);
            var second = c.Begin(true);
            Assert.True(first.Token.IsCancellationRequested);
            Assert.False(c.IsCurrent(first));
            Assert.True(c.IsCurrent(second));
            c.Complete(second);
            Assert.False(c.IsBusy);
            Assert.False(c.IsCurrent(second));
        }
    }

    public class UpdateParsingTests
    {
        [Theory]
        [InlineData("v2.0.0", 2, 0, 0, 0)]
        [InlineData("v1.0.0", 1, 0, 0, 0)]
        [InlineData("2.1.3-beta", 2, 1, 3, 0)]
        [InlineData("v2.0", 2, 0, 0, 0)]
        public void ParseVersion_Works(string tag, int major, int minor, int build, int revision)
        {
            Assert.Equal(new Version(major, minor, build, revision), UpdateService.ParseVersion(tag));
        }

        [Fact]
        public void ParseVersion_InvalidReturnsNull()
        {
            Assert.Null(UpdateService.ParseVersion("latest"));
            Assert.Null(UpdateService.ParseVersion(""));
        }

        [Fact]
        public void FindChecksum_FindsHashForAssetOnly()
        {
            string a = new string('a', 64);
            string b = new string('b', 64);
            string sums = b + "  DesktopTranslator.exe\r\n" + a + "  DesktopTranslator-Setup.exe\r\n";
            Assert.Equal(a, UpdateService.FindChecksum(sums, "DesktopTranslator-Setup.exe"));
            Assert.Equal("", UpdateService.FindChecksum(sums, "Other.exe"));
        }

        [Fact]
        public void Repository_IsTakenFromBuildMetadata()
        {
            Assert.Equal("DeskHunt/DesktopTranslator", new UpdateService().Repository);
        }
    }
}
