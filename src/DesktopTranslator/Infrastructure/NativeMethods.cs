using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopTranslator
{
    internal static class NativeMethods
    {
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        public const uint MOD_NOREPEAT = 0x4000;

        public const int WM_HOTKEY = 0x0312;
        public const int VK_CONTROL = 0x11;
        public const int VK_MENU = 0x12;
        public const int VK_SHIFT = 0x10;
        public const int VK_LWIN = 0x5B;
        public const int VK_RWIN = 0x5C;
        public const int VK_ESCAPE = 0x1B;
        public const int VK_LBUTTON = 0x01;
        public const byte VK_C = 0x43;

        public const uint KEYEVENTF_KEYUP = 0x0002;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        public static extern uint MapVirtualKey(uint uCode, uint uMapType);

        [DllImport("user32.dll")]
        public static extern uint GetClipboardSequenceNumber();

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maxCount);

        public static string GetWindowClassName(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return "";
            try
            {
                var sb = new StringBuilder(256);
                int len = GetClassName(hWnd, sb, sb.Capacity);
                return len > 0 ? sb.ToString(0, len) : "";
            }
            catch
            {
                return "";
            }
        }

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [DllImport("dwmapi.dll")]
        public static extern int DwmFlush();

        [DllImport("user32.dll")]
        public static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("shcore.dll")]
        public static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
            public POINT(int x, int y) { X = x; Y = y; }
        }

        public static void SendKey(byte vk, bool keyUp)
        {
            byte scan = (byte)MapVirtualKey(vk, 0);
            keybd_event(vk, scan, keyUp ? KEYEVENTF_KEYUP : 0, UIntPtr.Zero);
        }

        public static void SendCtrlC()
        {
            SendKey((byte)VK_CONTROL, false);
            System.Threading.Thread.Sleep(20);
            SendKey(VK_C, false);
            System.Threading.Thread.Sleep(40);
            SendKey(VK_C, true);
            System.Threading.Thread.Sleep(20);
            SendKey((byte)VK_CONTROL, true);
        }

        public static bool IsKeyDown(int vk)
        {
            return (GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        public static bool IsAnyModifierDown()
        {
            return IsKeyDown(VK_CONTROL) || IsKeyDown(VK_MENU) || IsKeyDown(VK_SHIFT) ||
                   IsKeyDown(VK_LWIN) || IsKeyDown(VK_RWIN);
        }

        public static bool IsLeftMouseDown()
        {
            return IsKeyDown(VK_LBUTTON);
        }
    }

    internal static class DpiHelper
    {
        public static double GetScaleAt(Point screenPoint)
        {
            try
            {
                IntPtr monitor = NativeMethods.MonitorFromPoint(new NativeMethods.POINT(screenPoint.X, screenPoint.Y), 2);
                uint dx, dy;
                if (monitor != IntPtr.Zero && NativeMethods.GetDpiForMonitor(monitor, 0, out dx, out dy) == 0 && dx >= 96)
                    return Math.Max(1.0, Math.Min(4.0, dx / 96.0));
            }
            catch
            {
            }
            try
            {
                using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero))
                    return Math.Max(1.0, Math.Min(4.0, g.DpiX / 96.0));
            }
            catch
            {
                return 1.0;
            }
        }
    }
}
