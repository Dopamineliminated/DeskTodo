using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace DeskTodo
{
    enum Mark { None, Box, Radio }

    sealed class PopupRow
    {
        public string Label = "", Note = "";
        public Mark Mark;
        public Color Color = Color.Gainsboro; // 네모 색이 바탕화면의 점 색과 같다
        public bool On = true, Enabled = true, Line;
        public bool Stay; // 여러 개를 이어서 켜고 끌 수 있게, 눌러도 메뉴를 닫지 않는다
        public Action<PopupRow> Click;

        public static PopupRow Separator() { return new PopupRow { Line = true, Enabled = false }; }
    }

    /// <summary>버튼을 눌렀을 때 뜨는 메뉴. 마우스와 키보드(↑↓ Enter Esc)로 고르고, 다른 곳을 누르면 닫힌다.</summary>
    sealed class Popup : LayeredWindow
    {
        static readonly Color Back = Color.FromArgb(28, 31, 38), Hot = Color.FromArgb(50, 55, 67), Edge = Color.FromArgb(70, 76, 90),
            Text = Color.FromArgb(238, 240, 244), Soft = Color.FromArgb(160, 166, 178);

        const float TextLeft = 40, Right = 18, Gap = 26, MaxText = 250, LineHeight = 13, Pad = 7;

        readonly List<PopupRow> rows;
        readonly TextKit kit = new TextKit();
        readonly TextKit.Face font;
        readonly float u, rowHeight;
        readonly Rectangle place;
        int hot = -1;
        bool closing;

        public event Action Closed;

        /// <param name="corner">메뉴의 오른쪽 아래 모서리가 놓일 곳</param>
        public Popup(List<PopupRow> rows, Point corner) : base("바탕화면 할 일 - 메뉴", Native.WS_EX_TOPMOST)
        {
            this.rows = rows;
            u = Native.ScaleAt(corner);
            font = kit.BodyFont(13 * u, false);

            var area = Screen.FromPoint(corner).WorkingArea;
            int lines = rows.Count(r => r.Line);
            float free = area.Height - 16 * u - 2 * Pad * u - lines * LineHeight * u;
            rowHeight = Math.Min(29 * u, free / (rows.Count - lines)); // 항목이 아주 많으면 줄 간격을 줄인다

            float text = rows.Max(r => Math.Min(MaxText * u, kit.Single(r.Label, font).Width));
            float note = rows.Any(r => r.Note != "") ? kit.Single("연결 안 됨", font).Width + Gap * u : 0;
            int w = (int)Math.Ceiling(TextLeft * u + Math.Max(100 * u, text) + note + Right * u), h = (int)Math.Ceiling(rows.Sum(r => HeightOf(r)) + 2 * Pad * u);
            place = new Rectangle(Math.Max(area.Left, Math.Min(corner.X, area.Right) - w), Math.Max(area.Top, Math.Min(corner.Y, area.Bottom) - h), w, h);
        }

        float HeightOf(PopupRow r) { return r.Line ? LineHeight * u : rowHeight; }

        public void Open()
        {
            Redraw();
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_SHOWWINDOW);
            Native.SetForegroundWindow(Handle); // 앞에 있어야 다른 곳을 눌렀을 때 닫히고 키보드도 받는다
        }

        public void Close()
        {
            if (closing) return;
            closing = true;
            Native.PostMessageW(Handle, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }

        public void Redraw() { if (!closing) Present(place, Paint); }

        // ---------- 입력 ----------

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case Native.WM_SETCURSOR:
                    Cursor.Current = Cursors.Default;
                    m.Result = new IntPtr(1);
                    return;
                case Native.WM_MOUSEMOVE:
                    Native.NotifyMouseLeave(Handle);
                    Select(RowAt(m.LParam));
                    return;
                case Native.WM_MOUSELEAVE:
                    Select(-1);
                    return;
                case Native.WM_LBUTTONUP:
                    Invoke(RowAt(m.LParam));
                    return;
                case Native.WM_GETDLGCODE: // 방향키와 Enter를 대화상자 이동 키로 가로채지 말고 그대로 달라는 뜻
                    m.Result = new IntPtr(4);
                    return;
                case Native.WM_KEYDOWN:
                    Key((Keys)m.WParam.ToInt32());
                    return;
                case Native.WM_ACTIVATE:
                    if ((m.WParam.ToInt64() & 0xFFFF) == 0) Close();
                    break;
                case Native.WM_NCDESTROY:
                    base.WndProc(ref m);
                    kit.Dispose();
                    if (Closed != null) Closed();
                    return;
            }
            base.WndProc(ref m);
        }

        int RowAt(IntPtr lParam)
        {
            float y = (short)((lParam.ToInt64() >> 16) & 0xFFFF) - Pad * u;
            for (int i = 0; i < rows.Count; i++)
            {
                if (y < 0) return -1;
                y -= HeightOf(rows[i]);
                if (y < 0) return rows[i].Enabled ? i : -1;
            }
            return -1;
        }

        void Select(int i)
        {
            if (i == hot) return;
            hot = i;
            Redraw();
        }

        void Invoke(int i)
        {
            if (i < 0 || closing) return;
            var r = rows[i];
            if (!r.Stay) Close();
            r.Click(r);
            Redraw();
        }

        void Key(Keys k)
        {
            if (k == Keys.Escape) Close();
            else if (k == Keys.Enter || k == Keys.Space) Invoke(hot);
            else if (k == Keys.Up || k == Keys.Down)
            {
                int step = k == Keys.Down ? 1 : rows.Count - 1, i = hot < 0 && k == Keys.Up ? 0 : hot;
                do i = (i + step + rows.Count) % rows.Count; while (!rows[i].Enabled);
                Select(i);
            }
        }

        // ---------- 그리기 ----------

        void Paint(Graphics g)
        {
            using (var path = Board.Round(new RectangleF(0.5f, 0.5f, place.Width - 1, place.Height - 1), 11 * u))
            {
                using (var back = new SolidBrush(Back)) g.FillPath(back, path);
                using (var edge = new Pen(Edge)) g.DrawPath(edge, path);
            }

            float y = Pad * u;
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                float h = HeightOf(r), baseline = y + h / 2 + 4.7f * u;
                if (r.Line)
                {
                    using (var pen = new Pen(Hot)) g.DrawLine(pen, 12 * u, y + h / 2, place.Width - 12 * u, y + h / 2);
                    y += h;
                    continue;
                }
                if (i == hot)
                    using (var path = Board.Round(new RectangleF(5 * u, y, place.Width - 10 * u, h), 6 * u))
                    using (var brush = new SolidBrush(Hot)) g.FillPath(brush, path);

                float right = place.Width - Right * u, left = TextLeft * u;
                if (r.Note != "")
                {
                    var note = kit.Single(r.Note, font);
                    right -= note.Width;
                    kit.Draw(g, note, right, baseline, Soft, 0);
                    right -= 12 * u;
                }
                bool dim = !r.Enabled || (!r.On && r.Mark == Mark.Box);
                kit.Draw(g, kit.Wrap(r.Label, font, right - left, 1)[0], left, baseline, dim ? Soft : Text, 0);
                DrawMark(g, r, y + h / 2);
                y += h;
            }
        }

        void DrawMark(Graphics g, PopupRow row, float middle)
        {
            if (row.Mark == Mark.None) return;
            var r = new RectangleF(15 * u, middle - 7 * u, 14 * u, 14 * u);
            if (row.Mark == Mark.Radio)
            {
                using (var pen = new Pen(row.On ? row.Color : Soft, 1.4f * u)) g.DrawEllipse(pen, r);
                if (row.On)
                    using (var fill = new SolidBrush(row.Color)) g.FillEllipse(fill, r.X + 3.5f * u, r.Y + 3.5f * u, 7 * u, 7 * u);
                return;
            }
            using (var path = Board.Round(r, 3.5f * u))
            {
                if (!row.On)
                {
                    using (var pen = new Pen(Soft, 1.4f * u)) g.DrawPath(pen, path);
                    return;
                }
                using (var fill = new SolidBrush(row.Color)) g.FillPath(fill, path);
                using (var pen = new Pen(Back, 2 * u) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new[] { new PointF(r.X + 3.3f * u, r.Y + 7.3f * u), new PointF(r.X + 6 * u, r.Y + 10 * u), new PointF(r.X + 10.8f * u, r.Y + 4.4f * u) });
            }
        }
    }
}
