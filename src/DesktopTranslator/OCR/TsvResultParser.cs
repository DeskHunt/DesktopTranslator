using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopTranslator
{
    public sealed class ParsedOcrText
    {
        public string Text = "";
        public int WordCount;
        public double MeanConfidence;
    }

    // Разбирает TSV Tesseract (level=5 — слова) и собирает абзацы в порядке чтения.
    public static class TsvResultParser
    {
        public static ParsedOcrText Parse(string tsv)
        {
            var result = new ParsedOcrText();
            if (string.IsNullOrEmpty(tsv)) return result;

            var blocks = new SortedDictionary<int, SortedDictionary<int, SortedDictionary<int, List<string>>>>();
            double confSum = 0;
            int confWeight = 0;
            int words = 0;

            foreach (string raw in tsv.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] c = raw.Split('\t');
                if (c.Length < 12) continue;
                int level, block, par, line, word;
                if (!int.TryParse(c[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out level) || level != 5) continue;
                if (!int.TryParse(c[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) continue;
                if (!int.TryParse(c[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out block)) continue;
                if (!int.TryParse(c[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out par)) continue;
                if (!int.TryParse(c[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out line)) continue;
                if (!int.TryParse(c[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out word)) continue;
                double conf;
                if (!double.TryParse(c[10], NumberStyles.Float, CultureInfo.InvariantCulture, out conf)) conf = 0;
                string text = c[11].Trim();
                if (text.Length == 0) continue;
                if (conf < 0) conf = 0;
                if (conf > 100) conf = 100;

                SortedDictionary<int, SortedDictionary<int, List<string>>> blockDict;
                if (!blocks.TryGetValue(block, out blockDict)) { blockDict = new SortedDictionary<int, SortedDictionary<int, List<string>>>(); blocks[block] = blockDict; }
                SortedDictionary<int, List<string>> parDict;
                if (!blockDict.TryGetValue(par, out parDict)) { parDict = new SortedDictionary<int, List<string>>(); blockDict[par] = parDict; }
                List<string> lineWords;
                if (!parDict.TryGetValue(line, out lineWords)) { lineWords = new List<string>(); parDict[line] = lineWords; }
                lineWords.Add(text);

                confSum += conf * Math.Max(1, text.Length);
                confWeight += Math.Max(1, text.Length);
                words++;
            }

            var paragraphs = new List<string>();
            foreach (var blockDict in blocks.Values)
            {
                foreach (var parDict in blockDict.Values)
                {
                    var lines = new List<string>();
                    foreach (List<string> lineWords in parDict.Values)
                    {
                        string joined = JoinWords(lineWords);
                        if (!string.IsNullOrWhiteSpace(joined)) lines.Add(joined);
                    }
                    if (lines.Count > 0) paragraphs.Add(string.Join("\n", lines));
                }
            }

            result.Text = string.Join("\n\n", paragraphs).Trim();
            result.WordCount = words;
            result.MeanConfidence = confWeight > 0 ? confSum / confWeight : 0;
            return result;
        }

        private static string JoinWords(List<string> words)
        {
            var sb = new StringBuilder();
            foreach (string w0 in words)
            {
                string w = w0.Trim();
                if (w.Length == 0) continue;
                if (sb.Length == 0) { sb.Append(w); continue; }
                char prev = sb[sb.Length - 1];
                char next = w[0];
                if (!IsCjk(prev) && !IsCjk(next)) sb.Append(' ');
                sb.Append(w);
            }
            return sb.ToString();
        }

        private static bool IsCjk(char ch)
        {
            return (ch >= '\u3000' && ch <= '\u30FF') || (ch >= '\u3400' && ch <= '\u4DBF') ||
                   (ch >= '\u4E00' && ch <= '\u9FFF') || (ch >= '\uAC00' && ch <= '\uD7AF') ||
                   (ch >= '\uF900' && ch <= '\uFAFF');
        }
    }
}
