using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace DeskTodo
{
    /// <summary>프로그램의 각 부분을 명령줄에서 따로 돌려 본다. 파이썬 시험들이 불러 쓴다.</summary>
    static class Check
    {
        static readonly Encoding Utf8 = new UTF8Encoding(false);

        static int Main(string[] a)
        {
            Console.OutputEncoding = Utf8;
            switch (a[0])
            {
                case "json": EachLine(a[1], a[2], RoundTrip); break;
                case "ics": EachLine(a[1], a[2], ReadCalendar); break;
                case "fetch": Fetch(a[1], Date(a[2]), a.Skip(3)); break;
                case "list": List(a[1], a[2]); break;
                case "ids": foreach (var link in a.Skip(1)) Console.WriteLine(NotionApi.ParseId(link) ?? "-"); break;
                case "migrate": Migrate(); break;
                case "script": File.WriteAllText(a[1], Sources.TasksScript("k1"), Utf8); break;
                case "shot": Shot(J.Parse(File.ReadAllText(a[1], Utf8)), a[2]); break;
                default: return 2;
            }
            return 0;
        }

        static DateTime Date(string s) { return DateTime.Parse(s, CultureInfo.InvariantCulture); }

        static Dictionary<string, object> Obj(params object[] pairs)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i < pairs.Length; i += 2) d[(string)pairs[i]] = pairs[i + 1];
            return d;
        }

        static void EachLine(string from, string to, Func<string, string> work)
        {
            using (var w = new StreamWriter(to, false, Utf8))
                foreach (var line in File.ReadAllLines(from, Utf8)) w.WriteLine(work(line));
        }

        static string RoundTrip(string line)
        {
            try { return J.Write(J.Parse(line)); }
            catch (FormatException) { return "\"<<bad>>\""; }
        }

        /// <param name="line">{"text": iCal 내용, "from": 시작, "to": 끝, "owner": 내 이메일}</param>
        static string ReadCalendar(string line)
        {
            var j = J.Parse(line);
            try
            {
                using (var reader = new StringReader(j["text"].Str))
                {
                    var ics = Ics.Read(reader, Date(j["from"].Str), Date(j["to"].Str), TimeZoneInfo.Local, j["owner"].Str);
                    return J.Write(Obj("name", ics.Name, "items", ics.Items.Select(i => i.ToJson())));
                }
            }
            catch (Exception ex) { return J.Write(Obj("error", ex.GetType().Name + ": " + ex.Message)); }
        }

        /// <summary>설정 대신 cal=주소, token=토큰, db=ID, page=링크, tasks=주소, hide=ID 인자로 받아 온다.</summary>
        static void Fetch(string server, DateTime today, IEnumerable<string> args)
        {
            NotionApi.Base = server;
            var s = new Settings();
            foreach (var x in args)
            {
                int i = x.IndexOf('=');
                string value = x.Substring(i + 1);
                switch (x.Substring(0, i))
                {
                    case "cal": s.Calendars.Add(value); break;
                    case "token": s.NotionToken = value; break;
                    case "db": s.NotionSources.Add(new NotionSource { Id = value, Name = "이전 이름" }); break;
                    case "page": s.NotionSources.Add(new NotionSource { Id = NotionApi.ParseId(value), Name = "이전 이름", Page = true }); break;
                    case "tasks": s.TasksUrl = value; s.TasksKey = "k1"; break;
                    case "hide": s.Hidden.Add(value); break;
                }
            }
            Console.WriteLine(J.Write(Sources.FetchAll(s, new List<Feed>(), today)
                .Select(f => Obj("id", f.Id, "kind", f.Kind, "name", f.Name, "error", f.Error, "items", f.Items.Select(i => i.ToJson())))));
        }

        static void List(string server, string token)
        {
            NotionApi.Base = server;
            Console.WriteLine(J.Write(new NotionApi(token).Find().Select(f => Obj("id", f.Source.Id, "name", f.Source.Name, "page", f.Source.Page, "todo", f.LooksLikeTodo))));
        }

        /// <summary>1.0이 저장한 설정을 읽는지</summary>
        static void Migrate()
        {
            Store.Folder = Path.Combine(Path.GetTempPath(), "DeskTodoMigrate");
            Store.Write("settings.dat", "{\"notionToken\":\"ntn_good\",\"days\":3,\"notionDatabases\":[{\"id\":\"a\",\"name\":\"표\"}],"
                + "\"notionPages\":[\"https://www.notion.so/x-0123456789abcdef0123456789abcdef\",\"깨진 링크\"]}");
            Settings.Load().Save();
            var s = Settings.Load();
            Console.WriteLine(s.NotionToken + " " + s.Days + " | " + string.Join(" | ", s.NotionSources.Select(n => n.Id + " " + n)));
        }

        /// <summary>가짜 내용으로 판을 그려 PNG로 저장한다. from이 있으면 거기서부터 마구 스크롤해서 scroll까지 간다.</summary>
        static void Shot(J j, string file)
        {
            var s = new Settings { Days = (int)j["days"].Num(7) };
            var now = Date(j["now"].Str);
            var feeds = j["feeds"].Items.Select((f, n) => new Feed { Id = "f" + n, Name = f["name"].Str, Items = f["items"].Items.Select(Item.FromJson).ToList() }).ToList();
            using (var board = new Board((float)j["scale"].Num(1), (int)j["text"].Num(100), (int)j["panel"].Num(70)))
            {
                board.Measure(now, Timeline.Build(feeds, s, now), j["notices"].Items.Select(x => x.Str).ToList(), j["hint"].Str, (int)j["max"].Num(980));
                using (var canvas = new Canvas(board.Size))
                {
                    bool hot = j["hot"].True;
                    int to = Math.Min((int)j["scroll"].Num(0), board.MaxScroll), at = Math.Min((int)j["from"].Num(to), board.MaxScroll);
                    board.Paint(canvas.G, at, hot);
                    for (var random = new Random(3); at != to;)
                    {
                        int next = random.Next(60) == 0 ? to
                            : random.Next(4) == 0 ? random.Next(board.MaxScroll + 1)
                            : Math.Max(0, Math.Min(board.MaxScroll, at + random.Next(-120, 121)));
                        board.PaintRows(canvas.G, canvas.Shift(board.Rows, next - at), next);
                        at = next;
                        if (at == to) board.PaintBar(canvas.G, at, hot);
                    }
                    canvas.G.Flush(FlushIntention.Sync);
                    var bitmap = typeof(Canvas).GetField("bitmap", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(canvas);
                    ((Bitmap)bitmap).Save(file, ImageFormat.Png);
                }
            }
        }
    }
}
