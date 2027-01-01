#!/bin/bash
# 리눅스에서 빌드한다. 윈도우에서는 build.bat을 쓴다.
. "$(dirname "$0")/env.sh"
set -e
mkdir -p out
refs="-nostdlib -noconfig"
for name in mscorlib System System.Core System.Drawing System.Windows.Forms System.Net.Http System.Security; do
  refs="$refs -r:$REF/$name.dll"
done
build() {
  dotnet "$CSC" -nologo -langversion:5 -warn:4 -optimize+ -debug- -deterministic+ -platform:anycpu -utf8output \
    $refs -win32icon:app.ico -resource:app.ico,app.ico "$@"
}
build -target:winexe -win32manifest:app.manifest -out:out/DeskTodo.exe src/*.cs
build -target:winexe -win32manifest:app.manifest -main:DeskTodo.TestMain -out:out/DeskTodoTest.exe src/*.cs tests/TestMain.cs
build -target:exe -main:DeskTodo.Check -out:out/Check.exe src/*.cs tests/Check.cs
build -target:exe -out:out/FakeShell.exe tests/FakeShell.cs
