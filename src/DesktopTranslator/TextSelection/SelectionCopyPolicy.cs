using System.Collections.Generic;

namespace DesktopTranslator
{
    public enum SelectionCopyShortcut
    {
        CtrlInsert,
        CtrlC,
        CtrlShiftC
    }

    // Терминалы и консоли не получают Ctrl+C как «копировать» без выделения:
    // в них Ctrl+C может прервать выполняемую команду. Для них используются только безопасные сочетания копирования.
    public static class SelectionCopyPolicy
    {
        private static readonly HashSet<string> ConsoleWindowClasses = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase)
        {
            "ConsoleWindowClass",
            "CASCADIA_HOSTING_WINDOW_CLASS",
            "VirtualConsoleClass",
            "mintty",
            "PuTTY"
        };

        private static readonly HashSet<string> ConsoleProcessNames = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase)
        {
            "cmd", "conhost", "OpenConsole", "WindowsTerminal", "powershell", "pwsh",
            "mintty", "putty", "wezterm-gui", "alacritty", "ConEmu", "ConEmu64", "far"
        };

        public static bool IsConsoleLike(string windowClass, string processName)
        {
            string cls = (windowClass ?? "").Trim();
            if (cls.Length > 0 && ConsoleWindowClasses.Contains(cls)) return true;
            string proc = (processName ?? "").Trim();
            if (proc.EndsWith(".exe", System.StringComparison.OrdinalIgnoreCase))
                proc = proc.Substring(0, proc.Length - 4);
            return proc.Length > 0 && ConsoleProcessNames.Contains(proc);
        }

        public static List<SelectionCopyShortcut> GetCopyShortcuts(bool consoleLike)
        {
            if (consoleLike)
            {
                return new List<SelectionCopyShortcut>
                {
                    SelectionCopyShortcut.CtrlInsert,
                    SelectionCopyShortcut.CtrlShiftC
                };
            }
            // В обычных GUI-программах Ctrl+C — самый совместимый вариант (включая Obsidian/Electron,
            // где Ctrl+Insert может быть не привязан к копированию); Ctrl+Insert — резервный.
            return new List<SelectionCopyShortcut>
            {
                SelectionCopyShortcut.CtrlC,
                SelectionCopyShortcut.CtrlInsert
            };
        }

        public static string GetShortcutName(SelectionCopyShortcut shortcut)
        {
            switch (shortcut)
            {
                case SelectionCopyShortcut.CtrlInsert: return "Ctrl+Insert";
                case SelectionCopyShortcut.CtrlC: return "Ctrl+C";
                case SelectionCopyShortcut.CtrlShiftC: return "Ctrl+Shift+C";
                default: return shortcut.ToString();
            }
        }
    }
}
