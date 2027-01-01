"""스크롤할 때 그림을 밀고 드러난 줄만 그리는데, 그 결과가 처음부터 새로 그린 것과 점 하나까지 같은지 본다.

    python3 tests/test_scroll.py [난수 씨앗]
"""
import json
import random
import sys
from datetime import datetime, timedelta

from PIL import Image, ImageChops

from wine import Report, check, path

WORDS = "회의 자료 정리 빨래 병원 예약 확인 보고서 English text gpqy 운동 장보기 (1/2) 제출 마감 전화 세금 계산".split()
NOW = datetime(2027, 1, 1, 22, 15)
rnd = random.Random(int(sys.argv[1]) if len(sys.argv) > 1 else 1)
report = Report()


def stamp(t):
    return t.strftime("%Y-%m-%dT%H:%M:%S")


def item():
    made = {"t": " ".join(rnd.choice(WORDS) for _ in range(rnd.randint(1, 12))), "k": rnd.random() < 0.6, "a": False}
    kind = rnd.choice(["날짜 없음", "종일", "시각", "시각", "끝이 있음"])
    at = NOW.replace(minute=0) + timedelta(days=rnd.randint(-3, 9), hours=rnd.randint(-12, 12))
    if kind == "종일":
        made.update(a=True, s=stamp(at.replace(hour=0)))
    elif kind != "날짜 없음":
        made["s"] = stamp(at)
        if kind == "끝이 있음":
            made["e"] = stamp(at + timedelta(hours=rnd.randint(1, 30)))
    return made


def shot(spec, name):
    with open(path(name + ".json"), "w", encoding="utf-8") as f:
        json.dump(spec, f, ensure_ascii=False)
    check("shot", f"@{name}.json", f"@{name}.png")
    return Image.open(path(name + ".png")).convert("RGBA")


for case in range(24):
    spec = {
        "now": stamp(NOW),
        "days": 7,
        "panel": rnd.choice([0, 1, 40, 70, 100]),
        "text": rnd.choice([80, 100, 125, 150]),
        "scale": rnd.choice([1, 1, 1.25, 1.5, 1.75, 2]),
        "max": rnd.randint(260, 980),
        "scroll": rnd.choice([0, 10**6, rnd.randint(1, 2500)]),
        "hot": rnd.random() < 0.5,
        "notices": ["가족 캘린더: 인터넷 연결 안 됨"] if rnd.random() < 0.3 else [],
        "feeds": [{"name": f"목록 {n}", "items": [item() for _ in range(rnd.randint(15, 60))]} for n in range(2)],
    }
    whole = shot(spec, "whole")
    moved = shot({**spec, "from": rnd.randint(0, 200)}, "moved")
    about = ", ".join(f"{k} {spec[k]}" for k in ("panel", "text", "scale", "max", "scroll", "hot"))
    report.expect(about, [band.getbbox() for band in ImageChops.difference(whole, moved).split()], [None] * 4)
report.finish()
