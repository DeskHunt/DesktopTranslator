using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace DesktopTranslator
{
    internal class EndpointDef
    {
        public string Name;
        public string UrlFormat; // {0}=encoded source, {1}=encoded target, {2}=encoded text
    }

    internal class ChunkResult
    {
        public bool Ok;
        public string Translation = "";
        public string Detected = "";
        public string Error = "";
    }

    // Перенесено из Desktop Translator 1.0 с сохранением проверенной логики Google Translate.
    public static class GoogleTranslator
    {
        const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36";

        static readonly EndpointDef[] Endpoints = new EndpointDef[]
        {
            new EndpointDef { Name = "clients5", UrlFormat = "https://clients5.google.com/translate_a/t?client=dict-chrome-ex&sl={0}&tl={1}&q={2}" },
            new EndpointDef { Name = "googleapis-single", UrlFormat = "https://translate.googleapis.com/translate_a/single?client=gtx&sl={0}&tl={1}&dt=t&q={2}" },
            new EndpointDef { Name = "google-single", UrlFormat = "https://translate.google.com/translate_a/single?client=gtx&sl={0}&tl={1}&dt=t&q={2}" }
        };

        static void Report(Action<int, int> progress, int done, int total)
        {
            if (progress == null) return;
            try { progress(done, total); }
            catch { }
        }

        static ChunkResult Fail(string message)
        {
            ChunkResult r = new ChunkResult();
            r.Ok = false;
            r.Error = message;
            return r;
        }

        static string NormalizeSpace(string s)
        {
            if (s == null) return "";
            string[] parts = s.Split(new char[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return string.Join(" ", parts).Trim();
        }

        // Русское название языка по коду Google Translate (en, ru, de, fr, ...).
        public static string GetLanguageName(string code)
        {
            if (string.IsNullOrEmpty(code)) return "";
            string c = code.Trim().ToLowerInvariant();
            switch (c)
            {
                case "en": return "Английский";
                case "ru": return "Русский";
                case "de": return "Немецкий";
                case "fr": return "Французский";
                case "es": return "Испанский";
                case "it": return "Итальянский";
                case "pt": return "Португальский";
                case "uk": return "Украинский";
                case "pl": return "Польский";
                case "nl": return "Нидерландский";
                case "cs": return "Чешский";
                case "sv": return "Шведский";
                case "tr": return "Турецкий";
                case "ar": return "Арабский";
                case "zh": case "zh-cn": case "zh-tw": return "Китайский";
                case "ja": return "Японский";
                case "ko": return "Корейский";
                case "he": case "iw": return "Иврит";
                case "ro": return "Румынский";
                case "hu": return "Венгерский";
                case "fi": return "Финский";
                case "da": return "Датский";
                case "no": case "nb": return "Норвежский";
                case "el": return "Греческий";
                case "bg": return "Болгарский";
                case "sr": return "Сербский";
                case "hr": return "Хорватский";
                case "sk": return "Словацкий";
                case "lt": return "Литовский";
                case "lv": return "Латышский";
                case "et": return "Эстонский";
                case "hi": return "Хинди";
                case "th": return "Тайский";
                case "vi": return "Вьетнамский";
                case "id": return "Индонезийский";
                case "ms": return "Малайский";
                case "fa": return "Персидский";
                case "ka": return "Грузинский";
                case "hy": return "Армянский";
                case "az": return "Азербайджанский";
                case "kk": return "Казахский";
                case "uz": return "Узбекский";
                case "be": return "Белорусский";
                default: return c.ToUpperInvariant();
            }
        }

        public static List<string> SplitIntoChunks(string text, int maxChars)
        {
            if (maxChars < 200) maxChars = 200;
            List<string> chunks = new List<string>();
            StringBuilder cur = new StringBuilder();
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string suffix = (i < lines.Length - 1) ? "\n" : "";
                string line = lines[i];
                if (line.Length <= maxChars)
                {
                    AddPiece(chunks, cur, line + suffix, maxChars);
                    continue;
                }
                string rest = line;
                while (rest.Length > maxChars)
                {
                    int cut = rest.LastIndexOf(' ', maxChars);
                    if (cut < maxChars / 2) cut = maxChars;
                    string part = rest.Substring(0, cut);
                    rest = rest.Substring(cut).TrimStart();
                    AddPiece(chunks, cur, part + " ", maxChars);
                }
                AddPiece(chunks, cur, rest + suffix, maxChars);
            }
            Flush(chunks, cur);
            if (chunks.Count == 0) chunks.Add(text);
            return chunks;
        }

        static void AddPiece(List<string> chunks, StringBuilder cur, string piece, int maxChars)
        {
            if (piece.Length == 0) return;
            if (cur.Length > 0 && cur.Length + piece.Length > maxChars) Flush(chunks, cur);
            cur.Append(piece);
            if (cur.Length >= maxChars) Flush(chunks, cur);
        }

        static void Flush(List<string> chunks, StringBuilder cur)
        {
            if (cur.Length > 0)
            {
                chunks.Add(cur.ToString());
                cur.Length = 0;
            }
        }

        static ChunkResult ParseResponse(string body)
        {
            if (string.IsNullOrEmpty(body)) return null;
            try
            {
                using (JsonDocument doc = JsonDocument.Parse(body))
                {
                    JsonElement root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0) return null;
                    JsonElement first = root[0];
                    if (first.ValueKind != JsonValueKind.Array || first.GetArrayLength() == 0) return null;

                    if (first[0].ValueKind == JsonValueKind.String)
                    {
                        // Format A (clients5 dict-chrome-ex): [["translated text", "en"]]
                        string tr = first[0].GetString();
                        string lang = "";
                        if (first.GetArrayLength() > 1 && first[1].ValueKind == JsonValueKind.String) lang = first[1].GetString();
                        if (string.IsNullOrWhiteSpace(tr)) return null;
                        return new ChunkResult { Ok = true, Translation = tr, Detected = lang ?? "" };
                    }

                    // Format B (translate.googleapis.com /translate_a/single):
                    // [[[translated, original, ...], ...], null, "en", ...]
                    var sb = new StringBuilder();
                    foreach (JsonElement seg in first.EnumerateArray())
                    {
                        if (seg.ValueKind == JsonValueKind.Array && seg.GetArrayLength() > 0 && seg[0].ValueKind == JsonValueKind.String)
                            sb.Append(seg[0].GetString());
                    }
                    string det = "";
                    if (root.GetArrayLength() > 2 && root[2].ValueKind == JsonValueKind.String) det = root[2].GetString();
                    string text = sb.ToString();
                    if (string.IsNullOrWhiteSpace(text)) return null;
                    return new ChunkResult { Ok = true, Translation = text, Detected = det ?? "" };
                }
            }
            catch
            {
                return null;
            }
        }

        static ChunkResult TranslateChunk(string text, string source, string target, int timeoutSec, Action<string, string> log, CancellationToken ct)
        {
            string lastError = "";
            bool hadTimeout = false;
            string encodedSrc = Uri.EscapeDataString(source);
            string encodedTgt = Uri.EscapeDataString(target);
            string encodedText = Uri.EscapeDataString(text);

            for (int round = 0; round < 2; round++)
            {
                bool retryable = false;
                foreach (EndpointDef ep in Endpoints)
                {
                    ct.ThrowIfCancellationRequested();
                    string url = string.Format(ep.UrlFormat, encodedSrc, encodedTgt, encodedText);
                    HttpWebRequest req = null;
                    try
                    {
                        req = (HttpWebRequest)WebRequest.Create(url);
                        req.Method = "GET";
                        req.UserAgent = UserAgent;
                        req.Timeout = timeoutSec * 1000;
                        req.ReadWriteTimeout = timeoutSec * 1000;
                        req.Accept = "*/*";
                        using (ct.Register(delegate { try { if (req != null) req.Abort(); } catch { } }))
                        using (WebResponse resp = req.GetResponse())
                        using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        {
                            string body = sr.ReadToEnd();
                            ChunkResult parsed = ParseResponse(body);
                            if (parsed != null && parsed.Ok)
                            {
                                if (log != null && !string.Equals(ep.Name, "clients5", StringComparison.Ordinal))
                                    log("INFO", "Used fallback endpoint " + ep.Name);
                                return parsed;
                            }
                            lastError = ep.Name + ": unexpected response";
                            retryable = true;
                            if (log != null) log("WARN", "Endpoint " + ep.Name + " returned unexpected response");
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (WebException wex)
                    {
                        if (ct.IsCancellationRequested) throw new OperationCanceledException();
                        lastError = ep.Name + ": " + wex.Message;
                        if (wex.Status == WebExceptionStatus.Timeout)
                        {
                            hadTimeout = true;
                            if (log != null) log("WARN", "Endpoint " + ep.Name + " timeout");
                            break;
                        }
                        if (wex.Status == WebExceptionStatus.ProtocolError)
                        {
                            retryable = true;
                            int code = 0;
                            try
                            {
                                HttpWebResponse hr = wex.Response as HttpWebResponse;
                                if (hr != null) code = (int)hr.StatusCode;
                            }
                            catch { }
                            if (log != null) log("WARN", "Endpoint " + ep.Name + " HTTP " + code);
                            continue;
                        }
                        if (wex.Status == WebExceptionStatus.NameResolutionFailure ||
                            wex.Status == WebExceptionStatus.ConnectFailure ||
                            wex.Status == WebExceptionStatus.TrustFailure ||
                            wex.Status == WebExceptionStatus.SecureChannelFailure)
                        {
                            lastError = ep.Name + ": " + wex.Message;
                            if (log != null) log("ERROR", "Network error on " + ep.Name + ": " + wex.Message);
                            retryable = true;
                            continue;
                        }
                        if (log != null) log("WARN", "Endpoint " + ep.Name + " error: " + wex.Message);
                        retryable = true;
                    }
                    catch (Exception ex)
                    {
                        if (ct.IsCancellationRequested) throw new OperationCanceledException();
                        lastError = ep.Name + ": " + ex.Message;
                        if (log != null) log("WARN", "Endpoint " + ep.Name + " parse/other error: " + ex.Message);
                        retryable = true;
                    }
                }
                if (!retryable) break;
                if (round == 0) Thread.Sleep(350);
            }

            if (hadTimeout)
                return Fail("Превышено время ожидания ответа от сервиса перевода. Проверьте интернет и попробуйте снова.");
            if (log != null && lastError.Length > 0) log("ERROR", "All endpoints failed. Last: " + lastError);
            return Fail("Не удалось получить перевод. Проверьте подключение к интернету и доступность Google Translate.");
        }

        public static TranslationResult Translate(string text, string source, string target, int timeoutSec, int chunkSize,
            Action<int, int> progress, Action<string, string> log, CancellationToken ct)
        {
            TranslationResult result = new TranslationResult();
            try
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    result.Error = "Текст не выделен.";
                    return result;
                }

                List<string> chunks = SplitIntoChunks(text, chunkSize);
                int total = chunks.Count;
                int done = 0;
                StringBuilder sb = new StringBuilder();
                string detected = "";

                foreach (string chunk in chunks)
                {
                    ct.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(chunk))
                    {
                        sb.Append(chunk);
                        done++;
                        Report(progress, done, total);
                        continue;
                    }

                    int lead = 0;
                    int len = chunk.Length;
                    while (lead < len && char.IsWhiteSpace(chunk[lead])) lead++;
                    int end = len;
                    while (end > lead && char.IsWhiteSpace(chunk[end - 1])) end--;
                    string leadWs = chunk.Substring(0, lead);
                    string core = chunk.Substring(lead, end - lead);
                    string trailWs = chunk.Substring(end);
                    if (core.Length == 0)
                    {
                        sb.Append(chunk);
                        done++;
                        Report(progress, done, total);
                        continue;
                    }

                    ChunkResult cr = TranslateChunk(core, source, target, timeoutSec, log, ct);
                    if (!cr.Ok)
                    {
                        result.Ok = false;
                        result.Error = cr.Error;
                        return result;
                    }
                    sb.Append(leadWs).Append(cr.Translation).Append(trailWs);
                    if (detected.Length == 0 && !string.IsNullOrEmpty(cr.Detected)) detected = cr.Detected;
                    done++;
                    Report(progress, done, total);
                }

                result.Translation = sb.ToString();
                result.DetectedLang = detected;
                result.Ok = true;

                if (string.Equals(detected, target, StringComparison.OrdinalIgnoreCase))
                {
                    string normSrc = NormalizeSpace(text);
                    string normTr = NormalizeSpace(result.Translation);
                    if (normSrc == normTr) result.SameLanguage = true;
                }
                return result;
            }
            catch (OperationCanceledException)
            {
                result.Ok = false;
                result.Error = "cancelled";
                return result;
            }
            catch (Exception ex)
            {
                if (log != null) log("ERROR", "Unhandled translation error: " + ex.Message);
                result.Ok = false;
                result.Error = "Произошла ошибка при переводе. Попробуйте ещё раз.";
                return result;
            }
        }
    }
}
