# 리눅스에서 빌드하고 Wine으로 시험할 때 쓰는 값. 미리 정해 둔 것이 있으면 그것을 쓴다.
export WINEPREFIX="${WINEPREFIX:-$HOME/.wine-desktodo}" WINEARCH=win64 WINEDEBUG=-all DISPLAY="${DISPLAY:-:77}"
export TZ=Asia/Seoul LC_ALL=C.UTF-8 # 시험의 기댓값은 한국 시각 기준
export WINE="${WINE:-$(command -v wine64 || command -v wine)}"
export REF="${REF:-/opt/reference-assemblies/v4.8}"
export CSC="${CSC:-$(ls /usr/lib/dotnet/sdk/*/Roslyn/bincore/csc.dll /usr/share/dotnet/sdk/*/Roslyn/bincore/csc.dll 2>/dev/null | tail -1)}"
export WORK="${WORK:-/tmp/desktodo}"
mkdir -p "$WORK"
cd "$(dirname "${BASH_SOURCE[0]}")/.."
