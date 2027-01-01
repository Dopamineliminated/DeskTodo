using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DeskTodo
{
    /// <summary>iCal RRULE. 시각은 모두 "그 일정 시간대의 벽시계 시각"으로 다룬다.</summary>
    sealed class Rule
    {
        struct NthDay { public int N; public DayOfWeek Day; }

        string freq;
        int interval = 1;
        int? count;
        int[] byMonth, byMonthDay, byYearDay, bySetPos, byHour, byMinute, bySecond;
        List<NthDay> byDay;
        DayOfWeek weekStart = DayOfWeek.Monday;

        /// <summary>UNTIL 원문 (20270131 또는 20270131T145959Z). 없으면 null.</summary>
        public string Until;

        static readonly string[] DayCodes = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };

        public static Rule Parse(string text)
        {
            var r = new Rule();
            foreach (var part in text.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq < 0) continue;
                string key = part.Substring(0, eq).Trim().ToUpperInvariant(), val = part.Substring(eq + 1).Trim().ToUpperInvariant();
                switch (key)
                {
                    case "FREQ": r.freq = val; break;
                    case "INTERVAL": r.interval = Math.Max(1, Int(val)); break;
                    case "COUNT": r.count = Int(val); break;
                    case "UNTIL": r.Until = val; break;
                    case "WKST": r.weekStart = Day(val); break;
                    case "BYMONTH": r.byMonth = Ints(val); break;
                    case "BYMONTHDAY": r.byMonthDay = Ints(val); break;
                    case "BYYEARDAY": r.byYearDay = Ints(val); break;
                    case "BYSETPOS": r.bySetPos = Ints(val); break;
                    case "BYHOUR": r.byHour = Ints(val); break;
                    case "BYMINUTE": r.byMinute = Ints(val); break;
                    case "BYSECOND": r.bySecond = Ints(val); break;
                    case "BYDAY":
                        r.byDay = val.Split(',').Select(x => new NthDay
                        {
                            Day = Day(x.Substring(x.Length - 2)),
                            N = x.Length > 2 ? Int(x.Substring(0, x.Length - 2)) : 0
                        }).ToList();
                        break;
                }
            }
            return r;
        }

        static int Int(string s) { return int.Parse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture); }
        static int[] Ints(string s) { return s.Split(',').Select(Int).ToArray(); }

        static DayOfWeek Day(string s)
        {
            int i = Array.IndexOf(DayCodes, s);
            if (i < 0) throw new FormatException("요일 코드 오류: " + s);
            return (DayOfWeek)i;
        }

        /// <summary>
        /// 시작 시각부터 오름차순으로 반복 시각을 낸다. COUNT가 없으면 notBefore 근처까지 건너뛰므로
        /// 몇 년 전에 시작한 일정도 바로 계산된다. UNTIL 판정은 시간대가 필요해서 부르는 쪽에서 한다.
        /// </summary>
        public IEnumerable<DateTime> Expand(DateTime start, DateTime notBefore, DateTime end)
        {
            var months = byMonth;
            var monthDays = byMonthDay;
            var days = byDay;
            if (byDay == null && byMonthDay == null && byYearDay == null)
            {
                if (freq == "YEARLY")
                {
                    if (months == null) months = new[] { start.Month };
                    monthDays = new[] { start.Day };
                }
                else if (freq == "MONTHLY") monthDays = new[] { start.Day };
                else if (freq == "WEEKLY") days = new List<NthDay> { new NthDay { Day = start.DayOfWeek } };
            }

            var times = (from h in byHour ?? new[] { start.Hour }
                         from m in byMinute ?? new[] { start.Minute }
                         from s in bySecond ?? new[] { start.Second }
                         let time = new TimeSpan(h, m, s)
                         orderby time
                         select time).ToArray();

            int produced = 0;
            for (long k = count == null ? FirstPeriod(start, notBefore) : 0; ; k++)
            {
                DateTime first;
                int length;
                if (!Period(start, k, out first, out length) || first > end) yield break;

                var set = new List<DateTime>();
                for (int i = 0; i < length; i++)
                {
                    var d = first.AddDays(i);
                    if (Matches(d, months, monthDays, days))
                        foreach (var t in times) set.Add(d + t);
                }
                if (bySetPos != null)
                    set = bySetPos.Select(p => p > 0 ? p - 1 : set.Count + p)
                                  .Where(p => p >= 0 && p < set.Count).Distinct().OrderBy(p => p)
                                  .Select(p => set[p]).ToList();

                foreach (var x in set)
                {
                    if (x < start) continue;
                    yield return x;
                    if (count != null && ++produced >= count) yield break;
                }
            }
        }

        long FirstPeriod(DateTime start, DateTime notBefore)
        {
            if (notBefore <= start) return 0;
            double units;
            switch (freq)
            {
                case "YEARLY": units = notBefore.Year - start.Year; break;
                case "MONTHLY": units = (notBefore.Year - start.Year) * 12 + notBefore.Month - start.Month; break;
                case "WEEKLY": units = (notBefore - start).TotalDays / 7; break;
                default: units = (notBefore - start).TotalDays; break;
            }
            return Math.Max(0, (long)(units / interval) - 1);
        }

        bool Period(DateTime start, long k, out DateTime first, out int length)
        {
            first = start.Date;
            length = 1;
            long step = k * interval;
            switch (freq)
            {
                case "DAILY":
                    if (step > 3000000) return false;
                    first = start.Date.AddDays(step);
                    return true;
                case "WEEKLY":
                    if (step > 400000) return false;
                    first = start.Date.AddDays(-(((int)start.DayOfWeek - (int)weekStart + 7) % 7) + 7 * step);
                    length = 7;
                    return true;
                case "MONTHLY":
                    long m = start.Year * 12L + start.Month - 1 + step;
                    if (m / 12 > 9000) return false;
                    first = new DateTime((int)(m / 12), (int)(m % 12) + 1, 1);
                    length = DateTime.DaysInMonth(first.Year, first.Month);
                    return true;
                case "YEARLY":
                    if (start.Year + step > 9000) return false;
                    first = new DateTime((int)(start.Year + step), 1, 1);
                    length = DateTime.IsLeapYear(first.Year) ? 366 : 365;
                    return true;
                default:
                    return false; // 시간/분 단위 반복은 캘린더 앱이 만들지 않는다. 첫 일정만 남는다.
            }
        }

        bool Matches(DateTime d, int[] months, int[] monthDays, List<NthDay> days)
        {
            if (months != null && !months.Contains(d.Month)) return false;

            int inMonth = DateTime.DaysInMonth(d.Year, d.Month);
            if (monthDays != null && !monthDays.Contains(d.Day) && !monthDays.Contains(d.Day - inMonth - 1)) return false;

            int inYear = DateTime.IsLeapYear(d.Year) ? 366 : 365;
            if (byYearDay != null && !byYearDay.Contains(d.DayOfYear) && !byYearDay.Contains(d.DayOfYear - inYear - 1)) return false;

            if (days == null) return true;
            bool nth = freq == "MONTHLY" || freq == "YEARLY";
            bool withinMonth = freq == "MONTHLY" || months != null;
            int pos = withinMonth ? d.Day : d.DayOfYear, len = withinMonth ? inMonth : inYear;
            foreach (var w in days)
            {
                if (w.Day != d.DayOfWeek) continue;
                if (w.N == 0 || !nth) return true;
                if (w.N > 0 ? (pos - 1) / 7 + 1 == w.N : (len - pos) / 7 + 1 == -w.N) return true;
            }
            return false;
        }
    }
}
