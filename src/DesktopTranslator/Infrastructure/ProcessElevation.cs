using System;
using System.Runtime.InteropServices;

namespace DesktopTranslator
{
    // Определение реального уровня целостности процесса (UAC elevation), а не членства в группе администраторов.
    public static class ProcessElevation
    {
        private const uint ProcessQueryLimitedInformation = 0x1000;
        private const uint TokenQuery = 0x0008;
        private const int TokenElevationClass = 20;
        private const int ErrorAccessDenied = 5;

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr tokenHandle, int tokenInformationClass,
            out uint tokenInformation, uint tokenInformationLength, out uint returnLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        public static bool IsCurrentProcessElevated()
        {
            IntPtr token = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(GetCurrentProcess(), TokenQuery, out token)) return false;
                return IsTokenElevated(token);
            }
            catch
            {
                return false;
            }
            finally
            {
                if (token != IntPtr.Zero) CloseHandle(token);
            }
        }

        public static bool IsProcessElevated(int processId)
        {
            if (processId <= 0) return false;
            IntPtr process = IntPtr.Zero;
            IntPtr token = IntPtr.Zero;
            try
            {
                process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
                if (process == IntPtr.Zero)
                    return Marshal.GetLastWin32Error() == ErrorAccessDenied;
                if (!OpenProcessToken(process, TokenQuery, out token))
                    return Marshal.GetLastWin32Error() == ErrorAccessDenied;
                return IsTokenElevated(token);
            }
            catch
            {
                return false;
            }
            finally
            {
                if (token != IntPtr.Zero) CloseHandle(token);
                if (process != IntPtr.Zero) CloseHandle(process);
            }
        }

        private static bool IsTokenElevated(IntPtr token)
        {
            uint elevation;
            uint returned;
            return GetTokenInformation(token, TokenElevationClass, out elevation, sizeof(uint), out returned) && elevation != 0;
        }
    }
}
