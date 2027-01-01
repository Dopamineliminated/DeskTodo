using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace DeskTodo
{
    /// <summary>사용자에게 그대로 보여 줄 수 있는 문장을 담은 오류</summary>
    sealed class SourceException : Exception
    {
        public const string Offline = "인터넷 연결 안 됨";
        public SourceException(string message) : base(message) { }
    }

    static class Http
    {
        static readonly HttpClient client = Create();

        static HttpClient Create()
        {
            var c = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate, UseCookies = false });
            c.Timeout = TimeSpan.FromSeconds(30);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("DeskTodo/1.0");
            return c;
        }

        /// <summary>요청을 보내고 결과를 read로 넘긴다. 연결 자체가 안 되면 "인터넷 연결 안 됨"으로 바꿔 던진다.</summary>
        public static T Send<T>(Func<HttpRequestMessage> request, Func<HttpResponseMessage, T> read)
        {
            try
            {
                using (var req = request())
                using (var res = client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
                    return read(res);
            }
            catch (HttpRequestException ex) { Log.Write("연결 실패", ex.InnerException ?? ex); throw new SourceException(SourceException.Offline); }
            catch (TaskCanceledException ex) { Log.Write("응답 없음", ex); throw new SourceException(SourceException.Offline); }
            catch (IOException ex) { Log.Write("받는 중 끊김", ex); throw new SourceException(SourceException.Offline); }
            catch (WebException ex) { Log.Write("받는 중 끊김", ex); throw new SourceException(SourceException.Offline); }
        }

        public static TextReader Reader(HttpResponseMessage res)
        {
            return new StreamReader(res.Content.ReadAsStreamAsync().GetAwaiter().GetResult(), Encoding.UTF8);
        }

        public static string Text(HttpResponseMessage res)
        {
            using (var r = Reader(res)) return r.ReadToEnd();
        }
    }

    static class Sources
    {
        public const string Calendar = "캘린더", Notion = "노션", Tasks = "구글 할 일";

        /// <summary>켜져 있는 것만 받아 온다. 실패한 것은 지난번 내용을 그대로 두고 오류만 적는다. 백그라운드 스레드에서 부른다.</summary>
        public static List<Feed> FetchAll(Settings s, List<Feed> previous, DateTime today)
        {
            DateTime from = today.Date, to = from.AddDays(31);
            var old = new Dictionary<string, Feed>();
            foreach (var f in previous) old[f.Id] = f;

            var jobs = new List<Func<IEnumerable<Feed>>>();
            foreach (var url in s.Calendars)
            {
                string u = url;
                jobs.Add(() => new[] { Guard(s, old, CalendarId(u), Calendar, CalendarFallbackName(u), f => FetchCalendar(f, u, from, to)) });
            }
            if (s.NotionToken != "")
            {
                foreach (var source in s.NotionSources)
                {
                    var n = source;
                    jobs.Add(() => new[] { Guard(s, old, "notion:" + n.Id, Notion, n.Name, f =>
                    {
                        var api = new NotionApi(s.NotionToken);
                        if (n.Page) api.FetchPage(f, n.Id, from, to); else api.FetchDatabase(f, n.Id, from, to);
                    }) });
                }
            }
            if (s.TasksUrl != "") jobs.Add(() => FetchTasks(s, previous));

            var results = new IEnumerable<Feed>[jobs.Count];
            Parallel.For(0, jobs.Count, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i => results[i] = jobs[i]().ToList());
            return results.SelectMany(r => r).GroupBy(f => f.Id).Select(g => g.First()).ToList();
        }

        static Feed Guard(Settings s, Dictionary<string, Feed> old, string id, string kind, string name, Action<Feed> fetch)
        {
            Feed last;
            old.TryGetValue(id, out last);
            if (last != null && !string.IsNullOrEmpty(last.Name) && kind == Calendar) name = last.Name;
            if (s.Hidden.Contains(id)) return last ?? new Feed { Id = id, Kind = kind, Name = name };

            var feed = new Feed { Id = id, Kind = kind, Name = name };
            try
            {
                fetch(feed);
                feed.At = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                feed.Error = Explain(ex);
                if (last != null) { feed.Items = last.Items; feed.At = last.At; feed.Name = last.Name; }
            }
            return feed;
        }

        static string Explain(Exception ex)
        {
            if (ex is SourceException) return ex.Message;
            Log.Write("받아 오기 실패", ex);
            return ex is FormatException ? "받은 내용을 읽을 수 없음" : "알 수 없는 오류";
        }

        // ---------- iCal ----------

        public static string CalendarId(string url)
        {
            using (var sha = SHA1.Create())
                return "cal:" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(url)), 0, 8).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>구글 주소 안에 들어 있는 캘린더 이메일</summary>
        static string CalendarOwner(string url)
        {
            var m = Regex.Match(url, @"/calendar/ical/([^/]+)/");
            return m.Success ? Uri.UnescapeDataString(m.Groups[1].Value) : null;
        }

        static string CalendarFallbackName(string url)
        {
            string owner = CalendarOwner(url);
            return owner != null && !owner.EndsWith("calendar.google.com") ? owner : "캘린더";
        }

        public static string NormalizeCalendarUrl(string line)
        {
            line = line.Trim();
            if (line.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) line = "https://" + line.Substring(9);
            return line;
        }

        public static void FetchCalendar(Feed feed, string url, DateTime from, DateTime to)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || (uri.Scheme != "https" && uri.Scheme != "http")) throw new SourceException("주소 형식이 아님");

            Http.Send(() =>
            {
                var req = new HttpRequestMessage(HttpMethod.Get, uri);
                req.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
                return req;
            }, res =>
            {
                int code = (int)res.StatusCode;
                if (code == 404 || code == 403 || code == 401 || code == 410) throw new SourceException("열 수 없는 주소 (비공개 iCal 주소인지 확인)");
                if (!res.IsSuccessStatusCode) throw new SourceException("캘린더 서버 오류 " + code);
                using (var reader = Http.Reader(res))
                {
                    Ics ics;
                    try { ics = Ics.Read(reader, from, to, TimeZoneInfo.Local, CalendarOwner(url)); }
                    catch (FormatException) { throw new SourceException("iCal 주소가 아님 (.ics로 끝나는 주소 필요)"); }
                    if (!string.IsNullOrWhiteSpace(ics.Name)) feed.Name = ics.Name;
                    feed.Items = ics.Items;
                }
                return 0;
            });
        }

        // ---------- 구글 할 일 (내 Apps Script) ----------

        public const string TasksPrefix = "tasks:";

        static IEnumerable<Feed> FetchTasks(Settings s, List<Feed> previous)
        {
            try { return FetchTaskLists(s.TasksUrl, s.TasksKey); }
            catch (Exception ex)
            {
                string error = Explain(ex);
                var old = previous.Where(f => f.Id.StartsWith(TasksPrefix)).ToList();
                if (old.Count == 0) old.Add(new Feed { Id = TasksPrefix, Kind = Tasks, Name = Tasks });
                return old.Select(f => new Feed { Id = f.Id, Kind = f.Kind, Name = f.Name, Items = f.Items, At = f.At, Error = error });
            }
        }

        public static List<Feed> FetchTaskLists(string url, string key)
        {
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri) || uri.Scheme != "https" && !uri.IsLoopback) throw new SourceException("주소 형식이 아님");
            string full = uri.AbsoluteUri + (uri.Query == "" ? "?" : "&") + "key=" + Uri.EscapeDataString(key);

            string text = Http.Send(() => new HttpRequestMessage(HttpMethod.Get, full), res =>
            {
                if ((int)res.StatusCode == 404) throw new SourceException("스크립트 주소를 찾을 수 없음");
                return Http.Text(res);
            });
            if (!text.TrimStart().StartsWith("{")) throw new SourceException("스크립트 배포 설정 확인 필요 (액세스 권한: 모든 사용자)");

            var json = J.Parse(text);
            if (json["error"].Str != null) throw new SourceException("스크립트가 예전 것임 (다시 복사해서 배포)");

            return json["lists"].Items.Select(l => new Feed
            {
                Id = TasksPrefix + l["id"].Str,
                Kind = Tasks,
                Name = l["title"].Str ?? Tasks,
                At = DateTime.UtcNow,
                Items = l["items"].Items.Select(t => new Item { Title = t["title"].Str ?? "", Task = true, AllDay = true, Start = DateOnly(t["due"].Str) }).ToList()
            }).ToList();
        }

        /// <summary>구글 할 일의 due는 날짜만 의미가 있다 (시각은 항상 0시 UTC로 온다)</summary>
        static DateTime? DateOnly(string s)
        {
            DateTime d;
            return s != null && s.Length >= 10 && DateTime.TryParseExact(s.Substring(0, 10), "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out d) ? d : (DateTime?)null;
        }

        public static string TasksScript(string key)
        {
            return @"// 바탕화면 할 일: 구글 할 일을 읽어서 보내 주기만 합니다.
var KEY = '" + key + @"';

function doGet(e) {
  if (!e || !e.parameter || e.parameter.key !== KEY) return reply({ error: 'key' });
  var lists = (Tasks.Tasklists.list().items || []).map(function (list) {
    var items = [], token = null;
    do {
      var options = { showCompleted: false, maxResults: 100 };
      if (token) options.pageToken = token;
      var page = Tasks.Tasks.list(list.id, options);
      (page.items || []).forEach(function (t) {
        if (t.title) items.push({ title: t.title, due: t.due || null });
      });
      token = page.nextPageToken;
    } while (token);
    return { id: list.id, title: list.title, items: items };
  });
  return reply({ lists: lists });
}

function reply(data) {
  return ContentService.createTextOutput(JSON.stringify(data)).setMimeType(ContentService.MimeType.JSON);
}
".Replace("\r\n", "\n").Replace("\n", "\r\n");
        }
    }
}
