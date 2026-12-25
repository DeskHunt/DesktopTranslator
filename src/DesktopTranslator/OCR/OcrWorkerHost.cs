using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using InteropDotNet;

namespace DesktopTranslator
{
    // Дочерний процесс --ocr-worker. Обслуживает одно действие OCR (одно или несколько
    // изображений подряд, например несколько мониторов Ctrl+F3) и завершается по EOF stdin.
    // Протокол запроса: [int32 metaLen][UTF-8 JSON метаданных][int32 width][int32 height][int32 dataLen][BGRA].
    // Протокол ответа: одна строка UTF-8 JSON на запрос.
    internal static class OcrWorkerHost
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);

        private const int MaxMetaBytes = 1024 * 1024;
        private const int MaxDimension = 16384;
        private const long MaxImageBytes = 512L * 1024 * 1024;

        public static int Run()
        {
            bool profile = string.Equals(Environment.GetEnvironmentVariable("DT_PROFILE"), "1", StringComparison.Ordinal);
            using (Stream stdin = Console.OpenStandardInput())
            using (Stream stdout = Console.OpenStandardOutput())
            {
                try
                {
                    // В single-file EXE native-библиотеки и модели находятся во встроенных ресурсах.
                    string runtimeDir = AppPaths.EnsureRuntimeExtracted();
                    SetDllDirectory(AppPaths.X64Dir);
                    Directory.SetCurrentDirectory(AppPaths.X64Dir);
                    LibraryLoader.Instance.CustomSearchPath = runtimeDir;
                }
                catch (Exception ex)
                {
                    WriteResponse(stdout, new OcrWorkerResponse { Ok = false, Error = "OCR worker: " + ex.Message });
                    return 0;
                }

                byte[] metaBytes = null;
                byte[] imageBytes = null;
                using (var engine = new TesseractOcrEngine())
                {
                    while (true)
                    {
                        int metaLen;
                        if (!TryReadInt32(stdin, out metaLen)) break; // чистое завершение по EOF

                        OcrWorkerResponse response;
                        bool canContinue = true;
                        Stopwatch readWatch = profile ? Stopwatch.StartNew() : null;
                        try
                        {
                            if (metaLen <= 0 || metaLen > MaxMetaBytes)
                                throw new InvalidOperationException("Некорректный размер заголовка OCR-запроса.");
                            if (metaBytes == null || metaBytes.Length < metaLen) metaBytes = new byte[metaLen];
                            stdin.ReadExactly(metaBytes, 0, metaLen);
                            var request = JsonSerializer.Deserialize<OcrWorkerRequest>(new ReadOnlySpan<byte>(metaBytes, 0, metaLen), JsonCodec.Options);
                            if (request == null) throw new InvalidOperationException("Пустой запрос OCR.");

                            int width, height, dataLen;
                            if (!TryReadInt32(stdin, out width) || !TryReadInt32(stdin, out height) || !TryReadInt32(stdin, out dataLen))
                                throw new EndOfStreamException("Неожиданный конец потока запроса OCR.");
                            if (width <= 0 || height <= 0 || width > MaxDimension || height > MaxDimension)
                                throw new InvalidOperationException("Некорректные размеры изображения OCR.");
                            long expected = (long)width * height * 4;
                            if (dataLen <= 0 || dataLen != expected || dataLen > MaxImageBytes)
                                throw new InvalidOperationException("Некорректный размер изображения OCR.");
                            if (imageBytes == null || imageBytes.Length != dataLen) imageBytes = new byte[dataLen];
                            stdin.ReadExactly(imageBytes, 0, dataLen);

                            double readMs = profile ? readWatch.Elapsed.TotalMilliseconds : 0;
                            response = engine.Recognize(request, imageBytes, width, height);
                            if (profile)
                            {
                                response.Profile = "read=" + readMs.ToString("F1", CultureInfo.InvariantCulture) + ";" + response.Profile;
                            }
                        }
                        catch (EndOfStreamException)
                        {
                            response = new OcrWorkerResponse { Ok = false, Error = "OCR worker: неожиданный конец потока запроса." };
                            canContinue = false;
                        }
                        catch (Exception ex)
                        {
                            response = new OcrWorkerResponse { Ok = false, Error = "OCR worker: " + ex.Message };
                        }

                        if (!WriteResponse(stdout, response)) break;
                        if (!canContinue) break;
                    }
                }
            }
            return 0;
        }

        private static bool WriteResponse(Stream stdout, OcrWorkerResponse response)
        {
            try
            {
                byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(response, JsonCodec.Options);
                stdout.Write(bytes, 0, bytes.Length);
                stdout.WriteByte((byte)'\n');
                stdout.Flush();
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryReadInt32(Stream stream, out int value)
        {
            Span<byte> buffer = stackalloc byte[4];
            int first = stream.Read(buffer.Slice(0, 1));
            if (first == 0)
            {
                value = 0;
                return false;
            }
            stream.ReadExactly(buffer.Slice(1, 3));
            value = BinaryPrimitives.ReadInt32LittleEndian(buffer);
            return true;
        }
    }
}
