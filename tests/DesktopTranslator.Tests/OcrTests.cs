using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using DesktopTranslator;
using Xunit;

namespace DesktopTranslator.Tests
{
    public class TsvParserTests
    {
        private static string Row(int level, int page, int block, int par, int line, int word, double conf, string text)
        {
            return string.Join("\t", level, page, block, par, line, word, 0, 0, 10, 10, conf.ToString("F1", System.Globalization.CultureInfo.InvariantCulture), text);
        }

        [Fact]
        public void Parse_BuildsParagraphsInReadingOrder()
        {
            string[] rows =
            {
                "level\tpage_num\tblock_num\tpar_num\tline_num\tword_num\tleft\ttop\twidth\theight\tconf\ttext",
                Row(4, 1, 1, 1, 1, 0, -1, ""),
                Row(5, 1, 1, 1, 1, 1, 95, "First"),
                Row(5, 1, 1, 1, 1, 2, 90, "line"),
                Row(4, 1, 1, 1, 2, 0, -1, ""),
                Row(5, 1, 1, 1, 2, 1, 88, "Second"),
                Row(5, 1, 1, 1, 2, 2, 92, "line"),
                Row(4, 1, 2, 1, 1, 0, -1, ""),
                Row(5, 1, 2, 1, 1, 1, 85, "Next"),
                Row(5, 1, 2, 1, 1, 2, 95, "paragraph")
            };
            var parsed = TsvResultParser.Parse(string.Join("\r\n", rows));
            Assert.Equal("First line\nSecond line\n\nNext paragraph", parsed.Text);
            Assert.Equal(6, parsed.WordCount);
            Assert.InRange(parsed.MeanConfidence, 88, 95);
        }

        [Fact]
        public void Parse_DoesNotInsertSpacesBetweenCjk()
        {
            string[] rows =
            {
                Row(5, 1, 1, 1, 1, 1, 90, "你"),
                Row(5, 1, 1, 1, 1, 2, 90, "好"),
                Row(5, 1, 1, 1, 1, 3, 90, "world")
            };
            var parsed = TsvResultParser.Parse(string.Join("\n", rows));
            Assert.Equal("你好world", parsed.Text);
        }

        [Fact]
        public void Parse_EmptyOrGarbage_ReturnsEmpty()
        {
            Assert.Equal("", TsvResultParser.Parse("").Text);
            Assert.Equal("", TsvResultParser.Parse("not a tsv").Text);
        }
    }

    public class OcrLanguageTests
    {
        [Fact]
        public void ConfiguredLanguages_AreNormalized()
        {
            var list = OcrLanguageManager.GetConfigured("rus+eng+unknown");
            Assert.Equal(new[] { "rus", "eng" }, list);
            Assert.Equal(new[] { "rus", "eng" }, OcrLanguageManager.GetConfigured(""));
        }

        [Fact]
        public void HanScript_KeepsHanAndLatin()
        {
            var filtered = OcrLanguageManager.FilterByScript(new[] { "rus", "eng", "chi_sim", "deu" }.ToList(), "Han");
            Assert.Contains("chi_sim", filtered);
            Assert.Contains("eng", filtered);
            Assert.Contains("deu", filtered);
            Assert.DoesNotContain("rus", filtered);
        }

        [Theory]
        [InlineData("Cyrillic", "Cyrillic")]
        [InlineData("Latin", "Latin")]
        [InlineData("Japanese", "Japanese")]
        [InlineData("UnknownScript", "")]
        public void ScriptNames_AreMapped(string input, string expected)
        {
            Assert.Equal(expected, OcrLanguageManager.MapScriptName(input));
        }
    }

    public class ImagePreprocessorTests
    {
        [Fact]
        public void GrayFromBgra_ConvertsWhiteAndBlack()
        {
            using (var bmp = MakeTextBitmap(Color.White, Color.Black))
            {
                byte[] bgra = ReadBgra(bmp);
                byte[] gray = ImagePreprocessor.GrayFromBgra(bgra, bmp.Width, bmp.Height);
                Assert.Equal(bmp.Width * bmp.Height, gray.Length);
                Assert.True(gray[0] > 250); // угол — белый фон
                Assert.Contains(gray, v => v < 40); // есть тёмные пиксели текста
            }
        }

        [Theory]
        [InlineData(800, 400, 2.0)]
        [InlineData(800, 220, 2.0)]
        [InlineData(1300, 700, 1.0)]
        [InlineData(1920, 1080, 1.0)]
        public void SuggestedScale_UpscalesOnlySmallRegions(int width, int height, double expected)
        {
            Assert.Equal(expected, ImagePreprocessor.SuggestedScale(width, height));
        }

        [Fact]
        public void ResampleBicubic_DoublesSize_AndKeepsFlatField()
        {
            int sw = 50, sh = 30;
            var src = new byte[sw * sh];
            for (int i = 0; i < src.Length; i++) src[i] = 180;
            byte[] dst = ImagePreprocessor.ResampleBicubic(src, sw, sh, sw * 2, sh * 2);
            Assert.Equal(sw * 2 * sh * 2, dst.Length);
            Assert.All(dst, v => Assert.Equal((byte)180, v));
        }

        [Fact]
        public void ContrastStretchInPlace_ExpandsNarrowRange()
        {
            var gray = new byte[1000];
            for (int i = 0; i < gray.Length; i++) gray[i] = (byte)(100 + (i % 40));
            ImagePreprocessor.ContrastStretchInPlace(gray);
            Assert.Equal(0, gray[0]);
            Assert.Equal(255, gray[39]);
        }

        [Fact]
        public void OtsuBinarize_InvertsLightTextOnDarkBackground()
        {
            using (var bmp = MakeTextBitmap(Color.FromArgb(25, 25, 25), Color.White))
            {
                byte[] bgra = ReadBgra(bmp);
                int w = bmp.Width, h = bmp.Height;
                byte[] gray = ImagePreprocessor.GrayFromBgra(bgra, w, h);
                ImagePreprocessor.ContrastStretchInPlace(gray);
                var output = new byte[gray.Length];
                ImagePreprocessor.OtsuBinarize(gray, output);
                // Угол изображения — фон. После бинаризации он должен стать белым (255), а не чёрным.
                Assert.True(output[2 * w + 2] > 200);
                Assert.Contains(output, v => v == 0);
            }
        }

        [Fact]
        public void AdaptiveBinarize_MatchesNaiveReference()
        {
            int w = 240, h = 160;
            var gray = new byte[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    gray[y * w + x] = (byte)(((x * 3 + y * 5) % 180) + 30);
            for (int i = 0; i < 400; i++) gray[(i * 37) % gray.Length] = 250;

            var actual = new byte[w * h];
            ImagePreprocessor.AdaptiveBinarize(gray, actual, w, h);
            byte[] expected = NaiveAdaptive(gray, w, h);
            Assert.Equal(expected, actual);
        }

        private static byte[] NaiveAdaptive(byte[] gray, int w, int h)
        {
            int radius = Math.Max(12, Math.Min(45, Math.Min(w, h) / 35));
            long sumAll = 0;
            for (int i = 0; i < gray.Length; i++) sumAll += gray[i];
            bool lightTextOnDark = sumAll / (double)((long)w * h) < 118;
            const int margin = 7;
            var output = new byte[w * h];
            for (int y = 0; y < h; y++)
            {
                int y0 = Math.Max(0, y - radius), y1 = Math.Min(h - 1, y + radius);
                for (int x = 0; x < w; x++)
                {
                    int x0 = Math.Max(0, x - radius), x1 = Math.Min(w - 1, x + radius);
                    long sum = 0;
                    for (int yy = y0; yy <= y1; yy++)
                        for (int xx = x0; xx <= x1; xx++) sum += gray[yy * w + xx];
                    long area = (long)(x1 - x0 + 1) * (y1 - y0 + 1);
                    int localMean = (int)(sum / area);
                    int v = gray[y * w + x];
                    bool fg = lightTextOnDark ? v > localMean + margin : v < localMean - margin;
                    output[y * w + x] = fg ? (byte)0 : (byte)255;
                }
            }
            return output;
        }

        private static byte[] ReadBgra(Bitmap bmp)
        {
            int w = bmp.Width, h = bmp.Height;
            var bytes = new byte[w * h * 4];
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < h; y++)
                    System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), bytes, y * w * 4, w * 4);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
            return bytes;
        }

        private static Bitmap MakeTextBitmap(Color bg, Color fg)
        {
            var bmp = new Bitmap(800, 220, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            using (var font = new Font("Segoe UI", 20f))
            using (var brush = new SolidBrush(fg))
            {
                g.Clear(bg);
                g.DrawString("Desktop Translator 2.0\nПроверка OCR", font, brush, 24, 36);
            }
            return bmp;
        }
    }

    public class OcrCpuLimiterTests
    {
        [Fact]
        public void DefaultMode_IsFast_AndHasNoLimit()
        {
            var s = new AppSettings();
            Assert.Equal("fast", s.OcrCpuSaving);
            Assert.False(OcrCpuLimiter.IsEnabled(s.OcrCpuSaving));
            Assert.Equal(0, OcrCpuLimiter.PercentOfOneCore(s.OcrCpuSaving));
        }

        [Theory]
        [InlineData("fast", "fast")]
        [InlineData("balanced", "balanced")]
        [InlineData("ECO", "eco")]
        [InlineData("unknown", "fast")]
        [InlineData("", "fast")]
        [InlineData(null, "fast")]
        public void Mode_IsNormalized(string input, string expected)
        {
            Assert.Equal(expected, OcrCpuLimiter.NormalizeMode(input));
        }

        [Fact]
        public void CpuRate_MatchesExperimentValues()
        {
            // Значения из эксперимента на ПК с 12 логическими CPU.
            Assert.Equal(417, OcrCpuLimiter.ComputeCpuRate(12, 50));
            Assert.Equal(208, OcrCpuLimiter.ComputeCpuRate(12, 25));
            // На одном логическом CPU процент ядра совпадает с процентом всей ёмкости.
            Assert.Equal(5000, OcrCpuLimiter.ComputeCpuRate(1, 50));
            Assert.Equal(2500, OcrCpuLimiter.ComputeCpuRate(1, 25));
            Assert.Equal(0, OcrCpuLimiter.ComputeCpuRate(12, 0));
            Assert.Equal(2, OcrCpuLimiter.ComputeCpuRate(64, 1));
            Assert.Equal(1, OcrCpuLimiter.ComputeCpuRate(128, 1)); // минимум CpuRate = 1
        }

        [Fact]
        public void ModePercentages_AreFiftyAndTwentyFive()
        {
            Assert.Equal(50, OcrCpuLimiter.PercentOfOneCore("balanced"));
            Assert.Equal(25, OcrCpuLimiter.PercentOfOneCore("eco"));
            Assert.True(OcrCpuLimiter.IsEnabled("balanced"));
            Assert.True(OcrCpuLimiter.IsEnabled("eco"));
            Assert.False(OcrCpuLimiter.IsEnabled("fast"));
        }

        [Fact]
        public void ApplyFailure_ReturnsNullWithError_ForSafeFallback()
        {
            string error;
            OcrCpuLimiter limiter = OcrCpuLimiter.TryApply(null, "balanced", out error);
            Assert.Null(limiter);
            Assert.False(string.IsNullOrEmpty(error));

            using (var notStarted = new System.Diagnostics.Process())
            {
                OcrCpuLimiter limiter2 = OcrCpuLimiter.TryApply(notStarted, "eco", out error);
                Assert.Null(limiter2);
                Assert.False(string.IsNullOrEmpty(error));
            }

            // В режиме «Быстро» ограничение не создаётся и ошибка не пишется.
            OcrCpuLimiter fast = OcrCpuLimiter.TryApply(null, "fast", out error);
            Assert.Null(fast);
            Assert.Equal("", error);
        }
    }
}
