#!/usr/bin/env bash
# Publishes the Stage 0 test app as a folder that needs nothing installed, and zips it (TASK-008).
# The zip is artifacts/SchoolManagerStage0.zip.
set -euo pipefail
cd "$(dirname "$0")/.."

folder=artifacts/SchoolManagerStage0
rm -rf "$folder" "$folder.zip"

dotnet publish tools/Stage0 -c Release -r win-x64 --self-contained -o "$folder"
cp tools/Stage0/README-STAGE0.md "$folder/"

# Every font in the app travels with its licence.
for licence in OFL-Inter.txt OFL-NotoSans.txt OFL-NotoSansDevanagari.txt; do
  find "$folder" -name "$licence" | grep -q . || { echo "Missing font licence: $licence" >&2; exit 1; }
done

# Git Bash on Windows has no zip program, so PowerShell is used there.
if command -v zip >/dev/null; then
  (cd artifacts && zip -qr SchoolManagerStage0.zip SchoolManagerStage0)
else
  powershell -NoProfile -Command "Compress-Archive -Path '$folder' -DestinationPath '$folder.zip'"
fi

echo "Made $folder.zip"
