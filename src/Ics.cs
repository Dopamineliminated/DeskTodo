using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace DeskTodo
{
    /// <summary>iCal(.ics)을 한 줄씩 읽어 기간 안의 일정만 뽑는다. 몇 년치 캘린더도 통째로 메모리에 올리지 않는다.</summary>
    sealed class Ics
    {
        public string Name;
        public readonly List<Item> Items = new List<Item>();

        struct Stamp
        {
            public DateTime Wall;
            public bool DateOnly, Utc;
            public string Zone;
        }

        sealed class Event
        {
            public string Uid = "", Summary, Rrule, Duration, Status;
            public bool Todo, Declined;
            public Stamp? Start, End, RecurrenceId;
            public readonly List<Stamp> ExDates = new List<Stamp>(), RDates = new List<Stamp>();
        }

        sealed class Observance
        {
            public DateTime Start;
            public TimeSpan From, To;
            public string Rrule;
            public readonly List<DateTime> RDates = new List<DateTime>();
        }

        readonly DateTime from, to;
        readonly TimeZoneInfo local;
        readonly string owner;
        readonly Dictionary<string, List<Observance>> zones = new Dictionary<string, List<Observance>>();
        readonly Dictionary<string, TimeSpan> offsetCache = new Dictionary<string, TimeSpan>();

        Ics(DateTime from, DateTime to, TimeZoneInfo local, string owner)
        {
            this.from = from;
            this.to = to;
            this.local = local;
            this.owner = owner;
        }

        /// <param name="owner">내 캘린더 주소(이메일). 내가 거절한 초대를 빼는 데 쓴다.</param>
        public static Ics Read(TextReader reader, DateTime from, DateTime to, TimeZoneInfo local, string owner)
        {
            var ics = new Ics(from, to, local, owner);
            ics.Load(reader);
            return ics;
        }

        // ---------- 읽기 ----------

        static IEnumerable<string> Unfold(TextReader reader)
        {
            StringBuilder long_ = null;
            string current = null, line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length > 0 && (line[0] == ' ' || line[0] == '\t') && current != null)
                {
                    if (long_ == null) long_ = new StringBuilder(current);
                    long_.Append(line, 1, line.Length - 1);
                    continue;
                }
                if (current != null) yield return long_ != null ? long_.ToString() : current;
                long_ = null;
                current = line;
            }
            if (current != null) yield return long_ != null ? long_.ToString() : current;
        }

        static void Split(string line, out string name, out Dictionary<string, string> args, out string value)
        {
            args = null;
            bool quoted = false;
            int colon = -1, semi = -1;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"') quoted = !quoted;
                else if (quoted) continue;
                else if (c == ';' && semi < 0) semi = i;
                else if (c == ':') { colon = i; break; }
            }
            if (colon < 0) { name = ""; value = ""; return; }
            value = line.Substring(colon + 1);
            if (semi < 0) { name = line.Substring(0, colon).ToUpperInvariant(); return; }

            name = line.Substring(0, semi).ToUpperInvariant();
            args = new Dictionary<string, string>();
            foreach (var part in line.Substring(semi + 1, colon - semi - 1).Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq > 0) args[part.Substring(0, eq).ToUpperInvariant()] = part.Substring(eq + 1).Trim('"');
            }
        }

        void Load(TextReader reader)
        {
            var events = new List<Event>();
            bool isCalendar = false;
            string zoneId = null;
            List<Observance> zone = null;
            Observance obs = null;
            Event ev = null;
            int nested = 0; // VEVENT 안의 VALARM 같은 하위 블록

            foreach (var line in Unfold(reader))
            {
                string name, value;
                Dictionary<string, string> args;
                Split(line, out name, out args, out value);

                if (name == "BEGIN")
                {
                    string kind = value.Trim().ToUpperInvariant();
                    if (ev != null) nested++;
                    else if (kind == "VCALENDAR") isCalendar = true;
                    else if (kind == "VEVENT" || kind == "VTODO") ev = new Event { Todo = kind == "VTODO" };
                    else if (kind == "VTIMEZONE") { zone = new List<Observance>(); zoneId = null; }
                    else if (zone != null && (kind == "STANDARD" || kind == "DAYLIGHT")) obs = new Observance();
                    continue;
                }
                if (name == "END")
                {
                    string kind = value.Trim().ToUpperInvariant();
                    if (nested > 0) nested--;
                    else if (ev != null) { if (MightMatter(ev)) events.Add(ev); ev = null; }
                    else if (obs != null) { zone.Add(obs); obs = null; }
                    else if (kind == "VTIMEZONE") { if (zoneId != null) zones[zoneId] = zone; zone = null; }
                    continue;
                }
                if (nested > 0) continue;

                try
                {
                    if (ev != null) ReadEvent(ev, name, args, value);
                    else if (obs != null) ReadObservance(obs, name, value);
                    else if (zone != null) { if (name == "TZID") zoneId = value.Trim(); }
                    else if (name == "X-WR-CALNAME") Name = Unescape(value);
                }
                catch (FormatException) { } // 깨진 속성 하나 때문에 캘린더 전체를 버리지 않는다
                catch (OverflowException) { }
            }

            if (!isCalendar) throw new FormatException("iCal 형식이 아님");

            // 반복 일정 중 따로 옮기거나 지운 날: 원래 자리는 비운다
            var moved = new HashSet<string>();
            foreach (var e in events) if (e.RecurrenceId != null) moved.Add(e.Uid + "|" + Key(e.RecurrenceId.Value));
            foreach (var e in events)
            {
                try { Emit(e, moved); }
                catch (FormatException) { }
                catch (ArgumentException) { }
                catch (OverflowException) { }
            }
        }

        bool MightMatter(Event e)
        {
            if (e.Todo) return e.Status != "COMPLETED" && e.Status != "CANCELLED";
            if (e.Start == null) return false;
            if (e.RecurrenceId != null || e.Rrule != null || e.RDates.Count > 0) return true;
            if (e.Status == "CANCELLED" || e.Declined || e.Start.Value.Wall > to.AddDays(2)) return false;
            return e.Duration != null || (e.End ?? e.Start).Value.Wall > from.AddDays(-2);
        }

        void ReadEvent(Event e, string name, Dictionary<string, string> args, string value)
        {
            switch (name)
            {
                case "UID": e.Uid = value; break;
                case "SUMMARY": e.Summary = Unescape(value).Trim(); break;
                case "STATUS": e.Status = value.Trim().ToUpperInvariant(); break;
                case "DTSTART": e.Start = ParseStamp(value, args); break;
                case "DTEND": case "DUE": e.End = ParseStamp(value, args); break;
                case "DURATION": e.Duration = value.Trim(); break;
                case "RRULE": e.Rrule = value; break;
                case "RECURRENCE-ID": e.RecurrenceId = ParseStamp(value, args); break;
                case "EXDATE": foreach (var v in value.Split(',')) e.ExDates.Add(ParseStamp(v, args)); break;
                case "RDATE": foreach (var v in value.Split(',')) e.RDates.Add(ParseStamp(v.Split('/')[0], args)); break;
                case "ATTENDEE":
                    string stat;
                    if (owner != null && args != null && args.TryGetValue("PARTSTAT", out stat) && stat.ToUpperInvariant() == "DECLINED"
                        && value.Trim().Equals("mailto:" + owner, StringComparison.OrdinalIgnoreCase)) e.Declined = true;
                    break;
            }
        }

        static void ReadObservance(Observance o, string name, string value)
        {
            switch (name)
            {
                case "DTSTART": o.Start = ParseStamp(value, null).Wall; break;
                case "TZOFFSETFROM": o.From = ParseOffset(value); break;
                case "TZOFFSETTO": o.To = ParseOffset(value); break;
                case "RRULE": o.Rrule = value; break;
                case "RDATE": foreach (var v in value.Split(',')) o.RDates.Add(ParseStamp(v, null).Wall); break;
            }
        }

        static TimeSpan ParseOffset(string s)
        {
            s = s.Trim();
            int sign = s[0] == '-' ? -1 : 1;
            s = s.TrimStart('+', '-');
            int h = int.Parse(s.Substring(0, 2), CultureInfo.InvariantCulture), m = int.Parse(s.Substring(2, 2), CultureInfo.InvariantCulture);
            return TimeSpan.FromMinutes(sign * (h * 60 + m));
        }

        static Stamp ParseStamp(string s, Dictionary<string, string> args)
        {
            s = s.Trim();
            var st = new Stamp();
            if (s.Length == 8)
            {
                st.DateOnly = true;
                st.Wall = DateTime.ParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture);
                return st;
            }
            if (s.EndsWith("Z", StringComparison.OrdinalIgnoreCase)) { st.Utc = true; s = s.Substring(0, s.Length - 1); }
            st.Wall = DateTime.ParseExact(s, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
            if (!st.Utc && args != null) args.TryGetValue("TZID", out st.Zone);
            return st;
        }

        static TimeSpan ParseDuration(string s)
        {
            // P1W, P2D, PT1H30M, -PT15M
            bool negative = s.StartsWith("-");
            double seconds = 0, n = 0;
            foreach (char c in s)
            {
                if (c >= '0' && c <= '9') { n = n * 10 + (c - '0'); continue; }
                switch (c)
                {
                    case 'W': seconds += n * 604800; break;
                    case 'D': seconds += n * 86400; break;
                    case 'H': seconds += n * 3600; break;
                    case 'M': seconds += n * 60; break;
                    case 'S': seconds += n; break;
                }
                n = 0;
            }
            return TimeSpan.FromSeconds(negative ? 0 : seconds);
        }

        static string Unescape(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] != '\\' || i + 1 == s.Length) { sb.Append(s[i]); continue; }
                char c = s[++i];
                sb.Append(c == 'n' || c == 'N' ? ' ' : c);
            }
            return sb.ToString();
        }

        // ---------- 시간대 ----------

        DateTime ToUtc(Stamp s, DateTime wall)
        {
            if (s.Utc) return wall;
            return wall - Offset(s.Zone, wall);
        }

        DateTime ToLocal(DateTime utc) { return utc + local.GetUtcOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)); }

        TimeSpan Offset(string zone, DateTime wall)
        {
            if (zone == null) return local.GetUtcOffset(DateTime.SpecifyKind(wall, DateTimeKind.Unspecified));

            // 전환 시각 전후가 섞이지 않도록 시간 단위로만 기억해 둔다
            string key = zone + wall.ToString("yyyyMMddHH", CultureInfo.InvariantCulture);
            TimeSpan offset;
            if (wall.Minute == 0 && offsetCache.TryGetValue(key, out offset)) return offset;

            List<Observance> defs;
            if (zones.TryGetValue(zone, out defs) && defs.Count > 0) offset = OffsetFrom(defs, wall);
            else offset = Known(zone).GetUtcOffset(DateTime.SpecifyKind(wall, DateTimeKind.Unspecified));
            if (wall.Minute == 0) offsetCache[key] = offset;
            return offset;
        }

        static TimeSpan OffsetFrom(List<Observance> defs, DateTime wall)
        {
            Observance best = null;
            DateTime bestUtc = DateTime.MinValue;
            foreach (var o in defs)
            {
                // 시계가 앞으로 갈 때는 건너뛴 시각이 끝나야 새 오프셋이 적용된다
                var jump = o.To > o.From ? o.To - o.From : TimeSpan.Zero;
                DateTime? onset = LastOnset(o, wall - jump);
                if (onset == null) continue;
                var utc = onset.Value - o.From;
                if (best == null || utc > bestUtc) { best = o; bestUtc = utc; }
            }
            return best != null ? best.To : defs.OrderBy(o => o.Start).First().From;
        }

        static DateTime? LastOnset(Observance o, DateTime limit)
        {
            DateTime? last = null;
            if (o.Start <= limit) last = o.Start;
            foreach (var d in o.RDates) if (d <= limit && (last == null || d > last)) last = d;
            if (o.Rrule == null || o.Start > limit) return last;

            var rule = Rule.Parse(o.Rrule);
            if (rule.Until != null)
            {
                var until = ParseStamp(rule.Until, null);
                var untilWall = until.Utc ? until.Wall + o.From : until.Wall;
                if (untilWall < limit) limit = untilWall;
            }
            foreach (var d in rule.Expand(o.Start, limit.AddYears(-1), limit))
            {
                if (d > limit) break;
                if (last == null || d > last) last = d;
            }
            return last;
        }

        /// <summary>파일에 시간대 정의가 없을 때만 쓰는 이름표</summary>
        TimeZoneInfo Known(string zone)
        {
            string id;
            switch (zone)
            {
                case "Asia/Seoul": id = "Korea Standard Time"; break;
                case "Asia/Tokyo": id = "Tokyo Standard Time"; break;
                case "Asia/Shanghai": case "Asia/Hong_Kong": id = "China Standard Time"; break;
                case "Asia/Singapore": id = "Singapore Standard Time"; break;
                case "Europe/London": id = "GMT Standard Time"; break;
                case "Europe/Paris": id = "Romance Standard Time"; break;
                case "Europe/Berlin": id = "W. Europe Standard Time"; break;
                case "America/New_York": id = "Eastern Standard Time"; break;
                case "America/Chicago": id = "Central Standard Time"; break;
                case "America/Denver": id = "Mountain Standard Time"; break;
                case "America/Los_Angeles": id = "Pacific Standard Time"; break;
                case "Etc/UTC": case "UTC": case "GMT": return TimeZoneInfo.Utc;
                default: id = zone; break;
            }
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { return local; }
            catch (InvalidTimeZoneException) { return local; }
        }

        string Key(Stamp s) { return s.DateOnly ? s.Wall.ToString("yyyyMMdd") : ToUtc(s, s.Wall).Ticks.ToString(); }

        // ---------- 일정 펼치기 ----------

        void Emit(Event e, HashSet<string> moved)
        {
            if (e.Status == "CANCELLED" || e.Declined) return;
            if (e.Todo) { EmitTodo(e); return; }

            var start = e.Start.Value;
            TimeSpan length;
            if (e.End != null)
                length = start.DateOnly ? e.End.Value.Wall.Date - start.Wall.Date : ToUtc(e.End.Value, e.End.Value.Wall) - ToUtc(start, start.Wall);
            else if (e.Duration != null) length = ParseDuration(e.Duration);
            else length = TimeSpan.Zero;
            if (start.DateOnly && length < TimeSpan.FromDays(1)) length = TimeSpan.FromDays(1);
            if (length < TimeSpan.Zero) length = TimeSpan.Zero;

            if (e.RecurrenceId != null || (e.Rrule == null && e.RDates.Count == 0))
            {
                Add(e, start, start.Wall, length);
                return;
            }

            var skip = new HashSet<string>(e.ExDates.Select(Key));
            var seen = new HashSet<DateTime>();
            var early = from - length - TimeSpan.FromDays(2);
            var late = to.AddDays(2);

            Action<Stamp, DateTime> one = (stamp, wall) =>
            {
                if (!seen.Add(wall)) return;
                var at = stamp;
                at.Wall = wall;
                string key = Key(at);
                if (skip.Contains(key) || moved.Contains(e.Uid + "|" + key)) return;
                if (!start.DateOnly && skip.Contains(wall.ToString("yyyyMMdd"))) return;
                Add(e, at, wall, length);
            };

            var rule = e.Rrule == null ? null : Rule.Parse(e.Rrule);
            Stamp? until = rule == null || rule.Until == null ? (Stamp?)null : ParseStamp(rule.Until, null);
            Func<DateTime, bool> ended = wall =>
            {
                if (until == null) return false;
                var u = until.Value;
                return start.DateOnly || u.DateOnly ? wall.Date > u.Wall.Date : u.Utc ? ToUtc(start, wall) > u.Wall : wall > u.Wall;
            };

            // 첫날은 규칙과 어긋나도 일정으로 친다. 단, 첫날부터 이미 끝난 반복(구글이 일정을 나눌 때 남는 껍데기)은 없는 셈이다
            if (start.Wall >= early && start.Wall <= late && !ended(start.Wall)) one(start, start.Wall);
            foreach (var r in e.RDates) if (r.Wall >= early && r.Wall <= late) one(r, r.Wall);
            if (rule == null) return;

            foreach (var wall in rule.Expand(start.Wall, early, late))
            {
                if (wall > late || ended(wall)) break;
                if (wall >= early) one(start, wall);
            }
        }

        void Add(Event e, Stamp stamp, DateTime wall, TimeSpan length)
        {
            DateTime a = stamp.DateOnly ? wall : ToLocal(ToUtc(stamp, wall));
            DateTime b = a + length;
            if (a >= to || (b <= from && !(length == TimeSpan.Zero && a >= from))) return;
            Items.Add(new Item { Title = string.IsNullOrEmpty(e.Summary) ? "(제목 없음)" : e.Summary, AllDay = stamp.DateOnly, Start = a, End = b });
        }

        void EmitTodo(Event e)
        {
            var due = e.End ?? e.Start;
            var item = new Item { Title = string.IsNullOrEmpty(e.Summary) ? "(제목 없음)" : e.Summary, Task = true, AllDay = true };
            if (due != null)
            {
                item.AllDay = due.Value.DateOnly;
                item.Start = due.Value.DateOnly ? due.Value.Wall : ToLocal(ToUtc(due.Value, due.Value.Wall));
                if (item.Start >= to) return;
            }
            Items.Add(item);
        }
    }
}
