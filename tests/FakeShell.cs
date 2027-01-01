using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// 윈도우 탐색기의 바탕화면 창 구조를 흉내 내서, Win+D 같은 상황에서 판이 제자리를 찾는지 본다
static class FakeShell
{
    delegate IntPtr Proc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASS { public uint style; public Proc proc; public int a, b; public IntPtr inst, icon, cursor, back; public string menu, name; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClassW(ref WNDCLASS c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowExW(int ex, string cls, string title, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProcW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int b, uint f);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowW(string c, string t);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint c);
    [DllImport("user32.dll")] static extern IntPtr GetTopWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr h, int i);
    [DllImport("user32.dll")] static extern void NotifyWinEvent(uint e, IntPtr h, int o, int c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
    static readonly Proc proc = (h, m, w, l) => DefWindowProcW(h, m, w, l);
    static readonly Dictionary<IntPtr, string> names = new Dictionary<IntPtr, string>();
    static int fails;

    static IntPtr Make(string cls, string name, int ex, int style, IntPtr parent, int x, int y, int w, int h)
    {
        var c = new WNDCLASS { proc = proc, name = cls, back = new IntPtr(1 + 1) };
        RegisterClassW(ref c);
        var r = CreateWindowExW(ex, cls, name, style, x, y, w, h, parent, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        names[r] = name;
        return r;
    }

    static string Order()
    {
        var list = new List<string>();
        for (var h = GetTopWindow(IntPtr.Zero); h != IntPtr.Zero; h = GetWindow(h, 2))
        {
            string n;
            if (!names.TryGetValue(h, out n))
            {
                var sb = new StringBuilder(100); GetWindowTextW(h, sb, 100);
                n = sb.ToString() == "바탕화면 할 일" ? "판" : sb.ToString().StartsWith("바탕화면 할 일 -") ? "버튼" : null;
            }
            if (n != null && IsWindowVisible(h)) list.Add(n + ((GetWindowLongW(h, -20) & 8) != 0 ? "!" : ""));
        }
        return string.Join(" > ", list);
    }

    static void Pump(int ms) { var t = Environment.TickCount; while (Environment.TickCount - t < ms) { Application.DoEvents(); Thread.Sleep(5); } }

    // 앱끼리의 순서는 상관없다. 판과 버튼이 바탕화면과 앱 사이 어디에 있는지만 본다
    static string Shape(string order)
    {
        var x = order.Replace("!", "").Split(new[] { " > " }, StringSplitOptions.None).Select(n => n.StartsWith("앱") ? "앱" : n == "판" || n == "버튼" ? "판" : n);
        var r = new List<string>();
        foreach (var n in x) if (r.Count == 0 || r[r.Count - 1] != n) r.Add(n);
        return string.Join(" > ", r);
    }

    static void Expect(string what, int wait, params string[] want)
    {
        string before = Order();
        Pump(wait);
        string got = Order();
        bool ok = want.Contains(Shape(got));
        if (!ok) fails++;
        Console.WriteLine((ok ? "통과 " : "실패 ") + what + "  [" + got + "]" + (ok ? "" : "  기대: " + want[0] + "  직후: " + before));
    }

    static void Activate(IntPtr h) { SetForegroundWindow(h); NotifyWinEvent(3, h, 0, 0); } // 진짜 윈도우는 활성 창이 바뀌면 이 알림을 보낸다

    const uint F = 1 | 2 | 0x10; // NOSIZE NOMOVE NOACTIVATE
    static readonly IntPtr Top = IntPtr.Zero, Bottom = new IntPtr(1);

    static int Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        const int Popup = unchecked((int)0x80000000), Visible = 0x10000000, Child = 0x40000000, Overlapped = 0x00CF0000;
        var desk = Make("Progman", "바탕화면", 0x08000080, Popup | Visible, IntPtr.Zero, 0, 0, 1900, 1060);
        var icons = Make("SHELLDLL_DefView", "아이콘", 0, Child | Visible, desk, 0, 0, 1900, 1060);
        SetWindowPos(desk, Bottom, 0, 0, 0, 0, F);
        var a = Make("FakeApp", "앱1", 0, Overlapped | Visible, IntPtr.Zero, 200, 200, 600, 400);
        var b = Make("FakeApp", "앱2", 0, Overlapped | Visible, IntPtr.Zero, 400, 300, 600, 400);
        Activate(b);
        Expect("평소: 바탕화면 바로 위", 3000, "앱 > 판 > 바탕화면");

        SetWindowPos(desk, Top, 0, 0, 0, 0, F); Activate(desk); SetWindowPos(desk, Top, 0, 0, 0, 0, F);
        Expect("Win+D: 바탕화면이 올라오면 따라 올라감", 700, "판 > 바탕화면 > 앱");

        SetWindowPos(desk, Bottom, 0, 0, 0, 0, F); Activate(b); SetWindowPos(desk, Bottom, 0, 0, 0, 0, F);
        Expect("Win+D 해제: 다시 앱들 뒤로", 700, "앱 > 판 > 바탕화면");

        SetWindowPos(desk, Top, 0, 0, 0, 0, F);
        Expect("알림 없이 바탕화면만 올라온 경우 (2초 안에 복구)", 2600, "판 > 바탕화면 > 앱");
        SetWindowPos(desk, Bottom, 0, 0, 0, 0, F);
        Expect("알림 없이 내려간 경우 (2초 안에 복구)", 2600, "앱 > 판 > 바탕화면");

        ShowWindow(a, 6); ShowWindow(b, 6);
        Expect("앱을 모두 최소화", 700, "앱 > 판 > 바탕화면", "판 > 바탕화면 > 앱", "판 > 앱 > 바탕화면");
        ShowWindow(a, 9); ShowWindow(b, 9); Activate(a);
        Expect("다시 펼침", 2600, "앱 > 판 > 바탕화면");

        // 배경화면 프로그램이 켜지면 아이콘이 WorkerW로 옮겨 간다
        var worker = Make("WorkerW", "작업창", 0x08000080, Popup | Visible, IntPtr.Zero, 0, 0, 1900, 1060);
        Pump(900); // 리눅스 창 관리자가 새 창을 한 번 앞으로 꺼내므로 그 뒤에 내린다
        SetWindowPos(worker, Bottom, 0, 0, 0, 0, F); SetWindowPos(desk, Bottom, 0, 0, 0, 0, F);
        SetParent(icons, worker);
        Expect("아이콘이 WorkerW로 옮겨 간 뒤", 2600, "앱 > 판 > 작업창 > 바탕화면");
        SetWindowPos(worker, Top, 0, 0, 0, 0, F); Activate(worker); SetWindowPos(worker, Top, 0, 0, 0, 0, F);
        Expect("그 상태에서 Win+D", 700, "판 > 작업창 > 앱 > 바탕화면");
        SetWindowPos(worker, Bottom, 0, 0, 0, 0, F); SetWindowPos(desk, Bottom, 0, 0, 0, 0, F); Activate(a);
        Expect("해제", 700, "앱 > 판 > 작업창 > 바탕화면");

        DestroyWindow(worker); DestroyWindow(desk);
        Expect("탐색기가 죽은 동안에도 살아 있음", 2600, "앱 > 판", "판 > 앱");
        desk = Make("Progman", "바탕화면", 0x08000080, Popup | Visible, IntPtr.Zero, 0, 0, 1900, 1060);
        Make("SHELLDLL_DefView", "아이콘", 0, Child | Visible, desk, 0, 0, 1900, 1060);
        Pump(900);
        SetWindowPos(desk, Bottom, 0, 0, 0, 0, F);
        Expect("탐색기 재시작", 2600, "앱 > 판 > 바탕화면");
        Console.WriteLine("실패 " + fails);
        return fails;
    }
}
