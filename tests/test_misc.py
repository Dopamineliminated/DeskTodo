"""JSON 도구, 깨진 iCal, 노션 링크에서 ID 꺼내기"""
import json
import random

from wine import Report, check, path

rnd = random.Random(7)
report = Report()
expect = report.expect


def write(name, text):
    with open(path(name), "w", encoding="utf-8") as f:
        f.write(text)


def lines(name):
    with open(path(name), encoding="utf-8", newline="\n") as f:
        return [l for l in f.read().replace("\r\n", "\n").split("\n") if l]


# ---------- JSON ----------


def value(depth=0):
    kind = rnd.randrange(8 if depth < 4 else 6)
    if kind == 0:
        return None
    if kind == 1:
        return rnd.choice([True, False])
    if kind == 2:
        return rnd.randint(-(10**9), 10**9)
    if kind == 3:
        return round(rnd.uniform(-1e5, 1e5), 6)
    if kind in (4, 5):
        letters = ["가", "나", "a", '"', "\\", "\n", "\t", "/", "😀", "\u0001", " ", "é", "\u2028"]
        return "".join(rnd.choice(letters) for _ in range(rnd.randrange(0, 12)))
    if kind == 6:
        return [value(depth + 1) for _ in range(rnd.randrange(0, 5))]
    return {f"k{i}" + rnd.choice(["", "한글", '"']): value(depth + 1) for i in range(rnd.randrange(0, 5))}


def same(a, b):
    if isinstance(a, bool) or isinstance(b, bool) or a is None or b is None:
        return a is b
    if isinstance(a, (int, float)) and isinstance(b, (int, float)):
        return abs(a - b) <= 1e-9 * max(1, abs(a))
    if isinstance(a, list):
        return isinstance(b, list) and len(a) == len(b) and all(map(same, a, b))
    if isinstance(a, dict):
        return isinstance(b, dict) and a.keys() == b.keys() and all(same(a[k], b[k]) for k in a)
    return a == b


docs = [value() for _ in range(3000)]
write("json_in", "\n".join(json.dumps(d, ensure_ascii=rnd.random() < 0.5) for d in docs))
check("json", "@json_in", "@json_out")
back = [json.loads(l) for l in lines("json_out")]
expect("JSON 3000개를 읽고 다시 쓰기", len(back) == len(docs) and all(map(same, docs, back)))

broken = ["{", "[1,", '{"a" 1}', '"abc', '{"a":1,}', "tru", " ", "[1] x", '"\\u12"', "{1:2}", "[" * 5000]
write("json_in", "\n".join(broken))
check("json", "@json_in", "@json_out")
expect("깨진 JSON 거르기", lines("json_out"), ['"<<bad>>"'] * len(broken))

# ---------- iCal ----------


def ics(text, owner=None, wrap=True):
    if wrap:
        text = "BEGIN:VCALENDAR\n" + text.strip() + "\nEND:VCALENDAR\n"
    write("ics_in", json.dumps({"text": text.replace("\n", "\r\n"), "from": "2027-01-01", "to": "2027-02-01", "owner": owner}, ensure_ascii=False))
    check("ics", "@ics_in", "@ics_out")
    return json.loads(lines("ics_out")[0])


def titles(result):
    return [i["t"] for i in result.get("items", [])]


expect("HTML은 iCal이 아님", "error" in ics("<html><body>로그인</body></html>", wrap=False))

r = ics(
    """
BEGIN:VEVENT
DTSTART:20270105T010000Z
DTEND:20270105T020000Z
SUMMARY:아주 긴 제목이 줄바꿈되어 들어오는 경
 우\\, 쉼표와 \\;세미콜론\\n둘째 줄
END:VEVENT
"""
)
expect("접힌 줄과 이스케이프", titles(r), ["아주 긴 제목이 줄바꿈되어 들어오는 경우, 쉼표와 ;세미콜론 둘째 줄"])
expect("UTC 시각을 한국 시각으로", r["items"][0]["s"], "2027-01-05T10:00:00")

r = ics(
    """
BEGIN:VEVENT
DTSTART:이상한값
SUMMARY:x
END:VEVENT
BEGIN:VEVENT
DTSTART;VALUE=DATE:20270110
SUMMARY:정상
END:VEVENT
BEGIN:VEVENT
DTSTART:20270111T000000Z
RRULE:FREQ=WEEKLY;BYDAY=XX
SUMMARY:규칙오류
END:VEVENT
"""
)
expect("깨진 일정 하나가 전체를 막지 않음", "정상" in titles(r))

invite = """BEGIN:VEVENT
DTSTART:20270105T010000Z
DTEND:20270105T020000Z
SUMMARY:%s
ATTENDEE;CUTYPE=INDIVIDUAL;PARTSTAT=%s;CN="나: 본인; 이름";X-NUM-GUESTS=0:mailto:me@example.com
END:VEVENT
"""
r = ics(invite % ("거절함", "DECLINED") + invite % ("수락함", "ACCEPTED"), "me@example.com")
expect("내가 거절한 초대는 빠짐", titles(r), ["수락함"])

r = ics("BEGIN:VEVENT\nDTSTART;VALUE=DATE:20270104\nEND:VEVENT")
expect("제목 없는 일정", titles(r), ["(제목 없음)"])

r = ics(
    """
BEGIN:VTODO
SUMMARY:우유
DUE;VALUE=DATE:20270107
STATUS:NEEDS-ACTION
END:VTODO
BEGIN:VTODO
SUMMARY:끝난 것
STATUS:COMPLETED
END:VTODO
"""
)
expect("iCal 할 일(VTODO)", [(i["t"], i["k"], i["s"]) for i in r["items"]], [("우유", True, "2027-01-07T00:00:00")])

r = ics("BEGIN:VEVENT\nDTSTART;TZID=Asia/Tokyo:20270105T100000\nDTEND;TZID=Asia/Tokyo:20270105T110000\nSUMMARY:x\nEND:VEVENT")
expect("시간대 정의가 빠진 파일", r["items"][0]["s"], "2027-01-05T10:00:00")

# ---------- 노션 링크 ----------

ID = "0123456789abcdef0123456789abcdef"
DASHED = "01234567-89ab-cdef-0123-456789abcdef"
OTHER = "f" * 32
links = [
    f"https://www.notion.so/ws/My-Todo-{ID}?v={OTHER}&pvs=4",
    f"https://www.notion.so/{ID}",
    f"https://app.notion.com/p/ws/%ED%95%A0-%EC%9D%BC-{ID}",
    DASHED,
    ID.upper(),
    f"https://www.notion.so/ws/{OTHER}?v={OTHER}&p={ID}&pm=s",
    f"https://www.notion.so/Title-{ID}#{OTHER}",
]
expect("노션 링크에서 ID", check("ids", *links, "https://www.notion.so/ws/no-id-here", "안녕").split(), [DASHED] * len(links) + ["-"] * 2)
report.finish()
