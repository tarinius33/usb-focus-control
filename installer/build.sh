#!/bin/bash
# Builds dist/USB-Focus-Control-Setup.exe on Linux. Needs: .NET SDK 10, NSIS, Python with markdown and pikepdf, Chrome.
# For the program alone, on any system: dotnet build src -c Release      Tests: dotnet test tests
set -e
root=$(cd "$(dirname "$0")/.." && pwd); w=$(mktemp -d); mkdir -p "$w/f/Source/src" "$w/f/Source/driver" "$w/f/Source/tests" "$w/f/Source/installer" "$w/src" "$w/driver" "$root/dist"
version=$(sed -n 's:.*<Version>\([0-9]*\.[0-9]*\).*:\1:p' "$root/src/UsbFocusControl.csproj")
cp "$root"/src/*.* "$w/src/"; cp "$root"/driver/*.* "$w/driver/"
(cd "$w/src" && dotnet build -c Release -o "$w/out" -v q); (cd "$w/driver" && dotnet build -c Release -o "$w/out" -v q)
cp "$w/out/USB Focus Control.exe" "$w/out/USB Focus Control ASCOM.dll" "$root/LICENSE.txt" "$w/f/"
python3 "$root/installer/pdf.py" "$w/f/USB Focus Control manual.pdf"
for d in src driver tests installer; do cp "$root/$d"/*.* "$w/f/Source/$d/"; done
cp "$root/installer/setup.nsi" "$root/installer/side.bmp" "$root/src/focus.ico" "$w/"
(cd "$w/f/Source"; for d in src driver tests installer; do for x in $d/*; do echo "Delete \"\$INSTDIR\\Source\\${x/\//\\}\""; done; echo "RMDir \"\$INSTDIR\\Source\\$d\""; done) > "$w/sources.nsh"
find "$w/f" -exec touch -d '2026-01-01 00:00:00 UTC' {} +
(cd "$w" && makensis -V2 "-DVERSION=$version" "-DFILES=$w/f" setup.nsi)
cp "$w/USB Focus Control Setup.exe" "$root/dist/USB-Focus-Control-Setup.exe"
cp "$w/f/USB Focus Control manual.pdf" "$root/dist/USB-Focus-Control-manual.pdf"; cp "$w/f/USB Focus Control manual.pdf" "$root/docs/manual.pdf"
(cd "$root/dist" && sha256sum USB-Focus-Control-Setup.exe > SHA256.txt)
echo "$w" > "${BUILD_DIR_FILE:-/dev/null}"
