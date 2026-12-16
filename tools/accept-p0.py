"""Exercise a built Parallax Front CLI against the independent P0 oracles."""

import argparse
import hashlib
from itertools import zip_longest
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory


ROOT = Path(__file__).resolve().parents[1]
HANDOFF = ROOT / "handoff"
FIXTURES = HANDOFF / "fixtures"
RELEASE = ROOT / "src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli.dll"


def require(condition, message):
    if not condition:
        raise ValueError(message)


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8"))


def file_hashes(directory):
    return {str(p.relative_to(directory)): hashlib.sha256(p.read_bytes()).hexdigest()
            for p in directory.rglob("*") if p.is_file()}


def isolated_data(root):
    data = str(root / "data")
    return dict(os.environ, XDG_DATA_HOME=data, APPDATA=data, LOCALAPPDATA=data)


def check_standard_trace(actual, expected):
    with actual.open(encoding="utf-8") as left, expected.open(encoding="utf-8") as right:
        for tick, (a, b) in enumerate(zip_longest(left, right)):
            require(a and b and json.loads(a) == json.loads(b),
                    f"Standard pack mismatch at tick {tick}: expected {b}, got {a}")


def accept(cli, out, report):
    def execute(*args, expected=0, cwd=ROOT, reference=False):
        command = [sys.executable, "-B"] if reference else cli
        command = [*command, *map(str, args)]
        entry = {"cwd": str(cwd), "argv": command, "expectedExit": expected}
        report["commands"].append(entry)
        proc = subprocess.run(command, cwd=cwd, capture_output=True, timeout=60,
                              text=True, encoding="utf-8", env=env)
        entry.update(exitCode=proc.returncode, stdout=proc.stdout, stderr=proc.stderr)
        require(proc.returncode == expected,
                f"{args[0]}: expected exit {expected}, got {proc.returncode}: {proc.stderr}")
        if not reference and (expected == 0 or proc.stdout.strip()):
            entry["result"] = json.loads(proc.stdout)
            del entry["stdout"]

    traces = out / "traces"
    names = ("boundary", "late-bell")
    # Keep both expected traces and original content outside the CLI input tree.
    with TemporaryDirectory(dir=out) as temp:
        source = Path(temp)
        env = isolated_data(source)
        scenarios = source / "p0"
        scenarios.mkdir()
        for path in (FIXTURES / "p0").glob("*.json"):
            shutil.copyfile(path, scenarios / path.name)
        execute("validate", scenarios / "boundary.json")
        execute("verify-suite", scenarios, "--trace-dir", traces)
        execute(HANDOFF / "tools/check_handoff.py", "--actual-dir", traces, reference=True)
        invalid = read_json(scenarios / "boundary.json")
        ground = next(u for u in invalid["units"] if u["layer"] == "ground")
        ground["x"] = 41  # Outside the ground region, inside the map.
        bad_path = source / "invalid.json"
        bad_path.write_text(json.dumps(invalid), encoding="utf-8")
        execute("validate", bad_path, expected=2)

        mods = shutil.copytree(HANDOFF / "mods", source / "mods")
        profiles = shutil.copytree(HANDOFF / "profiles", source / "profiles")
        for name in names:
            options = ("--root", mods, "--profile", profiles / f"{name}.json")
            lock = out / f"{name}.lock.json"
            trace = out / f"{name}.ndjson"
            record = out / f"replay-{name}"
            execute("mods", "validate", *options, "--lock", lock)
            execute("run", *options, "--trace", trace, "--out", record)
            expected_lock = read_json(FIXTURES / "mods" / lock.name)
            for actual in (lock, record / "mods.lock.json"):
                require(read_json(actual) == expected_lock, f"Lock mismatch: {actual}")
            if name == "boundary":
                # The standard pack must reproduce the same trace as verify-suite.
                check_standard_trace(trace, traces / trace.name)
            else:
                execute(HANDOFF / "tools/check_mods.py", "--actual-lock", lock,
                        "--actual-trace", trace, reference=True)
            execute("replay", record, "--verify")

            existing = shutil.copytree(record, source / record.name)
            before = file_hashes(existing)
            execute("run", *options, "--trace", source / f"retry-{name}.ndjson",
                    "--out", existing, expected=4)
            require(file_hashes(existing) == before, f"Existing recording changed: {name}")

    # Discard the entire source tree before launching fresh processes for replay.
    with TemporaryDirectory(dir=out) as temp:
        isolated = Path(temp)
        env = isolated_data(isolated)
        for name in names:
            copy = shutil.copytree(out / f"replay-{name}", isolated / name)
            execute("replay", copy, "--verify", cwd=isolated)
        corrupt = isolated / "late-bell"
        palette = corrupt / "content/example.latebell/palettes/orchid.json"
        original = palette.read_bytes()
        # Change a single hex digit, leaving the JSON and the color valid.
        marker = original.index(b"#") + 1
        palette.write_bytes(original[:marker] + (b"0" if original[marker] != ord("0") else b"1")
                            + original[marker + 1:])
        execute("replay", corrupt, "--verify", expected=3, cwd=isolated)

    counts = {p.stem: len(p.read_bytes().splitlines()) for p in traces.glob("*.ndjson")}
    counts["late-bell"] = len((out / "late-bell.ndjson").read_bytes().splitlines())
    require(sum(counts.values()) == 415, f"Unexpected state counts: {counts}")
    report.update(states=counts, totalStates=sum(counts.values()), locks=list(names))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True, help="New evidence directory")
    parser.add_argument("--cli", type=Path, help="Native CLI executable instead of the Release DLL")
    args = parser.parse_args()
    cli = [str(args.cli.resolve())] if args.cli else ["dotnet", str(RELEASE)]
    out = args.out.resolve()
    try:
        out.mkdir(parents=True, exist_ok=False)
    except OSError as exc:
        parser.error(str(exc))

    report = {"passed": False, "commands": []}
    try:
        accept(cli, out, report)
        report["passed"] = True
    except (OSError, ValueError, subprocess.SubprocessError) as exc:
        report["error"] = str(exc)
        print(exc, file=sys.stderr)
    finally:
        path = out / "report.json"
        path.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        print(path)
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
