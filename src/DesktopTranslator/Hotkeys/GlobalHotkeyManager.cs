using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace DesktopTranslator
{
    public enum HotkeyAction
    {
        TranslateSelection = 1001,
        TranslateRegion = 1002,
        TranslateFullScreen = 1003,
        Escape = 1099
    }

    public enum HotkeyRegistrationState
    {
        Registered,
        NotRegistered,
        Conflict,
        Error,
        Duplicate,
        Invalid,
        Disabled
    }

    public sealed class HotkeyStatusInfo
    {
        public HotkeyAction Action { get; set; }
        public string ActionName { get; set; } = "";
        public string HotkeyText { get; set; } = "";
        public HotkeyRegistrationState State { get; set; } = HotkeyRegistrationState.NotRegistered;
        public int Win32Error { get; set; }
        public string Message { get; set; } = "";

        public bool Registered { get { return State == HotkeyRegistrationState.Registered; } }

        public string DisplayStatus
        {
            get
            {
                switch (State)
                {
                    case HotkeyRegistrationState.Registered: return "Зарегистрирована";
                    case HotkeyRegistrationState.NotRegistered: return "Не зарегистрирована";
                    case HotkeyRegistrationState.Conflict: return "Конфликт с другой программой";
                    case HotkeyRegistrationState.Duplicate: return "Конфликт внутри программы";
                    case HotkeyRegistrationState.Invalid: return "Некорректное сочетание";
                    case HotkeyRegistrationState.Disabled: return "Отключена";
                    default: return Win32Error != 0 ? "Ошибка регистрации (код " + Win32Error + ")" : "Ошибка регистрации";
                }
            }
        }
    }

    public sealed class HotkeyResetResult
    {
        public bool Ok;
        public IReadOnlyList<HotkeyStatusInfo> Statuses;
        public string ActualSelection = "";
        public string ActualRegion = "";
        public string ActualFullScreen = "";
    }

    public static class HotkeyGesture
    {
        private static readonly Dictionary<string, uint> KeyAliases = BuildKeyAliases();
        private static readonly Dictionary<uint, string> KeyCanonical = BuildKeyCanonical();

        private static Dictionary<string, uint> BuildKeyAliases()
        {
            var d = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            Action<string, uint> add = (name, vk) => d[name] = vk;

            add("Backspace", 0x08); add("Back", 0x08);
            add("Tab", 0x09);
            add("Enter", 0x0D); add("Return", 0x0D);
            add("Pause", 0x13); add("Break", 0x13);
            add("CapsLock", 0x14); add("Capital", 0x14);
            add("Escape", 0x1B); add("Esc", 0x1B);
            add("Space", 0x20); add("Spacebar", 0x20);
            add("PageUp", 0x21); add("PgUp", 0x21);
            add("PageDown", 0x22); add("PgDn", 0x22);
            add("End", 0x23);
            add("Home", 0x24);
            add("Left", 0x25);
            add("Up", 0x26);
            add("Right", 0x27);
            add("Down", 0x28);
            add("PrintScreen", 0x2C); add("PrtSc", 0x2C); add("Snapshot", 0x2C);
            add("Insert", 0x2D); add("Ins", 0x2D);
            add("Delete", 0x2E); add("Del", 0x2E);

            for (int i = 0; i <= 9; i++) add("Num" + i, (uint)(0x60 + i));
            add("NumMultiply", 0x6A); add("Multiply", 0x6A);
            add("NumAdd", 0x6B); add("Add", 0x6B);
            add("NumSeparator", 0x6C); add("Separator", 0x6C);
            add("NumSubtract", 0x6D); add("Subtract", 0x6D);
            add("NumDecimal", 0x6E); add("Decimal", 0x6E);
            add("NumDivide", 0x6F); add("Divide", 0x6F);

            add("Semicolon", 0xBA); add("OemSemicolon", 0xBA); add("Oem1", 0xBA);
            add("Plus", 0xBB); add("Oemplus", 0xBB); add("OemPlus", 0xBB);
            add("Comma", 0xBC); add("OemComma", 0xBC);
            add("Minus", 0xBD); add("OemMinus", 0xBD);
            add("Period", 0xBE); add("OemPeriod", 0xBE);
            add("Slash", 0xBF); add("OemQuestion", 0xBF); add("Oem2", 0xBF);
            add("Tilde", 0xC0); add("OemTilde", 0xC0); add("Oem3", 0xC0);
            add("LBracket", 0xDB); add("OemOpenBrackets", 0xDB); add("Oem4", 0xDB);
            add("Backslash", 0xDC); add("OemPipe", 0xDC); add("Oem5", 0xDC); add("OemBackslash", 0xE2);
            add("RBracket", 0xDD); add("OemCloseBrackets", 0xDD); add("Oem6", 0xDD);
            add("Quote", 0xDE); add("OemQuotes", 0xDE); add("Oem7", 0xDE);
            add("IntlBackslash", 0xE2); add("Oem8", 0xE2);
            return d;
        }

        private static Dictionary<uint, string> BuildKeyCanonical()
        {
            var d = new Dictionary<uint, string>();
            Action<uint, string> add = (vk, name) => { if (!d.ContainsKey(vk)) d[vk] = name; };
            add(0x08, "Backspace"); add(0x09, "Tab"); add(0x0D, "Enter"); add(0x13, "Pause");
            add(0x14, "CapsLock"); add(0x1B, "Escape"); add(0x20, "Space");
            add(0x21, "PageUp"); add(0x22, "PageDown"); add(0x23, "End"); add(0x24, "Home");
            add(0x25, "Left"); add(0x26, "Up"); add(0x27, "Right"); add(0x28, "Down");
            add(0x2C, "PrintScreen"); add(0x2D, "Insert"); add(0x2E, "Delete");
            for (int i = 0; i <= 9; i++) add((uint)(0x60 + i), "Num" + i);
            add(0x6A, "NumMultiply"); add(0x6B, "NumAdd"); add(0x6C, "NumSeparator");
            add(0x6D, "NumSubtract"); add(0x6E, "NumDecimal"); add(0x6F, "NumDivide");
            add(0xBA, "Semicolon"); add(0xBB, "Plus"); add(0xBC, "Comma"); add(0xBD, "Minus");
            add(0xBE, "Period"); add(0xBF, "Slash"); add(0xC0, "Tilde"); add(0xDB, "LBracket");
            add(0xDC, "Backslash"); add(0xDD, "RBracket"); add(0xDE, "Quote"); add(0xE2, "IntlBackslash");
            return d;
        }

        public static bool TryParse(string text, out uint mods, out uint vk)
        {
            mods = 0;
            vk = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string[] parts = text.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) return false;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                string p = parts[i].Trim().ToLowerInvariant();
                if (p == "ctrl" || p == "control") mods |= NativeMethods.MOD_CONTROL;
                else if (p == "alt") mods |= NativeMethods.MOD_ALT;
                else if (p == "shift") mods |= NativeMethods.MOD_SHIFT;
                else if (p == "win" || p == "windows") mods |= NativeMethods.MOD_WIN;
                else return false;
            }
            string keyName = parts[parts.Length - 1].Trim();
            if (!TryParseKeyName(keyName, out vk)) return false;
            return mods != 0;
        }

        private static bool TryParseKeyName(string keyName, out uint vk)
        {
            vk = 0;
            if (string.IsNullOrEmpty(keyName)) return false;
            if (keyName.Length == 1)
            {
                char c = char.ToUpperInvariant(keyName[0]);
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
                {
                    vk = c;
                    return true;
                }
                return false;
            }
            if ((keyName[0] == 'F' || keyName[0] == 'f') &&
                int.TryParse(keyName.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out int n) &&
                n >= 1 && n <= 24)
            {
                vk = (uint)(0x70 + n - 1);
                return true;
            }
            return KeyAliases.TryGetValue(keyName, out vk);
        }

        private static bool TryGetKeyName(uint vk, out string name)
        {
            name = "";
            if (vk >= 'A' && vk <= 'Z') { name = ((char)vk).ToString(); return true; }
            if (vk >= '0' && vk <= '9') { name = ((char)vk).ToString(); return true; }
            if (vk >= 0x70 && vk <= 0x87) { name = "F" + (vk - 0x70 + 1); return true; }
            return KeyCanonical.TryGetValue(vk, out name);
        }

        public static bool TryFormat(uint vk, uint mods, out string text)
        {
            text = null;
            if (mods == 0) return false;
            string key;
            if (!TryGetKeyName(vk, out key)) return false;
            var parts = new List<string>();
            if ((mods & NativeMethods.MOD_CONTROL) != 0) parts.Add("Ctrl");
            if ((mods & NativeMethods.MOD_ALT) != 0) parts.Add("Alt");
            if ((mods & NativeMethods.MOD_SHIFT) != 0) parts.Add("Shift");
            if ((mods & NativeMethods.MOD_WIN) != 0) parts.Add("Win");
            if (parts.Count == 0) return false;
            parts.Add(key);
            text = string.Join("+", parts);
            return true;
        }

        public static string Normalize(string text)
        {
            uint mods, vk;
            if (!TryParse(text, out mods, out vk)) return (text ?? "").Trim();
            string formatted;
            return TryFormat(vk, mods, out formatted) ? formatted : (text ?? "").Trim();
        }

        public static string Format(uint mods, uint vk)
        {
            string text;
            return TryFormat(vk, mods, out text) ? text : "";
        }

        public static string DescribeForLog(uint mods, uint vk)
        {
            string key;
            TryGetKeyName(vk, out key);
            return "mods=0x" + mods.ToString("X4", CultureInfo.InvariantCulture) +
                   " [Ctrl=" + ((mods & NativeMethods.MOD_CONTROL) != 0) +
                   ", Alt=" + ((mods & NativeMethods.MOD_ALT) != 0) +
                   ", Shift=" + ((mods & NativeMethods.MOD_SHIFT) != 0) +
                   ", Win=" + ((mods & NativeMethods.MOD_WIN) != 0) + "]" +
                   ", vk=0x" + vk.ToString("X2", CultureInfo.InvariantCulture) + " (" + (key ?? "?") + ")";
        }

        // Совместимый метод для существующих вызовов без Win.
        public static string Capture(Keys key, Keys modifiers)
        {
            return Capture(key, modifiers, false);
        }

        public static string Capture(Keys key, Keys modifiers, bool winDown)
        {
            uint mods = 0;
            if ((modifiers & Keys.Control) == Keys.Control) mods |= NativeMethods.MOD_CONTROL;
            if ((modifiers & Keys.Alt) == Keys.Alt) mods |= NativeMethods.MOD_ALT;
            if ((modifiers & Keys.Shift) == Keys.Shift) mods |= NativeMethods.MOD_SHIFT;
            if (winDown) mods |= NativeMethods.MOD_WIN;
            string text;
            return TryFormat((uint)key, mods, out text) ? text : null;
        }
    }

    internal sealed class HotkeyMessageWindow : NativeWindow, IDisposable
    {
        public event Action<int> HotkeyPressed;

        public HotkeyMessageWindow()
        {
            // Message-only window: невидимо, не попадает в Alt+Tab/панель задач, живёт до DestroyHandle.
            var cp = new CreateParams { Parent = new IntPtr(-3) };
            CreateHandle(cp);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                HotkeyLog.Info("WM_HOTKEY received: id=" + id + ", hwnd=0x" + Handle.ToInt64().ToString("X"));
                var handler = HotkeyPressed;
                if (handler != null) handler(id);
                else HotkeyLog.Warn("WM_HOTKEY id=" + id + " has no handler");
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }

    public sealed class GlobalHotkeyManager : IDisposable
    {
        private const int ProbeRegistrationId = 1098;
        private const int ErrorHotkeyAlreadyRegistered = 1409;

        private sealed class Registration
        {
            public HotkeyAction Action;
            public string Text = "";
            public uint Mods;
            public uint Vk;
            public HotkeyRegistrationState State = HotkeyRegistrationState.NotRegistered;
            public int Win32Error;
            public string Message = "";
        }

        private sealed class ParsedSpec
        {
            public HotkeyAction Action;
            public string Raw = "";
            public string Text = "";
            public uint Mods;
            public uint Vk;
            public bool Enabled = true;
            public HotkeyRegistrationState State = HotkeyRegistrationState.Registered;
            public string Error = "";
        }

        private readonly HotkeyMessageWindow _window;
        private readonly Dictionary<HotkeyAction, Registration> _registrations = new Dictionary<HotkeyAction, Registration>();
        private bool _escapeRegistered;
        private bool _disposed;
        private bool _suspended;

        public event Action<HotkeyAction> Pressed;

        public IntPtr MessageWindowHandle { get { return _window.Handle; } }

        public GlobalHotkeyManager()
        {
            _window = new HotkeyMessageWindow();
            _window.HotkeyPressed += OnWindowHotkey;
            HotkeyLog.Info("Hotkey manager initialized: messageWindow=0x" + _window.Handle.ToInt64().ToString("X"));
        }

        public static string GetActionName(HotkeyAction action)
        {
            switch (action)
            {
                case HotkeyAction.TranslateSelection: return "Перевод выделенного текста";
                case HotkeyAction.TranslateRegion: return "Перевод области экрана";
                case HotkeyAction.TranslateFullScreen: return "Перевод всего экрана";
                case HotkeyAction.Escape: return "Закрытие окна перевода (Escape)";
                default: return "Горячая клавиша ID " + (int)action;
            }
        }

        private void OnWindowHotkey(int id)
        {
            HotkeyAction action = (HotkeyAction)id;
            HotkeyLog.Info("Dispatch hotkey: id=" + id + " -> " + action + " (" + GetActionName(action) + ")");
            var handler = Pressed;
            if (handler != null) handler(action);
            else HotkeyLog.Warn("Hotkey handler is not subscribed: id=" + id);
        }

        // Временно снимает только активные основные регистрации, пока пользователь записывает
        // новое сочетание в поле настроек. Состояния сохраняются для Resume.
        public void Suspend()
        {
            if (_suspended) return;
            _suspended = true;
            HotkeyLog.Info("Hotkeys suspended (recording/editing hotkey field)");
            foreach (Registration r in _registrations.Values)
            {
                if (r.State != HotkeyRegistrationState.Registered) continue;
                bool ok = NativeMethods.UnregisterHotKey(_window.Handle, (int)r.Action);
                if (!ok)
                    HotkeyLog.Warn("Suspend UnregisterHotKey failed: id=" + (int)r.Action + " win32=" + Marshal.GetLastWin32Error());
            }
            HotkeyLog.Info("Hotkeys suspended: active registrations temporarily removed");
        }

        public void Resume()
        {
            if (!_suspended) return;
            _suspended = false;
            HotkeyLog.Info("Hotkeys resume requested");
            foreach (Registration r in _registrations.Values)
            {
                if (r.State != HotkeyRegistrationState.Registered) continue;
                bool ok = NativeMethods.RegisterHotKey(_window.Handle, (int)r.Action, r.Mods | NativeMethods.MOD_NOREPEAT, r.Vk);
                if (ok)
                {
                    HotkeyLog.Info("Resume RegisterHotKey success: id=" + (int)r.Action + " gesture=" + r.Text);
                }
                else
                {
                    int err = Marshal.GetLastWin32Error();
                    r.State = err == ErrorHotkeyAlreadyRegistered ? HotkeyRegistrationState.Conflict : HotkeyRegistrationState.Error;
                    r.Win32Error = err;
                    r.Message = BuildRegisterFailure(r.Action, r.Text, err);
                    HotkeyLog.Error("Resume RegisterHotKey failed: id=" + (int)r.Action + " gesture=" + r.Text + " win32=" + err);
                }
            }
            HotkeyLog.Info("Hotkeys resumed: " + FormatStatusesForLog());
        }

        public List<string> RegisterInitial(AppSettings s)
        {
            if (_suspended) Resume();
            HotkeyLog.Info("RegisterInitial begin: " + FormatSettingsForLog(s));
            UnregisterAllActions("register-initial");
            var failures = new List<string>();
            List<ParsedSpec> specs = ParseSpecs(s, failures);
            foreach (ParsedSpec spec in specs)
            {
                var reg = new Registration { Action = spec.Action, Text = spec.Text.Length > 0 ? spec.Text : spec.Raw, Mods = spec.Mods, Vk = spec.Vk };
                if (spec.State == HotkeyRegistrationState.Disabled)
                {
                    reg.State = HotkeyRegistrationState.Disabled;
                    reg.Message = string.IsNullOrEmpty(spec.Error) ? "Комбинация отключена." : spec.Error;
                    _registrations[spec.Action] = reg;
                    HotkeyLog.Info("Hotkey skipped [initial]: id=" + (int)spec.Action + " action=" + spec.Action + " gesture='" + spec.Raw + "' - disabled (" + reg.Message + ")");
                    continue;
                }
                if (spec.State != HotkeyRegistrationState.Registered)
                {
                    reg.State = spec.State;
                    reg.Message = spec.Error;
                    _registrations[spec.Action] = reg;
                    HotkeyLog.Warn("Hotkey not registered: id=" + (int)spec.Action + " action=" + spec.Action + " gesture='" + spec.Raw + "' state=" + spec.State + " reason=" + spec.Error);
                    continue;
                }
                AttemptRegister(reg, "initial");
                _registrations[spec.Action] = reg;
                if (reg.State != HotkeyRegistrationState.Registered) failures.Add(reg.Message);
            }
            HotkeyLog.Info("RegisterInitial finished: " + FormatStatusesForLog() + "; failures=" + failures.Count);
            return failures;
        }

        private static bool IsActionEnabled(AppSettings s, HotkeyAction action)
        {
            switch (action)
            {
                case HotkeyAction.TranslateSelection: return true; // базовый режим работает всегда
                case HotkeyAction.TranslateRegion: return s.RegionTranslationEnabled;
                case HotkeyAction.TranslateFullScreen: return s.FullScreenTranslationEnabled;
                default: return true;
            }
        }

        private static List<ParsedSpec> ParseSpecs(AppSettings s, List<string> failures)
        {
            var specs = new List<ParsedSpec>
            {
                new ParsedSpec { Action = HotkeyAction.TranslateSelection, Raw = s.HotkeySelection ?? "", Enabled = true },
                new ParsedSpec { Action = HotkeyAction.TranslateRegion, Raw = s.HotkeyRegion ?? "", Enabled = s.RegionTranslationEnabled },
                new ParsedSpec { Action = HotkeyAction.TranslateFullScreen, Raw = s.HotkeyFullScreen ?? "", Enabled = s.FullScreenTranslationEnabled }
            };
            var used = new Dictionary<string, HotkeyAction>(StringComparer.OrdinalIgnoreCase);
            foreach (ParsedSpec spec in specs)
            {
                if (!spec.Enabled)
                {
                    spec.State = HotkeyRegistrationState.Disabled;
                    uint disabledMods, disabledVk;
                    spec.Text = HotkeyGesture.TryParse(spec.Raw, out disabledMods, out disabledVk)
                        ? HotkeyGesture.Format(disabledMods, disabledVk)
                        : spec.Raw.Trim();
                    spec.Mods = disabledMods;
                    spec.Vk = disabledVk;
                    spec.Error = "Режим отключён в настройках.";
                    HotkeyLog.Info("Hotkey mode disabled in settings: action=" + spec.Action + " gesture='" + spec.Text + "'; registration skipped");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(spec.Raw))
                {
                    // Пустое поле = пользователь отключил горячую клавишу. Это не ошибка.
                    spec.State = HotkeyRegistrationState.Disabled;
                    spec.Text = "";
                    spec.Mods = 0;
                    spec.Vk = 0;
                    spec.Error = "Комбинация отключена (пустое поле).";
                    HotkeyLog.Info("Hotkey disabled by empty gesture: action=" + spec.Action + "; mode remains enabled, registration skipped");
                    continue;
                }
                uint mods, vk;
                if (!HotkeyGesture.TryParse(spec.Raw, out mods, out vk))
                {
                    spec.State = HotkeyRegistrationState.Invalid;
                    spec.Error = "Некорректное сочетание «" + spec.Raw + "» для функции «" + GetActionName(spec.Action) + "».";
                    spec.Text = spec.Raw.Trim();
                    failures.Add(spec.Error);
                    HotkeyLog.Warn("Hotkey parse failed: action=" + spec.Action + " raw='" + spec.Raw + "'");
                    continue;
                }
                spec.Mods = mods;
                spec.Vk = vk;
                spec.Text = HotkeyGesture.Format(mods, vk);
                HotkeyAction firstAction;
                if (used.TryGetValue(spec.Text, out firstAction))
                {
                    spec.State = HotkeyRegistrationState.Duplicate;
                    spec.Error = "Сочетание " + spec.Text + " уже используется функцией «" + GetActionName(firstAction) + "». Все три комбинации должны быть разными.";
                    failures.Add(GetActionName(spec.Action) + ": " + spec.Error);
                    HotkeyLog.Warn("Hotkey duplicate in settings: action=" + spec.Action + " gesture=" + spec.Text + " firstAction=" + firstAction);
                    continue;
                }
                used[spec.Text] = spec.Action;
            }
            return specs;
        }

        private void AttemptRegister(Registration reg, string phase)
        {
            HotkeyLog.Info("RegisterHotKey attempt [" + phase + "]: id=" + (int)reg.Action + ", action=" + reg.Action +
                           ", gesture=" + reg.Text + ", " + HotkeyGesture.DescribeForLog(reg.Mods, reg.Vk) + ", MOD_NOREPEAT");
            bool ok = NativeMethods.RegisterHotKey(_window.Handle, (int)reg.Action, reg.Mods | NativeMethods.MOD_NOREPEAT, reg.Vk);
            if (ok)
            {
                reg.State = HotkeyRegistrationState.Registered;
                reg.Win32Error = 0;
                reg.Message = "";
                HotkeyLog.Info("RegisterHotKey success [" + phase + "]: id=" + (int)reg.Action + ", action=" + reg.Action + ", gesture=" + reg.Text);
                return;
            }
            int err = Marshal.GetLastWin32Error();
            reg.Win32Error = err;
            reg.State = err == ErrorHotkeyAlreadyRegistered ? HotkeyRegistrationState.Conflict : HotkeyRegistrationState.Error;
            reg.Message = BuildRegisterFailure(reg.Action, reg.Text, err);
            HotkeyLog.Error("RegisterHotKey failed [" + phase + "]: id=" + (int)reg.Action + ", action=" + reg.Action +
                            ", gesture=" + reg.Text + ", win32=" + err + " (" + DescribeWin32Error(err) + ")");
        }

        private static string DescribeWin32Error(int error)
        {
            if (error == ErrorHotkeyAlreadyRegistered) return "ERROR_HOTKEY_ALREADY_REGISTERED";
            if (error == 5) return "ERROR_ACCESS_DENIED";
            if (error == 87) return "ERROR_INVALID_PARAMETER";
            if (error == 6) return "ERROR_INVALID_HANDLE";
            return "Win32 error " + error;
        }

        private string BuildRegisterFailure(HotkeyAction action, string gesture, int err)
        {
            string prefix = GetActionName(action) + ": ";
            if (err == ErrorHotkeyAlreadyRegistered)
                return prefix + "не удалось зарегистрировать " + gesture + ". Это сочетание уже используется другой программой. Выберите другое сочетание.";
            return prefix + "не удалось зарегистрировать " + gesture + " (код ошибки Windows " + err + "). Выберите другое сочетание.";
        }

        private bool UnregisterHotkey(Registration reg, string reason)
        {
            HotkeyLog.Info("UnregisterHotKey attempt [" + reason + "]: id=" + (int)reg.Action + ", action=" + reg.Action + ", gesture=" + reg.Text);
            bool ok = NativeMethods.UnregisterHotKey(_window.Handle, (int)reg.Action);
            if (ok)
            {
                HotkeyLog.Info("UnregisterHotKey success [" + reason + "]: id=" + (int)reg.Action);
                return true;
            }
            int err = Marshal.GetLastWin32Error();
            HotkeyLog.Warn("UnregisterHotKey failed [" + reason + "]: id=" + (int)reg.Action + ", win32=" + err + " (" + DescribeWin32Error(err) + ")");
            return false;
        }

        private static Registration Clone(Registration r)
        {
            if (r == null) return null;
            return new Registration
            {
                Action = r.Action, Text = r.Text, Mods = r.Mods, Vk = r.Vk, State = r.State,
                Win32Error = r.Win32Error, Message = r.Message
            };
        }

        private Dictionary<HotkeyAction, Registration> Snapshot()
        {
            var copy = new Dictionary<HotkeyAction, Registration>();
            foreach (var kv in _registrations) copy[kv.Key] = Clone(kv.Value);
            return copy;
        }

        // Транзакционная замена: сначала освобождаются только изменяемые старые регистрации,
        // затем регистрируются новые. При любой ошибке новые снимаются, старые восстанавливаются.
        public bool TryReplaceAll(AppSettings s, out List<string> failures)
        {
            if (_suspended) Resume();
            failures = new List<string>();
            HotkeyLog.Info("TryReplaceAll begin: old={" + FormatSettingsForLogFromRegistrations() + "}, new={" + FormatSettingsForLog(s) + "}");
            List<ParsedSpec> specs = ParseSpecs(s, failures);
            if (failures.Count > 0)
            {
                HotkeyLog.Warn("TryReplaceAll validation failed: " + string.Join(" | ", failures));
                return false;
            }

            Dictionary<HotkeyAction, Registration> previous = Snapshot();
            var changed = new List<ParsedSpec>();
            foreach (ParsedSpec spec in specs)
            {
                Registration old;
                bool hasOld = previous.TryGetValue(spec.Action, out old);
                bool differs;
                if (spec.State == HotkeyRegistrationState.Disabled)
                    differs = !hasOld || old.State != HotkeyRegistrationState.Disabled;
                else
                    differs = !hasOld || old.State != HotkeyRegistrationState.Registered || old.Mods != spec.Mods || old.Vk != spec.Vk;
                if (differs) changed.Add(spec);
            }
            if (changed.Count == 0)
            {
                foreach (ParsedSpec spec in specs)
                    if (!string.IsNullOrEmpty(spec.Text)) _registrations[spec.Action].Text = spec.Text;
                HotkeyLog.Info("TryReplaceAll no changes: registration states already match settings: " + FormatStatusesForLog());
                return true;
            }

            HotkeyLog.Info("TryReplaceAll changed actions: " + string.Join(", ", changed.Select(x => x.Action.ToString())));
            foreach (ParsedSpec spec in changed)
            {
                Registration old;
                if (previous.TryGetValue(spec.Action, out old) && old.State == HotkeyRegistrationState.Registered)
                    UnregisterHotkey(old, "replace-old:" + spec.Action);
            }

            var newlyRegistered = new List<Registration>();
            bool allOk = true;
            foreach (ParsedSpec spec in changed)
            {
                if (spec.State == HotkeyRegistrationState.Disabled)
                {
                    _registrations[spec.Action] = new Registration
                    {
                        Action = spec.Action, Text = spec.Text.Length > 0 ? spec.Text : spec.Raw, Mods = spec.Mods, Vk = spec.Vk,
                        State = HotkeyRegistrationState.Disabled,
                        Message = string.IsNullOrEmpty(spec.Error) ? "Комбинация отключена." : spec.Error
                    };
                    HotkeyLog.Info("TryReplaceAll disabled action [" + spec.Action + "]: '" + (spec.Text.Length > 0 ? spec.Text : spec.Raw) + "' - registration not created (" + spec.Error + ")");
                    continue;
                }
                var reg = new Registration { Action = spec.Action, Text = spec.Text, Mods = spec.Mods, Vk = spec.Vk };
                AttemptRegister(reg, "replace-new:" + spec.Action);
                _registrations[spec.Action] = reg;
                if (reg.State == HotkeyRegistrationState.Registered) newlyRegistered.Add(reg);
                else
                {
                    failures.Add(reg.Message);
                    allOk = false;
                    break;
                }
            }

            if (!allOk)
            {
                HotkeyLog.Warn("TryReplaceAll failed, restoring previous registrations");
                foreach (Registration reg in newlyRegistered)
                {
                    UnregisterHotkey(reg, "rollback-release-new");
                }
                bool rollbackOk = true;
                foreach (ParsedSpec spec in changed)
                {
                    Registration old;
                    if (!previous.TryGetValue(spec.Action, out old))
                    {
                        _registrations.Remove(spec.Action);
                        continue;
                    }
                    if (old.State == HotkeyRegistrationState.Registered)
                    {
                        var restored = Clone(old);
                        AttemptRegister(restored, "rollback-restore-old:" + spec.Action);
                        _registrations[spec.Action] = restored;
                        if (restored.State != HotkeyRegistrationState.Registered)
                        {
                            rollbackOk = false;
                            failures.Add("Не удалось восстановить прежнюю комбинацию " + old.Text + " для функции «" + GetActionName(old.Action) + "»: " + restored.Message);
                        }
                    }
                    else
                    {
                        _registrations[spec.Action] = Clone(old);
                    }
                }
                HotkeyLog.Error("TryReplaceAll rolled back: " + (rollbackOk ? "old hotkeys restored" : "not all old hotkeys restored") + "; " + FormatStatusesForLog());
                return false;
            }

            foreach (ParsedSpec spec in specs)
            {
                Registration reg = _registrations[spec.Action];
                if (!string.IsNullOrEmpty(spec.Text)) reg.Text = spec.Text;
            }
            HotkeyLog.Info("TryReplaceAll success: " + FormatStatusesForLog());
            return true;
        }

        // Фактическая проверка: зарегистрированные проверяются снятием и повторной регистрацией,
        // незарегистрированные — пробной регистрацией на отдельном ID.
        public List<HotkeyStatusInfo> RefreshStatuses()
        {
            HotkeyLog.Info("RefreshStatuses begin: " + FormatStatusesForLog());
            foreach (HotkeyAction action in new[] { HotkeyAction.TranslateSelection, HotkeyAction.TranslateRegion, HotkeyAction.TranslateFullScreen })
            {
                Registration reg;
                if (!_registrations.TryGetValue(action, out reg)) continue;
                if (reg.State == HotkeyRegistrationState.Registered)
                {
                    if (UnregisterHotkey(reg, "verify-unregister"))
                    {
                        bool ok = NativeMethods.RegisterHotKey(_window.Handle, (int)action, reg.Mods | NativeMethods.MOD_NOREPEAT, reg.Vk);
                        if (ok)
                        {
                            reg.State = HotkeyRegistrationState.Registered;
                            reg.Win32Error = 0;
                            reg.Message = "";
                            HotkeyLog.Info("Verify success: id=" + (int)action + ", gesture=" + reg.Text + " still registered");
                        }
                        else
                        {
                            int err = Marshal.GetLastWin32Error();
                            MarkUnregisteredState(reg, err, "verify-register");
                        }
                    }
                    else
                    {
                        // Регистрация была потеряна. Проверяем, свободна ли комбинация.
                        ProbeFreeOrBusy(reg, "verify-lost");
                    }
                }
                else if (reg.State == HotkeyRegistrationState.Conflict || reg.State == HotkeyRegistrationState.Error || reg.State == HotkeyRegistrationState.NotRegistered)
                {
                    ProbeFreeOrBusy(reg, "verify-unregistered");
                }
            }
            HotkeyLog.Info("RefreshStatuses finished: " + FormatStatusesForLog());
            return GetStatuses();
        }

        private void ProbeFreeOrBusy(Registration reg, string phase)
        {
            bool ok = NativeMethods.RegisterHotKey(_window.Handle, ProbeRegistrationId, reg.Mods | NativeMethods.MOD_NOREPEAT, reg.Vk);
            if (ok)
            {
                bool unreg = NativeMethods.UnregisterHotKey(_window.Handle, ProbeRegistrationId);
                reg.State = HotkeyRegistrationState.NotRegistered;
                reg.Win32Error = 0;
                reg.Message = "Сочетание свободно, но приложением не зарегистрировано.";
                HotkeyLog.Info("Probe [" + phase + "]: id=" + (int)reg.Action + " gesture=" + reg.Text + " is FREE; probe unregistered=" + unreg);
            }
            else
            {
                int err = Marshal.GetLastWin32Error();
                MarkUnregisteredState(reg, err, "probe:" + phase);
            }
        }

        private void MarkUnregisteredState(Registration reg, int err, string phase)
        {
            reg.Win32Error = err;
            if (err == ErrorHotkeyAlreadyRegistered)
            {
                reg.State = HotkeyRegistrationState.Conflict;
                reg.Message = BuildRegisterFailure(reg.Action, reg.Text, err);
                HotkeyLog.Warn("Hotkey verification [" + phase + "]: id=" + (int)reg.Action + " gesture=" + reg.Text + " conflict, win32=" + err);
            }
            else
            {
                reg.State = HotkeyRegistrationState.Error;
                reg.Message = "Ошибка проверки регистрации " + reg.Text + " (код Windows " + err + ").";
                HotkeyLog.Error("Hotkey verification [" + phase + "]: id=" + (int)reg.Action + " gesture=" + reg.Text + " failed, win32=" + err);
            }
        }

        public List<HotkeyStatusInfo> GetStatuses()
        {
            var result = new List<HotkeyStatusInfo>();
            foreach (HotkeyAction action in new[] { HotkeyAction.TranslateSelection, HotkeyAction.TranslateRegion, HotkeyAction.TranslateFullScreen })
            {
                Registration reg;
                _registrations.TryGetValue(action, out reg);
                result.Add(new HotkeyStatusInfo
                {
                    Action = action,
                    ActionName = GetActionName(action),
                    HotkeyText = reg != null ? reg.Text : "",
                    State = reg != null ? reg.State : HotkeyRegistrationState.NotRegistered,
                    Win32Error = reg != null ? reg.Win32Error : 0,
                    Message = reg != null ? reg.Message : ""
                });
            }
            return result;
        }

        public void RegisterEscape()
        {
            if (_escapeRegistered) return;
            _escapeRegistered = NativeMethods.RegisterHotKey(_window.Handle, (int)HotkeyAction.Escape, NativeMethods.MOD_NOREPEAT, NativeMethods.VK_ESCAPE);
            if (_escapeRegistered) HotkeyLog.Info("RegisterHotKey success [escape]: id=" + (int)HotkeyAction.Escape + ", vk=0x1B, mods=0, MOD_NOREPEAT");
            else HotkeyLog.Warn("RegisterHotKey failed [escape]: win32=" + Marshal.GetLastWin32Error());
        }

        public void UnregisterEscape()
        {
            if (!_escapeRegistered) return;
            bool ok = NativeMethods.UnregisterHotKey(_window.Handle, (int)HotkeyAction.Escape);
            _escapeRegistered = false;
            HotkeyLog.Info("UnregisterHotKey [escape]: success=" + ok + (ok ? "" : ", win32=" + Marshal.GetLastWin32Error()));
        }

        private void UnregisterAllActions(string reason)
        {
            foreach (Registration r in _registrations.Values.ToList())
            {
                if (r.State == HotkeyRegistrationState.Registered)
                    UnregisterHotkey(r, reason);
            }
            _registrations.Clear();
        }

        private string FormatStatusesForLog()
        {
            return string.Join("; ", GetStatuses().Select(x =>
                x.Action + "=" + (x.HotkeyText.Length > 0 ? x.HotkeyText : "<empty>") + " [" + x.DisplayStatus +
                (x.Win32Error != 0 ? ", win32=" + x.Win32Error : "") + "]"));
        }

        private static string FormatSettingsForLog(AppSettings s)
        {
            if (s == null) return "<null>";
            return "selection='" + (s.HotkeySelection ?? "") + "', region='" + (s.HotkeyRegion ?? "") +
                   "' (mode=" + (s.RegionTranslationEnabled ? "on" : "off") + "), fullscreen='" + (s.HotkeyFullScreen ?? "") +
                   "' (mode=" + (s.FullScreenTranslationEnabled ? "on" : "off") + "), selectionMode=always-on";
        }

        private string FormatSettingsForLogFromRegistrations()
        {
            return string.Join(", ", _registrations.Values.Select(r =>
                r.Action + "='" + r.Text + "'[" + r.State + (r.Win32Error != 0 ? ",win32=" + r.Win32Error : "") + "]"));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            HotkeyLog.Info("Hotkey manager Dispose begin");
            UnregisterAllActions("dispose");
            UnregisterEscape();
            _window.Dispose();
            HotkeyLog.Info("Hotkey manager disposed: messageWindow destroyed");
        }
    }
}
