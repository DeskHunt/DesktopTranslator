using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DesktopTranslator
{
    // Ограничение CPU только для процесса OCR-worker через Job Object (ENABLE | HARD_CAP).
    // CpuRate задаётся в 1/10000 от общей ёмкости всех логических CPU Windows:
    // например, 50% одного ядра на 12 потоках = 5000 / 12 ≈ 417.
    // Ограничение действует на среднюю нагрузку; кратковременные всплески возможны.
    public sealed class OcrCpuLimiter : IDisposable
    {
        public const string ModeFast = "fast";
        public const string ModeBalanced = "balanced";
        public const string ModeEco = "eco";
        public const int BalancedPercentOfOneCore = 50;
        public const int EcoPercentOfOneCore = 25;

        private const int JobObjectCpuRateControlInformation = 15;
        private const uint JobObjectCpuRateControlEnable = 0x1;
        private const uint JobObjectCpuRateControlHardCap = 0x4;

        private IntPtr _job;

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_CPU_RATE_CONTROL_INFORMATION
        {
            public uint ControlFlags;
            public uint CpuRate;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr hJob, int infoClass,
            ref JOBOBJECT_CPU_RATE_CONTROL_INFORMATION info, uint infoLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        public static string NormalizeMode(string mode)
        {
            if (string.Equals(mode, ModeBalanced, StringComparison.OrdinalIgnoreCase)) return ModeBalanced;
            if (string.Equals(mode, ModeEco, StringComparison.OrdinalIgnoreCase)) return ModeEco;
            return ModeFast;
        }

        public static bool IsEnabled(string mode)
        {
            string normalized = NormalizeMode(mode);
            return normalized == ModeBalanced || normalized == ModeEco;
        }

        public static int PercentOfOneCore(string mode)
        {
            string normalized = NormalizeMode(mode);
            if (normalized == ModeBalanced) return BalancedPercentOfOneCore;
            if (normalized == ModeEco) return EcoPercentOfOneCore;
            return 0;
        }

        // «% одного логического ядра» -> CpuRate Job Object (1/10000 от ёмкости всех логических CPU).
        // На 12 потоках: 50% -> 417, 25% -> 208.
        public static int ComputeCpuRate(int logicalProcessors, int percentOfOneCore)
        {
            if (percentOfOneCore <= 0) return 0;
            if (logicalProcessors <= 0) logicalProcessors = 1;
            double rate = Math.Round(percentOfOneCore * 10000.0 / 100.0 / logicalProcessors, MidpointRounding.AwayFromZero);
            if (rate < 1) rate = 1;
            if (rate > 10000) rate = 10000;
            return (int)rate;
        }

        public static int ComputeCpuRate(string mode)
        {
            return ComputeCpuRate(Environment.ProcessorCount, PercentOfOneCore(mode));
        }

        // Назначает уже запущенный процесс worker в Job с ENABLE | HARD_CAP.
        // При любой ошибке возвращает null и текст ошибки — OCR должен продолжиться без ограничения.
        public static OcrCpuLimiter TryApply(Process process, string mode, out string error)
        {
            error = "";
            string normalized = NormalizeMode(mode);
            int percent = PercentOfOneCore(normalized);
            if (percent <= 0) return null;
            if (process == null)
            {
                error = "OCR worker не создан; ограничение CPU не применено.";
                return null;
            }
            int cpuRate = ComputeCpuRate(normalized);
            IntPtr job = IntPtr.Zero;
            try
            {
                job = CreateJobObject(IntPtr.Zero, null);
                if (job == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());

                var info = new JOBOBJECT_CPU_RATE_CONTROL_INFORMATION
                {
                    ControlFlags = JobObjectCpuRateControlEnable | JobObjectCpuRateControlHardCap,
                    CpuRate = (uint)cpuRate
                };
                if (!SetInformationJobObject(job, JobObjectCpuRateControlInformation, ref info,
                        (uint)Marshal.SizeOf(typeof(JOBOBJECT_CPU_RATE_CONTROL_INFORMATION))))
                    throw new Win32Exception(Marshal.GetLastWin32Error());

                if (!AssignProcessToJobObject(job, process.Handle))
                    throw new Win32Exception(Marshal.GetLastWin32Error());

                var limiter = new OcrCpuLimiter { _job = job };
                job = IntPtr.Zero;
                return limiter;
            }
            catch (Exception ex)
            {
                error = "Не удалось включить ограничение CPU OCR-worker (режим " + normalized + ", CpuRate=" + cpuRate +
                        "): " + ex.Message + ". OCR продолжит работу без ограничения.";
                return null;
            }
            finally
            {
                if (job != IntPtr.Zero) CloseHandle(job);
            }
        }

        public void Dispose()
        {
            IntPtr job = _job;
            _job = IntPtr.Zero;
            if (job != IntPtr.Zero)
            {
                try { CloseHandle(job); } catch { }
            }
        }
    }
}
