using System;
using System.Collections.Generic;
using System.Text;

namespace DesktopTranslator
{
    public static class TextChunker
    {
        public static List<string> Split(string text, int maxChars)
        {
            if (text == null) text = "";
            if (maxChars < 200) maxChars = 200;
            var chunks = new List<string>();
            var cur = new StringBuilder();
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
                    int cut = maxChars;
                    int space = rest.LastIndexOf(' ', maxChars - 1);
                    bool cutAtSpace = space >= maxChars / 2;
                    if (cutAtSpace) cut = space;
                    else
                    {
                        // Для текста без пробелов (например, CJK) режем по границе surrogate-пары.
                        if (cut > 0 && cut < rest.Length && char.IsHighSurrogate(rest[cut - 1])) cut--;
                    }
                    string part = rest.Substring(0, cut);
                    rest = rest.Substring(cut).TrimStart();
                    AddPiece(chunks, cur, part + (cutAtSpace && rest.Length > 0 ? " " : ""), maxChars);
                }
                AddPiece(chunks, cur, rest + suffix, maxChars);
            }
            Flush(chunks, cur);
            if (chunks.Count == 0) chunks.Add(text);
            return chunks;
        }

        private static void AddPiece(List<string> chunks, StringBuilder cur, string piece, int maxChars)
        {
            if (piece.Length == 0) return;
            if (cur.Length > 0 && cur.Length + piece.Length > maxChars) Flush(chunks, cur);
            cur.Append(piece);
            if (cur.Length >= maxChars) Flush(chunks, cur);
        }

        private static void Flush(List<string> chunks, StringBuilder cur)
        {
            if (cur.Length > 0)
            {
                chunks.Add(cur.ToString());
                cur.Length = 0;
            }
        }
    }
}
