#!/usr/bin/env bash
# A C# exception in _ExitTree can be logged after the final assertion even when Godot exits 0.
set -euo pipefail
"${GODOT_BIN:-godot}" "$@" 2>&1 | awk '
    { print; fflush() }
    /(^|[[:space:]])(ERROR:|Unhandled exception\.)/ { failed = 1 }
    END { exit failed ? 1 : 0 }
'
