using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskTodo
{
    /// <summary>화면 밖 그림판. 여기에 그린 것을 창으로 그대로 넘긴다.</summary>
    sealed class Canvas : IDisposable
    {
        public readonly Size Size;
        public readonly IntPtr Dc;
        public readonly Graphics G;
        readonly IntPtr dib, old;
        readonly Bitmap bitmap;

        public Canvas(Size size)
        {
            Size = size;
            Dc = Native.CreateCompatibleDC(IntPtr.Zero);
            var info = new Native.BITMAPINFOHEADER { Size = Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER)), Width = size.Width, Height = -size.Height, Planes = 1, BitCount = 32 };
            IntPtr bits;
            dib = Native.CreateDIBSection(Dc, ref info, 0, out bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero)
            {
                var error = new Win32Exception();
                Native.DeleteDC(Dc);
                throw error;
            }
            old = Native.SelectObject(Dc, dib);
            bitmap = new Bitmap(size.Width, size.Height, size.Width * 4, PixelFormat.Format32bppPArgb, bits);
            G = Graphics.FromImage(bitmap);
            G.SmoothingMode = SmoothingMode.AntiAlias;
            G.PixelOffsetMode = PixelOffsetMode.HighQuality;
            G.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }

        /// <summary>area 안의 그림을 위로 dy만큼(음수면 아래로) 밀고, 새로 드러난 띠를 돌려준다.</summary>
        public Rectangle Shift(Rectangle area, int dy)
        {
            const uint Copy = 0x00CC0020;
            int keep = area.Height - Math.Abs(dy);
            if (keep <= 0) return area;
            G.Flush(FlushIntention.Sync);
            Native.BitBlt(Dc, area.X, area.Y + Math.Max(0, -dy), area.Width, keep, Dc, area.X, area.Y + Math.Max(0, dy), Copy);
            Native.GdiFlush();
            return dy > 0 ? new Rectangle(area.X, area.Y + keep, area.Width, dy) : new Rectangle(area.X, area.Y, area.Width, -dy);
        }

        public void Dispose()
        {
            G.Dispose();
            bitmap.Dispose();
            Native.SelectObject(Dc, old);
            Native.DeleteObject(dib);
            Native.DeleteDC(Dc);
        }
    }

    /// <summary>
    /// 투명도가 있는 그림 한 장을 띄우는 창. 한 번 넘긴 그림은 윈도우가 들고 있으므로
    /// 내용이 바뀌기 전까지 이 프로그램은 다시 그리지 않는다.
    /// </summary>
    class LayeredWindow : NativeWindow, IDisposable
    {
        public Rectangle Bounds { get; private set; }

        public LayeredWindow(string title, int exStyle)
        {
            CreateHandle(new CreateParams { Caption = title, Style = Native.WS_POPUP, ExStyle = Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | exStyle });
            Native.KeepDuringPeek(Handle);
        }

        public void Present(Rectangle bounds, Action<Graphics> paint)
        {
            using (var canvas = new Canvas(bounds.Size))
            {
                paint(canvas.G);
                Present(bounds.Location, canvas);
            }
        }

        protected void Present(Point at, Canvas canvas)
        {
            canvas.G.Flush(FlushIntention.Sync);
            var pos = new Native.POINT { X = at.X, Y = at.Y };
            var size = new Native.SIZE { W = canvas.Size.Width, H = canvas.Size.Height };
            var zero = new Native.POINT();
            var blend = new Native.BLENDFUNCTION { Alpha = 255, Format = 1 };
            if (!Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref pos, ref size, canvas.Dc, ref zero, 0, ref blend, Native.ULW_ALPHA)) throw new Win32Exception();
            Bounds = new Rectangle(at, canvas.Size);
        }

        protected override void OnThreadException(Exception e) { Log.Write("창 오류", e); }

        public void Dispose() { DestroyHandle(); }
    }

    /// <summary>
    /// 날짜와 목록이 나오는 창. 목록이 다 보이면 마우스를 그대로 통과시키고, 넘칠 때만 휠과 스크롤 막대를 받는다.
    /// </summary>
    sealed class BoardWindow : LayeredWindow
    {
        readonly Timer motion = new Timer { Interval = 15 };
        Board board; // 스크롤할 것이 있을 때만 들고 있는다
        Canvas canvas; // 지금 보이는 그림. 스크롤할 때 통째로 다시 그리지 않고 밀어서 쓴다
        int shown;
        float scroll, target, grab;
        bool hot, dragging;

        public BoardWindow() : base("바탕화면 할 일", Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT)
        {
            motion.Tick += delegate { Move(); };
        }

        /// <param name="next">이 창이 넘겨받아 정리한다</param>
        public void Show(Board next, Point at, int width, bool fromTop)
        {
            Clear();
            board = next;
            target = scroll = fromTop ? 0 : Math.Min(scroll, next.MaxScroll);
            shown = (int)Math.Round(scroll);
            Native.SetClickThrough(Handle, !next.CanScroll);
            if (!next.CanScroll) hot = dragging = false;
            canvas = new Canvas(new Size(width, next.Size.Height));
            board.Paint(canvas.G, shown, hot || dragging);
            Present(at, canvas);
            if (!next.CanScroll) Clear();
        }

        void Clear()
        {
            if (canvas != null) canvas.Dispose();
            if (board != null) board.Dispose();
            canvas = null;
            board = null;
        }

        void Repaint()
        {
            if (canvas == null) return;
            int now = (int)Math.Round(scroll);
            if (now != shown) board.PaintRows(canvas.G, canvas.Shift(board.Rows, now - shown), now);
            shown = now;
            board.PaintBar(canvas.G, now, hot || dragging);
            Present(Bounds.Location, canvas);
        }

        void ScrollTo(float to, bool smooth)
        {
            target = Math.Max(0, Math.Min(board.MaxScroll, to));
            if (!smooth) scroll = target;
            motion.Start(); // 휠이 몰려 와도 한 번에 모아서 그린다
        }

        void Move()
        {
            if (board == null) { motion.Stop(); return; }
            scroll += (target - scroll) * 0.45f;
            if (Math.Abs(target - scroll) < 1) { scroll = target; motion.Stop(); }
            Repaint();
        }

        static Point PointOf(IntPtr l) { return new Point((short)(l.ToInt64() & 0xFFFF), (short)((l.ToInt64() >> 16) & 0xFFFF)); }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case Native.WM_MOUSEACTIVATE:
                    m.Result = new IntPtr(Native.MA_NOACTIVATE);
                    return;
                case Native.WM_SETCURSOR:
                    Cursor.Current = Cursors.Default;
                    m.Result = new IntPtr(1);
                    return;
                case Native.WM_MOUSEWHEEL:
                    if (board == null) break;
                    int lines = SystemInformation.MouseWheelScrollLines;
                    float step = lines < 0 ? board.Page : Math.Max(1, lines) * board.LineStep;
                    ScrollTo(target - (short)((m.WParam.ToInt64() >> 16) & 0xFFFF) / 120f * step, true);
                    return;
                case Native.WM_LBUTTONDOWN:
                    if (board == null) break;
                    var p = PointOf(m.LParam);
                    if (!board.OverBar(p)) return;
                    var thumb = board.Thumb(scroll);
                    if (p.Y < thumb.Top) ScrollTo(target - board.Page, true);
                    else if (p.Y > thumb.Bottom) ScrollTo(target + board.Page, true);
                    else
                    {
                        dragging = true;
                        grab = p.Y - thumb.Top;
                        Native.SetCapture(Handle);
                    }
                    return;
                case Native.WM_MOUSEMOVE:
                    if (board == null) break;
                    var at = PointOf(m.LParam);
                    if (dragging) { ScrollTo(board.ScrollAt(at.Y - grab), false); return; }
                    Native.NotifyMouseLeave(Handle);
                    SetHot(board.OverBar(at));
                    return;
                case Native.WM_LBUTTONUP:
                    Native.ReleaseCapture();
                    return;
                case Native.WM_CAPTURECHANGED:
                    dragging = false;
                    Repaint();
                    break;
                case Native.WM_MOUSELEAVE:
                    SetHot(false);
                    return;
                case Native.WM_NCDESTROY:
                    motion.Dispose();
                    Clear();
                    break;
            }
            base.WndProc(ref m);
        }

        void SetHot(bool on)
        {
            if (on == hot) return;
            hot = on;
            if (!dragging) Repaint();
        }
    }

    /// <summary>우측 하단의 버튼. 화면 변경, 절전 해제 같은 시스템 알림도 이 창이 대신 받는다.</summary>
    sealed class ButtonWindow : LayeredWindow
    {
        static readonly int TaskbarCreated = Native.RegisterWindowMessageW("TaskbarCreated");
        public static readonly int ShowSettings = Native.RegisterWindowMessageW("DeskTodo.ShowSettings");

        public event Action Clicked, HoverChanged, ScreenChanged, Resumed, SettingsRequested;
        public bool Hover { get; private set; }

        public ButtonWindow() : base("바탕화면 할 일 - 표시 항목", Native.WS_EX_NOACTIVATE) { }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case Native.WM_MOUSEACTIVATE:
                    m.Result = new IntPtr(Native.MA_NOACTIVATE);
                    return;
                case Native.WM_SETCURSOR:
                    Cursor.Current = Cursors.Hand;
                    m.Result = new IntPtr(1);
                    return;
                case Native.WM_MOUSEMOVE:
                    if (!Hover)
                    {
                        Native.NotifyMouseLeave(Handle);
                        Hover = true;
                        Raise(HoverChanged);
                    }
                    break;
                case Native.WM_MOUSELEAVE:
                    Hover = false;
                    Raise(HoverChanged);
                    break;
                case Native.WM_LBUTTONUP:
                case Native.WM_RBUTTONUP:
                    Raise(Clicked);
                    return;
                case Native.WM_DISPLAYCHANGE:
                case Native.WM_SETTINGCHANGE:
                case Native.WM_DPICHANGED:
                    Raise(ScreenChanged);
                    break;
                case Native.WM_POWERBROADCAST:
                    if (m.WParam.ToInt64() == Native.PBT_APMRESUMEAUTOMATIC) Raise(Resumed);
                    break;
                default:
                    if (m.Msg == TaskbarCreated) Raise(ScreenChanged);
                    else if (m.Msg == ShowSettings) Raise(SettingsRequested);
                    break;
            }
            base.WndProc(ref m);
        }

        static void Raise(Action a) { if (a != null) a(); }
    }

    /// <summary>
    /// 창들을 늘 "바탕화면 바로 위, 다른 모든 창 아래"에 둔다.
    /// Win+D를 누르면 윈도우가 바탕화면을 맨 위로 끌어올리므로 그때 따라 올라가고, 풀리면 같이 내려온다.
    /// </summary>
    sealed class DesktopLayer : IDisposable
    {
        readonly IntPtr[] mine;
        readonly Native.WinEventProc proc; // 가비지 수집되지 않게 붙잡아 둔다
        readonly IntPtr foregroundHook, minimizeHook;
        readonly Timer settle = new Timer { Interval = 90 }, watch = new Timer { Interval = 2000 };
        int left;

        /// <summary>사용자가 바탕화면을 보게 된 순간</summary>
        public event Action DesktopShown;
        public event Action OtherAppActivated;
        /// <summary>2초마다. 창 순서를 확인하는 김에 날짜가 바뀌었는지도 본다.</summary>
        public event Action Tick;

        public DesktopLayer(params LayeredWindow[] windows)
        {
            mine = windows.Select(w => w.Handle).ToArray();
            proc = OnEvent;
            foregroundHook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, proc, 0, 0, Native.WINEVENT_SKIPOWNPROCESS);
            minimizeHook = Native.SetWinEventHook(Native.EVENT_SYSTEM_MINIMIZESTART, Native.EVENT_SYSTEM_MINIMIZEEND, IntPtr.Zero, proc, 0, 0, Native.WINEVENT_SKIPOWNPROCESS);
            settle.Tick += delegate { Check(); if (--left <= 0) settle.Stop(); };
            watch.Tick += delegate { Check(); if (Tick != null) Tick(); };
            watch.Start();
        }

        void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            // 창 순서는 이 알림 직후에도 잠깐 더 바뀌므로 몇 번 나눠서 확인한다
            Check();
            left = 6;
            settle.Start();
            if (ev != Native.EVENT_SYSTEM_FOREGROUND) return;
            if (OtherAppActivated != null) OtherAppActivated();
            string cls = Native.ClassOf(hwnd);
            if ((cls == "Progman" || cls == "WorkerW") && DesktopShown != null) DesktopShown();
        }

        /// <summary>바탕화면 아이콘이 들어 있는 창. 배경화면 프로그램이 돌면 Progman 대신 WorkerW로 옮겨 간다.</summary>
        static IntPtr FindDesktop()
        {
            IntPtr progman = Native.FindWindowW("Progman", null);
            if (progman != IntPtr.Zero && Native.FindWindowExW(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) return progman;
            IntPtr w = IntPtr.Zero;
            while ((w = Native.FindWindowExW(IntPtr.Zero, w, "WorkerW", null)) != IntPtr.Zero)
                if (Native.FindWindowExW(w, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) return w;
            return progman;
        }

        public void Check()
        {
            IntPtr desktop = FindDesktop();
            if (!InPlace(desktop)) Place(desktop);
        }

        bool InPlace(IntPtr desktop)
        {
            if (mine.Any(h => !Native.IsWindowVisible(h))) return false;
            if (desktop == IntPtr.Zero) return true;
            int found = 0, steps = 0;
            for (IntPtr w = Native.GetWindow(desktop, Native.GW_HWNDPREV); w != IntPtr.Zero && steps++ < 3000; w = Native.GetWindow(w, Native.GW_HWNDPREV))
            {
                if (Array.IndexOf(mine, w) >= 0) { if (++found == mine.Length) return true; }
                else if (IsOrdinaryWindow(w)) return false;
            }
            return false; // 바탕화면이 우리보다 위에 있다
        }

        static bool IsOrdinaryWindow(IntPtr w)
        {
            return Native.IsWindowVisible(w) && !Native.IsIconic(w)
                && (Native.GetWindowLongW(w, Native.GWL_EXSTYLE) & Native.WS_EX_TOOLWINDOW) == 0 && !Native.IsCloaked(w);
        }

        void Place(IntPtr desktop)
        {
            IntPtr above = desktop == IntPtr.Zero ? Native.HWND_BOTTOM : Native.GetWindow(desktop, Native.GW_HWNDPREV);
            while (desktop != IntPtr.Zero && Array.IndexOf(mine, above) >= 0) above = Native.GetWindow(above, Native.GW_HWNDPREV);
            foreach (var h in mine)
                Native.SetWindowPos(h, above, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER | Native.SWP_SHOWWINDOW);
        }

        public void Dispose()
        {
            Native.UnhookWinEvent(foregroundHook);
            Native.UnhookWinEvent(minimizeHook);
            settle.Dispose();
            watch.Dispose();
        }
    }
}
