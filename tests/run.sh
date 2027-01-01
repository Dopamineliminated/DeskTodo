#!/bin/bash
# 가짜 노션·구글 서버에 붙인 시험용 프로그램을 띄워 눈으로 본다. 먼저 tests/all.sh를 한 번 돌려 둔다.
# 예: tests/run.sh long height=80 panel=40 text=130 side=left days=30
. "$(dirname "$0")/env.sh"
python3 tests/mock.py 8099 & mock=$!
trap 'kill $mock' EXIT
"$WINE" out/DeskTodoTest.exe seed "$@"
"$WINE" out/DeskTodoTest.exe
