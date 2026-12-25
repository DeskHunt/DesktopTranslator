using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace DesktopTranslator
{
    internal static class Program
    {
        internal const string InstanceMutexName = "Local\\DesktopTranslator_SingleInstance_2_1";
        internal const string ActivationEventName = "Local\\DesktopTranslator_Activate_2_1";
        private const string LegacyMutexName = "Local\\DesktopTranslator_SingleInstance";

        [STAThread]
        private static int Main(string[] args)
        {
            if (args != null && args.Length > 0 && string.Equals(args[0], "--ocr-worker", StringComparison.OrdinalIgnoreCase))
                return OcrWorkerHost.Run();
            bool startedFromAutostart = false;
            bool waitForPrevious = false;
            long retrySelectionWindow = 0;
            if (args != null)
            {
                foreach (string arg in args)
                {
                    if (string.Equals(arg, "--autostart", StringComparison.OrdinalIgnoreCase)) startedFromAutostart = true;
                    else if (string.Equals(arg, "--wait-for-previous", StringComparison.OrdinalIgnoreCase)) waitForPrevious = true;
                    else if (arg.StartsWith("--retry-selection=", StringComparison.OrdinalIgnoreCase))
                    {
                        long parsed;
                        if (long.TryParse(arg.Substring("--retry-selection=".Length), NumberStyles.HexNumber,
                                CultureInfo.InvariantCulture, out parsed))
                            retrySelectionWindow = parsed;
                    }
                }
            }

            // --wait-for-previous используется при перезапуске с повышением прав: новый процесс
            // ждёт, пока прежний экземпляр освободит мьютекс и завершится, вместо активации старого.
            Mutex instanceMutex = null;
            var wait = Stopwatch.StartNew();
            while (true)
            {
                bool createdNew;
                instanceMutex = new Mutex(true, InstanceMutexName, out createdNew);
                if (createdNew) break;
                instanceMutex.Dispose();
                instanceMutex = null;
                if (!waitForPrevious || wait.ElapsedMilliseconds > 15000)
                {
                    // Второй экземпляр не запускает новый процесс, а активирует уже работающий.
                    SignalExistingInstance();
                    return 0;
                }
                Thread.Sleep(120);
            }

            try
            {
                bool legacyCreated;
                using (var legacyMutex = new Mutex(true, LegacyMutexName, out legacyCreated))
                {
                    if (!legacyCreated)
                    {
                        MessageBox.Show("Desktop Translator уже запущен (другая версия).\n\nЗавершите работающий экземпляр и запустите Desktop Translator 2.2.1 Portable снова.",
                            "Desktop Translator", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return 0;
                    }

                    using (var activationEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivationEventName))
                    {
                        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                        Application.EnableVisualStyles();
                        Application.SetCompatibleTextRenderingDefault(false);
                        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                        Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                        {
                            AppLog.Error("UI thread exception: " + e.Exception);
                            try
                            {
                                MessageBox.Show("Произошла ошибка: " + e.Exception.Message, "Desktop Translator",
                                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                            }
                            catch { }
                        };
                        Application.Run(new DesktopTranslatorApplicationContext(activationEvent, startedFromAutostart,
                            retrySelectionWindow, waitForPrevious || retrySelectionWindow != 0));
                    }
                }
            }
            finally
            {
                if (instanceMutex != null)
                {
                    try { instanceMutex.ReleaseMutex(); } catch { }
                    instanceMutex.Dispose();
                }
            }
            return 0;
        }

        private static void SignalExistingInstance()
        {
            for (int i = 0; i < 25; i++)
            {
                try
                {
                    using (var existing = EventWaitHandle.OpenExisting(ActivationEventName))
                    {
                        existing.Set();
                        return;
                    }
                }
                catch (WaitHandleCannotBeOpenedException)
                {
                    Thread.Sleep(100);
                }
                catch
                {
                    return;
                }
            }
        }
    }
}
