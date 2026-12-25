using System;
using System.Linq;
using DesktopTranslator;
using Xunit;

namespace DesktopTranslator.Tests
{
    public class SelectionCopyPolicyTests
    {
        [Theory]
        [InlineData("ConsoleWindowClass", "cmd.exe", true)]
        [InlineData("CASCADIA_HOSTING_WINDOW_CLASS", "WindowsTerminal", true)]
        [InlineData("mintty", "mintty", true)]
        [InlineData("PuTTY", "putty", true)]
        [InlineData("SomeWindow", "OpenConsole", true)]
        [InlineData("SomeWindow", "powershell", true)]
        [InlineData("SomeWindow", "pwsh.exe", true)]
        [InlineData("WindowsForms10.Window.8.app", "DesktopTranslator", false)]
        [InlineData("Chrome_WidgetWin_1", "chrome", false)]
        [InlineData("Chrome_WidgetWin_1", "VSCodium", false)]
        [InlineData("CabinetWClass", "explorer", false)]
        [InlineData("", "", false)]
        public void ConsoleLike_Detection(string windowClass, string processName, bool expected)
        {
            Assert.Equal(expected, SelectionCopyPolicy.IsConsoleLike(windowClass, processName));
        }

        [Fact]
        public void ConsoleShortcuts_NeverUseCtrlC()
        {
            var shortcuts = SelectionCopyPolicy.GetCopyShortcuts(true);
            Assert.Equal(new[] { SelectionCopyShortcut.CtrlInsert, SelectionCopyShortcut.CtrlShiftC }, shortcuts);
            Assert.DoesNotContain(SelectionCopyShortcut.CtrlC, shortcuts);
            Assert.Equal("Ctrl+Insert", SelectionCopyPolicy.GetShortcutName(SelectionCopyShortcut.CtrlInsert));
            Assert.Equal("Ctrl+Shift+C", SelectionCopyPolicy.GetShortcutName(SelectionCopyShortcut.CtrlShiftC));
            Assert.Equal("Ctrl+C", SelectionCopyPolicy.GetShortcutName(SelectionCopyShortcut.CtrlC));
        }

        [Fact]
        public void GuiShortcuts_TryCtrlCFirstThenSafeCopyFallback()
        {
            var shortcuts = SelectionCopyPolicy.GetCopyShortcuts(false);
            Assert.Equal(new[] { SelectionCopyShortcut.CtrlC, SelectionCopyShortcut.CtrlInsert }, shortcuts);
            Assert.DoesNotContain(SelectionCopyShortcut.CtrlShiftC, shortcuts);
        }

        [Fact]
        public void ProcessElevation_InvalidPid_IsSafe()
        {
            Assert.False(ProcessElevation.IsProcessElevated(0));
            Assert.False(ProcessElevation.IsProcessElevated(-1));
            Assert.False(ProcessElevation.IsProcessElevated(int.MaxValue));
            Assert.Equal(ProcessElevation.IsCurrentProcessElevated(), ProcessElevation.IsCurrentProcessElevated());
        }

        [Fact]
        public void SelectionPrompt_ElevatedTarget_OffersAdminRestartAndRegionHint()
        {
            var settings = new AppSettings { RegionTranslationEnabled = true, HotkeyRegion = "Ctrl+F2" };
            var selection = new SelectionResult { ElevatedTargetBlocked = true };
            SelectionPrompt prompt = SelectionPromptBuilder.Build(settings, selection);

            Assert.Equal(SelectionRecoveryAction.RestartAsAdministrator, prompt.Action);
            Assert.Equal("Запустить от администратора", prompt.ActionText);
            Assert.Contains("запущена от имени администратора", prompt.Message);
            Assert.Contains("Ctrl+F2", prompt.Message);
            Assert.Contains("распознаётся локально", prompt.Message);

            settings.RegionTranslationEnabled = false;
            SelectionPrompt disabled = SelectionPromptBuilder.Build(settings, selection);
            Assert.Equal(SelectionRecoveryAction.RestartAsAdministrator, disabled.Action);
            Assert.Contains("Распознавание OCR", disabled.Message);
        }

        [Fact]
        public void TrayTooltip_IsProductNameWithVersionInParentheses()
        {
            Assert.Equal("Desktop Translator (2.2.1)", DesktopTranslatorApplicationContext.GetTrayTooltip());
            Assert.True(DesktopTranslatorApplicationContext.GetTrayTooltip().Length <= 63);
        }

        [Fact]
        public void WindowActivation_InvalidHandle_IsSafe()
        {
            Assert.False(WindowActivation.BringToForeground(IntPtr.Zero));
            Assert.False(WindowActivation.BringToForeground(new IntPtr(-12345)));
        }

        [Fact]
        public void SelectionPrompt_NormalEmpty_UsesHotkeyAndRegionAction()
        {
            var settings = new AppSettings { HotkeySelection = "Ctrl+F1", RegionTranslationEnabled = true };
            var selection = new SelectionResult { Error = "clipboard busy" };
            SelectionPrompt prompt = SelectionPromptBuilder.Build(settings, selection);

            Assert.Equal(SelectionRecoveryAction.TranslateRegion, prompt.Action);
            Assert.Equal("Перевести область экрана", prompt.ActionText);
            Assert.Contains("Ctrl+F1", prompt.Message);
            Assert.Contains("clipboard busy", prompt.Message);
            Assert.DoesNotContain("администратора", prompt.Message);

            settings.RegionTranslationEnabled = false;
            settings.HotkeySelection = "";
            SelectionPrompt disabled = SelectionPromptBuilder.Build(settings, selection);
            Assert.Equal(SelectionRecoveryAction.None, disabled.Action);
            Assert.Contains("из меню трея", disabled.Message);
            Assert.Contains("отключён", disabled.Message);
        }
    }
}
