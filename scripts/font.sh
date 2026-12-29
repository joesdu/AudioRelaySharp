#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
font="${1:-/usr/share/fonts/noto-cjk/NotoSansCJK-Regular.ttc}"
work=$(mktemp)
trap 'unlink "$work"' EXIT
subset() {
  pyftsubset "$font" --font-number=2 --output-file="$1" --text-file="$work" --name-IDs='*' --name-languages='*'
}
# The browser canvas cannot fall back to system fonts. Future update
# notes are not known at build time. Include common simplified Chinese
# (GB 2312 level 1) and the app's own terms, including the latest notes.
cat src/Browser/Program.cs src/UI/{PlaybackPicker,ThemePicker,StudioTheme,UpdatePanel,Words}.cs \
    src/Browser/wwwroot/*.js scripts/release-notes.md > "$work"
python3 - <<'PY' >> "$work"
print(bytes(b for row in range(0xb0, 0xd8) for cell in range(0xa1, 0xff)
            for b in (row, cell)).decode("gb2312", errors="ignore"))
PY
subset src/Browser/wwwroot/Chinese.otf
# Keep platform fonts for Latin text. Only add the characters used by this app.
python3 -c 'import sys; print("".join(sorted(set(c for c in sys.stdin.read() if ord(c)>255))))' \
  < <(cat src/{Core,Core/Voice,Service,Desktop,Desktop/Linux,Cli,Cli/Mac,Android,UI}/*.cs scripts/release-notes.md) > "$work"
subset src/UI/Chinese.otf
