using System;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("바탕화면 할 일")]
[assembly: AssemblyProduct("DeskTodo")]
[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace DeskTodo
{
    static class Program
    {
        [STAThread]
        internal static void Main(string[] args)
        {
            bool first;
            using (var single = new Mutex(true, "Local\\DeskTodo.Single", out first))
            {
                if (!first)
                {
                    // 이미 켜져 있으면 그쪽의 설정 창을 연다
                    Native.AllowSetForegroundWindow(-1);
                    Native.PostMessageW(Native.HWND_BROADCAST, ButtonWindow.ShowSettings, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => Log.Write("화면 오류", e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("멈춤", e.ExceptionObject as Exception ?? new Exception("알 수 없음"));
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

                Application.Run(new App(args.Contains(Startup.Flag)));
            }
        }
    }

    static class AppIcon
    {
        public static System.Drawing.Icon Get(System.Drawing.Size size)
        {
            using (var s = typeof(AppIcon).Assembly.GetManifestResourceStream("app.ico")) return new System.Drawing.Icon(s, size);
        }
    }

    /// <summary>윈도우 시작할 때 자동 실행 (현재 사용자만, 관리자 권한 필요 없음)</summary>
    static class Startup
    {
        public const string Flag = "/auto";
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "DeskTodo";

        public static bool Enabled
        {
            get
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key)) return k != null && k.GetValue(Name) != null;
            }
            set
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key))
                {
                    if (value) k.SetValue(Name, "\"" + Application.ExecutablePath + "\" " + Flag);
                    else k.DeleteValue(Name, false);
                }
            }
        }

        /// <summary>파일을 다른 폴더로 옮긴 뒤 한 번 실행하면 자동 실행 경로도 따라간다.</summary>
        public static void KeepPath() { if (Enabled) Enabled = true; }
    }
}
