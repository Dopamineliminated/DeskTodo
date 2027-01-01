"""가짜 서버(mock.py 8099 2027-01-01)에 붙여 노션, 구글 할 일, 캘린더를 제대로 받아 오는지 본다."""
import json
import urllib.request

from wine import Report, check

SERVER = "http://127.0.0.1:8099"
report = Report()
expect = report.expect


def uid(n):
    return "00000000-0000-4000-8000-%012x" % n


def fetch(*args, server=SERVER):
    return json.loads(check("fetch", server, "2027-01-01", *args))


def notion(*args, token="ntn_good", **more):
    return fetch("token=" + token, *args, **more)


def items(feed):
    return sorted((i["t"], i["s"], i["e"], i["k"], i["a"]) for i in feed["items"])


def task(title, start=None, end=None, allday=True, is_task=True):
    def full(d):
        return d if d is None or "T" in d else d + "T00:00:00"

    return title, full(start), full(end), is_task, allday


# ---------- 노션 데이터베이스 ----------

r = notion(*["db=" + uid(n) for n in (1, 2, 3, 4)])
expect("이름을 노션에서 다시 읽음", [f["name"] for f in r], ["할 일 📌", "장보기", "공연 일정", "과제"])
expect("오류 없음", [f["error"] for f in r], [None] * 4)
expect(
    "상태 속성 + 마감일",
    items(r[0]),
    sorted(
        [
            task("보고서 초안 보내기", "2027-01-01"),
            task("도서관 책 반납", "2026-12-29"),
            task("치과 예약 전화", "2027-01-02T14:30:00", allday=False),
            task("여행 짐 싸기", "2026-12-31", "2027-01-04"),
            task("날짜 없는 일"),
            task("(제목 없음)", "2027-01-05"),
        ]
    ),
)
expect("체크박스만 있는 표", items(r[1]), [task("우유"), task("커피 원두")])
expect(
    "완료 개념이 없는 일정표",
    items(r[2]),
    sorted(
        [
            task("콘서트", "2027-01-06T19:00:00", "2027-01-06T21:30:00", allday=False, is_task=False),
            task("전시회", "2026-12-27", "2027-01-05", is_task=False),
            task("지난 공연", "2026-12-22", is_task=False),
        ]
    ),
)
expect("선택 속성(완료/미완료)", items(r[3]), sorted([task("수학 3장", "2027-01-03"), task("과학 실험", "2027-01-04")]))
r = notion("db=" + uid(5))
expect("큰 표: 여러 쪽", (len(r[0]["items"]), r[0]["error"]), (250, None))

# ---------- 노션 페이지 ----------

r = notion("page=https://www.notion.so/ws/x-" + uid(900).replace("-", ""))
chores = ["방 청소", "책상 정리", "토글 속 할 일", "동기화 블록 속", "우유", "커피 원두"]
expect("페이지 체크박스", (r[0]["name"], items(r[0])), ("집안일", sorted([task(t) for t in chores] + [task("택배 보내기", "2027-01-02")])))
r = notion("page=" + uid(903))
expect("체크박스 없는 페이지는 글을 한 줄씩", (r[0]["name"], [i["t"] for i in r[0]["items"]]), ("주말 메모", ["커튼 길이 재기", "전등 바꾸기", "색상 고르기", "예약하기"]))
expect("글에 적힌 @날짜", r[0]["items"][-1]["s"], "2027-01-03T00:00:00")
r = notion("page=" + uid(902))
expect("다 체크한 페이지는 비어 있음", (r[0]["name"], r[0]["items"], r[0]["error"]), ("이사 준비", [], None))
r = notion("page=" + uid(904))
expect("빈 페이지", (r[0]["name"], r[0]["items"], r[0]["error"]), ("제목 없는 페이지", [], None))
r = notion("page=" + uid(906))
expect("긴 페이지도 끝까지", len(r[0]["items"]), 450)
r = notion("page=https://www.notion.so/ws/" + uid(801).replace("-", "") + "?v=" + "a" * 32)
expect("데이터베이스 링크", (r[0]["name"], len(r[0]["items"])), ("할 일 📌", 6))

# ---------- 오류 ----------

r = notion("page=https://www.notion.so/ws/" + "9" * 32)
expect("권한 없는 페이지", r[0]["error"], "연결이 추가되지 않은 페이지")
r = notion("db=" + uid(1), token="ntn_old")
expect("만료된 토큰", (r[0]["error"], r[0]["name"]), ("토큰이 틀렸거나 만료됨", "이전 이름"))
r = notion("db=" + uid(1), server="http://127.0.0.1:8098")
expect("서버에 못 닿음", r[0]["error"], "인터넷 연결 안 됨")

# ---------- 설정 창의 목록 ----------

found = json.loads(check("list", SERVER, "ntn_good"))
expect(
    "목록에 데이터베이스와 페이지가 모두",
    [("페이지 " if f["page"] else "표 ") + f["name"] for f in found],
    ["표 할 일 📌", "표 장보기", "표 공연 일정", "표 과제", "표 큰 표"]
    + ["페이지 집안일", "페이지 이사 준비", "페이지 주말 메모", "페이지 제목 없는 페이지", "페이지 읽을 책", "페이지 여행 사진 모음"],
)
expect("미리 체크할 것은 이름이 할 일 같은 것만", [f["name"] for f in found if f["todo"]], ["할 일 📌", "주말 메모"])
expect(
    "이전 버전 설정 이어받기",
    check("migrate").strip(),
    "ntn_good 3 | a 데이터베이스: 표 | 01234567-89ab-cdef-0123-456789abcdef 페이지: 노션 페이지",
)

# ---------- 구글 ----------

r = fetch("tasks=" + SERVER + "/tasks/exec")
expect("구글 할 일 목록 이름", [f["name"] for f in r], ["내 할 일 목록", "긴 목록", "빈 목록"])
expect("구글 할 일 내용", items(r[0]), sorted([task("엄마 선물 고르기", "2027-01-01"), task("헬스장 등록"), task("세금 신고서", "2027-01-04")]))
r = fetch("tasks=" + SERVER + "/login/exec")
expect("로그인 화면이 돌아옴", r[0]["error"], "스크립트 배포 설정 확인 필요 (액세스 권한: 모든 사용자)")
calendar = SERVER + "/calendar/ical/me%40example.com/private-x/personal/basic.ics"
r = fetch("cal=" + calendar, "cal=" + calendar.replace("personal", "nope"), "cal=" + SERVER + "/login/exec", "cal=안녕")
expect(
    "캘린더 이름과 오류",
    [(f["name"], f["error"]) for f in r],
    [
        ("개인", None),
        ("me@example.com", "열 수 없는 주소 (비공개 iCal 주소인지 확인)"),
        ("캘린더", "iCal 주소가 아님 (.ics로 끝나는 주소 필요)"),
        ("캘린더", "주소 형식이 아님"),
    ],
)
expect("반복 일정 포함", len([i for i in r[0]["items"] if i["t"] == "영어 스터디"]), 8)  # 1월의 월·수요일은 8번

# ---------- 요청 ----------

r = notion("db=" + uid(1), "db=" + uid(2), "hide=notion:" + uid(1))
expect("꺼 둔 것은 안 받아 옴", [len(f["items"]) for f in r], [0, 2])
log = json.load(urllib.request.urlopen(SERVER + "/log"))
expect("쓰기 요청 없음", [l for l in log if not l.startswith("GET") and "/v1/search" not in l and "/query" not in l], [])
report.finish()
