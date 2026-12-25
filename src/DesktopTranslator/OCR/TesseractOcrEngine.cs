using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Tesseract;

namespace DesktopTranslator
{
    // Экземпляр живёт в дочернем процессе --ocr-worker и переиспользует загруженные
    // движки Tesseract в пределах одной операции (например, несколько мониторов).
    internal sealed class TesseractOcrEngine : IDisposable
    {
        private static readonly bool ProfileEnabled =
            string.Equals(Environment.GetEnvironmentVariable("DT_PROFILE"), "1", StringComparison.Ordinal);

        private readonly Dictionary<string, TesseractEngine> _engines = new Dictionary<string, TesseractEngine>(StringComparer.Ordinal);

        public OcrWorkerResponse Recognize(OcrWorkerRequest request, byte[] bgra, int width, int height)
        {
            var response = new OcrWorkerResponse();
            Stopwatch totalWatch = ProfileEnabled ? Stopwatch.StartNew() : null;
            var prof = ProfileEnabled ? new StringBuilder() : null;
            try
            {
                if (request == null || bgra == null || width <= 0 || height <= 0)
                {
                    response.Error = "Некорректный OCR-запрос.";
                    return response;
                }
                string tessdata = request.TessdataPath;
                if (string.IsNullOrEmpty(tessdata) || !Directory.Exists(tessdata))
                {
                    response.Error = "Папка языковых моделей OCR не найдена: " + tessdata;
                    return response;
                }

                List<string> configured = OcrLanguageManager.GetInstalled(tessdata, OcrLanguageManager.GetConfigured(request.Languages));
                if (configured.Count == 0)
                {
                    response.Error = "Не установлены выбранные языковые модели OCR.";
                    return response;
                }

                long t0 = ProfileEnabled ? Stopwatch.GetTimestamp() : 0;
                // Базовое серое изображение без масштабирования: нужно для OSD и как источник для масштабирования.
                byte[] baseGray = ImagePreprocessor.GrayFromBgra(bgra, width, height);
                if (prof != null) prof.Append("gray=").Append(Ms(t0)).Append(';');

                List<string> languages = configured;
                if (request.AutoLanguage && File.Exists(Path.Combine(tessdata, "osd.traineddata")))
                {
                    t0 = ProfileEnabled ? Stopwatch.GetTimestamp() : 0;
                    string script = TryDetectScript(tessdata, baseGray, width, height);
                    if (prof != null) prof.Append("osd=").Append(Ms(t0)).Append(';');
                    response.AutoScript = script ?? "";
                    if (!string.IsNullOrEmpty(script))
                        languages = OcrLanguageManager.FilterByScript(configured, script);
                }
                response.LanguagesUsed = string.Join("+", languages);

                string mode = (request.Preprocess ?? "auto").ToLowerInvariant();
                bool originalOnly = mode == "off";

                double scale = originalOnly ? 1.0 : ImagePreprocessor.SuggestedScale(width, height);
                int w, h, dpi;
                ImagePreprocessor.GetScaledSize(width, height, scale, out w, out h, out dpi);

                t0 = ProfileEnabled ? Stopwatch.GetTimestamp() : 0;
                byte[] gray;
                if (w == width && h == height)
                {
                    gray = baseGray;
                }
                else
                {
                    gray = ImagePreprocessor.ResampleBicubic(baseGray, width, height, w, h);
                    baseGray = null;
                }
                if (prof != null) prof.Append("scale=").Append(scale.ToString("0.#", CultureInfo.InvariantCulture))
                    .Append("(").Append(w).Append('x').Append(h).Append(")=").Append(Ms(t0)).Append(';');

                var best = new ParsedOcrText();
                string bestVariant = "";
                double bestScore = -1;
                var used = new List<string>();
                PageSegMode psm = width > height * 1.35 ? PageSegMode.SparseText : PageSegMode.Auto;

                TesseractEngine engine = GetOrCreateEngine(tessdata, string.Join("+", languages), out t0, prof);

                if (originalOnly)
                {
                    used.Add("original");
                    ParsedOcrText parsed = ProcessVariant(engine, gray, w, h, dpi, psm, "original", prof);
                    best = parsed;
                    bestScore = Score(parsed);
                    bestVariant = "original";
                }
                else
                {
                    t0 = ProfileEnabled ? Stopwatch.GetTimestamp() : 0;
                    // Растянутый контраст считается один раз и используется как основа для Otsu/adaptive.
                    byte[] stretched = (byte[])gray.Clone();
                    ImagePreprocessor.ContrastStretchInPlace(stretched);
                    if (prof != null) prof.Append("stretch=").Append(Ms(t0)).Append(';');

                    byte[] bin = null;
                    OcrVariantKind[] kinds = { OcrVariantKind.GrayContrast, OcrVariantKind.OtsuBinarized, OcrVariantKind.AdaptiveBinarized };
                    foreach (OcrVariantKind kind in kinds)
                    {
                        byte[] pixels = null;
                        string name;
                        if (kind == OcrVariantKind.GrayContrast)
                        {
                            pixels = stretched;
                            name = "gray";
                        }
                        else
                        {
                            t0 = ProfileEnabled ? Stopwatch.GetTimestamp() : 0;
                            if (bin == null) bin = new byte[w * h];
                            if (kind == OcrVariantKind.OtsuBinarized)
                            {
                                ImagePreprocessor.OtsuBinarize(stretched, bin);
                                name = "otsu";
                            }
                            else
                            {
                                ImagePreprocessor.AdaptiveBinarize(stretched, bin, w, h);
                                name = "adaptive";
                            }
                            pixels = bin;
                            if (prof != null) prof.Append("prep.").Append(name).Append('=').Append(Ms(t0)).Append(';');
                        }

                        used.Add(name);
                        ParsedOcrText parsed = ProcessVariant(engine, pixels, w, h, dpi, psm, name, prof);
                        double score = Score(parsed);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            best = parsed;
                            bestVariant = name;
                        }

                        // В автоматическом режиме не гоняем остальные варианты, если текст уже уверенно распознан.
                        if (mode != "always" && IsConfident(parsed)) break;
                    }
                }

                response.Ok = true;
                response.Text = best.Text ?? "";
                response.Confidence = best.MeanConfidence;
                response.WordCount = best.WordCount;
                response.Variants = string.Join(",", used) + (bestVariant.Length > 0 ? " -> " + bestVariant : "");
            }
            catch (Exception ex)
            {
                response.Ok = false;
                response.Error = "Ошибка OCR: " + ex.Message;
                if (prof != null) prof.Append("EX=").Append(ex.ToString().Replace('\r', ' ').Replace('\n', ' ').Replace(';', ',')).Append(';');
            }
            finally
            {
                if (prof != null)
                {
                    prof.Append("managed=").Append((GC.GetTotalMemory(false) / (1024 * 1024)).ToString(CultureInfo.InvariantCulture)).Append("MB;");
                    prof.Append("total=").Append(((long)totalWatch.Elapsed.TotalMilliseconds).ToString(CultureInfo.InvariantCulture)).Append("ms;");
                    response.Profile = prof.ToString();
                }
            }
            return response;
        }

        private TesseractEngine GetOrCreateEngine(string tessdata, string languages, out long t0, StringBuilder prof)
        {
            t0 = ProfileEnabled ? Stopwatch.GetTimestamp() : 0;
            string key = tessdata + "|" + languages;
            TesseractEngine engine;
            if (!_engines.TryGetValue(key, out engine))
            {
                engine = new TesseractEngine(tessdata, languages, EngineMode.LstmOnly);
                engine.SetVariable("preserve_interword_spaces", "1");
                _engines[key] = engine;
            }
            if (prof != null) prof.Append("engine=").Append(Ms(t0)).Append(';');
            return engine;
        }

        private static ParsedOcrText ProcessVariant(TesseractEngine engine, byte[] pixels, int w, int h, int dpi, PageSegMode psm,
            string variantName, StringBuilder prof)
        {
            long t0 = ProfileEnabled ? Stopwatch.GetTimestamp() : 0;
            ParsedOcrText parsed;
            engine.SetVariable("user_defined_dpi", dpi.ToString(CultureInfo.InvariantCulture));
            using (Pix pix = CreatePix(pixels, w, h, dpi))
            using (Page page = engine.Process(pix, psm))
            {
                string tsv = page.GetTsvText(0) ?? "";
                parsed = TsvResultParser.Parse(tsv);
            }
            if (prof != null) prof.Append("ocr.").Append(variantName).Append('=').Append(Ms(t0)).Append(';');
            return parsed;
        }

        // Создаёт 8-битный Pix и копирует в него серое изображение построчно (без PNG и GDI+).
        // Leptonica хранит байты 8-битного растра в обратном порядке внутри каждого 32-битного слова
        // (см. PixData.SetDataByte), поэтому каждую четвёрку пикселей записываем развёрнутой.
        private static Pix CreatePix(byte[] gray, int width, int height, int dpi)
        {
            Pix pix = Pix.Create(width, height, 8);
            if (pix == null) throw new InvalidOperationException("Не удалось создать Pix для OCR.");
            PixData data = pix.GetData();
            if (data == null || data.Data == IntPtr.Zero) throw new InvalidOperationException("Не удалось получить буфер Pix.");
            int strideBytes = data.WordsPerLine * 4;
            IntPtr basePtr = data.Data;
            var row = new byte[strideBytes];
            int fullWords = width >> 2;
            int tail = width & 3;
            for (int y = 0; y < height; y++)
            {
                int si = y * width;
                for (int w4 = 0; w4 < fullWords; w4++)
                {
                    int s = si + (w4 << 2);
                    int d = w4 << 2;
                    row[d] = gray[s + 3];
                    row[d + 1] = gray[s + 2];
                    row[d + 2] = gray[s + 1];
                    row[d + 3] = gray[s];
                }
                if (tail > 0)
                {
                    int s = si + (fullWords << 2);
                    int d = fullWords << 2;
                    for (int k = 0; k < tail; k++) row[d + (k ^ 3)] = gray[s + k];
                    for (int k = tail; k < 4; k++) row[d + (k ^ 3)] = 0;
                }
                Marshal.Copy(row, 0, IntPtr.Add(basePtr, y * strideBytes), strideBytes);
            }
            pix.XRes = dpi;
            pix.YRes = dpi;
            return pix;
        }

        private string TryDetectScript(string tessdata, byte[] gray, int width, int height)
        {
            try
            {
                // OSD-модель заметно объёмная, поэтому движок создаётся только на время определения
                // письменности и сразу освобождается (не удерживает память до конца операции).
                using (var osdEngine = new TesseractEngine(tessdata, "osd", EngineMode.Default))
                using (Pix pix = CreatePix(gray, width, height, 96))
                using (Page page = osdEngine.Process(pix, PageSegMode.OsdOnly))
                {
                    int orientation;
                    float orientationConfidence;
                    string script;
                    float scriptConfidence;
                    page.DetectBestOrientationAndScript(out orientation, out orientationConfidence, out script, out scriptConfidence);
                    if (scriptConfidence <= 0.15f) return "";
                    return script ?? "";
                }
            }
            catch
            {
                return "";
            }
        }

        private static string Ms(long startTimestamp)
        {
            return Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds.ToString("F1", CultureInfo.InvariantCulture);
        }

        private static double Score(ParsedOcrText text)
        {
            if (text == null || text.WordCount == 0 || string.IsNullOrWhiteSpace(text.Text)) return 0;
            return text.MeanConfidence * (0.5 + Math.Sqrt(Math.Min(text.WordCount, 500))) + Math.Min(20, text.Text.Length / 40.0);
        }

        private static bool IsConfident(ParsedOcrText text)
        {
            if (text == null || text.WordCount == 0) return false;
            if (text.WordCount >= 3 && text.MeanConfidence >= 68) return true;
            if (text.WordCount >= 12 && text.MeanConfidence >= 58) return true;
            return false;
        }

        public void Dispose()
        {
            foreach (TesseractEngine engine in _engines.Values)
            {
                try { engine.Dispose(); } catch { }
            }
            _engines.Clear();
        }
    }
}
