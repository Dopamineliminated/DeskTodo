"""무작위로 만든 반복 일정을 풀어서 python-dateutil + zoneinfo의 결과와 견준다.

    python3 tests/test_ics.py [난수 씨앗] [캘린더 수]
"""
import json
import random
import sys
from datetime import datetime, timedelta
from zoneinfo import ZoneInfo

from dateutil.rrule import DAILY, FR, MO, MONTHLY, SA, SU, TH, TU, WE, WEEKLY, YEARLY, rrule

from wine import check, path

SEED = int(sys.argv[1]) if len(sys.argv) > 1 else 1
COUNT = int(sys.argv[2]) if len(sys.argv) > 2 else 2500
rnd = random.Random(SEED)
KST, UTC = ZoneInfo("Asia/Seoul"), ZoneInfo("UTC")
FREQ = {"DAILY": DAILY, "WEEKLY": WEEKLY, "MONTHLY": MONTHLY, "YEARLY": YEARLY}
DAYS = [MO, TU, WE, TH, FR, SA, SU]
NAMES = ["MO", "TU", "WE", "TH", "FR", "SA", "SU"]


def part(kind, offset_from, offset_to, start, rule=None):
    lines = [f"BEGIN:{kind}", f"TZOFFSETFROM:{offset_from}", f"TZOFFSETTO:{offset_to}", f"DTSTART:{start}"]
    return lines + ([f"RRULE:FREQ=YEARLY;{rule}"] if rule else []) + [f"END:{kind}"]


ZONES = {
    "Asia/Seoul": part("STANDARD", "+0900", "+0900", "19700101T000000"),
    "America/New_York": part("DAYLIGHT", "-0500", "-0400", "19700308T020000", "BYMONTH=3;BYDAY=2SU")
    + part("STANDARD", "-0400", "-0500", "19701101T020000", "BYMONTH=11;BYDAY=1SU"),
    "Europe/London": part("DAYLIGHT", "+0000", "+0100", "19700329T010000", "BYMONTH=3;BYDAY=-1SU")
    + part("STANDARD", "+0100", "+0000", "19701025T020000", "BYMONTH=10;BYDAY=-1SU"),
    "Australia/Sydney": part("STANDARD", "+1100", "+1000", "19700405T030000", "BYMONTH=4;BYDAY=1SU")
    + part("DAYLIGHT", "+1000", "+1100", "19701004T020000", "BYMONTH=10;BYDAY=1SU"),
}


def random_rule():
    """dateutil에 넘길 값과 RRULE 글자를 함께 만든다."""
    freq = rnd.choice(list(FREQ))
    args, text = {"interval": rnd.choice([1, 1, 1, 2, 3, 4])}, [f"FREQ={freq}"]
    if args["interval"] > 1:
        text.append(f"INTERVAL={args['interval']}")

    def weekdays(few, many):
        chosen = rnd.sample(range(7), rnd.randint(few, many))
        args["byweekday"] = [DAYS[i] for i in chosen]
        text.append("BYDAY=" + ",".join(NAMES[i] for i in chosen))

    def nth(numbers):
        i, n = rnd.randrange(7), rnd.choice(numbers)
        args["byweekday"] = [DAYS[i](n)]
        text.append(f"BYDAY={n}{NAMES[i]}")

    def numbers(key, name, chosen):
        args[key] = chosen
        text.append(name + "=" + ",".join(map(str, chosen)))

    dice = rnd.random()
    if freq == "DAILY":
        if dice < 0.2:
            weekdays(2, 5)
    elif freq == "WEEKLY":
        if dice < 0.7:
            weekdays(1, 4)
        if rnd.random() < 0.5:
            first = rnd.choice([0, 6])
            args["wkst"] = DAYS[first]
            text.append("WKST=" + NAMES[first])
    elif freq == "MONTHLY":
        if dice < 0.3:
            numbers("bymonthday", "BYMONTHDAY", rnd.sample([1, 5, 15, 28, 29, 30, 31, -1, -2], rnd.randint(1, 3)))
        elif dice < 0.6:
            nth([1, 2, 3, 4, 5, -1, -2])
        elif dice < 0.75:
            args["byweekday"] = DAYS[:5]
            args["bysetpos"] = rnd.choice([1, -1, 2, -2])
            text += ["BYDAY=MO,TU,WE,TH,FR", f"BYSETPOS={args['bysetpos']}"]
    else:
        if dice < 0.25:
            numbers("bymonth", "BYMONTH", rnd.sample(range(1, 13), rnd.randint(1, 3)))
        elif dice < 0.5:
            numbers("bymonth", "BYMONTH", [rnd.randint(1, 12)])
            nth([1, 2, 3, 4, -1])
        elif dice < 0.6:
            nth([1, 10, 20, 52, -1, -10])
        elif dice < 0.7:
            numbers("byyearday", "BYYEARDAY", rnd.sample([1, 60, 100, 200, 365, 366, -1, -100], 2))
    return freq, args, text


def compact(t):
    return t.strftime("%Y%m%dT%H%M%S")


def case():
    """캘린더 하나와, 그 안에서 나와야 하는 일정들"""
    begin = datetime(2026, 1, 1) + timedelta(days=rnd.randrange(0, 720))
    end = begin + timedelta(days=31)
    allday = rnd.random() < 0.3
    zone = rnd.choice(list(ZONES) + ["Asia/Seoul", "Z", None])
    start = datetime(2026, 1, 1) + timedelta(days=rnd.randrange(-2500, 700))
    if allday:
        length = timedelta(days=rnd.choice([1, 1, 1, 2, 5, 12]))
    else:
        start += timedelta(minutes=rnd.randrange(0, 1440, rnd.choice([5, 30])))
        length = timedelta(minutes=rnd.choice([0, 30, 60, 60, 90, 240, 1500, 4320]))
    expected = []

    def utc(wall):
        z = UTC if zone == "Z" else KST if zone is None else ZoneInfo(zone)
        return wall.replace(tzinfo=z).astimezone(UTC).replace(tzinfo=None)

    def prop(name, wall):
        if allday:
            return f"{name};VALUE=DATE:{wall:%Y%m%d}"
        if zone in ("Z", None):
            return f"{name}:{compact(wall)}" + (zone or "")
        return f"{name};TZID={zone}:{compact(wall)}"

    def add(wall, duration, title):
        a = wall if allday else utc(wall).replace(tzinfo=UTC).astimezone(KST).replace(tzinfo=None)
        b = a + duration
        if a < end and (b > begin or (not duration and a >= begin)):
            expected.append([a.isoformat(), b.isoformat(), title])

    def elapsed(first, last):  # 서머타임이 바뀌는 날에는 벽시계 차이와 실제 길이가 다르다
        return last - first if allday else max(timedelta(0), utc(last) - utc(first))

    rule, starts = None, [start]
    if rnd.random() < 0.85:
        while True:
            freq, args, text = random_rule()
            first = next(iter(rrule(FREQ[freq], dtstart=start, **args)), None)
            if first and first.year < 2029:
                start = first
                break
        if rnd.random() < 0.3:
            args["count"] = rnd.choice([1, 2, 5, 20, 100, 400])
            text.append(f"COUNT={args['count']}")
        starts = []
        for t in rrule(FREQ[freq], dtstart=start, **args):
            if t > end + timedelta(days=40):
                break
            starts.append(t)
        if "count" not in args and rnd.random() < 0.4 and starts:
            until = rnd.choice(starts[-60:])
            if allday:
                text.append(f"UNTIL={until:%Y%m%d}")
                starts = [t for t in starts if t <= until]
            else:
                until = utc(until) + timedelta(minutes=rnd.choice([0, 0, -1, 600]))
                text.append(f"UNTIL={compact(until)}Z")
                starts = [t for t in starts if utc(t) <= until]
        rule = ";".join(text)

    main = ["BEGIN:VEVENT", prop("DTSTART", start)]
    duration = elapsed(start, start + length)
    if not allday and rnd.random() < 0.15:
        main.append("DURATION:PT%dM" % (duration.total_seconds() // 60))
    elif not (allday and length == timedelta(days=1) and rnd.random() < 0.3):  # 하루짜리는 끝을 안 적기도 한다
        main.append(prop("DTEND", start + length))
    main += ["UID:u1@google.com", "SUMMARY:기본"]
    if rule:
        main.append("RRULE:" + rule)

    # 반복 중에서 몇 번은 지우거나 다른 시각으로 옮긴다
    gone, moved = set(), []
    near = [t for t in starts if begin - timedelta(days=20) < t < end + timedelta(days=5)] if rule else []
    for t in rnd.sample(near, min(len(near), rnd.choice([0, 0, 1, 2, 3]))):
        main.append("EXDATE:" + compact(utc(t)) + "Z" if not allday and rnd.random() < 0.2 else prop("EXDATE", t))
        gone.add(t)
    near = [t for t in near if t not in gone]
    for n, t in enumerate(rnd.sample(near, min(len(near), rnd.choice([0, 0, 1, 2])))):
        gone.add(t)
        cancelled = rnd.random() < 0.3
        to = t + (timedelta(days=rnd.randint(-9, 9)) if allday else timedelta(minutes=rnd.randint(-4000, 4000)))
        after = to + (timedelta(days=rnd.choice([1, 3])) if allday else timedelta(minutes=45))
        moved += ["BEGIN:VEVENT", prop("DTSTART", to), prop("DTEND", after), "UID:u1@google.com", prop("RECURRENCE-ID", t)]
        moved += [f"SUMMARY:옮김{n}", "STATUS:" + ("CANCELLED" if cancelled else "CONFIRMED"), "END:VEVENT"]
        if not cancelled:
            add(to, elapsed(to, after), f"옮김{n}")
    main += ["BEGIN:VALARM", "ACTION:DISPLAY", "TRIGGER:-P0DT0H10M0S", "DESCRIPTION:알림", "END:VALARM", "END:VEVENT"]
    for t in starts:
        if t not in gone:
            add(t, duration, "기본")

    lines = ["BEGIN:VCALENDAR", "PRODID:-//Google Inc//Google Calendar 70.9054//EN", "X-WR-CALNAME:시험"]
    if zone in ZONES and not allday:
        lines += ["BEGIN:VTIMEZONE", "TZID:" + zone, *ZONES[zone], "END:VTIMEZONE"]
    lines += main + moved if rnd.random() < 0.5 else moved + main
    text = "\r\n".join(lines + ["END:VCALENDAR", ""])
    return {"text": text, "from": begin.isoformat(), "to": end.isoformat(), "owner": None}, sorted(expected)


cases = [case() for _ in range(COUNT)]
with open(path("ics_in"), "w", encoding="utf-8") as f:
    f.write("\n".join(json.dumps(c, ensure_ascii=False) for c, _ in cases))
check("ics", "@ics_in", "@ics_out")
with open(path("ics_out"), encoding="utf-8") as f:
    results = [json.loads(line) for line in f]

wrong = total = 0
for (calendar, expected), result in zip(cases, results, strict=True):
    got = sorted([i["s"], i["e"], i["t"]] for i in result.get("items", []))
    total += len(expected)
    if got == expected and "error" not in result:
        continue
    wrong += 1
    if wrong <= 3:
        print(calendar["text"], "\n기대", expected[:8], len(expected), "\n결과", result.get("error"), got[:8], len(got))
print("실패" if wrong else "통과", f"씨앗 {SEED}: 캘린더 {COUNT}개, 일정 {total}개, 다른 것 {wrong}개")
sys.exit(wrong > 0)
