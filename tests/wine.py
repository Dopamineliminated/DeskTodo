"""Wine으로 out/Check.exe를 돌리는 도우미. 환경 변수는 tests/env.sh가 정한다."""
import os
import subprocess

WORK = os.environ["WORK"]


def path(name):
    return os.path.join(WORK, name)


def check(*args):
    """Check.exe를 돌려 출력을 돌려준다. 앞에 @가 붙은 인자는 WORK 폴더의 파일을 가리키는 윈도우 경로로 바꾼다."""
    args = ["Z:" + path(a[1:]).replace("/", "\\") if a.startswith("@") else a for a in args]
    done = subprocess.run([os.environ["WINE"], "out/Check.exe", *args], check=True, capture_output=True)
    return done.stdout.decode("utf-8", "replace")


class Report:
    """통과와 실패를 적고, 끝날 때 실패한 수를 알려 준다."""

    failed = 0

    def expect(self, name, got, want=True):
        ok = got == want
        self.failed += not ok
        print("통과" if ok else "실패", name)
        if not ok:
            print("  결과", got)
            print("  기대", want)

    def finish(self):
        print("실패", self.failed)
        raise SystemExit(self.failed > 0)
