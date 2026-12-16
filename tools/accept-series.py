"""Acceptance for unattended series and measurement plumbing. No performance claims are made."""

import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import runpy
import subprocess
import sys
from tempfile import TemporaryDirectory


RELEASE = Path(__file__).resolve().parents[1] / "src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli.dll"


class Failure(Exception):
    pass


def check(ok, message):
    if not ok:
        raise Failure(message)


def read(path):
    return json.loads(path.read_bytes())


def compact(value):
    return json.dumps(value, separators=(",", ":")).encode("ascii")


def digest(folder):
    return {p.relative_to(folder): sha256(p.read_bytes()).hexdigest() for p in folder.rglob("*") if p.is_file()}


def accept(cli, root, report):
    home = str(root / "home")
    env = dict(os.environ, HOME=home, APPDATA=home, LOCALAPPDATA=home, XDG_DATA_HOME=home, DOTNET_CLI_HOME=home,
               DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")

    def run(*args, expected=0):
        proc = subprocess.run([*cli, "field", *args], cwd=root, env=env, timeout=120, capture_output=True)
        check(proc.returncode == expected, f"{args[0]} exited with {proc.returncode}, expected {expected}")
        return json.loads(proc.stderr if expected else proc.stdout)

    def begin(name):
        item = {"case": name, "passed": False}
        report["checks"].append(item)
        return item

    item = begin("three-independent-matches")
    options = ["--preset", "integrated", "--seed", "42"]
    command = ["series", *options, "--match-seed", "42", "--runs", "3", "--out", "series"]
    summary = run(*command)
    folder = root / "series"
    check(read(folder / "summary.json") == summary, "CLI response differs from series summary")
    matches = summary["matches"]
    check(summary["runs"] == len(matches) == 3 and [m["matchSeed"] for m in matches] == [42, 43, 44]
          and len({m["matchId"] for m in matches}) == 3, "Seeds or match identities are not distinct")
    check(summary["placementCalls"] == summary["phaseCalls"] == 0, "Unexpected inference in unattended series")
    check(sorted(p.name for p in folder.iterdir()) == ["run-0001", "run-0002", "run-0003", "summary.json"],
          "Series did not publish complete individual recording folders")
    item.update(passed=True, runs=3, seeds=[42, 43, 44])

    item = begin("fixed-terrain-new-seeds-and-replays")
    before = digest(folder)
    total = 0
    for i, match in enumerate(matches, 1):
        name = f"run-{i:04}"
        record = folder / name
        check(match["recording"] == name and match["verified"], "Unverified series entry")
        initial = read(record / "initial.json")
        grid = initial["scenario"]
        seed = 41 + i
        run("generate", *options, "--match-seed", str(seed), "--out", f"{name}.json")
        check(grid == read(root / f"{name}.json"), "Series changed more than the match-seed generation input")
        check(sha256(compact(grid["map"])).hexdigest() == summary["terrainHash"]
              and sha256(compact(grid["regions"])).hexdigest() == summary["regionHash"],
              "Terrain or movement domains changed during series")
        check(initial.get("modelId") is None and all(t["placement"] == "manual" for t in grid["teams"]),
              "Model selected for a generated series")
        replay = run("replay", "series/" + name, "--verify", "--trace", name + ".ndjson")
        trace = [json.loads(line) for line in (root / (name + ".ndjson")).read_bytes().splitlines()]
        check(replay["verified"] and replay["result"] == match["result"] and replay["teams"] == match["teams"]
              and replay["matchId"] == match["matchId"] and trace[-1]["sha256"] == match["stateHash"]
              and len(trace) == replay["states"] == match["result"]["tick"] + 1,
              "Independent replay disagrees with summary")
        total += len(trace)
    item.update(passed=True, replayStates=total, terrainHash=summary["terrainHash"])

    item = begin("preserve-existing-and-reject-invalid-ranges")
    run(*command, expected=4)
    for args in (["--runs", "0"], ["--runs", "2", "--match-seed", "2147483647"],
                 ["--runs", "1", "--model", "unused"], ["--runs", "1", "--width", "0"]):
        run("series", *args, "--out", "rejected", expected=2)
        check(not list(root.glob("rejected*")), "Invalid options produced a partial series")
    run("measure", "--record", "series/run-0001", expected=4)
    run("measure", "--air-width", "0", expected=2)
    run("measure", "--air-depth", "33", expected=2)
    check(before == digest(folder), "A replay or refused operation modified the old recordings")
    item.update(passed=True)

    # Exercise the real worker, parameter matrix and metrics checks once. Only measure-fields.py's
    # public command runs the repeated performance experiment and retains its measurements.
    item = begin("worker-contract-only")
    driver = runpy.run_path(str(Path(__file__).with_name("measure-fields.py")))
    scratch = root / "smoke"
    scratch.mkdir()
    smoke = {"cases": {}, "checks": []}
    try:
        driver["measure"](cli, scratch, env, 1, smoke)
    except driver["Failure"] as exc:
        raise Failure(str(exc)) from exc
    check(len(smoke["checks"]) == 5 and all(c["matchingTrials"] == 2 for c in smoke["checks"]),
          "Recording on/off agreement missing from the measurement matrix")
    check(not list(scratch.rglob("*.warmup-*")), "Warmup files remained in the sample folder")
    for case, case_data in smoke["cases"].items():
        trace_file = f"{case}.ndjson"
        replay = run("replay", f"smoke/recordings/{case}-record-01", "--verify", "--trace", trace_file)
        states = [json.loads(line)["state"] for line in (root / trace_file).read_bytes().splitlines()]
        trace_hash = sha256(b"".join(compact(state) + b"\n" for state in states)).hexdigest()
        check(replay["verified"] and len(states) == case_data["states"] and trace_hash == case_data["stateTraceSha256"],
              "A per-trial state digest does not match the independent replay")
    item.update(passed=True, cases=list(smoke["cases"]), statesMatched=True, formalMeasurement=False)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, help="Native Release executable instead of the Release DLL")
    parser.add_argument("--out", type=Path, required=True, help="New evidence directory")
    args = parser.parse_args()
    cli = [str(args.cli.resolve())] if args.cli else ["dotnet", str(RELEASE)]
    out = args.out.resolve()
    try:
        out.mkdir(parents=True, exist_ok=False)
    except OSError:
        parser.error("Choose an unused writable directory.")
    report = {"passed": False, "native": bool(args.cli), "checks": []}
    try:
        with TemporaryDirectory(dir=out) as temp:
            accept(cli, Path(temp), report)
        report["passed"] = True
    except Failure as exc:
        report["error"] = str(exc)
    except Exception as exc:
        report["error"] = type(exc).__name__
    text = json.dumps(report, indent=2) + "\n"
    (out / "report.json").write_text(text, encoding="utf-8")
    print(text, end="")
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
