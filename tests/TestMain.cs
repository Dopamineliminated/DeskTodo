using System;
using System.IO;
using System.Linq;

namespace DeskTodo
{
    /// <summary>
    /// 실제 프로그램과 같은 코드를 가짜 서버(mock.py)에 붙여 실행한다. 설정은 임시 폴더에 둔다.
    /// 인자 seed로 부르면 설정만 만들고 끝난다: seed [long] [side=left] [panel=40] [text=130] [days=30] [height=80]
    /// </summary>
    static class TestMain
    {
        const string Server = "http://127.0.0.1:8099";

        [STAThread]
        static void Main(string[] args)
        {
            NotionApi.Base = Server;
            Store.Folder = Path.Combine(Path.GetTempPath(), "DeskTodoTest");
            if (args.Length == 0 || args[0] != "seed")
            {
                Program.Main(args);
                return;
            }

            var s = new Settings { NotionToken = "ntn_good", TasksUrl = Server + "/tasks/exec", TasksKey = "k1" };
            foreach (var name in new[] { "personal", "work" }) s.Calendars.Add(Server + "/calendar/ical/me%40example.com/private-x/" + name + "/basic.ics");
            s.NotionSources.Add(new NotionSource { Id = "00000000-0000-4000-8000-000000000001", Name = "할 일" });
            s.NotionSources.Add(new NotionSource { Id = "00000000-0000-4000-8000-000000000002", Name = "장보기" });
            s.Hidden.Add("tasks:L2");
            foreach (var option in args.Skip(1).Select(a => a.Split('=')))
            {
                string value = option.Last();
                switch (option[0])
                {
                    case "long": s.NotionSources.Add(new NotionSource { Id = "00000000-0000-4000-8000-00000000038a", Name = "읽을 책", Page = true }); break;
                    case "side": s.Side = value; break;
                    case "panel": s.PanelPercent = int.Parse(value); break;
                    case "text": s.TextPercent = int.Parse(value); break;
                    case "days": s.Days = int.Parse(value); break;
                    case "height": s.HeightPercent = int.Parse(value); break;
                }
            }
            s.Save();
        }
    }
}
