using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace DeskTodo
{
    /// <summary>
    /// 바탕화면에 나오는 판의 배치와 그리기. 위의 날짜와 아래의 알림은 그대로 있고, 가운데 목록만 높이가 넘칠 때 스크롤된다.
    /// </summary>
    sealed class Board : IDisposable
    {
        sealed class Block
        {
            public float Height;
            public bool Heading;
            public Action<Graphics, float> Draw;
        }

        const float PanelWidth = 400, Pad = 26, BarArea = 22;

        readonly TextKit kit = new TextKit();
        readonly float u; // 화면 배율과 글자 크기 설정을 곱한 값
        readonly float shadow;
        readonly int panelAlpha;
        Block head;
        List<Block> list, tail;
        int top, view; // 목록이 보이는 곳의 위치와 높이
        float length; // 목록 전체 길이

        public Size Size { get; private set; }

        public Board(float scale, int textPercent, int panelPercent)
        {
            u = scale * textPercent / 100f;
            panelAlpha = 255 * panelPercent / 100;
            shadow = panelPercent < 40 ? Math.Max(1, u) : 0;
        }

        public void Measure(DateTime today, List<Section> sections, List<string> notices, string hint, int maxHeight)
        {
            float left = Pad * u, width = (PanelWidth - 2 * Pad) * u;
            head = Header(today, left, width);
            tail = notices.SelectMany(n => Notice(n, left, width)).ToList();
            list = hint != null ? Paragraph(hint, left, width, Theme.Muted, 14, 16).ToList() : sections.SelectMany(s => SectionBlocks(s, left, width)).ToList();

            float around = 2 * Pad * u + head.Height + tail.Sum(b => b.Height), room = Math.Max(80 * u, maxHeight - around);
            length = list.Sum(b => b.Height);
            float visible = length;
            if (length > room)
            {
                // 처음 보이는 화면에서 마지막 줄이 반쯤 잘리지 않게 줄 경계에 맞춘다
                int n = 0;
                for (visible = 0; n < list.Count && visible + list[n].Height <= room; n++) visible += list[n].Height;
                while (n > 1 && list[n - 1].Heading) visible -= list[--n].Height;
            }
            top = (int)Math.Round(Pad * u + head.Height);
            view = (int)Math.Ceiling(visible);
            Size = new Size((int)Math.Ceiling(PanelWidth * u), (int)Math.Ceiling(around + view));
        }

        // ---------- 스크롤 ----------

        public bool CanScroll { get { return length > view + 1; } }
        public int MaxScroll { get { return Math.Max(0, (int)Math.Ceiling(length) - view); } }
        public int Page { get { return Math.Max(1, view - (int)(27 * u)); } }

        /// <summary>휠 한 줄에 움직일 거리</summary>
        public float LineStep { get { return 27 * u; } }

        public bool OverBar(Point p) { return CanScroll && p.X >= Size.Width - BarArea * u && p.Y >= top && p.Y < top + view; }

        /// <summary>스크롤 막대의 위치</summary>
        public RectangleF Thumb(float scroll)
        {
            float h = Math.Max(28 * u, view * view / length), w = 5 * u;
            return new RectangleF(Size.Width - 11 * u - w / 2, top + (view - h) * (MaxScroll == 0 ? 0 : scroll / MaxScroll), w, h);
        }

        /// <summary>막대 윗변을 y에 두려면 얼마나 스크롤해야 하는지</summary>
        public float ScrollAt(float y)
        {
            float travel = view - Thumb(0).Height;
            return travel <= 0 ? 0 : (y - top) / travel * MaxScroll;
        }

        /// <summary>목록의 글이 나오는 곳. 오른쪽의 스크롤 막대 자리는 뺀다.</summary>
        public Rectangle Rows { get { return new Rectangle(0, top, Size.Width - Bar.Width, view); } }
        Rectangle Bar { get { int w = (int)Math.Ceiling(BarArea * u); return new Rectangle(Size.Width - w, top, w, view); } }

        // 완전히 투명한 곳은 마우스도 통과하므로, 스크롤할 때는 눈에 안 띄는 바탕이라도 깔아 둔다
        Color Back { get { return Color.FromArgb(CanScroll ? Math.Max(1, panelAlpha) : panelAlpha, Theme.Panel); } }

        public void Paint(Graphics g, int scroll, bool barHot)
        {
            if (Back.A > 0)
                using (var path = Round(new RectangleF(0, 0, Size.Width, Size.Height), 16 * u))
                using (var brush = new SolidBrush(Back)) g.FillPath(brush, path);

            head.Draw(g, Pad * u);
            float y = top + view;
            foreach (var b in tail) { b.Draw(g, y); y += b.Height; }

            if (!CanScroll) { DrawRows(g, top, top + view, 0); return; }
            PaintRows(g, Rows, scroll);
            PaintBar(g, scroll, barHot);
        }

        /// <summary>목록에서 area에 걸치는 줄만 새로 그린다.</summary>
        public void PaintRows(Graphics g, Rectangle area, int scroll)
        {
            Wipe(g, area);
            g.SetClip(area);
            DrawRows(g, area.Top, area.Bottom, scroll);
            g.ResetClip();
        }

        void DrawRows(Graphics g, int from, int to, int scroll)
        {
            float y = top - scroll, over = 6 * u; // 글자 꼬리와 그림자는 옆줄로 조금 넘어간다
            foreach (var b in list)
            {
                if (y - over >= to) break;
                if (y + b.Height + over > from) b.Draw(g, y);
                y += b.Height;
            }
        }

        public void PaintBar(Graphics g, int scroll, bool barHot)
        {
            Wipe(g, Bar);
            var thumb = Thumb(scroll);
            if (barHot) thumb.Inflate(1.5f * u, 0);
            using (var path = Round(thumb, thumb.Width / 2))
            using (var brush = new SolidBrush(Color.FromArgb(barHot ? 190 : 105, 255, 255, 255))) g.FillPath(brush, path);
        }

        /// <summary>그 자리를 판 바탕색으로 되돌린다. 겹쳐 칠하지 않고 바꿔 쓴다.</summary>
        void Wipe(Graphics g, Rectangle area)
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            using (var brush = new SolidBrush(Back)) g.FillRectangle(brush, area);
            g.CompositingMode = CompositingMode.SourceOver;
        }

        // ---------- 조각들 ----------

        Block Header(DateTime today, float left, float width)
        {
            var date = kit.Single(Timeline.MonthDay(today), kit.ThinFont(44 * u));
            var day = kit.Single(Timeline.Weekday(today), kit.BodyFont(18 * u, false));
            return new Block
            {
                Height = 58 * u, // 스크롤된 줄이 날짜에 바로 붙지 않을 만큼
                Draw = (g, y) =>
                {
                    kit.Draw(g, date, left - 2 * u, y + 38 * u, Theme.Text, shadow);
                    kit.Draw(g, day, left + date.Width + 12 * u, y + 38 * u, Theme.Day(today, Theme.Muted), shadow);
                }
            };
        }

        IEnumerable<Block> SectionBlocks(Section s, float left, float width)
        {
            var title = kit.Single(s.Title, kit.BodyFont(13.5f * u, true));
            var note = kit.Single(s.Note, kit.BodyFont(13 * u, false));
            yield return new Block
            {
                Heading = true,
                Height = 44 * u,
                Draw = (g, y) =>
                {
                    kit.Draw(g, title, left, y + 32 * u, s.Color, shadow);
                    kit.Draw(g, note, left + title.Width + 8 * u, y + 32 * u, Theme.Faint, shadow);
                }
            };
            if (s.Rows.Count == 0 && s.Empty != null) yield return Text(s.Empty, left, 14, Theme.Faint, 26 * u, 18);
            bool times = s.Rows.Any(r => r.Time != "");
            foreach (var r in s.Rows)
                foreach (var line in RowBlocks(r, left, width, times)) yield return line;
        }

        /// <summary>할 일 하나. 제목이 길면 여러 줄이 된다.</summary>
        /// <param name="times">시각 칸을 둘지. 시각이 하나도 없는 묶음은 그 자리까지 글에 쓴다.</param>
        IEnumerable<Block> RowBlocks(Row r, float left, float width, bool times)
        {
            const float TimeWidth = 44;
            float dotX = times ? 53 : 4, textX = times ? 64 : 16;
            var title = kit.Wrap(r.Title, kit.BodyFont(15 * u, false), width - textX * u, int.MaxValue);
            var time = kit.Single(r.Time, kit.BodyFont(13 * u, false));
            for (int i = 0; i < title.Count; i++)
            {
                var line = title[i];
                bool first = i == 0;
                yield return new Block
                {
                    Height = (i == title.Count - 1 ? 27 : 21) * u,
                    Draw = (g, y) =>
                    {
                        float baseline = y + 18 * u;
                        if (first)
                        {
                            kit.Draw(g, time, left + TimeWidth * u - time.Width, baseline, r.Faded ? Theme.Faint : Theme.Muted, shadow);
                            using (var dot = new SolidBrush(Color.FromArgb(r.Faded ? 110 : 255, r.Dot))) g.FillEllipse(dot, left + (dotX - 3) * u, baseline - 8.2f * u, 6 * u, 6 * u);
                        }
                        kit.Draw(g, line, left + textX * u, baseline, r.Faded ? Theme.Faint : Theme.Text, shadow);
                    }
                };
            }
        }

        Block Text(string text, float x, float size, Color color, float height, float baseline)
        {
            var line = kit.Single(text, kit.BodyFont(size * u, false));
            return new Block { Height = height, Draw = (g, y) => kit.Draw(g, line, x, y + baseline * u, color, shadow) };
        }

        IEnumerable<Block> Paragraph(string text, float left, float width, Color color, float size, float top)
        {
            yield return new Block { Height = top * u, Draw = delegate { } };
            foreach (var part in text.Split('\n'))
                foreach (var line in kit.Wrap(part, kit.BodyFont(size * u, false), width, 4))
                {
                    var l = line;
                    yield return new Block { Height = size * 1.6f * u, Draw = (g, y) => kit.Draw(g, l, left, y + size * 1.15f * u, color, shadow) };
                }
        }

        IEnumerable<Block> Notice(string text, float left, float width) { return Paragraph(text, left, width, Theme.Warn, 12.5f, 10); }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public void Dispose() { kit.Dispose(); }
    }

    /// <summary>우측 하단 버튼의 그림</summary>
    sealed class ButtonFace : IDisposable
    {
        const string Label = "표시 항목";
        readonly TextKit kit = new TextKit();
        readonly TextKit.Line text;
        readonly float u;

        public readonly Size Size;

        public ButtonFace(float scale)
        {
            u = scale;
            text = kit.Single(Label, kit.BodyFont(13.5f * u, false));
            Size = new Size((int)Math.Ceiling(text.Width + 52 * u), (int)Math.Ceiling(36 * u));
        }

        public void Paint(Graphics g, bool hover)
        {
            using (var path = Board.Round(new RectangleF(0, 0, Size.Width, Size.Height), 18 * u))
            using (var back = new SolidBrush(hover ? Color.FromArgb(235, 48, 53, 64) : Color.FromArgb(190, Theme.Panel))) g.FillPath(back, path);
            using (var pen = new Pen(hover ? Theme.Text : Theme.Muted, 1.6f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                for (int i = 0; i < 3; i++) g.DrawLine(pen, 17 * u, (12.5f + i * 5.5f) * u, (i == 2 ? 24 : 29) * u, (12.5f + i * 5.5f) * u);
            kit.Draw(g, text, 37 * u, 22.8f * u, hover ? Theme.Text : Theme.Muted, 0);
        }

        public void Dispose() { kit.Dispose(); }
    }
}
