#!/usr/bin/env bash
# Run inside a graphical desktop. The C# test advances a controlled match clock between rendered frames.
set -euo pipefail
cd "$(dirname "$0")/.."
dest="$(realpath -m "${1:?Provide an unused output directory}")"
test ! -e "$dest" || { echo "Output already exists" >&2; exit 2; }
godot_bin="${GODOT_BIN:-godot}"
client=client/Parallax.Godot
dotnet build "$client/Parallax.Godot.csproj" -c Debug
"$godot_bin" --path "$client" --audio-driver Dummy -- --check-ui "$dest"
python3 handoff/tools/check_mods.py --actual-lock "$dest/late-bell.lock.json" --actual-trace "$dest/late-bell.ndjson"
python3 - "$dest" <<'PY'
from pathlib import Path
import json, sys
root = Path(sys.argv[1])
def trace(file):
    return [json.loads(row) for row in file.read_text(encoding='utf8').splitlines()]
expected = trace(Path("handoff/fixtures/p0/boundary.ndjson"))
for file in ("boundary.ndjson", "boundary-4x.ndjson", "boundary-restored.ndjson"):
    if trace(root / file) != expected:
        sys.exit(f"{file}: standard trace mismatch")
if (root / "boundary-t70-b1.json").read_bytes() != (root / "replay-t70-b1.json").read_bytes():
    sys.exit("B1 projection mismatch")
report = json.loads((root / "ui.json").read_text(encoding="utf8"))
if not report["passed"]:
    sys.exit("UI check failed")
print("Rendered checks OK:", len(report["checks"]), "Standard, 4x and post-MOD traces match. B1 replay matches.")
PY
