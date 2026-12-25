using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DesktopTranslator
{
    // Один дочерний OCR-процесс на операцию. Может обработать несколько изображений
    // подряд (например, все мониторы в Ctrl+F3), сохраняя загруженные движки Tesseract.
    // Изображение передаётся сырыми пикселями BGRA без PNG-кодирования.
    public sealed class OcrWorkerSession : IDisposable
    {
        private const int RequestTimeoutSeconds = 150;
        private const int GracefulExitMs = 1500;

        private Process _process;
        private Stream _stdin;
        private StreamReader _stdout;
        private Task<string> _stderrTask;
        private byte[] _rawBuffer;
        private OcrCpuLimiter _cpuLimiter;
        private bool _disposed;

        public async Task<OcrWorkerResponse> RecognizeAsync(Bitmap source, string tessdataPath, string languages,
            bool autoLanguage, string preprocess, CancellationToken ct, string cpuMode = null)
        {
            ct.ThrowIfCancellationRequested();
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (_disposed) throw new ObjectDisposedException(nameof(OcrWorkerSession));

            // Модели и native-библиотеки извлекаются из встроенных ресурсов один раз.
            AppPaths.EnsureRuntimeExtracted();
            EnsureStarted(cpuMode);

            var request = new OcrWorkerRequest
            {
                TessdataPath = tessdataPath,
                Languages = languages,
                AutoLanguage = autoLanguage,
                Preprocess = preprocess
            };
            byte[] metaBytes = JsonSerializer.SerializeToUtf8Bytes(request, JsonCodec.Options);
            try
            {
                // Упаковка пикселей и запись в pipe не должны блокировать UI-поток, пока worker запускается.
                Bitmap sourceForSend = source;
                await Task.Run(() => SendRequest(sourceForSend, metaBytes)).ConfigureAwait(false);
            }
            catch
            {
                KillWorker();
                return new OcrWorkerResponse { Ok = false, Error = "Не удалось передать изображение OCR-процессу." };
            }

            string line;
            try
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(RequestTimeoutSeconds));
                    line = await _stdout.ReadLineAsync(timeout.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                KillWorker();
                ct.ThrowIfCancellationRequested(); // отмена пользователем/новой операцией — пробрасываем
                return new OcrWorkerResponse { Ok = false, Error = "OCR-процесс не вернул результат вовремя." };
            }
            catch (Exception ex)
            {
                KillWorker();
                return new OcrWorkerResponse { Ok = false, Error = "OCR-процесс завершился с ошибкой: " + ex.Message };
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                KillWorker();
                string details = await TakeStderrAsync().ConfigureAwait(false);
                return new OcrWorkerResponse { Ok = false, Error = "OCR-процесс не вернул результат." + (details.Length > 0 ? " " + details : "") };
            }

            try
            {
                var response = JsonSerializer.Deserialize<OcrWorkerResponse>(line, JsonCodec.Options);
                return response ?? new OcrWorkerResponse { Ok = false, Error = "Пустой ответ OCR-процесса." };
            }
            catch (Exception ex)
            {
                return new OcrWorkerResponse { Ok = false, Error = "Некорректный ответ OCR-процесса: " + ex.Message };
            }
        }

        private void EnsureStarted(string cpuMode)
        {
            if (_process != null && !_process.HasExited) return;
            CleanupProcess();

            string exe = string.IsNullOrEmpty(OcrClient.WorkerPathOverride)
                ? Environment.ProcessPath ?? Application.ExecutablePath
                : OcrClient.WorkerPathOverride;
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = "--ocr-worker",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardErrorEncoding = Encoding.UTF8,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = AppPaths.RuntimeDir
            };

            var process = new Process { StartInfo = psi };
            try
            {
                process.Start();
            }
            catch
            {
                process.Dispose();
                throw;
            }
            _process = process;
            _stdin = process.StandardInput.BaseStream;
            _stdout = new StreamReader(process.StandardOutput.BaseStream, new UTF8Encoding(false), false, 64 * 1024);
            _stderrTask = process.StandardError.ReadToEndAsync();

            // Ограничение CPU применяется только к процессу OCR-worker (Job Object, ENABLE | HARD_CAP),
            // основной Desktop Translator и Ctrl+F1 не ограничиваются. При ошибке OCR работает без лимита.
            string normalizedMode = OcrCpuLimiter.NormalizeMode(cpuMode);
            if (OcrCpuLimiter.IsEnabled(normalizedMode))
            {
                string limiterError;
                OcrCpuLimiter limiter = OcrCpuLimiter.TryApply(process, normalizedMode, out limiterError);
                if (limiter == null)
                {
                    AppLog.Warn(limiterError);
                }
                else
                {
                    _cpuLimiter = limiter;
                    AppLog.Info("OCR worker CPU limit enabled: mode=" + normalizedMode +
                                ", percentOfOneLogicalCore=" + OcrCpuLimiter.PercentOfOneCore(normalizedMode) +
                                ", cpuRate=" + OcrCpuLimiter.ComputeCpuRate(normalizedMode) +
                                ", logicalCpus=" + Environment.ProcessorCount);
                }
            }
        }

        private void SendRequest(Bitmap source, byte[] metaBytes)
        {
            int width = source.Width;
            int height = source.Height;
            if (width <= 0 || height <= 0) throw new ArgumentException("Пустое изображение для OCR.");
            long length = (long)width * height * 4;
            if (length > int.MaxValue) throw new InvalidOperationException("Изображение слишком велико для OCR.");
            int rowBytes = width * 4;
            int total = (int)length;
            if (_rawBuffer == null || _rawBuffer.Length < total) _rawBuffer = new byte[total];

            Bitmap temp = null;
            try
            {
                Bitmap src = source;
                PixelFormat format = source.PixelFormat;
                if (format != PixelFormat.Format32bppArgb && format != PixelFormat.Format32bppPArgb)
                {
                    temp = source.Clone(new Rectangle(0, 0, width, height), PixelFormat.Format32bppArgb);
                    src = temp;
                    format = PixelFormat.Format32bppArgb;
                }
                BitmapData data = src.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, format);
                try
                {
                    if (data.Stride == rowBytes)
                    {
                        Marshal.Copy(data.Scan0, _rawBuffer, 0, total);
                    }
                    else
                    {
                        int stride = Math.Abs(data.Stride);
                        bool bottomUp = data.Stride < 0;
                        for (int y = 0; y < height; y++)
                        {
                            IntPtr srcPtr = bottomUp
                                ? IntPtr.Add(data.Scan0, (height - 1 - y) * stride)
                                : IntPtr.Add(data.Scan0, y * stride);
                            Marshal.Copy(srcPtr, _rawBuffer, y * rowBytes, rowBytes);
                        }
                    }
                }
                finally
                {
                    src.UnlockBits(data);
                }
            }
            finally
            {
                if (temp != null) temp.Dispose();
            }

            Stream input = _stdin;
            WriteInt32(input, metaBytes.Length);
            input.Write(metaBytes, 0, metaBytes.Length);
            WriteInt32(input, width);
            WriteInt32(input, height);
            WriteInt32(input, total);
            input.Write(_rawBuffer, 0, total);
            input.Flush();
        }

        private static void WriteInt32(Stream stream, int value)
        {
            Span<byte> buffer = stackalloc byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
            stream.Write(buffer);
        }

        private void KillWorker()
        {
            Process p = _process;
            if (p == null) return;
            try { if (!p.HasExited) p.Kill(); } catch { }
        }

        private async Task<string> TakeStderrAsync()
        {
            Task<string> task = _stderrTask;
            if (task == null) return "";
            try
            {
                Task completed = await Task.WhenAny(task, Task.Delay(700)).ConfigureAwait(false);
                if (completed != task) return "";
                string text = (await task.ConfigureAwait(false) ?? "").Trim();
                if (text.Length > 300) text = text.Substring(0, 300);
                return text;
            }
            catch
            {
                return "";
            }
        }

        private void CleanupProcess()
        {
            Process p = _process;
            _process = null;
            if (p == null) return;
            try { _stdin?.Close(); } catch { }
            try { if (!p.WaitForExit(GracefulExitMs)) p.Kill(); } catch { }
            try { _stdout?.Dispose(); } catch { }
            _stdout = null;
            _stdin = null;
            _stderrTask = null;
            _rawBuffer = null;
            try { _cpuLimiter?.Dispose(); } catch { }
            _cpuLimiter = null;
            try { p.Dispose(); } catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            CleanupProcess();
        }
    }
}
