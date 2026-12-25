using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Interop.UIAutomationClient;

namespace DesktopTranslator
{
    public sealed class SelectionResult
    {
        public string Text = "";
        public Rectangle Anchor = Rectangle.Empty;
        public bool FromUia;
        public bool FromClipboard;
        public bool ElevatedTargetBlocked;
        public IntPtr TargetWindow = IntPtr.Zero;
        public string Error = "";
        public string TargetProcess = "";
    }

    public sealed class SelectedTextService
    {
        private static readonly object ClipboardGate = new object();

        public Task<SelectionResult> GetSelectedTextAsync(AppSettings settings, CancellationToken ct)
        {
            return Task.Run(() => GetSelectedText(settings, ct), ct);
        }

        private sealed class TargetInfo
        {
            public IntPtr Window = IntPtr.Zero;
            public int ProcessId;
            public string ProcessName = "";
            public string ClassName = "";
            public bool Elevated;
            public bool ConsoleLike;
        }

        private static TargetInfo GetForegroundTarget()
        {
            var info = new TargetInfo();
            try
            {
                info.Window = NativeMethods.GetForegroundWindow();
                if (info.Window == IntPtr.Zero) return info;
                uint pid;
                NativeMethods.GetWindowThreadProcessId(info.Window, out pid);
                info.ProcessId = (int)pid;
                info.ClassName = NativeMethods.GetWindowClassName(info.Window);
                if (info.ProcessId > 0)
                {
                    try
                    {
                        using (Process p = Process.GetProcessById(info.ProcessId))
                            info.ProcessName = p.ProcessName ?? "";
                    }
                    catch { }
                }
                info.Elevated = ProcessElevation.IsProcessElevated(info.ProcessId);
                info.ConsoleLike = SelectionCopyPolicy.IsConsoleLike(info.ClassName, info.ProcessName);
            }
            catch { }
            return info;
        }

        private static SelectionResult GetSelectedText(AppSettings settings, CancellationToken ct)
        {
            var result = new SelectionResult();
            TargetInfo target = GetForegroundTarget();
            result.TargetProcess = target.ProcessName ?? "";
            result.TargetWindow = target.Window;
            bool selfElevated = ProcessElevation.IsCurrentProcessElevated();
            bool elevatedTargetBlocked = target.Elevated && !selfElevated;
            AppLog.Debug("Selection target: hwnd=0x" + target.Window.ToInt64().ToString("X") +
                         ", pid=" + target.ProcessId + ", process='" + target.ProcessName +
                         "', class='" + target.ClassName + "', console=" + target.ConsoleLike +
                         ", elevatedTarget=" + target.Elevated + ", elevatedSelf=" + selfElevated);

            string copyError = "";
            if (elevatedTargetBlocked)
            {
                // UIPI: обычный процесс не может ни внедрить Ctrl+C, ни прочитать данные из процесса
                // с более высоким уровнем целостности. Сначала пробуем только чтение через UI Automation.
                AppLog.Debug("Selection: foreground process is elevated and translator is not; skipping synthetic clipboard copy");
            }
            else
            {
                // Копирование через буфер обмена — основной путь для Electron, Chromium, редакторов и консолей.
                // Оно выполняется ДО UI Automation: обращение к UIA может занять сотни миллисекунд на включение
                // доступности в Electron/Chromium/WebView2 и заблокировать копирование в этот момент.
                string copied = CaptureViaClipboard(settings.ClipboardWaitMs, target.ConsoleLike, ct, out copyError);
                ct.ThrowIfCancellationRequested();
                if (!string.IsNullOrWhiteSpace(copied))
                {
                    result.Text = copied;
                    result.FromClipboard = true;
                    result.Anchor = new Rectangle(Cursor.Position, new Size(1, 1));
                    AppLog.Debug("Selection acquired via clipboard: length=" + copied.Length);
                    return result;
                }
                AppLog.Debug("Clipboard copy returned no text" + (string.IsNullOrEmpty(copyError) ? "" : ": " + copyError));
            }

            AppLog.Debug("Trying UI Automation selection fallback");
            int uiaTimeout = elevatedTargetBlocked ? Math.Max(settings.UiaTimeoutMs, 1500) : settings.UiaTimeoutMs;
            UiaRead uia = RunSta(() => ReadFromUia(), uiaTimeout, new UiaRead());
            ct.ThrowIfCancellationRequested();
            AppLog.Debug("UIA selection: textLen=" + (uia.Text ?? "").Length + ", anchor=" + uia.Anchor);
            if (!string.IsNullOrWhiteSpace(uia.Text))
            {
                result.Text = uia.Text;
                result.FromUia = true;
                result.Anchor = (uia.Anchor.Width > 0 && uia.Anchor.Height > 0)
                    ? uia.Anchor
                    : new Rectangle(Cursor.Position, new Size(1, 1));
                return result;
            }

            result.Anchor = new Rectangle(Cursor.Position, new Size(1, 1));
            result.Error = copyError ?? "";
            result.ElevatedTargetBlocked = elevatedTargetBlocked;
            if (elevatedTargetBlocked)
                AppLog.Warn("Selection unavailable: foreground process is elevated (process='" + target.ProcessName +
                            "', pid=" + target.ProcessId + ") and Desktop Translator is not elevated");
            return result;
        }

        private sealed class UiaRead
        {
            public string Text = "";
            public Rectangle Anchor = Rectangle.Empty;
        }

        private const string UiaClsid = "FF48DBA4-60EF-4201-AA87-54103EEF594E"; // CLSID_CUIAutomation

        private static UiaRead ReadFromUia()
        {
            var data = new UiaRead();
            try
            {
                // COM UI Automation Windows без WPF-рантайма (меньший размер одиночного EXE).
                Type comType = Type.GetTypeFromCLSID(new Guid(UiaClsid));
                if (comType == null) return data;
                var automation = Activator.CreateInstance(comType) as IUIAutomation;
                if (automation == null) return data;
                IUIAutomationElement current = automation.GetFocusedElement();
                if (current == null) return data;
                IUIAutomationTreeWalker walker = null;
                try { walker = automation.ControlViewWalker; } catch { }

                // Фокус может находиться на дочернем элементе редактора, а TextPattern с выделением — на документе выше.
                for (int depth = 0; current != null && depth < 6; depth++)
                {
                    string text;
                    Rectangle anchor;
                    if (TryReadElementSelection(current, out text, out anchor))
                    {
                        data.Text = text;
                        data.Anchor = anchor;
                        return data;
                    }
                    if (walker == null) break;
                    try { current = walker.GetParentElement(current); }
                    catch { break; }
                }
            }
            catch
            {
            }
            return data;
        }

        private static bool TryReadElementSelection(IUIAutomationElement element, out string text, out Rectangle anchor)
        {
            text = "";
            anchor = Rectangle.Empty;
            try
            {
                object patternObj = element.GetCurrentPattern(UIA_PatternIds.UIA_TextPatternId);
                var tp = patternObj as IUIAutomationTextPattern;
                if (tp == null) return false;
                IUIAutomationTextRangeArray ranges = tp.GetSelection();
                if (ranges == null || ranges.Length == 0) return false;

                var sb = new StringBuilder();
                double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
                bool anyRect = false;
                int count = ranges.Length;
                for (int i = 0; i < count; i++)
                {
                    IUIAutomationTextRange range = ranges.GetElement(i);
                    if (range == null) continue;
                    try
                    {
                        string t = range.GetText(-1);
                        if (!string.IsNullOrEmpty(t)) sb.Append(t);
                    }
                    catch { }
                    try
                    {
                        double[] rects = range.GetBoundingRectangles();
                        if (rects == null) continue;
                        for (int j = 0; j + 3 < rects.Length; j += 4)
                        {
                            double x = rects[j], y = rects[j + 1], w = rects[j + 2], h = rects[j + 3];
                            if (double.IsNaN(x) || double.IsNaN(y) || double.IsNaN(w) || double.IsNaN(h)) continue;
                            if (w <= 0.5 || h <= 0.5) continue;
                            if (x < -50000 || y < -50000 || x > 50000 || y > 50000) continue;
                            anyRect = true;
                            minX = Math.Min(minX, x); minY = Math.Min(minY, y);
                            maxX = Math.Max(maxX, x + w); maxY = Math.Max(maxY, y + h);
                        }
                    }
                    catch { }
                }
                string result = sb.ToString();
                if (string.IsNullOrWhiteSpace(result)) return false;
                text = result;
                if (anyRect)
                {
                    Rectangle vs = SystemInformation.VirtualScreen;
                    int left = Math.Max(vs.Left - 100, (int)Math.Floor(minX));
                    int top = Math.Max(vs.Top - 100, (int)Math.Floor(minY));
                    int right = Math.Min(vs.Right + 100, (int)Math.Ceiling(maxX));
                    int bottom = Math.Min(vs.Bottom + 100, (int)Math.Ceiling(maxY));
                    if (right - left >= 1 && bottom - top >= 1)
                        anchor = Rectangle.FromLTRB(left, top, right, bottom);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static T RunSta<T>(Func<T> func, int timeoutMs, T fallback)
        {
            T result = fallback;
            using (var done = new ManualResetEventSlim(false))
            {
                var thread = new Thread(() =>
                {
                    try { result = func(); }
                    catch { }
                    finally { try { done.Set(); } catch { } }
                });
                thread.IsBackground = true;
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                if (!done.Wait(Math.Max(50, timeoutMs))) return fallback;
                return result;
            }
        }

        private static string CaptureViaClipboard(int clipboardWaitMs, bool consoleLike, CancellationToken ct, out string error)
        {
            error = "";
            if (!Monitor.TryEnter(ClipboardGate, 1200))
            {
                error = "Предыдущий запрос буфера обмена ещё выполняется.";
                return "";
            }
            try
            {
                int waitMs = Math.Max(250, Math.Min(2000, clipboardWaitMs));
                int timeout = waitMs * 4 + 4000;
                string text = "";
                string localError = "";
                string got = RunSta(() =>
                {
                    localError = "";
                    try { return CaptureViaClipboardCore(waitMs, consoleLike, ct); }
                    catch (OperationCanceledException) { localError = "cancelled"; return ""; }
                    catch (Exception ex) { localError = ex.Message; return ""; }
                }, timeout, "");
                if (localError == "cancelled") ct.ThrowIfCancellationRequested();
                text = got ?? "";
                if (text.Length == 0 && localError.Length > 0) error = localError;
                return text;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return "";
            }
            finally
            {
                Monitor.Exit(ClipboardGate);
            }
        }

        private static string CaptureViaClipboardCore(int waitMs, bool consoleLike, CancellationToken ct)
        {
            int started = Environment.TickCount;
            string oldText;
            IDataObject snapshot = SnapshotClipboard(out oldText);
            string got = "";
            bool clipboardTouched = false;
            uint seqOwnedByUs = 0;
            List<SelectionCopyShortcut> shortcuts = SelectionCopyPolicy.GetCopyShortcuts(consoleLike);
            string shortcutNames = string.Join("/", shortcuts.ConvertAll(s => SelectionCopyPolicy.GetShortcutName(s)));
            try
            {
                // Ждём отпускания модификаторов, иначе синтетическое сочетание может прийти как другое.
                int modStart = Environment.TickCount;
                while (unchecked(Environment.TickCount - modStart) < 900)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!NativeMethods.IsAnyModifierDown()) break;
                    Thread.Sleep(15);
                }
                ct.ThrowIfCancellationRequested();

                bool inputBlocked = false;
                for (int round = 1; round <= 2 && got.Length == 0 && !inputBlocked; round++)
                {
                    foreach (SelectionCopyShortcut shortcut in shortcuts)
                    {
                        if (got.Length > 0) break;
                        ct.ThrowIfCancellationRequested();
                        try { Clipboard.Clear(); } catch (Exception ex) { AppLog.Debug("Clipboard clear failed: " + ex.GetType().Name); }
                        clipboardTouched = true;
                        uint seqAfterClear = NativeMethods.GetClipboardSequenceNumber();
                        seqOwnedByUs = seqAfterClear;

                        int inputError;
                        bool sent = InputSimulator.SendShortcut(shortcut, out inputError);
                        string shortcutName = SelectionCopyPolicy.GetShortcutName(shortcut);
                        if (!sent)
                        {
                            AppLog.Debug("Clipboard capture shortcut " + shortcutName + " SendInput failed: win32=" + inputError);
                            if (inputError == 5) { inputBlocked = true; break; }
                            continue;
                        }

                        int waitStart = Environment.TickCount;
                        while (unchecked(Environment.TickCount - waitStart) < waitMs)
                        {
                            ct.ThrowIfCancellationRequested();
                            Thread.Sleep(15);
                            uint seq = NativeMethods.GetClipboardSequenceNumber();
                            if (seq == seqAfterClear) continue;
                            try
                            {
                                if (Clipboard.ContainsText())
                                {
                                    string t = Clipboard.GetText();
                                    if (!string.IsNullOrEmpty(t))
                                    {
                                        got = t;
                                        seqOwnedByUs = seq;
                                        break;
                                    }
                                }
                                else
                                {
                                    // Наш Ctrl+C/Insert изменил буфер, но текста в нём нет; запоминаем
                                    // последовательность, чтобы восстановить прежний буфер в finally.
                                    seqOwnedByUs = seq;
                                }
                            }
                            catch { }
                        }
                        if (got.Length == 0)
                        {
                            try
                            {
                                uint seq = NativeMethods.GetClipboardSequenceNumber();
                                if (seq != seqAfterClear)
                                {
                                    seqOwnedByUs = seq;
                                    if (Clipboard.ContainsText())
                                    {
                                        string t = Clipboard.GetText();
                                        if (!string.IsNullOrEmpty(t)) got = t;
                                    }
                                }
                            }
                            catch { }
                        }
                        AppLog.Debug("Clipboard capture round " + round + " shortcut " + shortcutName + ": gotLen=" + got.Length +
                                     ", elapsedMs=" + unchecked(Environment.TickCount - started) +
                                     ", modifiersWaitMs=" + unchecked(modStart - started) +
                                     ", console=" + consoleLike);
                    }
                    if (got.Length == 0 && !inputBlocked && round < 2) Thread.Sleep(100);
                }
                AppLog.Debug("Clipboard capture finished: gotLen=" + got.Length + ", totalMs=" + unchecked(Environment.TickCount - started) +
                             ", console=" + consoleLike + ", shortcuts=" + shortcutNames);
                return got;
            }
            finally
            {
                if (clipboardTouched)
                {
                    // Восстанавливаем буфер, только пока в нём наши данные. Если пользователь успел
                    // скопировать что-то своё, его содержимое не затираем.
                    uint current = NativeMethods.GetClipboardSequenceNumber();
                    if (current == seqOwnedByUs)
                        RestoreClipboard(snapshot, oldText);
                    else
                        AppLog.Debug("Clipboard not restored: clipboard sequence changed by another copy");
                }
            }
        }

        private static IDataObject SnapshotClipboard(out string oldText)
        {
            oldText = "";
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (Clipboard.ContainsText()) oldText = Clipboard.GetText();
                    IDataObject src = Clipboard.GetDataObject();
                    if (src == null) return null;
                    string[] formats = src.GetFormats(false);
                    if (formats == null || formats.Length == 0) return null;
                    var copy = new DataObject();
                    int copied = 0;
                    foreach (string f in formats)
                    {
                        try
                        {
                            object data = src.GetData(f, false);
                            if (data != null)
                            {
                                copy.SetData(f, false, data);
                                copied++;
                            }
                        }
                        catch { }
                    }
                    return copied > 0 ? copy : null;
                }
                catch
                {
                    Thread.Sleep(30);
                }
            }
            return null;
        }

        private static void RestoreClipboard(IDataObject snapshot, string oldText)
        {
            if (snapshot != null)
            {
                for (int i = 0; i < 3; i++)
                {
                    try { Clipboard.SetDataObject(snapshot, true); return; }
                    catch { Thread.Sleep(40); }
                }
                AppLog.Warn("Failed to restore full clipboard, falling back to text");
            }
            if (!string.IsNullOrEmpty(oldText))
            {
                for (int i = 0; i < 3; i++)
                {
                    try { Clipboard.SetText(oldText); return; }
                    catch { Thread.Sleep(40); }
                }
            }
            else
            {
                try { Clipboard.Clear(); } catch { }
            }
        }
    }
}
