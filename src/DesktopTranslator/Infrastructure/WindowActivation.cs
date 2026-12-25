using System;

namespace DesktopTranslator
{
    // Возвращает фокус конкретному окну после UAC-запроса или перезапуска.
    // Используется только повышенным процессом для окна-источника выделенного текста.
    public static class WindowActivation
    {
        public static bool BringToForeground(IntPtr window)
        {
            if (window == IntPtr.Zero || !NativeMethods.IsWindow(window)) return false;
            try
            {
                NativeMethods.ShowWindow(window, 9); // SW_RESTORE
                IntPtr foreground = NativeMethods.GetForegroundWindow();
                uint currentThread = NativeMethods.GetCurrentThreadId();
                uint foregroundThread = 0;
                if (foreground != IntPtr.Zero)
                {
                    uint foregroundPid;
                    foregroundThread = NativeMethods.GetWindowThreadProcessId(foreground, out foregroundPid);
                }
                uint targetPid;
                uint targetThread = NativeMethods.GetWindowThreadProcessId(window, out targetPid);
                bool attachedForeground = foregroundThread != 0 && foregroundThread != currentThread &&
                                          NativeMethods.AttachThreadInput(currentThread, foregroundThread, true);
                bool attachedTarget = targetThread != 0 && targetThread != currentThread &&
                                      NativeMethods.AttachThreadInput(currentThread, targetThread, true);
                try
                {
                    NativeMethods.BringWindowToTop(window);
                    bool result = NativeMethods.SetForegroundWindow(window);
                    return result || NativeMethods.GetForegroundWindow() == window;
                }
                finally
                {
                    if (attachedTarget) NativeMethods.AttachThreadInput(currentThread, targetThread, false);
                    if (attachedForeground) NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
