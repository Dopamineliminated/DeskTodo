using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace DeskTodo
{
    sealed class Row
    {
        public string Time = "", Title;
        public Color Dot;
        public bool Faded; // 이미 끝난 일정
    }

    sealed class Section
    {
        public string Title, Note = "";
        public Color Color = Theme.Muted;
        public readonly List<Row> Rows = new List<Row>();
        public string Empty; // 비었을 때 대신 적을 말
    }

    static class Theme
    {
        public static readonly Color Text = Color.FromArgb(240, 255, 255, 255);
        public static readonly Color Muted = Color.FromArgb(172, 255, 255, 255);
        public static readonly Color Faint = Color.FromArgb(110, 255, 255, 255);
        public static readonly Color Warn = Color.FromArgb(255, 255, 183, 102);
        public static readonly Color Sunday = Color.FromArgb(255, 255, 148, 148);
        public static readonly Color Saturday = Color.FromArgb(255, 150, 190, 255);
        public static readonly Color Panel = Color.FromArgb(17, 19, 24);

        static readonly Color[] Dots =
        {
            Color.FromArgb(110, 168, 254), Color.FromArgb(246, 189, 96), Color.FromArgb(125, 211, 148),
            Color.FromArgb(240, 128, 160), Color.FromArgb(186, 154, 255), Color.FromArgb(94, 214, 222), Color.FromArgb(214, 214, 120)
        };

        public static Color Dot(int index) { return Dots[index % Dots.Length]; }

        public static Color Day(DateTime d, Color weekday)
        {
            return d.DayOfWeek == DayOfWeek.Sunday ? Sunday : d.DayOfWeek == DayOfWeek.Saturday ? Saturday : weekday;
        }
    }

    /// <summary>받아 온 것들을 오늘 / 지난 할 일 / 날짜별 / 날짜 없음으로 묶는다.</summary>
    static class Timeline
    {
        static readonly string[] Weekdays = { "일요일", "월요일", "화요일", "수요일", "목요일", "금요일", "토요일" };

        public static string Weekday(DateTime d) { return Weekdays[(int)d.DayOfWeek]; }
        public static string MonthDay(DateTime d) { return d.Month + "월 " + d.Day + "일"; }

        sealed class Entry { public Item Item; public Color Dot; public int Order; }

        public static List<Section> Build(List<Feed> feeds, Settings s, DateTime now)
        {
            DateTime today = now.Date;
            var entries = new List<Entry>();
            for (int i = 0; i < feeds.Count; i++)
                if (!s.Hidden.Contains(feeds[i].Id))
                    entries.AddRange(feeds[i].Items.Select(x => new Entry { Item = x, Dot = Theme.Dot(i), Order = entries.Count }));

            var dated = entries.Where(e => e.Item.Start != null).ToList();
            var result = new List<Section>();

            for (int i = 0; i < s.Days; i++)
            {
                DateTime day = today.AddDays(i);
                // 며칠에 걸친 일정은 한 번만: 시작하는 날, 이미 시작했으면 오늘
                var here = dated.Where(e => e.Item.LastDay >= today && (e.Item.Start.Value.Date < today ? today : e.Item.Start.Value.Date) == day)
                                .OrderBy(e => Rank(e.Item, day)).ThenBy(e => Rank(e.Item, day) == 2 ? e.Item.Start.Value : day).ThenBy(e => e.Order).ToList();
                if (here.Count > 0 || i == 0)
                {
                    var section = new Section { Title = i == 0 ? "오늘" : i == 1 ? "내일" : MonthDay(day), Note = i == 0 ? "" : i == 1 ? MonthDay(day) + " " + Weekday(day) : Weekday(day) };
                    if (i == 0) section.Color = Theme.Text;
                    else section.Color = Theme.Day(day, Theme.Muted);
                    section.Rows.AddRange(here.Select(e => ToRow(e, day, now)));
                    if (here.Count == 0) section.Empty = "일정 없음";
                    result.Add(section);
                }
                if (i == 0 && s.ShowOverdue) AddOverdue(result, dated, today);
            }

            if (s.ShowUndated)
            {
                var undated = entries.Where(e => e.Item.Start == null).ToList();
                if (undated.Count > 0)
                {
                    var section = new Section { Title = "날짜 없음" };
                    section.Rows.AddRange(undated.Select(e => new Row { Title = e.Item.Title, Dot = e.Dot }));
                    result.Add(section);
                }
            }
            return result;
        }

        static void AddOverdue(List<Section> result, List<Entry> dated, DateTime today)
        {
            var late = dated.Where(e => e.Item.Task && e.Item.LastDay < today).OrderByDescending(e => e.Item.LastDay).ThenBy(e => e.Order).ToList();
            if (late.Count == 0) return;
            var section = new Section { Title = "기한 지남", Color = Theme.Warn };
            section.Rows.AddRange(late.Select(e => new Row { Title = e.Item.Title, Dot = e.Dot, Time = Short(e.Item.LastDay, today) }));
            result.Add(section);
        }

        static string Short(DateTime d, DateTime today)
        {
            return d.Year == today.Year || (today - d).TotalDays < 180 ? d.Month + "/" + d.Day : "'" + (d.Year % 100).ToString("00") + "/" + d.Month;
        }

        /// <summary>하루 안의 순서: 종일 일정 → 시각 없는 할 일 → 시각 있는 것</summary>
        static int Rank(Item x, DateTime day)
        {
            if (!x.AllDay && (x.Start.Value.Date == day || x.LastDay == day)) return 2;
            return x.Task ? 1 : 0;
        }

        static Row ToRow(Entry e, DateTime day, DateTime now)
        {
            var x = e.Item;
            var row = new Row { Title = x.Title, Dot = e.Dot };
            if (x.AllDay) row.Time = x.Task ? "" : "종일";
            else if (x.Start.Value.Date == day) row.Time = x.Start.Value.ToString("HH:mm");
            else if (x.LastDay == day) row.Time = "~" + x.End.Value.ToString("HH:mm");
            else row.Time = "종일";

            // 며칠짜리만 끝나는 날을 적는다. 밤늦게 시작해 자정을 조금 넘기는 일정은 그냥 둔다
            if (x.LastDay > day && (x.AllDay || x.End - x.Start >= TimeSpan.FromDays(1))) row.Title += " (~" + x.LastDay.Month + "/" + x.LastDay.Day + ")";
            row.Faded = !x.Task && !x.AllDay && (x.End ?? x.Start.Value) <= now && x.Start.Value < now;
            return row;
        }
    }
}
