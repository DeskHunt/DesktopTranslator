using System;

namespace DesktopTranslator
{
    public enum OcrVariantKind
    {
        Original,
        GrayContrast,
        OtsuBinarized,
        AdaptiveBinarized
    }

    // Предобработка изображения перед Tesseract. Все операции локальные, в памяти,
    // без промежуточных GDI+ Bitmap и PNG-кодирования.
    public static class ImagePreprocessor
    {
        // Увеличение ×2 применяется только к небольшим областям: оно вчетверо
        // увеличивает число пикселей и стоимость распознавания.
        public const int UpscaleMaxDimension = 1000;
        public const long UpscaleMaxPixels = 600000;

        public static double SuggestedScale(int width, int height)
        {
            if (width <= 0 || height <= 0) return 1.0;
            int max = Math.Max(width, height);
            long pixels = (long)width * height;
            if (max <= UpscaleMaxDimension && pixels <= UpscaleMaxPixels) return 2.0;
            return 1.0;
        }

        // BGRA (top-down, 4 байта на пиксель) -> один байт яркости на пиксель.
        public static byte[] GrayFromBgra(byte[] bgra, int width, int height)
        {
            if (bgra == null) throw new ArgumentNullException(nameof(bgra));
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            long pixels = (long)width * height;
            if (pixels > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(width));
            if (bgra.Length < pixels * 4) throw new ArgumentException("Буфер изображения меньше ожидаемого.", nameof(bgra));

            var gray = new byte[(int)pixels];
            int di = 0;
            int si = 0;
            for (int i = 0; i < gray.Length; i++, si += 4, di++)
            {
                int b = bgra[si];
                int g = bgra[si + 1];
                int r = bgra[si + 2];
                gray[di] = (byte)((r * 77 + g * 150 + b * 29) >> 8);
            }
            return gray;
        }

        public static void GetScaledSize(int width, int height, double scale, out int outWidth, out int outHeight, out int dpi)
        {
            if (scale <= 0) scale = 1.0;
            outWidth = Math.Max(1, (int)Math.Round(width * scale));
            outHeight = Math.Max(1, (int)Math.Round(height * scale));
            dpi = Math.Max(96, (int)Math.Round(96 * scale));
        }

        // Билинейное масштабирование серого изображения (совместимость/тесты).
        public static byte[] ResampleBilinear(byte[] src, int srcWidth, int srcHeight, int dstWidth, int dstHeight)
        {
            if (src == null) throw new ArgumentNullException(nameof(src));
            if (dstWidth == srcWidth && dstHeight == srcHeight) return src;
            var x0 = new int[dstWidth];
            var x1 = new int[dstWidth];
            var wx = new int[dstWidth];
            for (int x = 0; x < dstWidth; x++)
            {
                double sx = (x + 0.5) * srcWidth / dstWidth - 0.5;
                if (sx < 0) sx = 0;
                else if (sx > srcWidth - 1) sx = srcWidth - 1;
                int ix = (int)sx;
                double f = sx - ix;
                x0[x] = ix;
                x1[x] = ix + 1 < srcWidth ? ix + 1 : ix;
                wx[x] = (int)Math.Round(f * 256.0);
            }

            var dst = new byte[dstWidth * dstHeight];
            for (int y = 0; y < dstHeight; y++)
            {
                double sy = (y + 0.5) * srcHeight / dstHeight - 0.5;
                if (sy < 0) sy = 0;
                else if (sy > srcHeight - 1) sy = srcHeight - 1;
                int iy = (int)sy;
                double fy = sy - iy;
                int iy1 = iy + 1 < srcHeight ? iy + 1 : iy;
                int wy = (int)Math.Round(fy * 256.0);
                int wy0 = 256 - wy;
                int row0 = iy * srcWidth;
                int row1 = iy1 * srcWidth;
                int di = y * dstWidth;
                for (int x = 0; x < dstWidth; x++)
                {
                    int wxx = wx[x];
                    int wxx0 = 256 - wxx;
                    int a = src[row0 + x0[x]];
                    int b = src[row0 + x1[x]];
                    int c = src[row1 + x0[x]];
                    int d = src[row1 + x1[x]];
                    int top = a * wxx0 + b * wxx;
                    int bottom = c * wxx0 + d * wxx;
                    dst[di + x] = (byte)((top * wy0 + bottom * wy) >> 16);
                }
            }
            return dst;
        }

        // Бикубическое масштабирование (Catmull-Rom) серого изображения: заметно ближе
        // к GDI+ HighQualityBicubic, чем билинейное, при том же порядке стоимости.
        public static byte[] ResampleBicubic(byte[] src, int srcWidth, int srcHeight, int dstWidth, int dstHeight)
        {
            if (src == null) throw new ArgumentNullException(nameof(src));
            if (dstWidth == srcWidth && dstHeight == srcHeight) return src;

            var xIdx = new int[4][];
            var yIdx = new int[4][];
            for (int i = 0; i < 4; i++) { xIdx[i] = new int[dstWidth]; yIdx[i] = new int[dstHeight]; }
            var xW = new int[4][];
            var yW = new int[4][];
            for (int i = 0; i < 4; i++) { xW[i] = new int[dstWidth]; yW[i] = new int[dstHeight]; }

            ComputeTaps(dstWidth, srcWidth, xIdx, xW);
            ComputeTaps(dstHeight, srcHeight, yIdx, yW);

            var dst = new byte[dstWidth * dstHeight];
            int[] xi0 = xIdx[0], xi1 = xIdx[1], xi2 = xIdx[2], xi3 = xIdx[3];
            int[] xw0 = xW[0], xw1 = xW[1], xw2 = xW[2], xw3 = xW[3];
            for (int y = 0; y < dstHeight; y++)
            {
                int r0 = yIdx[0][y] * srcWidth;
                int r1 = yIdx[1][y] * srcWidth;
                int r2 = yIdx[2][y] * srcWidth;
                int r3 = yIdx[3][y] * srcWidth;
                int wy0 = yW[0][y], wy1 = yW[1][y], wy2 = yW[2][y], wy3 = yW[3][y];
                int di = y * dstWidth;
                for (int x = 0; x < dstWidth; x++)
                {
                    int a0 = xi0[x], a1 = xi1[x], a2 = xi2[x], a3 = xi3[x];
                    int wx0 = xw0[x], wx1 = xw1[x], wx2 = xw2[x], wx3 = xw3[x];
                    int p0 = src[r0 + a0] * wx0 + src[r0 + a1] * wx1 + src[r0 + a2] * wx2 + src[r0 + a3] * wx3;
                    int p1 = src[r1 + a0] * wx0 + src[r1 + a1] * wx1 + src[r1 + a2] * wx2 + src[r1 + a3] * wx3;
                    int p2 = src[r2 + a0] * wx0 + src[r2 + a1] * wx1 + src[r2 + a2] * wx2 + src[r2 + a3] * wx3;
                    int p3 = src[r3 + a0] * wx0 + src[r3 + a1] * wx1 + src[r3 + a2] * wx2 + src[r3 + a3] * wx3;
                    int value = (p0 * wy0 + p1 * wy1 + p2 * wy2 + p3 * wy3 + 32768) >> 16;
                    if (value < 0) value = 0;
                    else if (value > 255) value = 255;
                    dst[di + x] = (byte)value;
                }
            }
            return dst;
        }

        private static void ComputeTaps(int dstSize, int srcSize, int[][] idx, int[][] weights)
        {
            for (int p = 0; p < dstSize; p++)
            {
                double s = (p + 0.5) * srcSize / dstSize - 0.5;
                int ip = (int)Math.Floor(s);
                double f = s - ip;
                double w0 = CubicWeight(1.0 + f);
                double w1 = CubicWeight(f);
                double w2 = CubicWeight(1.0 - f);
                double w3 = CubicWeight(2.0 - f);
                double sum = w0 + w1 + w2 + w3;
                if (Math.Abs(sum) < 1e-9) { w0 = 0; w1 = 1; w2 = 0; w3 = 0; sum = 1; }
                double scale = 256.0 / sum;
                int i0 = RoundWeight(w0 * scale);
                int i1 = RoundWeight(w1 * scale);
                int i2 = RoundWeight(w2 * scale);
                int i3 = 256 - i0 - i1 - i2;
                idx[0][p] = ClampIndex(ip - 1, srcSize);
                idx[1][p] = ClampIndex(ip, srcSize);
                idx[2][p] = ClampIndex(ip + 1, srcSize);
                idx[3][p] = ClampIndex(ip + 2, srcSize);
                weights[0][p] = i0;
                weights[1][p] = i1;
                weights[2][p] = i2;
                weights[3][p] = i3;
            }
        }

        private static int ClampIndex(int value, int size)
        {
            if (value < 0) return 0;
            if (value >= size) return size - 1;
            return value;
        }

        private static int RoundWeight(double value)
        {
            return (int)Math.Round(value);
        }

        private static double CubicWeight(double x)
        {
            if (x < 0) x = -x;
            if (x <= 1.0) return (1.5 * x - 2.5) * x * x + 1.0;
            if (x < 2.0) return ((-0.5 * x + 2.5) * x - 4.0) * x + 2.0;
            return 0.0;
        }

        // Растяжение контраста по гистограмме (1% отсечения с краёв), на месте.
        public static void ContrastStretchInPlace(byte[] gray)
        {
            if (gray == null) throw new ArgumentNullException(nameof(gray));
            if (gray.Length == 0) return;
            var hist = new int[256];
            for (int i = 0; i < gray.Length; i++) hist[gray[i]]++;
            long total = gray.Length;
            int low = 0, high = 255;
            long acc = 0;
            for (int i = 0; i < 256; i++)
            {
                acc += hist[i];
                if (acc >= total * 0.01) { low = i; break; }
            }
            acc = 0;
            for (int i = 255; i >= 0; i--)
            {
                acc += hist[i];
                if (acc >= total * 0.01) { high = i; break; }
            }
            if (high - low < 24) return;
            var map = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                int v = (i - low) * 255 / (high - low);
                map[i] = (byte)(v < 0 ? 0 : (v > 255 ? 255 : v));
            }
            for (int i = 0; i < gray.Length; i++) gray[i] = map[gray[i]];
        }

        // Бинаризация Оцу: тёмный фон инвертируется, чтобы текст оставался тёмным на светлом.
        public static void OtsuBinarize(byte[] gray, byte[] output)
        {
            if (gray == null) throw new ArgumentNullException(nameof(gray));
            if (output == null) throw new ArgumentNullException(nameof(output));
            if (output.Length < gray.Length) throw new ArgumentException("Выходной буфер меньше входного.", nameof(output));
            var hist = new int[256];
            long sumAll = 0;
            for (int i = 0; i < gray.Length; i++) { hist[gray[i]]++; sumAll += gray[i]; }
            long total = gray.Length;
            double sumB = 0, maxVar = -1;
            long wB = 0;
            int threshold = 127;
            for (int t = 0; t < 256; t++)
            {
                wB += hist[t];
                if (wB == 0) continue;
                long wF = total - wB;
                if (wF == 0) break;
                sumB += t * hist[t];
                double mB = (double)sumB / wB;
                double mF = (double)(sumAll - sumB) / wF;
                double diff = mB - mF;
                double var = (double)wB * wF * diff * diff;
                if (var > maxVar) { maxVar = var; threshold = t; }
            }
            bool lightTextOnDark = sumAll / (double)total < 118; // тёмный фон => светлый текст
            if (lightTextOnDark)
            {
                for (int i = 0; i < gray.Length; i++) output[i] = gray[i] > threshold ? (byte)0 : (byte)255;
            }
            else
            {
                for (int i = 0; i < gray.Length; i++) output[i] = gray[i] <= threshold ? (byte)0 : (byte)255;
            }
        }

        // Локальная адаптивная бинаризация: среднее по квадратному окну.
        // Скользящее окно по столбцам: O(w) дополнительной памяти вместо интегрального изображения O(w*h).
        // Результат побитово совпадает с расчётом по интегральному изображению.
        public static void AdaptiveBinarize(byte[] gray, byte[] output, int w, int h)
        {
            if (gray == null) throw new ArgumentNullException(nameof(gray));
            if (output == null) throw new ArgumentNullException(nameof(output));
            if (w <= 0 || h <= 0 || gray.Length < w * h || output.Length < w * h) throw new ArgumentException("Некорректные размеры изображения.");
            int radius = Math.Max(12, Math.Min(45, Math.Min(w, h) / 35));
            var colSum = new int[w];
            long sumAll = 0;
            for (int i = 0; i < w * h; i++) sumAll += gray[i];
            bool lightTextOnDark = sumAll / (double)((long)w * h) < 118;
            const int margin = 7;

            int initialBottom = Math.Min(h - 1, radius);
            for (int y = 0; y <= initialBottom; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++) colSum[x] += gray[row + x];
            }

            var windowWidth = new int[w];
            for (int x = 0; x < w; x++)
            {
                int x0 = Math.Max(0, x - radius);
                int x1 = Math.Min(w - 1, x + radius);
                windowWidth[x] = x1 - x0 + 1;
            }

            for (int y = 0; y < h; y++)
            {
                int y0 = Math.Max(0, y - radius);
                int y1 = Math.Min(h - 1, y + radius);
                int rows = y1 - y0 + 1;
                long sum = 0;
                int firstRight = Math.Min(w - 1, radius);
                for (int x = 0; x <= firstRight; x++) sum += colSum[x];

                int gi = y * w;
                for (int x = 0; x < w; x++)
                {
                    int localMean = (int)(sum / ((long)windowWidth[x] * rows));
                    int v = gray[gi + x];
                    bool fg = lightTextOnDark ? v > localMean + margin : v < localMean - margin;
                    output[gi + x] = fg ? (byte)0 : (byte)255;

                    int add = x + 1 + radius;
                    if (add < w) sum += colSum[add];
                    int remove = x - radius;
                    if (remove >= 0) sum -= colSum[remove];
                }

                // Переход к окну следующей строки.
                int addRow = y + 1 + radius;
                if (addRow < h)
                {
                    int ai = addRow * w;
                    for (int x = 0; x < w; x++) colSum[x] += gray[ai + x];
                }
                int removeRow = y - radius;
                if (removeRow >= 0)
                {
                    int ri = removeRow * w;
                    for (int x = 0; x < w; x++) colSum[x] -= gray[ri + x];
                }
            }
        }
    }
}
