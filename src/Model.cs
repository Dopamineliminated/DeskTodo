using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace DeskTodo
{
    /// <summary>화면에 한 줄로 나오는 일정 또는 할 일. 시각은 모두 이 PC의 현지 시각, End는 끝나는 순간(포함 안 함).</summary>
    sealed class Item
    {
        public string Title;
        public bool Task, AllDay;
        public DateTime? Start, End;

        public DateTime LastDay
        {
            get
            {
                if (End != null && End > Start) return End.Value.AddTicks(-1).Date;
                return Start.Value.Date;
            }
        }

        const string Format = "yyyy-MM-dd'T'HH:mm:ss";

        public Dictionary<string, object> ToJson()
        {
            return new Dictionary<string, object>
            {
                { "t", Title }, { "k", Task }, { "a", AllDay },
                { "s", Start == null ? null : Start.Value.ToString(Format, CultureInfo.InvariantCulture) },
                { "e", End == null ? null : End.Value.ToString(Format, CultureInfo.InvariantCulture) }
            };
        }

        public static Item FromJson(J j)
        {
            return new Item { Title = j["t"].Str ?? "", Task = j["k"].True, AllDay = j["a"].True, Start = When(j["s"]), End = When(j["e"]) };
        }

        static DateTime? When(J j)
        {
            DateTime d;
            return DateTime.TryParseExact(j.Str, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : (DateTime?)null;
        }
    }

    /// <summary>캘린더 하나, 노션 데이터베이스 하나, 할 일 목록 하나가 각각 Feed다. 버튼에서 켜고 끄는 단위이기도 하다.</summary>
    sealed class Feed
    {
        public string Id, Kind, Name, Error;
        public DateTime? At; // 마지막으로 잘 받아 온 시각
        public List<Item> Items = new List<Item>();
    }

    /// <summary>노션에서 고른 데이터베이스 또는 페이지</summary>
    sealed class NotionSource
    {
        public string Id, Name;
        public bool Page;

        public override string ToString() { return (Page ? "페이지: " : "데이터베이스: ") + Name; }
    }

    sealed class Settings
    {
        public List<string> Calendars = new List<string>();
        public string NotionToken = "";
        public List<NotionSource> NotionSources = new List<NotionSource>();
        public string TasksUrl = "", TasksKey = "";

        public HashSet<string> Hidden = new HashSet<string>();
        public int Days = 7;
        public bool ShowOverdue = true, ShowUndated = true;

        public string Side = "right", Screen = "";
        public int TextPercent = 100, PanelPercent = 70, HeightPercent = 60, RefreshMinutes = 10;

        public bool HasSources
        {
            get
            {
                return Calendars.Count > 0 || TasksUrl != ""
                    || (NotionToken != "" && NotionSources.Count > 0);
            }
        }

        public Settings Clone() { return FromJson(J.Parse(ToJson())); }

        string ToJson()
        {
            return J.Write(new Dictionary<string, object>
            {
                { "calendars", Calendars },
                { "notionToken", NotionToken },
                { "notionDatabases", NotionSources.Select(d => new Dictionary<string, object> { { "id", d.Id }, { "name", d.Name }, { "page", d.Page } }) },
                { "tasksUrl", TasksUrl }, { "tasksKey", TasksKey },
                { "hidden", Hidden }, { "days", Days }, { "overdue", ShowOverdue }, { "undated", ShowUndated },
                { "side", Side }, { "screen", Screen }, { "text", TextPercent }, { "panel", PanelPercent }, { "height", HeightPercent }, { "refresh", RefreshMinutes }
            });
        }

        static Settings FromJson(J j)
        {
            var s = new Settings();
            s.Calendars.AddRange(Strings(j["calendars"]));
            s.NotionToken = j["notionToken"].Str ?? "";
            s.NotionSources.AddRange(j["notionDatabases"].Items.Where(d => d["id"].Str != null)
                .Select(d => new NotionSource { Id = d["id"].Str, Name = d["name"].Str ?? "", Page = d["page"].True }));
            // 1.0에서는 페이지를 링크로 적었다
            s.NotionSources.AddRange(Strings(j["notionPages"]).Select(NotionApi.ParseId).Where(id => id != null)
                .Select(id => new NotionSource { Id = id, Name = "노션 페이지", Page = true }));
            s.TasksUrl = j["tasksUrl"].Str ?? "";
            s.TasksKey = j["tasksKey"].Str ?? "";
            s.Hidden.UnionWith(Strings(j["hidden"]));
            s.Days = Clamp(j["days"], s.Days, 1, 30);
            s.ShowOverdue = j["overdue"].Bool(s.ShowOverdue);
            s.ShowUndated = j["undated"].Bool(s.ShowUndated);
            s.Side = j["side"].Str ?? s.Side;
            s.Screen = j["screen"].Str ?? "";
            s.TextPercent = Clamp(j["text"], s.TextPercent, 80, 160);
            s.PanelPercent = Clamp(j["panel"], s.PanelPercent, 0, 100);
            s.HeightPercent = Clamp(j["height"], s.HeightPercent, 30, 100);
            s.RefreshMinutes = Clamp(j["refresh"], s.RefreshMinutes, 1, 240);
            return s;
        }

        static IEnumerable<string> Strings(J list) { return list.Items.Select(x => x.Str).Where(x => !string.IsNullOrEmpty(x)); }
        static int Clamp(J j, int fallback, int min, int max) { return Math.Min(max, Math.Max(min, (int)j.Num(fallback))); }

        public static Settings Load()
        {
            var text = Store.Read("settings.dat");
            if (text == null) return new Settings();
            try { return FromJson(J.Parse(text)); }
            catch (FormatException ex) { Log.Write("설정을 읽지 못해 처음 상태로 시작", ex); return new Settings(); }
        }

        public void Save() { Store.Write("settings.dat", ToJson()); }
    }

    /// <summary>마지막으로 받아 온 내용. 부팅 직후나 인터넷이 끊겼을 때 바로 보여 준다.</summary>
    static class Cache
    {
        public static List<Feed> Load()
        {
            var feeds = new List<Feed>();
            var text = Store.Read("cache.dat");
            if (text == null) return feeds;
            try
            {
                foreach (var f in J.Parse(text).Items)
                {
                    DateTime at;
                    feeds.Add(new Feed
                    {
                        Id = f["id"].Str, Kind = f["kind"].Str, Name = f["name"].Str, Error = f["error"].Str,
                        At = DateTime.TryParse(f["at"].Str, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out at) ? at : (DateTime?)null,
                        Items = f["items"].Items.Select(Item.FromJson).ToList()
                    });
                }
            }
            catch (FormatException ex) { Log.Write("저장된 내용을 읽지 못함", ex); feeds.Clear(); }
            return feeds;
        }

        public static void Save(IEnumerable<Feed> feeds)
        {
            Store.Write("cache.dat", J.Write(feeds.Select(f => new Dictionary<string, object>
            {
                { "id", f.Id }, { "kind", f.Kind }, { "name", f.Name }, { "error", f.Error },
                { "at", f.At == null ? null : f.At.Value.ToString("o", CultureInfo.InvariantCulture) },
                { "items", f.Items.Select(i => i.ToJson()) }
            })));
        }
    }

    /// <summary>토큰과 일정이 들어가므로 파일은 모두 이 윈도우 계정으로만 풀리게 암호화(DPAPI)해서 저장한다.</summary>
    static class Store
    {
        public static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskTodo");

        public static string Read(string name)
        {
            // 저장하다 꺼졌다면 본 파일과 임시 파일 중 하나는 온전하다
            foreach (var path in new[] { Path.Combine(Folder, name), Path.Combine(Folder, name + ".tmp") })
            {
                try
                {
                    if (File.Exists(path)) return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser));
                }
                catch (CryptographicException ex) { Log.Write(name + " 암호를 풀지 못함", ex); }
                catch (IOException ex) { Log.Write(name + " 읽기 실패", ex); }
                catch (UnauthorizedAccessException ex) { Log.Write(name + " 읽기 실패", ex); }
            }
            return null;
        }

        public static void Write(string name, string text)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                string path = Path.Combine(Folder, name), temp = path + ".tmp";
                File.WriteAllBytes(temp, ProtectedData.Protect(Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser));
                File.Copy(temp, path, true);
                File.Delete(temp);
            }
            catch (CryptographicException ex) { Log.Write(name + " 저장 실패", ex); }
            catch (IOException ex) { Log.Write(name + " 저장 실패", ex); }
            catch (UnauthorizedAccessException ex) { Log.Write(name + " 저장 실패", ex); }
        }
    }

    /// <summary>문제가 생겼을 때만 남기는 기록. 주소와 토큰은 적지 않는다.</summary>
    static class Log
    {
        static readonly object gate = new object();
        static string last;

        public static void Write(string what, Exception ex)
        {
            try
            {
                string line = what + ": " + ex.GetType().Name + " " + ex.Message;
                lock (gate)
                {
                    if (line == last) return; // 같은 문제가 되풀이되면 한 번만
                    last = line;
                    Directory.CreateDirectory(Store.Folder);
                    string path = Path.Combine(Store.Folder, "log.txt");
                    if (File.Exists(path) && new FileInfo(path).Length > 200000) File.Delete(path);
                    File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + line + "\r\n", Encoding.UTF8);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
