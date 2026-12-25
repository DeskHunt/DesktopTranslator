using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace DesktopTranslator
{
    // Синтетическое нажатие сочетаний клавиш через SendInput (в отличие от устаревшего keybd_event),
    // с явными виртуальными кодами и корректным расширенным сканом для Insert.
    public static class InputSimulator
    {
        private const uint InputKeyboard = 1;
        private const uint KeyEventExtendedKey = 0x0001;
        private const uint KeyEventKeyUp = 0x0002;
        private const byte VkControl = 0x11;
        private const byte VkShift = 0x10;
        private const byte VkInsert = 0x2D;
        private const byte VkC = 0x43;

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(uint uCode, uint uMapType);

        public static bool SendShortcut(SelectionCopyShortcut shortcut, out int win32Error)
        {
            switch (shortcut)
            {
                case SelectionCopyShortcut.CtrlInsert:
                    return SendChord(new byte[] { VkControl }, VkInsert, true, out win32Error);
                case SelectionCopyShortcut.CtrlC:
                    return SendChord(new byte[] { VkControl }, VkC, false, out win32Error);
                case SelectionCopyShortcut.CtrlShiftC:
                    return SendChord(new byte[] { VkControl, VkShift }, VkC, false, out win32Error);
                default:
                    win32Error = 87;
                    return false;
            }
        }

        private static bool SendChord(byte[] modifiers, byte key, bool keyExtended, out int win32Error)
        {
            win32Error = 0;
            try
            {
                var down = new List<INPUT>();
                foreach (byte mod in modifiers) down.Add(MakeKey(mod, false, false));
                down.Add(MakeKey(key, keyExtended, false));

                var up = new List<INPUT>();
                up.Add(MakeKey(key, keyExtended, true));
                for (int i = modifiers.Length - 1; i >= 0; i--) up.Add(MakeKey(modifiers[i], false, true));

                int size = Marshal.SizeOf(typeof(INPUT));
                uint sentDown = SendInput((uint)down.Count, down.ToArray(), size);
                if (sentDown != down.Count)
                {
                    win32Error = Marshal.GetLastWin32Error();
                    return false;
                }
                Thread.Sleep(45);
                uint sentUp = SendInput((uint)up.Count, up.ToArray(), size);
                if (sentUp != up.Count)
                {
                    win32Error = Marshal.GetLastWin32Error();
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                win32Error = Marshal.GetHRForException(ex);
                return false;
            }
        }

        private static INPUT MakeKey(byte vk, bool extended, bool keyUp)
        {
            uint flags = 0;
            if (extended) flags |= KeyEventExtendedKey;
            if (keyUp) flags |= KeyEventKeyUp;
            return new INPUT
            {
                type = InputKeyboard,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = vk,
                        wScan = (ushort)MapVirtualKey(vk, 0),
                        dwFlags = flags,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            };
        }
    }
}
