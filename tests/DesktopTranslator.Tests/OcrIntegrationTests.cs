using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DesktopTranslator;
using Xunit;

namespace DesktopTranslator.Tests
{
    public class OcrIntegrationTests
    {
        private static string FindRoot()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 8 && dir != null; i++)
            {
                if (File.Exists(Path.Combine(dir, "src", "DesktopTranslator", "DesktopTranslator.csproj"))) return dir;
                dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar));
            }
            return null;
        }

        private static Bitmap MakeTextBitmap(Color bg, Color fg, string text, float fontSize)
        {
            var bmp = new Bitmap(1100, 280, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            using (var font = new Font("Segoe UI", fontSize))
            using (var brush = new SolidBrush(fg))
            {
                g.Clear(bg);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.DrawString(text, font, brush, 28, 36);
            }
            return bmp;
        }

        [Fact]
        public async Task OcrWorker_RecognizesEnglishAndRussianDarkText()
        {
            string root = FindRoot();
            Assert.NotNull(root);
            string exe = Path.Combine(root, @"src\DesktopTranslator\bin\Release\net10.0-windows\win-x64\DesktopTranslator.exe");
            AppPaths.EnsureRuntimeExtracted(); string tessdata = AppPaths.TessdataDir;
            Assert.True(File.Exists(exe), "DesktopTranslator.exe not built: " + exe);
            Assert.True(File.Exists(Path.Combine(tessdata, "rus.traineddata")), "embedded tessdata was not extracted");

            var client = new OcrClient();
            OcrClient.WorkerPathOverride = exe;
            try
            {
                using (var en = MakeTextBitmap(Color.White, Color.Black, "Desktop Translator 2.0\nRecognizes this text.", 21f))
                {
                    var r = await client.RecognizeAsync(en, tessdata, "eng", false, "off", CancellationToken.None);
                    Assert.True(r.Ok, r.Error);
                    Assert.Contains("Desktop", r.Text, StringComparison.OrdinalIgnoreCase);
                    Assert.Contains("Recognizes", r.Text, StringComparison.OrdinalIgnoreCase);
                    Assert.True(r.Confidence > 60, "confidence=" + r.Confidence);
                }

                using (var ru = MakeTextBitmap(Color.FromArgb(30, 30, 30), Color.White, "Настройки программы\nПеревести выделенный текст", 20f))
                {
                    var r = await client.RecognizeAsync(ru, tessdata, "rus", false, "auto", CancellationToken.None);
                    Assert.True(r.Ok, r.Error);
                    Assert.Contains("Настройки", r.Text, StringComparison.OrdinalIgnoreCase);
                    Assert.Contains("Перевести", r.Text, StringComparison.OrdinalIgnoreCase);
                    Assert.True(r.Confidence > 60, "confidence=" + r.Confidence + " variants=" + r.Variants);
                }
            }
            finally
            {
                OcrClient.WorkerPathOverride = null;
            }
        }

        [Fact]
        public async Task OcrWorker_AutoLanguage_OsdDetectsScriptAndFiltersToLatin()
        {
            string root = FindRoot();
            Assert.NotNull(root);
            string exe = Path.Combine(root, @"src\DesktopTranslator\bin\Release\net10.0-windows\win-x64\DesktopTranslator.exe");
            AppPaths.EnsureRuntimeExtracted(); string tessdata = AppPaths.TessdataDir;
            Assert.True(File.Exists(exe), "DesktopTranslator.exe not built: " + exe);
            OcrClient.WorkerPathOverride = exe;
            try
            {
                using (var en = MakeTextBitmap(Color.White, Color.Black,
                    "Desktop Translator auto language detection test.\nThe quick brown fox jumps over the lazy dog.", 22f))
                {
                    var r = await new OcrClient().RecognizeAsync(en, tessdata, "rus+eng+deu", true, "auto", CancellationToken.None);
                    Assert.True(r.Ok, r.Error);
                    Assert.Contains("Desktop", r.Text, StringComparison.OrdinalIgnoreCase);
                    Assert.False(string.IsNullOrWhiteSpace(r.AutoScript), "OSD did not return a script; variants=" + r.Variants);
                    Assert.Contains("Latin", r.AutoScript, StringComparison.OrdinalIgnoreCase);
                    string[] used = r.LanguagesUsed.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
                    Assert.Equal(new[] { "eng", "deu" }, used); // OSD Latin оставляет латиницу, кириллица отфильтрована
                }
            }
            finally { OcrClient.WorkerPathOverride = null; }
        }

        [Fact]
        public async Task OcrWorker_ReturnsEmptyForBlankImage()
        {
            string root = FindRoot();
            Assert.NotNull(root);
            OcrClient.WorkerPathOverride = Path.Combine(root, @"src\DesktopTranslator\bin\Release\net10.0-windows\win-x64\DesktopTranslator.exe");
            try
            {
                using (var blank = new Bitmap(640, 360, PixelFormat.Format32bppArgb))
                using (var g = Graphics.FromImage(blank))
                using (var b = new SolidBrush(Color.FromArgb(240, 240, 240)))
                {
                    g.FillRectangle(b, 0, 0, 640, 360);
                    var r = await new OcrClient().RecognizeAsync(blank, AppPaths.TessdataDir,
                        "eng", false, "auto", CancellationToken.None);
                    Assert.True(r.Ok, r.Error);
                    Assert.True(string.IsNullOrWhiteSpace(r.Text), "unexpected text: " + r.Text);
                }
            }
            finally { OcrClient.WorkerPathOverride = null; }
        }

        [Fact]
        public async Task OcrWorkerSession_HandlesSeveralImagesInOneProcess()
        {
            string root = FindRoot();
            Assert.NotNull(root);
            string exe = Path.Combine(root, @"src\DesktopTranslator\bin\Release\net10.0-windows\win-x64\DesktopTranslator.exe");
            AppPaths.EnsureRuntimeExtracted();
            Assert.True(File.Exists(exe), "DesktopTranslator.exe not built: " + exe);
            OcrClient.WorkerPathOverride = exe;
            try
            {
                using (var session = new OcrWorkerSession())
                using (var first = MakeTextBitmap(Color.White, Color.Black, "First image recognition test.", 22f))
                using (var second = MakeTextBitmap(Color.FromArgb(25, 25, 25), Color.White, "Второе изображение для проверки.", 20f))
                {
                    var r1 = await session.RecognizeAsync(first, AppPaths.TessdataDir, "eng", false, "auto", CancellationToken.None);
                    Assert.True(r1.Ok, r1.Error);
                    Assert.Contains("First", r1.Text, StringComparison.OrdinalIgnoreCase);

                    // Второй запрос идёт в тот же процесс и переиспользует загруженный движок.
                    var r2 = await session.RecognizeAsync(second, AppPaths.TessdataDir, "rus", false, "auto", CancellationToken.None);
                    Assert.True(r2.Ok, r2.Error);
                    Assert.Contains("Второе", r2.Text, StringComparison.OrdinalIgnoreCase);
                }
            }
            finally { OcrClient.WorkerPathOverride = null; }
        }

        [Fact]
        public async Task OcrWorkerSession_CpuLimits_RecognizeSeveralImagesInOneWorker()
        {
            string root = FindRoot();
            Assert.NotNull(root);
            string exe = Path.Combine(root, @"src\DesktopTranslator\bin\Release\net10.0-windows\win-x64\DesktopTranslator.exe");
            AppPaths.EnsureRuntimeExtracted();
            Assert.True(File.Exists(exe), "DesktopTranslator.exe not built: " + exe);
            OcrClient.WorkerPathOverride = exe;
            try
            {
                using (var session = new OcrWorkerSession())
                using (var first = MakeTextBitmap(Color.White, Color.Black, "Balanced mode first image.", 22f))
                using (var second = MakeTextBitmap(Color.White, Color.Black, "Second image for OCR.", 22f))
                {
                    var r1 = await session.RecognizeAsync(first, AppPaths.TessdataDir, "eng", false, "auto", CancellationToken.None, OcrCpuLimiter.ModeBalanced);
                    Assert.True(r1.Ok, r1.Error);
                    Assert.Contains("Balanced", r1.Text, StringComparison.OrdinalIgnoreCase);

                    // Второе изображение идёт в тот же worker (как несколько мониторов Ctrl+F3) с тем же лимитом.
                    var r2 = await session.RecognizeAsync(second, AppPaths.TessdataDir, "eng", false, "auto", CancellationToken.None, OcrCpuLimiter.ModeBalanced);
                    Assert.True(r2.Ok, r2.Error);
                    Assert.Contains("Second", r2.Text, StringComparison.OrdinalIgnoreCase);
                }

                using (var session = new OcrWorkerSession())
                using (var image = MakeTextBitmap(Color.White, Color.Black, "Economy mode OCR.", 22f))
                {
                    var r = await session.RecognizeAsync(image, AppPaths.TessdataDir, "eng", false, "auto", CancellationToken.None, OcrCpuLimiter.ModeEco);
                    Assert.True(r.Ok, r.Error);
                    Assert.Contains("Economy", r.Text, StringComparison.OrdinalIgnoreCase);
                }
            }
            finally { OcrClient.WorkerPathOverride = null; }
        }

        [Fact]
        public async Task OcrWorkerSession_EcoLimit_CancelStopsWorkerPromptly()
        {
            string root = FindRoot();
            Assert.NotNull(root);
            string exe = Path.Combine(root, @"src\DesktopTranslator\bin\Release\net10.0-windows\win-x64\DesktopTranslator.exe");
            AppPaths.EnsureRuntimeExtracted();
            Assert.True(File.Exists(exe), "DesktopTranslator.exe not built: " + exe);
            OcrClient.WorkerPathOverride = exe;
            try
            {
                using (var session = new OcrWorkerSession())
                using (var image = MakeTextBitmap(Color.White, Color.Black, "Cancel this recognition in economy mode.", 22f))
                using (var cts = new CancellationTokenSource())
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    Task<OcrWorkerResponse> task = session.RecognizeAsync(image, AppPaths.TessdataDir, "eng", false, "auto",
                        cts.Token, OcrCpuLimiter.ModeEco);
                    await Task.Delay(350);
                    cts.Cancel();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await task);
                    sw.Stop();
                    Assert.True(sw.ElapsedMilliseconds < 4000, "cancel took too long: " + sw.ElapsedMilliseconds + " ms");
                }
            }
            finally { OcrClient.WorkerPathOverride = null; }
        }
    }
}

