"""가짜 노션·구글 서버. 요청 형식이 공식 문서와 다르면 진짜 서버처럼 거절한다.

    python3 tests/mock.py 포트 [기준 날짜]
"""
import json
import os
import re
import sys
from datetime import date, timedelta
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import parse_qs, urlparse

import calendars

TODAY = date.fromisoformat(sys.argv[2]) if len(sys.argv) > 2 else date.today()
TOKEN = "ntn_good"
ICS = calendars.make(TODAY)
LOG = []
throttled = False  # 첫 조회는 한 번 429로 돌려보낸다


def uid(n):
    return "00000000-0000-4000-8000-%012x" % n


def day(n):
    return (TODAY + timedelta(days=n)).isoformat()


def rich(text):
    return [{"type": "text", "text": {"content": text}, "plain_text": text}] if text else []


# ---------- 데이터베이스 ----------


def prop(name, kind, **detail):
    return {"id": name[:2], "name": name, "type": kind, kind: detail}


STATUS = prop(
    "상태",
    "status",
    options=[{"id": "o1", "name": "시작 전"}, {"id": "o2", "name": "진행 중"}, {"id": "o3", "name": "완료"}, {"id": "o4", "name": "보류함"}],
    groups=[
        {"id": "g1", "name": "할 일", "option_ids": ["o1"]},
        {"id": "g2", "name": "진행 중", "option_ids": ["o2"]},
        {"id": "g3", "name": "완료", "option_ids": ["o3", "o4"]},
    ],
)


def database(n, title, props, names, rows):
    """rows: 속성 값을 names 순서대로 적은 것"""
    table = [{"n": n * 1000 + i, "v": dict(zip(names, values))} for i, values in enumerate(rows, 1)]
    return {"id": uid(n), "title": title, "props": {p["name"]: p for p in props}, "rows": table}


DATABASES = [
    database(
        1,
        "할 일 📌",
        [prop("이름", "title"), STATUS, prop("마감일", "date"), prop("완료일", "date"), prop("담당자", "people")],
        ["이름", "상태", "마감일"],
        [
            ("보고서 초안 보내기", "진행 중", (day(0), None)),
            ("끝낸 일", "완료", (day(0), None)),
            ("보류한 일", "보류함", (day(1), None)),
            ("도서관 책 반납", "시작 전", (day(-3), None)),
            ("치과 예약 전화", "시작 전", (day(1) + "T14:30:00.000+09:00", None)),
            ("여행 짐 싸기", "시작 전", (day(-1), day(2))),
            ("날짜 없는 일", "시작 전", None),
            ("", "시작 전", None),
            ("먼 훗날", "시작 전", (day(60), None)),
            ("", "시작 전", (day(4), None)),
        ],
    ),
    database(
        2,
        "장보기",
        [prop("Name", "title"), prop("체크", "checkbox")],
        ["Name", "체크"],
        [("우유", False), ("계란", True), ("커피 원두", False)],
    ),
    database(
        3,
        "공연 일정",
        [prop("제목", "title"), prop("날짜", "date"), prop("중요", "checkbox")],
        ["제목", "날짜"],
        [
            ("콘서트", (day(5) + "T19:00:00.000+09:00", day(5) + "T21:30:00.000+09:00")),
            ("지난 공연", (day(-10), None)),
            ("전시회", (day(-5), day(3))),
        ],
    ),
    database(
        4,
        "과제",
        [
            prop("과제명", "title"),
            prop("진행", "select", options=[{"id": "a", "name": "미완료"}, {"id": "b", "name": "완료"}]),
            prop("제출 기한", "date"),
            prop("생성일", "date"),
        ],
        ["과제명", "진행", "제출 기한", "생성일"],
        [
            ("수학 3장", "미완료", (day(2), None), (day(-9), None)),
            ("영어 에세이", "완료", (day(2), None), None),
            ("과학 실험", None, (day(3), None), None),
        ],
    ),
    database(
        5,
        "큰 표",
        [prop("이름", "title"), prop("완료", "checkbox"), prop("날짜", "date")],
        ["이름", "완료", "날짜"],
        [(f"일 {i}", i % 2 == 0, (day(i % 20), None)) for i in range(500)],
    ),
]


def row_page(db, row):
    props = {}
    for name, p in db["props"].items():
        value, kind = row["v"].get(name), p["type"]
        if kind == "title":
            value = rich(value)
        elif kind == "checkbox":
            value = bool(value)
        elif kind == "date":
            value = {"start": value[0], "end": value[1], "time_zone": None} if value else None
        elif kind in ("status", "select"):
            value = {"name": value} if value else None
        else:
            value = []
        props[name] = {"id": p["id"], "type": kind, kind: value}
    parent = {"type": "data_source_id", "data_source_id": db["id"]}
    return {"object": "page", "id": uid(row["n"]), "in_trash": False, "parent": parent, "properties": props}


# ---------- 페이지 ----------


def block(n, kind, text="", children=False, **detail):
    if kind in ("to_do", "toggle", "paragraph", "heading_2", "bulleted_list_item", "numbered_list_item"):
        detail["rich_text"] = text if isinstance(text, list) else rich(text)
    return {"id": uid(n), "type": kind, "has_children": children, kind: detail}


def todo(n, text, checked=False, children=False):
    return block(n, "to_do", text, children, checked=checked)


def with_date(text, n):
    return rich(text) + [{"type": "mention", "mention": {"type": "date", "date": {"start": day(n), "end": None}}, "plain_text": day(n)}]


TOP = {"type": "workspace", "workspace": True}
TRASHED = 905
PAGES = [
    (901, "여행 사진 모음", {"type": "page_id", "page_id": uid(900)}),
    (900, "집안일", TOP),
    (902, "이사 준비", TOP),
    (903, "주말 메모", TOP),
    (904, "", TOP),
    (TRASHED, "휴지통에 있는 것", TOP),
    (906, "읽을 책", TOP),
]
BLOCKS = {
    900: [
        todo(910, "방 청소", children=True),
        todo(911, "빨래", checked=True),
        todo(912, with_date("택배 보내기 ", 1)),
        block(913, "toggle", "접어 둔 것", children=True),
        block(914, "child_page", children=True, title="다른 페이지"),
        block(915, "synced_block", children=True, synced_from={"block_id": uid(950)}),
        block(802, "child_database", title="장보기"),
        block(899, "child_database", title="링크된 보기"),
    ],
    910: [todo(920, "책상 정리")],
    913: [todo(921, "토글 속 할 일")],
    914: [todo(922, "나오면 안 됨")],
    950: [todo(923, "동기화 블록 속")],
    902: [todo(940, "다 끝낸 것", checked=True), block(941, "paragraph", "체크박스가 있는 페이지의 글은 안 나와야 함")],
    903: [
        block(930, "heading_2", "제목은 빼기"),
        block(931, "paragraph", "커튼 길이 재기"),
        block(932, "paragraph"),
        block(933, "bulleted_list_item", "전등 바꾸기", children=True),
        block(934, "numbered_list_item", with_date("예약하기 ", 2)),
        block(935, "image"),
        block(936, "divider"),
    ],
    933: [block(937, "bulleted_list_item", "색상 고르기")],
    904: [],
    906: [todo(20000 + i, f"책 {i + 1}") for i in range(450)],
}


def page(n, title, parent):
    props = {"title": {"id": "title", "type": "title", "title": rich(title)}}
    return {"object": "page", "id": uid(n), "in_trash": n == TRASHED, "parent": parent, "properties": props}


# ---------- 조회 조건 ----------


class Rejected(Exception):
    pass


def need(ok, why):
    if not ok:
        raise Rejected(why)


def matches(db, row, f):
    if "and" in f:
        return all(matches(db, row, x) for x in f["and"])
    need(set(f) <= {"property", "checkbox", "status", "select", "date"}, f"모르는 키 {f}")
    p = db["props"].get(f["property"])
    need(p, "없는 속성 " + f["property"])
    kind, value = p["type"], row["v"].get(f["property"])
    need(kind in f, "속성 종류가 다름 " + f["property"])
    ((op, want),) = f[kind].items()
    if kind == "checkbox":
        need(op == "equals" and isinstance(want, bool), "checkbox")
        return bool(value) == want
    if kind in ("status", "select"):
        need(op == "does_not_equal" and want in [o["name"] for o in p[kind]["options"]], kind)
        return value != want
    if op == "is_empty":
        need(want is True, "is_empty")
        return value is None
    need(op in ("on_or_before", "on_or_after") and re.fullmatch(r"\d{4}-\d\d-\d\d", want), "date")
    if value is None:
        return False
    return value[0][:10] <= want if op == "on_or_before" else value[0][:10] >= want


def query(db, body):
    rows = [r for r in db["rows"] if "filter" not in body or matches(db, r, body["filter"])]
    for sort in body.get("sorts", []):
        need(sort["direction"] == "descending", "direction")
        if "timestamp" in sort:
            rows.sort(key=lambda r: r["n"], reverse=True)
        else:
            need(db["props"][sort["property"]]["type"] == "date", "sort")
            rows.sort(key=lambda r: (r["v"].get(sort["property"]) or ("",))[0], reverse=True)
    return [row_page(db, r) for r in rows]


def search(body):
    kind = (body.get("filter") or {}).get("value")
    need(kind in ("data_source", "page") and body["filter"].get("property") == "object", "filter")
    need(body.get("sort") == {"timestamp": "last_edited_time", "direction": "descending"}, "sort")
    if kind == "data_source":
        return [{"object": kind, "id": d["id"], "title": rich(d["title"]), "in_trash": False, "properties": d["props"]} for d in DATABASES]
    # 진짜 노션처럼 데이터베이스의 줄, 최상위 페이지, 하위 페이지가 섞여 나온다
    rows, own = [row_page(d, r) for d in DATABASES for r in d["rows"]], [page(*p) for p in PAGES]
    return own[:2] + rows[:150] + own[2:] + rows[150:]


# ---------- 서버 ----------


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *args):
        pass

    def send(self, code, body, kind="application/json", **headers):
        if not isinstance(body, str):
            body = json.dumps(body, ensure_ascii=False)
        data = body.encode()
        self.send_response(code)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(data)))
        for name, value in headers.items():
            self.send_header(name.replace("_", "-"), value)
        self.end_headers()
        self.wfile.write(data)

    def error(self, code, kind, message="", **headers):
        self.send(code, {"object": "error", "status": code, "code": kind, "message": message}, **headers)

    def allowed(self):
        if self.headers.get("Notion-Version") != "2026-03-11":
            self.error(400, "missing_version")
        elif self.headers.get("Authorization") != "Bearer " + TOKEN:
            self.error(401, "unauthorized")
        else:
            return True

    def paged(self, items, cursor, size):
        if not 1 <= size <= 100:
            return self.error(400, "validation_error")
        start = int(cursor or 0)
        more = start + size < len(items)
        self.send(200, {"object": "list", "results": items[start : start + size], "has_more": more, "next_cursor": str(start + size) if more else None})

    def do_GET(self):
        url = urlparse(self.path)
        args = {k: v[0] for k, v in parse_qs(url.query).items()}
        LOG.append("GET " + self.path)
        if url.path == "/log":
            return self.send(200, LOG)
        if url.path.startswith("/calendar/ical/"):
            name = url.path.split("/")[-2]
            if name in ICS:
                return self.send(200, ICS[name], "text/calendar; charset=UTF-8")
            return self.send(404, "<html>404</html>", "text/html")
        if url.path == "/tasks/exec":  # Apps Script는 다른 주소로 한 번 넘긴 뒤에 답한다
            return self.send(302, "", "text/html", Location=f"http://{self.headers['Host']}/echo?{url.query}")
        if url.path == "/echo":
            name = "tasks.json" if args.get("key") == "k1" else "tasks_bad.json"
            with open(os.path.join(os.environ["WORK"], name), encoding="utf-8") as f:
                return self.send(200, f.read())
        if url.path == "/login/exec":
            return self.send(200, "<!DOCTYPE html><html>로그인</html>", "text/html")

        if not self.allowed():
            return
        m = re.fullmatch(r"/v1/(\w+)/([0-9a-f-]{36})(/children)?", url.path)
        if not m:
            return self.error(400, "invalid_request_url")
        kind, wanted = m.group(1), m.group(2)
        if kind == "data_sources":
            for d in DATABASES:
                if d["id"] == wanted:
                    return self.send(200, {"object": "data_source", "id": wanted, "title": rich(d["title"]), "properties": d["props"]})
        if kind == "databases":
            for n, d in enumerate(DATABASES, 1):
                if uid(800 + n) == wanted:
                    return self.send(200, {"object": "database", "id": wanted, "data_sources": [{"id": d["id"], "name": d["title"]}]})
        if kind == "pages":
            for p in PAGES:
                if uid(p[0]) == wanted:
                    return self.send(200, page(*p))
        if kind == "blocks" and m.group(3):
            for n, blocks in BLOCKS.items():
                if uid(n) == wanted:
                    return self.paged(blocks, args.get("start_cursor"), int(args.get("page_size", 100)))
        self.error(404, "object_not_found")

    def do_POST(self):
        global throttled
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        LOG.append("POST " + self.path)
        if not self.allowed():
            return
        try:
            if self.path == "/v1/search":
                size = body["page_size"] if body["filter"]["value"] == "page" else min(2, body["page_size"])
                return self.paged(search(body), body.get("start_cursor"), size)
            m = re.fullmatch(r"/v1/data_sources/([0-9a-f-]{36})/query", self.path)
            for d in DATABASES:
                if m and d["id"] == m.group(1):
                    if not throttled:
                        throttled = True
                        return self.error(429, "rate_limited", Retry_After="1")
                    return self.paged(query(d, body), body.get("start_cursor"), body.get("page_size", 100))
        except (Rejected, KeyError) as e:
            return self.error(400, "validation_error", str(e))
        self.error(404, "object_not_found")


ThreadingHTTPServer(("127.0.0.1", int(sys.argv[1])), Handler).serve_forever()
