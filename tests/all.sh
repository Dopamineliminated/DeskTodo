#!/bin/bash
# 빌드하고 시험을 모두 돌린다. 하나라도 실패하면 0이 아닌 값으로 끝난다.
. "$(dirname "$0")/env.sh"
tests/build.sh || exit 1
failed=0

"$WINE" out/Check.exe script "Z:${WORK//\//\\}\\script.gs"
node tests/test_script.js || failed=1

python3 tests/mock.py 8099 2027-01-01 & started="$!"
trap 'kill $started 2>/dev/null' EXIT
sleep 1
for test in test_ics test_misc test_fetch test_scroll; do
  echo "== $test"
  python3 tests/$test.py || failed=1
done

# 창 순서는 화면(Xvfb 등)과 창 관리자(openbox 등)가 있어야 볼 수 있다
if xdotool getdisplaygeometry >/dev/null 2>&1; then
  for list in long days=1; do
    echo "== 창 순서 ($list)"
    "$WINE" out/DeskTodoTest.exe seed $list
    "$WINE" out/DeskTodoTest.exe & app=$!
    started="$started $app"
    sleep 8
    kill -0 $app 2>/dev/null || { echo "실패 시험용 프로그램이 꺼졌거나 이미 켜져 있음"; failed=1; break; }
    "$WINE" out/FakeShell.exe || failed=1
    kill $app
    sleep 2
  done
fi

[ $failed = 0 ] && echo "모두 통과" || echo "실패한 것이 있음"
exit $failed
