using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DeskTodo
{
    /// <summary>한글 글꼴에 없는 이모지나 기호는 다른 글꼴로 나눠 그리고, 줄바꿈과 말줄임을 처리한다.</summary>
    sealed class TextKit : IDisposable
    {
        /// <summary>글꼴 하나와, 그 글꼴로 이미 재 본 글자 폭</summary>
        public sealed class Face
        {
            public Font Font;
            public FontFamily Family;
            public float Ascent;
            public readonly Dictionary<string, float> Widths = new Dictionary<string, float>();
        }

        public struct Run { public string Text; public Face Face; public float Width; }

        public sealed class Line
        {
            public readonly List<Run> Runs = new List<Run>();
            public float Width { get { return Runs.Sum(r => r.Width); } }
        }

        static readonly string[] Body = { "Malgun Gothic", "맑은 고딕", "Segoe UI" };
        static readonly string[] Thin = { "Malgun Gothic Semilight", "맑은 고딕 Semilight", "Malgun Gothic", "맑은 고딕", "Segoe UI" };
        static readonly string[] Symbols = { "Segoe UI Emoji", "Segoe UI Symbol" };

        readonly Bitmap scratch = new Bitmap(1, 1);
        readonly Graphics g;
        readonly StringFormat format;
        readonly Dictionary<string, Face> faces = new Dictionary<string, Face>();
        readonly Dictionary<string, Face> fallback = new Dictionary<string, Face>();

        public TextKit()
        {
            g = Graphics.FromImage(scratch);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            format = (StringFormat)StringFormat.GenericTypographic.Clone();
            format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
        }

        public Face BodyFont(float px, bool bold) { return Get(Body, px, bold ? FontStyle.Bold : FontStyle.Regular); }
        public Face ThinFont(float px) { return Get(Thin, px, FontStyle.Regular); }

        Face Get(string[] names, float px, FontStyle style)
        {
            string key = names[0] + px.ToString("0.0", CultureInfo.InvariantCulture) + style;
            Face face;
            if (faces.TryGetValue(key, out face)) return face;
            var family = names.Select(n => Find(n, style)).FirstOrDefault(f => f != null) ?? FontFamily.GenericSansSerif;
            face = new Face { Family = family, Font = new Font(family, px, style, GraphicsUnit.Pixel), Ascent = px * family.GetCellAscent(style) / family.GetEmHeight(style) };
            return faces[key] = face;
        }

        static FontFamily Find(string name, FontStyle style)
        {
            try
            {
                var family = new FontFamily(name);
                if (family.IsStyleAvailable(style)) return family;
                family.Dispose();
            }
            catch (ArgumentException) { } // 없는 글꼴
            return null;
        }

        // ---------- 글자별 글꼴 ----------

        static bool Invisible(int cp)
        {
            // 이어붙임표, 이모지 변형 표시, 피부색, 키캡: 흑백 글꼴에서는 네모로 보이므로 뺀다
            return cp == 0x200D || cp == 0xFE0E || cp == 0xFE0F || cp == 0x20E3 || (cp >= 0x1F3FB && cp <= 0x1F3FF) || (cp < 0x20 && cp != 0);
        }

        Face FaceFor(string element, Face main)
        {
            int cp = char.ConvertToUtf32(element, 0);
            if (cp < 0x2000 || (cp >= 0xAC00 && cp <= 0xD7A3) || (cp >= 0x3000 && cp <= 0x9FFF)) return main;

            string key = element + "|" + main.Font.Name + main.Font.Size + main.Font.Style;
            Face f;
            if (fallback.TryGetValue(key, out f)) return f;
            f = main;
            if (cp >= 0x1F000 && cp <= 0x1FAFF) f = Get(Symbols, main.Font.Size, FontStyle.Regular);
            else if (cp < 0x10000 && !HasGlyph(main.Font, element[0]))
                f = Symbols.Select(s => Get(new[] { s }, main.Font.Size, FontStyle.Regular)).FirstOrDefault(s => HasGlyph(s.Font, element[0])) ?? main;
            return fallback[key] = f;
        }

        bool HasGlyph(Font font, char c)
        {
            IntPtr hfont = font.ToHfont(), dc = Native.CreateCompatibleDC(IntPtr.Zero), old = Native.SelectObject(dc, hfont);
            try
            {
                var index = new ushort[1];
                uint n = Native.GetGlyphIndicesW(dc, c.ToString(), 1, index, 1);
                return n == 1 && index[0] != 0xFFFF;
            }
            finally
            {
                Native.SelectObject(dc, old);
                Native.DeleteDC(dc);
                Native.DeleteObject(hfont);
            }
        }

        // ---------- 재기 ----------

        float Measure(string s, Face f)
        {
            float w;
            if (!f.Widths.TryGetValue(s, out w)) f.Widths[s] = w = g.MeasureString(s, f.Font, PointF.Empty, format).Width;
            return w;
        }

        struct Glyph { public string Text; public Face Face; public float Width; }

        List<Glyph> Glyphs(string text, Face main)
        {
            var list = new List<Glyph>();
            for (int i = 0; i < text.Length;)
            {
                int n = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
                string s = text.Substring(i, n);
                i += n;
                if (n == 1 && char.IsSurrogate(s[0])) continue; // 짝이 깨진 글자
                if (Invisible(char.ConvertToUtf32(s, 0))) continue;
                var f = FaceFor(s, main);
                list.Add(new Glyph { Text = s, Face = f, Width = Measure(s, f) });
            }
            return list;
        }

        static Line ToLine(IEnumerable<Glyph> glyphs)
        {
            var line = new Line();
            var sb = new StringBuilder();
            Face face = null;
            float width = 0;
            foreach (var c in glyphs)
            {
                if (face != null && c.Face != face)
                {
                    line.Runs.Add(new Run { Text = sb.ToString(), Face = face, Width = width });
                    sb.Clear();
                    width = 0;
                }
                face = c.Face;
                sb.Append(c.Text);
                width += c.Width;
            }
            if (sb.Length > 0) line.Runs.Add(new Run { Text = sb.ToString(), Face = face, Width = width });
            return line;
        }

        public Line Single(string text, Face face) { return ToLine(Glyphs(text, face)); }

        /// <summary>띄어쓰기에서 줄을 바꾸고, 한 낱말이 너무 길면 글자 사이에서 끊는다. 넘치면 마지막 줄 끝에 …을 붙인다.</summary>
        public List<Line> Wrap(string text, Face face, float max, int maxLines)
        {
            var all = Glyphs(text, face);
            var lines = new List<Line>();
            int start = 0;
            while (start < all.Count)
            {
                int i = start, lastSpace = -1;
                float w = 0;
                while (i < all.Count && w + all[i].Width <= max)
                {
                    if (all[i].Text == " ") lastSpace = i;
                    w += all[i++].Width;
                }
                if (i == all.Count) { lines.Add(ToLine(all.Skip(start))); break; }

                if (lines.Count == maxLines - 1)
                {
                    var dots = new Glyph { Text = "…", Face = face, Width = Measure("…", face) };
                    while (i > start && w + dots.Width > max) w -= all[--i].Width;
                    while (i > start && all[i - 1].Text == " ") i--;
                    lines.Add(ToLine(all.Skip(start).Take(i - start).Concat(new[] { dots })));
                    break;
                }

                int end = all[i].Text == " " ? i : lastSpace > start ? lastSpace : Math.Max(i, start + 1);
                lines.Add(ToLine(all.Skip(start).Take(end - start)));
                start = end;
                while (start < all.Count && all[start].Text == " ") start++;
            }
            if (lines.Count == 0) lines.Add(new Line());
            return lines;
        }

        // ---------- 그리기 ----------

        /// <summary>baseline: 글자 밑선의 y. 크기가 다른 글자도 밑선이 맞는다.</summary>
        public void Draw(Graphics target, Line line, float x, float baseline, Color color, float shadow)
        {
            if (shadow > 0)
                using (var dark = new SolidBrush(Color.FromArgb((int)(170 * color.A / 255f), 0, 0, 0)))
                    foreach (var d in new[] { new PointF(0, shadow), new PointF(shadow, shadow), new PointF(-shadow / 2, shadow / 2) })
                        Draw(target, line, x + d.X, baseline + d.Y, dark);
            using (var brush = new SolidBrush(color)) Draw(target, line, x, baseline, brush);
        }

        void Draw(Graphics target, Line line, float x, float baseline, Brush brush)
        {
            foreach (var r in line.Runs)
            {
                target.DrawString(r.Text, r.Face.Font, brush, new PointF(x, baseline - r.Face.Ascent), format);
                x += r.Width;
            }
        }

        public void Dispose()
        {
            foreach (var f in faces.Values) { f.Font.Dispose(); f.Family.Dispose(); }
            format.Dispose();
            g.Dispose();
            scratch.Dispose();
        }
    }
}
