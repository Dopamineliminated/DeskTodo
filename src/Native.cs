using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace DeskTodo
{
    static class Native
    {
        public const int WS_POPUP = unchecked((int)0x80000000);
        public const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 8;
        public const int GWL_EXSTYLE = -20;

        public const int WM_SETCURSOR = 0x20, WM_MOUSEACTIVATE = 0x21, WM_SETTINGCHANGE = 0x1A, WM_DISPLAYCHANGE = 0x7E,
            WM_POWERBROADCAST = 0x218, WM_DPICHANGED = 0x2E0, WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_MOUSEWHEEL = 0x20A, WM_CAPTURECHANGED = 0x215, WM_RBUTTONUP = 0x205, WM_MOUSELEAVE = 0x2A3,
            WM_ACTIVATE = 6, WM_CLOSE = 0x10, WM_NCDESTROY = 0x82, WM_KEYDOWN = 0x100, WM_GETDLGCODE = 0x87;
        public const int MA_NOACTIVATE = 3, PBT_APMRESUMEAUTOMATIC = 0x12;

        public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_NOOWNERZORDER = 0x200;
        public static readonly IntPtr HWND_TOP = IntPtr.Zero, HWND_BOTTOM = new IntPtr(1), HWND_TOPMOST = new IntPtr(-1), HWND_BROADCAST = new IntPtr(0xFFFF);
        public const uint GW_HWNDPREV = 3;

        public const uint EVENT_SYSTEM_FOREGROUND = 3, EVENT_SYSTEM_MINIMIZESTART = 0x16, EVENT_SYSTEM_MINIMIZEEND = 0x17;
        public const uint WINEVENT_SKIPOWNPROCESS = 2;

        public const int ULW_ALPHA = 2, DWMWA_EXCLUDED_FROM_PEEK = 12, DWMWA_CLOAKED = 14;

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct SIZE { public int W, H; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public int Size, Width, Height;
            public short Planes, BitCount;
            public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct TRACKMOUSEEVENT { public int Size, Flags; public IntPtr Hwnd; public int HoverTime; }

        public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int fromX, int fromY, uint op);
        [DllImport("gdi32.dll")] public static extern bool GdiFlush();
        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER info, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern uint GetGlyphIndicesW(IntPtr dc, string text, int count, [Out] ushort[] indices, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dcDst, ref POINT pos, ref SIZE size, IntPtr dcSrc, ref POINT src, int key, ref BLENDFUNCTION blend, int flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(IntPtr hwnd, StringBuilder name, int max);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern int GetWindowLongW(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int SetWindowLongW(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")] public static extern IntPtr SetCapture(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int process);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessageW(string name);
        [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT e);
        [DllImport("user32.dll")]
        public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);

        public static float ScaleAt(Point p)
        {
            try
            {
                uint x, y;
                if (GetDpiForMonitor(MonitorFromPoint(new POINT { X = p.X, Y = p.Y }, 2), 0, out x, out y) == 0 && x > 0) return x / 96f;
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f;
        }

        /// <summary>켜면 마우스가 이 창을 통과해 아래의 아이콘에 닿는다.</summary>
        public static void SetClickThrough(IntPtr hwnd, bool on)
        {
            int style = GetWindowLongW(hwnd, GWL_EXSTYLE), next = on ? style | WS_EX_TRANSPARENT : style & ~WS_EX_TRANSPARENT;
            if (next != style) SetWindowLongW(hwnd, GWL_EXSTYLE, next);
        }

        /// <summary>마우스가 창을 벗어나면 WM_MOUSELEAVE를 한 번 받는다.</summary>
        public static void NotifyMouseLeave(IntPtr hwnd)
        {
            var t = new TRACKMOUSEEVENT { Size = Marshal.SizeOf(typeof(TRACKMOUSEEVENT)), Flags = 2, Hwnd = hwnd };
            TrackMouseEvent(ref t);
        }

        public static string ClassOf(IntPtr hwnd)
        {
            var sb = new StringBuilder(64);
            GetClassNameW(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }

        /// <summary>'바탕화면 미리 보기'를 해도 사라지지 않게 한다.</summary>
        public static void KeepDuringPeek(IntPtr hwnd)
        {
            try { int on = 1; DwmSetWindowAttribute(hwnd, DWMWA_EXCLUDED_FROM_PEEK, ref on, 4); }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        /// <summary>다른 가상 데스크톱에 있거나 잠든 앱 창. 스타일상으로는 보이지만 실제로는 안 보인다.</summary>
        public static bool IsCloaked(IntPtr hwnd)
        {
            try { int v; return DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out v, 4) == 0 && v != 0; }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
        }
    }
}
