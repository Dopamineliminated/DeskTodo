using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace DeskTodo
{
    /// <summary>노션 공식 API. 읽기 요청만 보낸다.</summary>
    sealed class NotionApi
    {
        // 버전을 고정해 두면 노션이 새 버전을 내도 응답 형식이 바뀌지 않는다
        const string Version = "2026-03-11";
        const int MaxPages = 10; // 한 목록에서 1000줄까지

        public static string Base = "https://api.notion.com";

        readonly string token;

        public NotionApi(string token)
        {
            this.token = token.Trim();
            if (!Regex.IsMatch(this.token, @"^[A-Za-z0-9_\-.~+/=]+$")) throw new SourceException("토큰 형식이 아님");
        }

        public sealed class Found
        {
            public NotionSource Source;
            public bool LooksLikeTodo;
        }

        // ---------- 요청 ----------

        J Call(HttpMethod method, string path, Dictionary<string, object> body)
        {
            for (int attempt = 1; ; attempt++)
            {
                int wait = 0;
                var result = Http.Send(() =>
                {
                    var req = new HttpRequestMessage(method, Base + path);
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    req.Headers.Add("Notion-Version", Version);
                    if (body != null) req.Content = new StringContent(J.Write(body), Encoding.UTF8, "application/json");
                    return req;
                }, res =>
                {
                    int code = (int)res.StatusCode;
                    if (res.IsSuccessStatusCode) return J.Parse(Http.Text(res));
                    if (attempt < 4 && (code == 429 || code == 529 || code >= 500))
                    {
                        var after = res.Headers.RetryAfter != null ? res.Headers.RetryAfter.Delta : null;
                        wait = (int)Math.Min(10000, after != null ? after.Value.TotalMilliseconds + 100 : 700 * attempt);
                        return default(J);
                    }
                    throw Error(code, res);
                });
                if (wait == 0) return result;
                Thread.Sleep(wait);
            }
        }

        static Exception Error(int code, HttpResponseMessage res)
        {
            string kind = null;
            try { kind = J.Parse(Http.Text(res))["code"].Str; }
            catch (FormatException) { }
            switch (code)
            {
                case 401: return new SourceException("토큰이 틀렸거나 만료됨");
                case 403: return new SourceException("토큰에 '콘텐츠 읽기' 권한이 없음");
                case 404: return new SourceException("연결이 추가되지 않은 페이지");
                case 429: case 529: return new SourceException("노션 요청이 몰림, 잠시 뒤 다시 시도");
                default: return new SourceException("노션 오류 " + code + (kind != null ? " " + kind : ""));
            }
        }

        static Dictionary<string, object> Obj(params object[] pairs)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i < pairs.Length; i += 2) d[(string)pairs[i]] = pairs[i + 1];
            return d;
        }

        /// <summary>목록 응답을 여러 쪽에 걸쳐 읽는다.</summary>
        IEnumerable<J> Pages(HttpMethod method, string path, Dictionary<string, object> body, int maxPages)
        {
            string cursor = null;
            for (int page = 0; page < maxPages; page++)
            {
                J res;
                if (body != null)
                {
                    if (cursor != null) body["start_cursor"] = cursor;
                    res = Call(method, path, body);
                }
                else res = Call(method, path + "?page_size=100" + (cursor != null ? "&start_cursor=" + Uri.EscapeDataString(cursor) : ""), null);

                foreach (var x in res["results"].Items) yield return x;
                cursor = res["next_cursor"].Str;
                if (!res["has_more"].True || cursor == null) yield break;
            }
        }

        // ---------- 무엇이 있는지 찾기 ----------

        static readonly Regex TodoName = new Regex("할 ?일|투 ?두|to-? ?do|체크 ?리스트|task|메모", RegexOptions.IgnoreCase);

        /// <summary>이 토큰으로 볼 수 있는 데이터베이스와 페이지. 최근에 고친 것부터 나온다.</summary>
        public List<Found> Find()
        {
            var found = Search("data_source").Select(x => new Found
            {
                Source = new NotionSource { Id = x["id"].Str, Name = NameOf(x["title"]) },
                LooksLikeTodo = new Shape(x["properties"]).Done != null && TodoName.IsMatch(NameOf(x["title"]))
            }).ToList();

            // 데이터베이스의 한 줄 한 줄도 API에서는 페이지로 나온다. 그것은 빼고, 맨 위에 있는 페이지부터 보여 준다
            found.AddRange(Search("page").Where(x => x["parent"]["type"].Str != "data_source_id" && x["parent"]["type"].Str != "database_id").Take(100)
                .OrderByDescending(x => x["parent"]["type"].Str == "workspace")
                .Select(x => new Found
                {
                    Source = new NotionSource { Id = x["id"].Str, Name = TitleOf(x), Page = true },
                    LooksLikeTodo = TodoName.IsMatch(TitleOf(x))
                }));
            return found;
        }

        IEnumerable<J> Search(string kind)
        {
            var body = Obj("filter", Obj("property", "object", "value", kind),
                           "sort", Obj("timestamp", "last_edited_time", "direction", "descending"),
                           "page_size", 100);
            return Pages(HttpMethod.Post, "/v1/search", body, MaxPages).Where(x => x["object"].Str == kind && !x["in_trash"].True && x["id"].Str != null);
        }

        static string TitleOf(J page)
        {
            string s = page["properties"].Props.Where(p => p.Value["type"].Str == "title").Select(p => Plain(p.Value["title"])).FirstOrDefault();
            return string.IsNullOrEmpty(s) ? "제목 없는 페이지" : s;
        }

        static string NameOf(J richText)
        {
            string s = Plain(richText);
            return s == "" ? "제목 없는 데이터베이스" : s;
        }

        static string Plain(J richText)
        {
            return string.Concat(richText.Items.Select(t => t["plain_text"].Str)).Replace('\n', ' ').Trim();
        }

        /// <summary>링크나 ID에서 32자리 ID를 꺼낸다. 데이터베이스 보기(v=)는 무시하고, 옆으로 열린 페이지(p=)가 있으면 그것을 쓴다.</summary>
        public static string ParseId(string link)
        {
            if (string.IsNullOrWhiteSpace(link)) return null;
            link = link.Trim();
            string path = link, query = "";
            int q = link.IndexOf('?');
            if (q >= 0) { path = link.Substring(0, q); query = link.Substring(q); }
            int hash = path.IndexOf('#');
            if (hash >= 0) path = path.Substring(0, hash);

            const string id = "[0-9a-fA-F]{8}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{12}";
            var peek = Regex.Match(query, "[?&]p=(" + id + ")");
            var m = peek.Success ? peek.Groups[1] : (Group)Regex.Match(path, id + "(?![0-9a-fA-F])", RegexOptions.RightToLeft);
            if (!m.Success) return null;
            string h = m.Value.Replace("-", "").ToLowerInvariant();
            return h.Substring(0, 8) + "-" + h.Substring(8, 4) + "-" + h.Substring(12, 4) + "-" + h.Substring(16, 4) + "-" + h.Substring(20);
        }

        // ---------- 데이터베이스 읽기 ----------

        /// <summary>데이터베이스의 속성 중에서 완료 표시와 날짜를 알아서 고른다.</summary>
        public sealed class Shape
        {
            public readonly string Title, Done, DoneType, Date;
            public readonly List<string> DoneOptions = new List<string>();

            static readonly Regex DoneName = new Regex("완료|완성|끝|체크|확인|했|done|complete|finish|check|✅|☑|✔", RegexOptions.IgnoreCase);
            static readonly Regex NotDoneBox = new Regex("중요|즐겨|고정|공개|긴급|important|favorite|star|pin|public|urgent", RegexOptions.IgnoreCase);
            static readonly Regex DoneOption = new Regex("완료|끝|종료|취소|done|complete|finish|cancel", RegexOptions.IgnoreCase);
            static readonly Regex UndoneOption = new Regex("미완|미 완|안 ?됨|전$|예정|not |in-?complete|undone|unfinish", RegexOptions.IgnoreCase);
            static readonly Regex DueName = new Regex("마감|기한|까지|due|deadline", RegexOptions.IgnoreCase);
            static readonly Regex DayName = new Regex("날짜|일정|일시|예정|할 ?날|date|when|schedule|day", RegexOptions.IgnoreCase);
            static readonly Regex PastName = new Regex("완료|생성|등록|작성|수정|completed|finished|created|edited", RegexOptions.IgnoreCase);

            public Shape(J properties)
            {
                var props = properties.Props.Select(p => new { Name = p.Key, Type = p.Value["type"].Str, Value = p.Value }).ToList();
                Title = props.Where(p => p.Type == "title").Select(p => p.Name).FirstOrDefault();

                var status = props.FirstOrDefault(p => p.Type == "status");
                var boxes = props.Where(p => p.Type == "checkbox").ToList();
                var box = boxes.FirstOrDefault(p => DoneName.IsMatch(p.Name));
                if (box == null && boxes.Count == 1 && !NotDoneBox.IsMatch(boxes[0].Name)) box = boxes[0];

                if (status != null)
                {
                    var groups = status.Value["status"]["groups"].Items.ToList();
                    var done = groups.FirstOrDefault(g => Regex.IsMatch(g["name"].Str ?? "", "complete|done|완료", RegexOptions.IgnoreCase));
                    if (done.IsNull && groups.Count > 1) done = groups[groups.Count - 1]; // 순서는 늘 할 일 → 진행 중 → 완료
                    var ids = new HashSet<string>(done["option_ids"].Items.Select(x => x.Str));
                    DoneOptions.AddRange(status.Value["status"]["options"].Items.Where(o => ids.Contains(o["id"].Str)).Select(o => o["name"].Str));
                    Done = status.Name;
                    DoneType = "status";
                }
                else if (box != null)
                {
                    Done = box.Name;
                    DoneType = "checkbox";
                }
                else
                {
                    foreach (var sel in props.Where(p => p.Type == "select"))
                    {
                        var names = sel.Value["select"]["options"].Items.Select(o => o["name"].Str ?? "").Where(n => DoneOption.IsMatch(n) && !UndoneOption.IsMatch(n)).ToList();
                        if (names.Count == 0) continue;
                        Done = sel.Name;
                        DoneType = "select";
                        DoneOptions.AddRange(names);
                        break;
                    }
                }

                Date = props.Where(p => p.Type == "date")
                    .OrderByDescending(p => PastName.IsMatch(p.Name) ? 0 : DueName.IsMatch(p.Name) ? 3 : DayName.IsMatch(p.Name) ? 2 : 1)
                    .Select(p => p.Name).FirstOrDefault();
            }

            public List<object> NotDone()
            {
                if (Done == null) return new List<object>();
                if (DoneType == "checkbox") return new List<object> { Obj("property", Done, "checkbox", Obj("equals", false)) };
                return DoneOptions.Select(o => (object)Obj("property", Done, DoneType, Obj("does_not_equal", o))).ToList();
            }

            public bool IsDone(J row)
            {
                if (Done == null) return false;
                var v = row["properties"][Done];
                return DoneType == "checkbox" ? v["checkbox"].True : DoneOptions.Contains(v[DoneType]["name"].Str);
            }
        }

        public void FetchDatabase(Feed feed, string id, DateTime from, DateTime to)
        {
            feed.Name = ReadDatabase(feed.Items, id, from, to);
        }

        string ReadDatabase(List<Item> items, string id, DateTime from, DateTime to)
        {
            var source = Call(HttpMethod.Get, "/v1/data_sources/" + id, null);
            var shape = new Shape(source["properties"]);
            string path = "/v1/data_sources/" + id + "/query";
            bool tasks = shape.Done != null;
            var rows = new List<J>();

            if (shape.Date != null)
            {
                // 가까운 날짜부터 받는다. 완료 개념이 없는 일정표라면 지난 것은 필요 없다 (진행 중인 기간 일정만 여유 있게)
                var and = shape.NotDone();
                and.Add(Obj("property", shape.Date, "date", Obj("on_or_before", Day(to))));
                if (!tasks) and.Add(Obj("property", shape.Date, "date", Obj("on_or_after", Day(from.AddDays(-31)))));
                rows.AddRange(Pages(HttpMethod.Post, path, Obj("filter", Obj("and", and), "page_size", 100,
                    "sorts", new[] { Obj("property", shape.Date, "direction", "descending") }), MaxPages));
            }
            if (tasks || shape.Date == null)
            {
                var and = shape.NotDone();
                if (shape.Date != null) and.Add(Obj("property", shape.Date, "date", Obj("is_empty", true)));
                var body = Obj("page_size", 100, "sorts", new[] { Obj("timestamp", "created_time", "direction", "descending") });
                if (and.Count > 0) body["filter"] = Obj("and", and);
                rows.AddRange(Pages(HttpMethod.Post, path, body, MaxPages));
            }

            foreach (var row in rows)
            {
                if (row["object"].Str != "page" || row["in_trash"].True || shape.IsDone(row)) continue;
                var date = shape.Date == null ? default(J) : row["properties"][shape.Date]["date"];
                string title = shape.Title == null ? "" : Plain(row["properties"][shape.Title]["title"]);
                if (title == "" && date.IsNull) continue; // 아직 아무것도 안 적은 빈 줄
                var item = new Item { Title = title == "" ? "(제목 없음)" : title, Task = tasks || date.IsNull };
                SetDates(item, date);
                items.Add(item);
            }
            return NameOf(source["title"]);
        }

        static string Day(DateTime d) { return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        static void SetDates(Item item, J date)
        {
            bool dateOnly, ignore;
            item.AllDay = true;
            item.Start = When(date["start"].Str, out dateOnly);
            if (item.Start == null) return;
            item.AllDay = dateOnly;
            item.End = When(date["end"].Str, out ignore);
            if (item.End != null && ignore) item.End = item.End.Value.AddDays(1); // 노션의 끝 날짜는 그날까지 포함
        }

        static DateTime? When(string s, out bool dateOnly)
        {
            dateOnly = false;
            if (string.IsNullOrEmpty(s)) return null;
            if (s.Length == 10)
            {
                dateOnly = true;
                return DateTime.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            // 시간대가 붙어 오면 이 PC 시각으로 바꾸고, 없으면 적힌 시각 그대로 쓴다
            if (Regex.IsMatch(s, @"(Z|[+-]\d\d:?\d\d)$"))
                return DateTimeOffset.Parse(s, CultureInfo.InvariantCulture).LocalDateTime;
            return DateTime.Parse(s, CultureInfo.InvariantCulture);
        }

        // ---------- 페이지 읽기 ----------

        sealed class PageContent
        {
            public readonly List<Item> Todos = new List<Item>(), Notes = new List<Item>();
            public bool HasBoxes;
            public int Budget = 100; // 접힌 내용이 아주 많은 페이지에서 요청을 끝없이 보내지 않게
        }

        /// <summary>
        /// 체크박스가 있는 페이지는 체크 안 된 것만, 체크박스가 하나도 없는 페이지는 메모로 보고 적힌 글을 한 줄씩 가져온다.
        /// </summary>
        public void FetchPage(Feed feed, string id, DateTime from, DateTime to)
        {
            J page;
            try { page = Call(HttpMethod.Get, "/v1/pages/" + id, null); }
            catch (SourceException)
            {
                // 페이지가 아니라 데이터베이스일 수 있다
                string source = DataSourceOf(id);
                if (source == null) throw;
                FetchDatabase(feed, source, from, to);
                return;
            }
            feed.Name = TitleOf(page);
            var content = new PageContent();
            ReadBlocks(content, id, 0, from, to);
            feed.Items.AddRange(content.HasBoxes || content.Todos.Count > 0 ? content.Todos : content.Notes);
        }

        string DataSourceOf(string databaseId)
        {
            var db = Call(HttpMethod.Get, "/v1/databases/" + databaseId, null);
            return db["data_sources"].Items.Select(x => x["id"].Str).FirstOrDefault();
        }

        static readonly HashSet<string> Writing = new HashSet<string> { "paragraph", "bulleted_list_item", "numbered_list_item", "toggle", "quote", "callout" };
        static readonly HashSet<string> Containers = new HashSet<string>(Writing)
        {
            "to_do", "column_list", "column", "synced_block", "heading_1", "heading_2", "heading_3", "heading_4"
        };

        void ReadBlocks(PageContent into, string blockId, int depth, DateTime from, DateTime to)
        {
            if (into.Budget-- <= 0) return;
            foreach (var b in Pages(HttpMethod.Get, "/v1/blocks/" + blockId + "/children", null, MaxPages).ToList())
            {
                string type = b["type"].Str;
                if (type == null) continue;
                if (type == "to_do")
                {
                    into.HasBoxes = true;
                    if (b["to_do"]["checked"].True) continue;
                    AddText(into.Todos, b["to_do"]["rich_text"]);
                }
                else if (Writing.Contains(type)) AddText(into.Notes, b[type]["rich_text"]);
                else if (type == "child_database")
                {
                    // 페이지 안에 만든 표. 다른 곳의 표를 비춰 둔 것(링크된 보기)은 API로 읽을 수 없어 건너뛴다
                    try { ReadDatabase(into.Todos, DataSourceOf(b["id"].Str), from, to); }
                    catch (SourceException ex) { if (ex.Message == SourceException.Offline) throw; }
                }
                if (b["has_children"].True && depth < 5 && Containers.Contains(type))
                    ReadBlocks(into, b["synced_block"]["synced_from"]["block_id"].Str ?? b["id"].Str, depth + 1, from, to);
            }
        }

        /// <summary>글 한 줄을 할 일로. 글 안에 @날짜가 있으면 기한으로 쓴다.</summary>
        static void AddText(List<Item> items, J text)
        {
            var mention = text.Items.Where(t => t["type"].Str == "mention" && t["mention"]["type"].Str == "date").Select(t => t["mention"]["date"]).FirstOrDefault();
            string title = string.Concat(text.Items.Where(t => t["mention"]["type"].Str != "date").Select(t => t["plain_text"].Str)).Replace('\n', ' ').Trim();
            if (title == "") return;
            var item = new Item { Title = title, Task = true };
            SetDates(item, mention);
            items.Add(item);
        }
    }
}
