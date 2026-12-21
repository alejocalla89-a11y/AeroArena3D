#!/usr/bin/env bash
# Optional OpenGL software backend for the Windows laboratory VM.
set -euo pipefail
root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
output=${1:-"$root/dist/.mesa-renderer"}
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
version=26.3.2
url="https://github.com/pal1000/mesa-dist-win/releases/download/$version/mesa3d-$version-release-mingw.7z"
curl -fL --retry 2 "$url" -o "$tmp/mesa.7z"
printf '%s  %s\n' 51c13c9c6fa0226d89141ccd6745a1352733fee6ecbcb99699599de64f49cbd7 "$tmp/mesa.7z" | sha256sum -c -
7z x -y "-o$tmp" "$tmp/mesa.7z" x64/opengl32.dll x64/libgallium_wgl.dll >/dev/null
mkdir -p "$output"
cp "$tmp/x64/opengl32.dll" "$tmp/x64/libgallium_wgl.dll" "$output/"
curl -fsSL https://docs.mesa3d.org/license.html -o "$output/Mesa-License.html"
curl -fsSL https://raw.githubusercontent.com/pal1000/mesa-dist-win/master/LICENSE -o "$output/Distribution-License.txt"
cat > "$output/NOTICE.txt" <<NOTICE
Optional software OpenGL renderer for Windows environments without accelerated OpenGL.
Mesa $version, MinGW x64 distribution by pal1000.
Binary release: https://github.com/pal1000/mesa-dist-win/releases/tag/$version
Mesa source: https://gitlab.freedesktop.org/mesa/mesa/-/tree/mesa-$version
Mesa license: https://docs.mesa3d.org/license.html
Original archive SHA-256: 51c13c9c6fa0226d89141ccd6745a1352733fee6ecbcb99699599de64f49cbd7
NOTICE
printf 'AEROARENA_SOFTWARE_RENDERER_DIR=%s\n' "$output"
