"""구글 캘린더가 주는 것과 같은 모양의 iCal 파일을 만든다."""
from datetime import timedelta

ZONE = "TZID=Asia/Seoul"
HEAD = """BEGIN:VCALENDAR
PRODID:-//Google Inc//Google Calendar 70.9054//EN
VERSION:2.0
X-WR-CALNAME:{name}
X-WR-TIMEZONE:Asia/Seoul
BEGIN:VTIMEZONE
TZID:Asia/Seoul
BEGIN:STANDARD
TZOFFSETFROM:+0900
TZOFFSETTO:+0900
TZNAME:GMT+9
DTSTART:19700101T000000
END:STANDARD
END:VTIMEZONE
"""


def make(today):
    def day(n):
        return f"{today + timedelta(days=n):%Y%m%d}"

    def timed(n, start, end, title, *more):
        return event(f"DTSTART;{ZONE}:{day(n)}T{start}00", f"DTEND;{ZONE}:{day(n)}T{end}00", *more, title=title)

    def allday(first, after, title):
        return event(f"DTSTART;VALUE=DATE:{day(first)}", f"DTEND;VALUE=DATE:{day(after)}", title=title)

    def event(*lines, title):
        event.count += 1
        return "\n".join(["BEGIN:VEVENT", *lines, f"UID:e{event.count}", "SUMMARY:" + title, "END:VEVENT", ""])

    event.count = 0
    monday = -today.weekday() - 700  # 오래전에 시작해 지금도 되풀이되는 일정
    personal = [
        timed(0, "0900", "1000", "아침 운동"),
        timed(0, "2100", "2230", "동생이랑 저녁 통화"),
        allday(0, 1, "신정"),
        timed(monday, "1900", "2000", "영어 스터디", "RRULE:FREQ=WEEKLY;BYDAY=MO,WE"),
        allday(2, 5, "부산 여행"),
        timed(3, "1500", "1600", "치과 정기 검진 받고 오는 길에 약국 들러서 처방약 찾고 은행 업무까지 보기 (신분증 꼭 챙기기, 주차는 뒤쪽 건물)"),
    ]
    work = [timed(0, "1400", "1500", "주간 회의"), timed(4, "1030", "1130", "기획안 리뷰 🎉")]
    return {"personal": finish("개인", personal), "work": finish("업무", work)}


def finish(name, events):
    return (HEAD.format(name=name) + "".join(events) + "END:VCALENDAR\n").replace("\n", "\r\n")
